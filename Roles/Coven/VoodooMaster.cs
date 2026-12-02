using Hazel;
using InnerNet;
using TOHE.Roles.Core;
using static TOHE.Options;
using static TOHE.Translator;
using static TOHE.Utils;

namespace TOHE.Roles.Coven;

internal class VoodooMaster : CovenManager
{
    //===========================SETUP================================\\
    private const int Id = 30700;
    public override bool IsDesyncRole => true;
    public override CustomRoles ThisRoleBase => CustomRoles.Impostor;
    public override Custom_RoleType ThisRoleType => Custom_RoleType.CovenUtility;
    //==================================================================\\

    private static OptionItem VoodooCooldown;
    private static OptionItem VoodoosPerRound;
    private static OptionItem CanDollCoven;
    private static OptionItem NecroAbilityCanKillCov;

    private static readonly Dictionary<byte, List<byte>> Dolls = [];
    private static readonly Dictionary<byte, HashSet<byte>> ReportingBlocks = [];
    private static readonly Dictionary<byte, bool> PreviousCanReport = [];

    public override void SetupCustomOption()
    {
        SetupSingleRoleOptions(Id, TabGroup.CovenRoles, CustomRoles.VoodooMaster, 1, zeroOne: false);
        VoodooCooldown = FloatOptionItem.Create(Id + 10, "VoodooCooldown", new(0f, 180f, 2.5f), 30f, TabGroup.CovenRoles, false).SetParent(CustomRoleSpawnChances[CustomRoles.VoodooMaster])
            .SetValueFormat(OptionFormat.Seconds);
        VoodoosPerRound = IntegerOptionItem.Create(Id + 11, "VoodooMasterPerRound", new(1, 15, 1), 1, TabGroup.CovenRoles, false).SetParent(CustomRoleSpawnChances[CustomRoles.VoodooMaster])
            .SetValueFormat(OptionFormat.Players);
        CanDollCoven = BooleanOptionItem.Create(Id + 12, "VoodooMasterCanDollCoven", true, TabGroup.CovenRoles, false).SetParent(CustomRoleSpawnChances[CustomRoles.VoodooMaster]);
        NecroAbilityCanKillCov = BooleanOptionItem.Create(Id + 13, "VoodooMasterNecroCanKillCov", true, TabGroup.CovenRoles, false).SetParent(CustomRoleSpawnChances[CustomRoles.VoodooMaster]);
    }
    public override void Init()
    {
        Dolls.Clear();
        ReportingBlocks.Clear();
        PreviousCanReport.Clear();
    }
    public override void Add(byte PlayerId)
    {
        Dolls[PlayerId] = [];
        ReportingBlocks[PlayerId] = [];
        AbilityLimit = VoodoosPerRound.GetInt();
        GetPlayerById(PlayerId)?.AddDoubleTrigger();
    }

    private void SendRPC(byte action, byte targetId)
    {
        var writer = CustomRpcTransport.Start(CustomRPC.SyncRoleSkill, SendOption.Reliable);
        writer.WriteNetObject(_Player);
        writer.Write(action);
        writer.Write(targetId);
        CustomRpcTransport.Finish(writer);

    }
    public override void ReceiveRPC(MessageReader reader, PlayerControl player)
    {
        byte action = reader.ReadByte();
        byte targetId = reader.ReadByte();

        switch (action)
        {
            case 0: Dolls[player.PlayerId].Add(targetId); break;
            case 1: Dolls[player.PlayerId].Remove(targetId); break;
            case 2: Dolls[player.PlayerId].Clear(); break;
        }
    }
    public override bool CanUseKillButton(PlayerControl pc) => true;
    public override void SetKillCooldown(byte id) => Main.AllPlayerKillCooldown[id] = VoodooCooldown.GetFloat();
    public override void SetAbilityButtonText(HudManager hud, byte playerId) =>
        hud.KillButton.OverrideText(GetString("ShamanButtonText"));
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
        => IsDoll(seer.PlayerId, seen.PlayerId) ? ColorString(GetRoleColor(CustomRoles.VoodooMaster), "✂") : string.Empty;
    public override string GetMarkOthers(PlayerControl seer, PlayerControl target, bool isForMeeting = false)
    {
        if (_Player == null) return string.Empty;
        if (IsDoll(_Player.PlayerId, target.PlayerId) && ((seer.IsPlayerCovenTeam() && seer.PlayerId != _Player.PlayerId) || !seer.IsAlive()))
        {
            return ColorString(GetRoleColor(CustomRoles.VoodooMaster), "✂");
        }
        return string.Empty;
    }
    public static bool IsDoll(byte pc, byte target) => Dolls.TryGetValue(pc, out var dollList) && dollList.Contains(target);
    internal static PlayerControl GetRandomLiveDoll(PlayerControl master)
    {
        if (master == null || !Dolls.TryGetValue(master.PlayerId, out var dolls)) return null;
        return dolls.Select(id => GetPlayerById(id))
            .Where(player => player != null && player != master && player.Data != null && !player.Data.Disconnected && !player.IsDisconnected() && player.IsAlive())
            .ToList().RandomElement();
    }
    internal static PlayerControl RedirectMeetingEffect(PlayerControl target)
    {
        if (target == null || target.GetRoleClass() is not VoodooMaster master) return target;
        var doll = GetRandomLiveDoll(target);
        if (doll == null) return target;

        RemoveDoll(target.PlayerId, doll.PlayerId);
        master.SendRPC(1, doll.PlayerId);
        SendMessage(string.Format(GetString("VoodooMasterTargetInMeeting"), doll.GetRealName()), target.PlayerId);
        return doll;
    }

    public override bool ForcedCheckMurderAsKiller(PlayerControl killer, PlayerControl target)
    {
        if (!HasNecronomicon(killer))
        {
            SetDoll(killer, target);
            return false;
        }
        if (killer.CheckDoubleTrigger(target, () => { SetDoll(killer, target); }))
        {
            if (HasNecronomicon(killer))
            {
                if (target.IsPlayerCovenTeam())
                {
                    killer.Notify(GetString("CovenDontKillOtherCoven"));
                    return false;
                }
                else return true;
            }
        }
        return false;
    }
    private void SetDoll(PlayerControl killer, PlayerControl target)
    {
        if (IsDoll(killer.PlayerId, target.PlayerId)) return;
        if (AbilityLimit > 0 && (!target.IsPlayerCovenTeam() || CanDollCoven.GetBool()))
        {
            Dolls[killer.PlayerId].Add(target.PlayerId);
            AbilityLimit--;
            SendRPC(0, target.PlayerId);

            killer.RpcGuardAndKill(target);
            killer.Notify(string.Format(GetString("VoodooMasterDolledSomeone"), target.GetRealName()));
            killer.ResetKillCooldown();
            killer.SetKillCooldown();
            if (HasNecronomicon(killer))
            {
                PreviousCanReport.TryAdd(target.PlayerId, ReportDeadBodyPatch.CanReport[target.PlayerId]);
                ReportingBlocks[killer.PlayerId].Add(target.PlayerId);
                ReportDeadBodyPatch.CanReport[target.PlayerId] = false;
            }
        }
        else if (target.IsPlayerCovenTeam() && !CanDollCoven.GetBool()) killer.Notify(GetString("VoodooMasterNoDollCoven"));
        else killer.Notify(GetString("VoodooMasterNoDollsLeft"));
    }
    public override bool OnCheckMurderAsTarget(PlayerControl killer, PlayerControl target)
    {
        if (Dolls[_Player.PlayerId].Count < 1) return true;
        if (killer.IsPlayerCovenTeam()) return true;

        PlayerControl ChoosenTarget = GetRandomLiveDoll(target);
        if (ChoosenTarget == null) return true;

        RemoveDoll(target.PlayerId, ChoosenTarget.PlayerId);
        SendRPC(1, ChoosenTarget.PlayerId);
        // The original attack already passed the interval check; this is its redirected target.
        CheckMurderPatch.LastKillAttemptTime.Remove(killer.PlayerId);
        if (killer.CheckForInvalidMurdering(ChoosenTarget) && killer.RpcCheckAndMurder(ChoosenTarget, check: true) && !ChoosenTarget.IsTransformedNeutralApocalypse())
        {
            killer.RpcMurderPlayer(ChoosenTarget);
            ChoosenTarget.SetRealKiller(_Player);
        }
        else
        {
            _Player.Notify(GetString("Shaman_KillerCannotMurderChosenTarget"), time: 10f);
        }
        return false;
    }
    private static void RemoveDoll(byte masterId, byte targetId)
    {
        if (!Dolls[masterId].Remove(targetId)) return;
        if (ReportingBlocks[masterId].Remove(targetId) &&
            !ReportingBlocks.Values.Any(blocked => blocked.Contains(targetId)) &&
            PreviousCanReport.Remove(targetId, out var canReport))
            ReportDeadBodyPatch.CanReport[targetId] = canReport;
    }
    private void ClearDolls(byte masterId)
    {
        if (!Dolls.TryGetValue(masterId, out var dolls) || dolls.Count == 0) return;

        foreach (var doll in dolls.ToArray()) RemoveDoll(masterId, doll);
        if (AmongUsClient.Instance.AmHost && _Player != null) SendRPC(2, byte.MaxValue);
    }
    public override void Remove(byte playerId) => ClearDolls(playerId);
    public override void AfterMeetingTasks()
    {
        ClearDolls(_state.PlayerId);
        AbilityLimit = VoodoosPerRound.GetInt();
    }
    public override bool CheckMurderOnOthersTarget(PlayerControl killer, PlayerControl target)
    {
        if (!IsDoll(_Player.PlayerId, target.PlayerId)) return false;
        if (!HasNecronomicon(_Player)) return false;
        if (!killer.IsPlayerCovenTeam() || NecroAbilityCanKillCov.GetBool())
        {
            killer.SetDeathReason(PlayerState.DeathReason.Sacrifice);
            killer.SetRealKiller(target);
            killer.RpcMurderPlayer(killer);
        }
        return false;
    }
}
