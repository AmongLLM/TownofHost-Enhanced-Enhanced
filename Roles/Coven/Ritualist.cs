using AmongUs.GameOptions;
using Hazel;
using System;
using TOHE.Modules.ChatManager;
using TOHE.Roles.AddOns.Common;
using TOHE.Roles.Core;
using TOHE.Roles.Crewmate;
using UnityEngine;
using static TOHE.Options;
using static TOHE.Translator;
using static TOHE.Utils;

namespace TOHE.Roles.Coven;

internal class Ritualist : CovenManager
{
    //===========================SETUP================================\\
    private const int Id = 30800;
    public override bool IsDesyncRole => true;
    public override CustomRoles ThisRoleBase => CustomRoles.Impostor;
    public override Custom_RoleType ThisRoleType => Custom_RoleType.CovenPower;
    //==================================================================\\

    private static OptionItem MaxRitsPerRound;
    public static OptionItem TryHideMsg;
    public static OptionItem EnchantedKnowsCoven;
    public static OptionItem EnchantedKnowsEnchanted;
    public static OptionItem ConvertedRitCanTargetCoven;
    public static OptionItem TNACanBeRitualed;
    private static OptionItem OverrideKillCooldown;
    private static OptionItem KillCooldown;

    private static readonly Dictionary<byte, int> RitualLimit = [];
    private static readonly Dictionary<byte, List<byte>> EnchantedPlayers = [];

    public override void SetupCustomOption()
    {
        SetupSingleRoleOptions(Id, TabGroup.CovenRoles, CustomRoles.Ritualist, 1, zeroOne: false);
        MaxRitsPerRound = IntegerOptionItem.Create(Id + 10, "RitualistMaxRitsPerRound", new(1, 15, 1), 2, TabGroup.CovenRoles, false).SetParent(CustomRoleSpawnChances[CustomRoles.Ritualist])
            .SetValueFormat(OptionFormat.Times);
        TryHideMsg = BooleanOptionItem.Create(Id + 11, "RitualistTryHideMsg", true, TabGroup.CovenRoles, false).SetParent(CustomRoleSpawnChances[CustomRoles.Ritualist])
            .SetColor(Color.green);
        EnchantedKnowsCoven = BooleanOptionItem.Create(Id + 12, "RitualistEnchantedKnowsCoven", true, TabGroup.CovenRoles, false).SetParent(CustomRoleSpawnChances[CustomRoles.Ritualist]);
        EnchantedKnowsEnchanted = BooleanOptionItem.Create(Id + 13, "RitualistEnchantedKnowsEnchanted", true, TabGroup.CovenRoles, false).SetParent(CustomRoleSpawnChances[CustomRoles.Ritualist]);
        ConvertedRitCanTargetCoven = BooleanOptionItem.Create(Id + 14, "RitualistConvertedRitCanTargetCoven", true, TabGroup.CovenRoles, false).SetParent(CustomRoleSpawnChances[CustomRoles.Ritualist]);
        TNACanBeRitualed = BooleanOptionItem.Create(Id + 15, "RitualistCanTargetTransformedApocalypse", false, TabGroup.CovenRoles, false).SetParent(CustomRoleSpawnChances[CustomRoles.Ritualist]);
        OverrideKillCooldown = BooleanOptionItem.Create(Id + 16, "OverrideKillCooldown", false, TabGroup.CovenRoles, false).SetParent(CustomRoleSpawnChances[CustomRoles.Ritualist]);
        KillCooldown = FloatOptionItem.Create(Id + 17, GeneralOption.KillCooldown, new(0f, 180f, 2.5f), 30f, TabGroup.CovenRoles, false).SetParent(OverrideKillCooldown)
            .SetValueFormat(OptionFormat.Seconds);
    }
    public override void Init()
    {
        RitualLimit.Clear();
        EnchantedPlayers.Clear();
    }
    public override void Add(byte PlayerId)
    {
        EnchantedPlayers[PlayerId] = [];
        RitualLimit[PlayerId] = MaxRitsPerRound.GetInt();
    }
    public override bool CanUseKillButton(PlayerControl pc) => CanKill(pc);
    public override void SetKillCooldown(byte id) =>
        Main.AllPlayerKillCooldown[id] = OverrideKillCooldown.GetBool() ? KillCooldown.GetFloat() : DefaultKillCooldown;
    public override void OnReportDeadBody(PlayerControl hatsune, NetworkedPlayerInfo miku)
    {
        foreach (var pid in RitualLimit.Keys)
        {
            RitualLimit[pid] = MaxRitsPerRound.GetInt();
        }
    }
    public override bool OnCheckMurderAsKiller(PlayerControl killer, PlayerControl target)
    {
        if (IsAlly(killer, target))
        {
            killer.Notify(GetString("CovenDontKillOtherCoven"));
            return false;
        }
        return true;
    }
    public override string NotifyPlayerName(PlayerControl seer, PlayerControl target, string TargetPlayerName = "", bool IsForMeeting = false)
        => IsForMeeting && seer.IsAlive() && target.IsAlive() ? ColorString(GetRoleColor(CustomRoles.Ritualist), target.PlayerId.ToString()) + " " + TargetPlayerName : "";
    public override string PVANameText(PlayerVoteArea pva, PlayerControl seer, PlayerControl target)
        => seer.IsAlive() && target.IsAlive() ? ColorString(GetRoleColor(CustomRoles.Ritualist), target.PlayerId.ToString()) + " " + pva.NameText.text : "";
    public static bool RitualistMsgCheck(PlayerControl pc, string msg, bool isUI = false)
    {
        var originMsg = msg;

        if (!AmongUsClient.Instance.AmHost) return false;
        if (!GameStates.IsMeeting || pc == null || GameStates.IsExilling) return false;
        if (!pc.Is(CustomRoles.Ritualist)) return false;

        int operate = 0; // 1:ID 2:猜测
        msg = msg.ToLower().TrimStart().TrimEnd();
        if (CheckCommond(ref msg, "id|guesslist|gl|编号|玩家编号|玩家id|id列表|玩家列表|列表|所有id|全部id|編號|玩家編號")) operate = 1;
        else if (CheckCommond(ref msg, "rt|rit|ritual|bloodritual|鲜血仪式|仪式|献祭|举行|附魔", false)) operate = 2;
        else return false;

        if (!pc.IsAlive())
        {
            pc.ShowInfoMessage(isUI, GetString("GuessDead"));
            return true;
        }

        if (operate == 1)
        {
            SendMessage(GuessManager.GetFormatString(), pc.PlayerId);
            return true;
        }

        else if (operate == 2)
        {
            if (Dreamweaver.IsInsomnia(pc.PlayerId))
            {
                pc.ShowInfoMessage(isUI, GetString("Dreamweaver.InsomniaNotification"));
                return true;
            }
            /*
            if (TryHideMsg.GetBool())
            {
                TryHideMsgForRitual();
                ChatManager.SendPreviousMessagesToAll();
            }
            */

            byte targetId;
            CustomRoles[] candidates;
            string error;
            if (!MsgToPlayerAndRole(msg, out targetId, out candidates, out error))
            {
                pc.ShowInfoMessage(isUI, error);
                return true;
            }
            var target = Utils.GetPlayerById(targetId);
            if (target == null || target.Data == null || target.Data.Disconnected || !target.IsAlive())
            {
                pc.ShowInfoMessage(isUI, GetString("GuessNull"));
                return true;
            }
            var selected = GuessCandidateSelector.Select(candidates,
                candidate => GetCandidateError(pc, target, candidate) == null, candidate => target.Is(candidate));
            if (!selected.HasValue)
            {
                pc.ShowInfoMessage(isUI, GetString(GetCandidateError(pc, target, candidates[0])));
                return true;
            }
            if (TryHideMsg.GetBool())
            {
                ChatBufferCover.Send(ChatBufferCover.Kind.Ritual);
            }
            else if (!HostOnlyChatCommand.IsActive && pc.AmOwner) SendMessage(originMsg, 255, pc.GetRealName());
            var role = selected.Value;
            if (RitualLimit[pc.PlayerId] <= 0)
            {
                pc.ShowInfoMessage(isUI, GetString("RitualistRitualMax"));
                return true;
            }
            
            if (!target.Is(role))
            {
                RPC.PlaySoundRPC(pc.PlayerId, Sounds.SabotageSound);
                pc.ShowInfoMessage(isUI, GetString("RitualistRitualFail"));
                RitualLimit[pc.PlayerId] = 0;
                return true;
            }
            if (!target.CanBeRecruitedBy(pc))
            {
                pc.ShowInfoMessage(isUI, GetString("RitualistRitualImpossible"));
                return true;
            }

            Logger.Info($"{pc.GetNameWithRole()} enchant {target.GetNameWithRole()}", "Ritualist");

            RitualLimit[pc.PlayerId]--;

            EnchantedPlayers[pc.PlayerId].Add(target.PlayerId);
            RPC.PlaySoundRPC(target.PlayerId, Sounds.TaskUpdateSound);
            SendMessage(string.Format(GetString("RitualistConvertNotif"), CustomRoles.Ritualist.ToColoredString()), sendTo: target.PlayerId, title: CustomRoles.Ritualist.ToColoredString().ToUpper());
            RPC.PlaySoundRPC(pc.PlayerId, Sounds.TaskComplete);
            SendMessage(string.Format(GetString("RitualistRitualSuccess"), $"<b>{target.GetRealName()}</b>"), pc.PlayerId, title: CustomRoles.Ritualist.ToColoredString().ToUpper());
            return true;
        }
        return false;
    }
    public static string GetCandidateError(PlayerControl pc, PlayerControl target, CustomRoles role)
    {
        var error = pc.GetRoleClass().GetGuessRoleError(pc, target, role)
            ?? target.GetRoleClass().GetGuessedRoleError(pc, target, role);
        if (error != null) return error;
        if (Jailer.IsTarget(pc.PlayerId) && role != CustomRoles.Jailer) return "JailedCanOnlyGuessJailer";
    
        if (role.IsAdditionRole())
        {
            return "RitualistGuessAddon";
        }

        if (role == CustomRoles.GM || target.Is(CustomRoles.GM))
        {
            return "GuessGM";
        }

        return null;
    }
    /*
    private static void TryHideMsgForRitual()
    {
        ChatUpdatePatch.DoBlockChat = true;
        if (ChatManager.quickChatSpamMode != QuickChatSpamMode.QuickChatSpam_Disabled)
        {
            ChatManager.SendQuickChatSpam();
            ChatUpdatePatch.DoBlockChat = false;
            return;
        }

        List<CustomRoles> roles = CustomRolesHelper.AllRoles.Where(x => x is not CustomRoles.NotAssigned).ToList();
        var rd = IRandom.Instance;
        string msg;
        string[] command = ["rt", "rit", "ritual", "bloodritual"];
        for (int i = 0; i < 20; i++)
        {
            msg = "/";
            if (rd.Next(1, 100) < 20)
            {
                msg += "id";
            }
            else
            {
                msg += command[rd.Next(0, command.Length - 1)];
                msg += rd.Next(1, 100) < 50 ? string.Empty : " ";
                msg += rd.Next(0, 15).ToString();
                msg += rd.Next(1, 100) < 50 ? string.Empty : " ";
                CustomRoles role = roles.RandomElement();
                msg += rd.Next(1, 100) < 50 ? string.Empty : " ";
                msg += Utils.GetRoleName(role);

            }
            var player = Main.AllAlivePlayerControls.RandomElement();
            DestroyableSingleton<HudManager>.Instance.Chat.AddChat(player, msg);
            var writer = CustomRpcSender.Create("MessagesToSend", SendOption.None);
            writer.StartMessage(-1);
            writer.StartRpc(player.NetId, (byte)RpcCalls.SendChat)
                .Write(msg)
                .EndRpc();
            writer.EndMessage();
            writer.SendMessage();
        }
        ChatUpdatePatch.DoBlockChat = false;
    }
    */
    public override void AfterMeetingTasks()
    {
        var ritualist = _Player;
        if (ritualist == null || ritualist.Data == null || ritualist.Data.Disconnected) return;

        var pending = EnchantedPlayers[ritualist.PlayerId];
        foreach (var id in pending)
        {
            var target = GetPlayerById(id);
            if (target != null && target.Data != null && !target.Data.Disconnected && target.IsAlive())
                ConvertRole(ritualist, target);
        }
        pending.Clear();
    }
    public void ConvertRole(PlayerControl killer, PlayerControl target)
    {
        var addon = killer.GetBetrayalAddon(true);
        if (target.CanBeRecruitedBy(killer))
        {
            Logger.Info("Set converted: " + target.GetNameWithRole().RemoveHtmlTags() + " to " + addon.ToString(), "Ritualist Assign");
            target.RpcSetCustomRole(addon);
            if (addon == CustomRoles.Enchanted && IndependentCoven.Enabled)
                IndependentCoven.Recruit(killer, target);
            if (addon is CustomRoles.Admired)
            {
                Admirer.AdmiredList[killer.PlayerId].Add(target.PlayerId);
                Admirer.SendRPC(killer.PlayerId, target.PlayerId);
            }
        }
    }
    private static bool MsgToPlayerAndRole(string msg, out byte id, out CustomRoles[] roles, out string error)
    {
        roles = [];
        error = GetString("RitualistCommandHelp");
        if (!RoleNameIndex.TrySplitGuess(msg, out id, out var roleName)) return false;

        roles = RoleNameResolver.Resolve(roleName);
        return roles.Length != 0;
    }
    public static bool CheckCommond(ref string msg, string command, bool exact = true)
    {
        foreach (var comm in command.Split('|').OrderByDescending(alias => alias.Length))
        {
            if (exact)
            {
                if (msg == "/" + comm) return true;
            }
            else
            {
                if (msg.StartsWith("/" + comm))
                {
                    msg = msg[(comm.Length + 1)..];
                    return true;
                }
            }
        }
        return false;
    }
    internal static bool CanConvertCovenAlly(CustomRoles addon) =>
        addon is not (CustomRoles.Enchanted or CustomRoles.NotAssigned) && ConvertedRitCanTargetCoven.GetBool();

    public static bool CanBeConverted(PlayerControl recruiter, PlayerControl target, CustomRoles addon)
    {
        if (target.IsTransformedNeutralApocalypse() && !TNACanBeRitualed.GetBool()) return false;

        return !IsAlly(recruiter, target) || CanConvertCovenAlly(addon);
    }
}
