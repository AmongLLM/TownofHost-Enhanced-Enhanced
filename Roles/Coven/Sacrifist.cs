using AmongUs.GameOptions;
using Hazel;
using InnerNet;
using TOHE.Modules;
using UnityEngine;
using static TOHE.Options;
using static TOHE.Translator;
using static TOHE.Utils;
using static UnityEngine.GraphicsBuffer;

namespace TOHE.Roles.Coven;

internal class Sacrifist : CovenManager
{
    //===========================SETUP================================\\
    private const int Id = 30600;
    public override bool IsDesyncRole => true;
    public override CustomRoles ThisRoleBase => CustomRoles.Shapeshifter;
    public override Custom_RoleType ThisRoleType => Custom_RoleType.CovenUtility;
    //==================================================================\\

    private static OptionItem DebuffCooldown;
    private static OptionItem DeathsAfterVote;
    private static OptionItem NecroReducedCooldown;
    private static OptionItem Vision;
    private static OptionItem VisionDuration;
    private static OptionItem Speed;
    private static OptionItem SpeedDuration;
    private static OptionItem IncreasedCooldown;

    private static byte DebuffID = 10;
    private static float debuffTimer;
    private static float maxDebuffTimer;
    private static byte randPlayer;
    private static bool ultimateSacrificeActive;
    private static readonly HashSet<byte> SacrificedGroups = [];
    internal static float GetKillCooldownMultiplier(PlayerControl player)
    {
        bool active = IndependentCoven.Enabled
            ? IndependentCoven.GroupOf(player) is byte group && SacrificedGroups.Contains(group)
            : ultimateSacrificeActive && player.IsPlayerCovenTeam();
        return active ? 1f - NecroReducedCooldown.GetFloat() / 100f : 1f;
    }
    private static readonly Dictionary<byte, float> originalSpeed = [];
    private static readonly Dictionary<byte, int> speedVersions = [];
    private static readonly Dictionary<byte, NetworkedPlayerInfo.PlayerOutfit> OriginalPlayerSkins = [];
    private static readonly Dictionary<byte, List<byte>> VisionChange = [];
    private static readonly HashSet<byte> ReportingBlocks = [];
    private static readonly Dictionary<byte, float> CooldownDebuffs = [];

    internal static bool IsReportBlocked(byte playerId) => ReportingBlocks.Contains(playerId);
    internal static float GetCooldownDebuffMultiplier(byte playerId) => CooldownDebuffs.GetValueOrDefault(playerId, 1f);
    internal static void ClearRoundDebuffs()
    {
        ReportingBlocks.Clear();
        var affectedPlayers = CooldownDebuffs.Keys.ToArray();
        CooldownDebuffs.Clear();
        foreach (var playerId in affectedPlayers)
        {
            var player = GetPlayerById(playerId);
            player?.ResetKillCooldown();
            player?.MarkDirtySettings();
        }
    }

    public override void SetupCustomOption()
    {
        SetupSingleRoleOptions(Id, TabGroup.CovenRoles, CustomRoles.Sacrifist, 1, zeroOne: false);
        DebuffCooldown = FloatOptionItem.Create(Id + 10, "SacrifistDebuffCooldown", new(0f, 180f, 2.5f), 30f, TabGroup.CovenRoles, false).SetParent(CustomRoleSpawnChances[CustomRoles.Sacrifist])
            .SetValueFormat(OptionFormat.Seconds);
        Vision = FloatOptionItem.Create(Id + 13, "SacrifistVision", new(0f, 5f, 0.25f), 0.5f, TabGroup.CovenRoles, false).SetParent(CustomRoleSpawnChances[CustomRoles.Sacrifist])
            .SetValueFormat(OptionFormat.Multiplier);
        VisionDuration = FloatOptionItem.Create(Id + 17, "SacrifistVisionDuration", new(0f, 180f, 2.5f), 30f, TabGroup.CovenRoles, false).SetParent(CustomRoleSpawnChances[CustomRoles.Sacrifist])
            .SetValueFormat(OptionFormat.Seconds);
        Speed = FloatOptionItem.Create(Id + 14, "SacrifistSpeed", new(0f, 5f, 0.25f), 0.5f, TabGroup.CovenRoles, false).SetParent(CustomRoleSpawnChances[CustomRoles.Sacrifist])
            .SetValueFormat(OptionFormat.Multiplier);
        SpeedDuration = FloatOptionItem.Create(Id + 18, "SacrifistSpeedDuration", new(0f, 180f, 2.5f), 30f, TabGroup.CovenRoles, false).SetParent(CustomRoleSpawnChances[CustomRoles.Sacrifist])
            .SetValueFormat(OptionFormat.Seconds);
        IncreasedCooldown = FloatOptionItem.Create(Id + 15, "SacrifistIncreasedCooldown", new(0f, 100f, 2.5f), 50f, TabGroup.CovenRoles, false).SetParent(CustomRoleSpawnChances[CustomRoles.Sacrifist])
            .SetValueFormat(OptionFormat.Percent);
        DeathsAfterVote = IntegerOptionItem.Create(Id + 11, "SacrifistDeathsAfterVote", new(0, 15, 1), 0, TabGroup.CovenRoles, false).SetParent(CustomRoleSpawnChances[CustomRoles.Sacrifist])
            .SetValueFormat(OptionFormat.Players);
        NecroReducedCooldown = FloatOptionItem.Create(Id + 12, "SacrifistNecroReducedCooldown", new(0f, 100f, 2.5f), 50f, TabGroup.CovenRoles, false).SetParent(CustomRoleSpawnChances[CustomRoles.Sacrifist])
            .SetValueFormat(OptionFormat.Percent);
    }

    public override void Init()
    {
        DebuffID = 10;
        randPlayer = byte.MaxValue;
        ultimateSacrificeActive = false;
        SacrificedGroups.Clear();
        originalSpeed.Clear();
        speedVersions.Clear();
        OriginalPlayerSkins.Clear();
        VisionChange.Clear();
        ReportingBlocks.Clear();
        CooldownDebuffs.Clear();
    }
    public override void Add(byte playerId)
    {
        debuffTimer = 0;
        maxDebuffTimer = DebuffCooldown.GetFloat();
        VisionChange[playerId] = [];
    }
    private void SendRPC(PlayerControl pc)
    {
        MessageWriter writer = CustomRpcTransport.Start(CustomRPC.SyncRoleSkill, SendOption.Reliable);
        writer.WriteNetObject(_Player);
        writer.Write(DebuffID);
        if (DebuffID == 6)
        {
            writer.Write(randPlayer);
            foreach (var playerId in new[] { _Player.PlayerId, randPlayer })
            {
                var taskState = Main.PlayerStates[playerId].TaskState;
                writer.WritePacked(taskState.AllTasksCount);
                writer.Write(taskState.hasTasks);
            }
        }
        CustomRpcTransport.Finish(writer);
    }
    public override void ReceiveRPC(MessageReader reader, PlayerControl player)
    {
        DebuffID = reader.ReadByte();
        if (DebuffID == 6)
        {
            var targetId = reader.ReadByte();
            foreach (var playerId in new[] { player.PlayerId, targetId })
            {
                var taskState = Main.PlayerStates[playerId].TaskState;
                taskState.AllTasksCount = reader.ReadPackedInt32();
                taskState.CompletedTasksCount = 0;
                taskState.hasTasks = reader.ReadBoolean();
            }
        }
    }
    public override bool CanUseImpostorVentButton(PlayerControl pc) => true;

    // Sacrifist shouldn't be able to kill at all but if there's solo Sacrifist the game is unwinnable so they can kill when solo
    public override bool CanUseKillButton(PlayerControl pc) => IndependentCoven.Enabled
        ? HasNecronomicon(pc) : Main.AllAlivePlayerControls.Where(player => player.Is(Custom_Team.Coven)).Count() == 1;
    public override bool OnCheckMurderAsKiller(PlayerControl killer, PlayerControl target)
    {
        if (!CanUseKillButton(killer)) return false;
        if (HasNecronomicon(killer) && !IsAlly(killer, target))
        {
            return true;
        }
        killer.Notify(GetString("CovenDontKillOtherCoven"));
        return false;
    }
    public override void UnShapeShiftButton(PlayerControl pc)
    {
        var rand = IRandom.Instance;
        DebuffID = (byte)rand.Next(0, 9);
        if (debuffTimer >= maxDebuffTimer)
        {
            Logger.Info($"{pc.GetRealName()} Started Sacrifice", "Sacrifist");
            if (HasNecronomicon(pc))
            {
                if (IndependentCoven.GroupOf(pc) is byte group) SacrificedGroups.Add(group);
                else ultimateSacrificeActive = true;
                pc.SetRealKiller(pc);
                pc.SetDeathReason(PlayerState.DeathReason.Suicide);
                pc.RpcMurderPlayer(pc);
                Logger.Info($"{pc.GetRealName()} Ultimate Sacrifice", "Sacrifist");
                var covList = Main.AllAlivePlayerControls.Where(x => IsAlly(pc, x));
                foreach (var cov in covList)
                {
                    cov.ResetKillCooldown();
                    cov.MarkDirtySettings();
                }
                return;
            }
            if (randPlayer == byte.MaxValue)
            {
                var target = Main.AllAlivePlayerControls.Where(x => !IsAlly(pc, x)).ToList().RandomElement();
                if (target == null) return;
                randPlayer = target.PlayerId;
            }
            var randPlayerPC = GetPlayerById(randPlayer);
            var affectedPlayer = randPlayer;
            var sacrifist = pc.PlayerId;
            switch (DebuffID)
            {
                default:
                    break;
                // Change Speed
                case 0:
                    originalSpeed.TryAdd(randPlayer, Main.AllPlayerSpeed[randPlayer]);
                    var targetSpeedVersion = speedVersions.GetValueOrDefault(randPlayer) + 1;
                    speedVersions[randPlayer] = targetSpeedVersion;
                    Main.AllPlayerSpeed[randPlayer] = Speed.GetFloat();
                    randPlayerPC.MarkDirtySettings();
                    originalSpeed.TryAdd(sacrifist, Main.AllPlayerSpeed[sacrifist]);
                    var selfSpeedVersion = speedVersions.GetValueOrDefault(sacrifist) + 1;
                    speedVersions[sacrifist] = selfSpeedVersion;
                    Main.AllPlayerSpeed[sacrifist] = Speed.GetFloat();
                    pc.MarkDirtySettings();
                    Logger.Info($"{pc.GetRealName()} Changed Speed for {randPlayerPC.GetRealName()} and self", "Sacrifist");
                    pc.Notify(GetString("SacrifistSpeedDebuff"), SpeedDuration.GetFloat());
                    _ = new LateTask(() =>
                    {
                        if (speedVersions.GetValueOrDefault(affectedPlayer) == targetSpeedVersion)
                        {
                            Main.AllPlayerSpeed[affectedPlayer] = originalSpeed[affectedPlayer];
                            GetPlayerById(affectedPlayer)?.SyncSettings();
                            originalSpeed.Remove(affectedPlayer);
                            speedVersions.Remove(affectedPlayer);
                        }
                        if (speedVersions.GetValueOrDefault(sacrifist) == selfSpeedVersion)
                        {
                            pc.Notify(GetString("SacrifistSpeedRevert"));
                            Main.AllPlayerSpeed[sacrifist] = originalSpeed[sacrifist];
                            pc.SyncSettings();
                            originalSpeed.Remove(sacrifist);
                            speedVersions.Remove(sacrifist);
                        }
                    }, SpeedDuration.GetFloat(), "Sacrifist Revert Speed");
                    break;
                // Change Vision
                case 1:
                    VisionChange[sacrifist].Add(sacrifist);
                    VisionChange[sacrifist].Add(affectedPlayer);
                    pc.MarkDirtySettings();
                    randPlayerPC.MarkDirtySettings();
                    pc.Notify(GetString("SacrifistVisionDebuff"), VisionDuration.GetFloat());
                    _ = new LateTask(() =>
                    {
                        VisionChange[sacrifist].Remove(sacrifist);
                        VisionChange[sacrifist].Remove(affectedPlayer);
                        pc.MarkDirtySettings();
                        GetPlayerById(affectedPlayer)?.MarkDirtySettings();
                        DebuffID = 10;
                        pc.Notify(GetString("SacrifistVisionRevert"), 5f);
                    }, VisionDuration.GetFloat(), "Sacrifist Revert Vision");
                    break;
                // Change Cooldown
                case 2:
                    var cooldownMultiplier = 1f + IncreasedCooldown.GetFloat() / 100f;
                    CooldownDebuffs[randPlayer] = GetCooldownDebuffMultiplier(randPlayer) * cooldownMultiplier;
                    CooldownDebuffs[sacrifist] = GetCooldownDebuffMultiplier(sacrifist) * cooldownMultiplier;
                    randPlayerPC.ResetKillCooldown();
                    randPlayerPC.MarkDirtySettings();
                    pc.ResetKillCooldown();
                    pc.MarkDirtySettings();
                    maxDebuffTimer += maxDebuffTimer * (IncreasedCooldown.GetFloat() / 100);
                    Logger.Info($"{pc.GetRealName()} Changed Cooldown for {randPlayerPC.GetRealName()} and self", "Sacrifist");
                    pc.Notify(GetString("SacrifistCooldownDebuff"), 5f);
                    break;
                // Cant Fix Sabotage (not coding allat, just give them Fool)
                case 3:
                    pc.RpcSetCustomRole(CustomRoles.Fool);
                    randPlayerPC.RpcSetCustomRole(CustomRoles.Fool);
                    Logger.Info($"{pc.GetRealName()} Gave Fool to {randPlayerPC.GetRealName()} and self", "Sacrifist");
                    pc.Notify(GetString("SacrifistFoolDebuff"), 5f);
                    break;
                // Make one of them call a meeting
                case 4:
                    pc.Notify(GetString("SacrifistMeetingDebuff"), 15f);
                    _ = new LateTask(() =>
                    {
                        switch (rand.Next(0, 2))
                        {
                            case 0:
                                randPlayerPC.NoCheckStartMeeting(null);
                                Logger.Info($"{pc.GetRealName()} Made Self Call meeting", "Sacrifist");
                                break;
                            case 1:
                                GetPlayerById(sacrifist).NoCheckStartMeeting(null);
                                Logger.Info($"{pc.GetRealName()} Made {randPlayerPC.GetRealName()} call meeting", "Sacrifist");
                                break;
                        }
                    }, 2f, "Sacrifist Call Meeting");
                    break;
                // Can't Report
                case 5:
                    ReportingBlocks.Add(randPlayer);
                    ReportingBlocks.Add(sacrifist);
                    Logger.Info($"{pc.GetRealName()} Made {randPlayerPC.GetRealName()} and self unable to report", "Sacrifist");
                    pc.Notify(GetString("SacrifistReportDebuff"), 5f);
                    break;
                // Reset Tasks
                case 6:
                    randPlayerPC.RpcResetTasks();
                    pc.RpcResetTasks();
                    pc.Notify(GetString("SacrifistTasksDebuff"), 5f);
                    Logger.Info($"{pc.GetRealName()} Made {randPlayerPC.GetRealName()} and self reset tasks", "Sacrifist");
                    break;
                // Swap Skins
                case 7:
                    var temp = new NetworkedPlayerInfo.PlayerOutfit()
                    .Set(pc.GetRealName(), pc.CurrentOutfit.ColorId, pc.CurrentOutfit.HatId, pc.CurrentOutfit.SkinId, pc.CurrentOutfit.VisorId, pc.CurrentOutfit.PetId, pc.CurrentOutfit.NamePlateId);
                    OriginalPlayerSkins.TryAdd(pc.PlayerId, Camouflage.PlayerSkins[pc.PlayerId]);
                    Camouflage.PlayerSkins[pc.PlayerId] = temp;
                    pc.SetNewOutfit(randPlayerPC.CurrentOutfit, setName: true, setNamePlate: true);

                    OriginalPlayerSkins.TryAdd(randPlayer, Camouflage.PlayerSkins[randPlayer]);
                    Camouflage.PlayerSkins[randPlayer] = randPlayerPC.CurrentOutfit;
                    randPlayerPC.SetNewOutfit(temp, setName: true, setNamePlate: true);
                    pc.Notify(GetString("SacrifistSwapSkinsDebuff"), 5f);
                    Logger.Info($"{pc.GetRealName()} swapped outfit with {randPlayerPC.GetRealName()}", "Sacrifist");
                    break;
                // Swap Sacrifist and Target
                case 8:
                    _ = new LateTask(() =>
                    {
                        var randPlayerPC = GetPlayerById(affectedPlayer);
                        if (pc.CanBeTeleported() && randPlayerPC.CanBeTeleported())
                        {
                            var originPs = randPlayerPC.GetCustomPosition();
                            randPlayerPC.RpcTeleport(pc.GetCustomPosition());
                            pc.RpcTeleport(originPs);

                            pc.RPCPlayCustomSound("Teleport");
                            randPlayerPC.RPCPlayCustomSound("Teleport");
                        }
                        else
                        {
                            pc.Notify(ColorString(GetRoleColor(CustomRoles.Sacrifist), GetString("ErrorTeleport")));
                        }
                    }, 0.01f, "Sacrifist Swap");
                    Logger.Info($"{pc.GetRealName()} Will Swap with {randPlayerPC.GetRealName()} 5s after exiting vent", "Sacrifist");
                    pc.Notify(GetString("SacrifistSwapDebuff"), 15f);
                    break;
            }
            SendRPC(pc);
            debuffTimer = 0;
        }
    }
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (_Player == null) return;
        if (randPlayer == byte.MaxValue) return;
        var sacrifist = _Player.PlayerId;
        DebuffID = 10;

        GetPlayerById(randPlayer)?.ResetKillCooldown();
        if (OriginalPlayerSkins.ContainsKey(randPlayer))
        {
            Camouflage.PlayerSkins[randPlayer] = OriginalPlayerSkins[randPlayer];

            if (!Camouflage.IsCamouflage)
            {
                PlayerControl pc =
                    Main.AllAlivePlayerControls.FirstOrDefault(a => a.PlayerId == randPlayer);

                pc?.SetNewOutfit(OriginalPlayerSkins[randPlayer], setName: true, setNamePlate: true);
            }
            OriginalPlayerSkins.Remove(randPlayer);
        }
        randPlayer = byte.MaxValue;
        Logger.Info($"Resetting Debuffs for Affected player", "Sacrifist");


        _Player.ResetKillCooldown();
        maxDebuffTimer = DebuffCooldown.GetFloat();
        if (OriginalPlayerSkins.ContainsKey(sacrifist))
        {
            Camouflage.PlayerSkins[sacrifist] = OriginalPlayerSkins[sacrifist];

            if (!Camouflage.IsCamouflage)
            {
                PlayerControl pc =
                    Main.AllAlivePlayerControls.FirstOrDefault(a => a.PlayerId == sacrifist);

                pc?.SetNewOutfit(OriginalPlayerSkins[sacrifist], setName: true, setNamePlate: true);
            }
            OriginalPlayerSkins.Remove(sacrifist);
        }
        Logger.Info($"Resetting Debuffs for Sacrifist", "Sacrifist");
    }
    public static void SetVision(PlayerControl player, IGameOptions opt)
    {
        if (VisionChange.Any(a => a.Value.Contains(player.PlayerId) &&
           Main.AllAlivePlayerControls.Any(b => b.PlayerId == a.Key)))
        {
            opt.SetVision(false);
            opt.SetFloat(FloatOptionNames.CrewLightMod, Vision.GetFloat());
            opt.SetFloat(FloatOptionNames.ImpostorLightMod, Vision.GetFloat());
        }
    }
    public override void AfterMeetingTasks()
    {
        debuffTimer = 0;
    }
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        return GetString("SacrifistDebuffCooldown") + ": " + string.Format("{0:f0}", debuffTimer) + "s / " + string.Format("{0:f0}", maxDebuffTimer) + "s";
    }
    public override void OnFixedUpdate(PlayerControl player, bool lowLoad, long nowTime)
    {
        if (debuffTimer < maxDebuffTimer)
        {
            debuffTimer += Time.fixedDeltaTime;
        }
    }
    public override void OnCheckForEndVoting(PlayerState.DeathReason deathReason, params byte[] exileIds)
    {
        if (deathReason != PlayerState.DeathReason.Vote || _Player == null || !exileIds.Contains(_Player.PlayerId)) return;

        List<PlayerControl> killPotentials = [];
        var votedForExiled = MeetingHud.Instance.playerStates.Where(a => a.VotedForId.Value == _Player.PlayerId && a.PlayerId.Value != _Player.PlayerId).ToArray();
        foreach (var playerVote in votedForExiled)
        {
            var crewPlayer = Main.AllPlayerControls.FirstOrDefault(a => a.PlayerId == playerVote.PlayerId.Value);
            if (crewPlayer == null || !crewPlayer.IsAlive() || crewPlayer.IsDisconnected() ||
                IsAlly(_Player, crewPlayer) || crewPlayer.GetCustomRole().IsTNA() ||
                Main.AfterMeetingDeathPlayers.ContainsKey(crewPlayer.PlayerId)) continue;
            killPotentials.Add(crewPlayer);
        }
        if (killPotentials.Count == 0) return;

        List<byte> killPlayers = [];

        for (int i = 0; i < DeathsAfterVote.GetInt(); i++)
        {
            if (killPotentials.Count == 0) break;

            PlayerControl target = killPotentials.RandomElement();
            target.SetRealKiller(_Player);
            killPlayers.Add(target.PlayerId);
            killPotentials.Remove(target);
        }

        CheckForEndVotingPatch.TryAddAfterMeetingDeathPlayers(PlayerState.DeathReason.Retribution, [.. killPlayers]);
    }
    public override void SetAbilityButtonText(HudManager hud, byte playerId)
    {
        if (HasNecronomicon(playerId))
        {
            hud.AbilityButton.OverrideText(GetString("SacrifistNecroShapeshiftButton"));
        }
        else
        {
            hud.AbilityButton.OverrideText(GetString("SacrifistShapeshiftButton"));
        }
    }
}
