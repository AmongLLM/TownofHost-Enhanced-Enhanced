using TOHE.Modules;
using TOHE.Roles.Core;
using TOHE.Roles.Crewmate;
using TOHE.Roles.Neutral;
using static TOHE.Options;
using static TOHE.Translator;
using static TOHE.Utils;

namespace TOHE.Roles.Coven;

internal class CovenLeader : CovenManager
{
    //===========================SETUP================================\\
    private const int Id = 30900;
    public override bool IsDesyncRole => true;
    public override CustomRoles ThisRoleBase => CustomRoles.Impostor;
    public override Custom_RoleType ThisRoleType => Custom_RoleType.CovenPower;
    //==================================================================\\

    private static OptionItem RetrainCooldown;
    public static OptionItem MaxRetrains;

    public static readonly Dictionary<byte, (byte LeaderId, CustomRoles Role)> retrainPlayer = [];

    public override void SetupCustomOption()
    {
        SetupSingleRoleOptions(Id, TabGroup.CovenRoles, CustomRoles.CovenLeader, 1, zeroOne: false);
        MaxRetrains = IntegerOptionItem.Create(Id + 10, "CovenLeaderMaxRetrains", new(1, 15, 1), 2, TabGroup.CovenRoles, false).SetParent(CustomRoleSpawnChances[CustomRoles.CovenLeader])
            .SetValueFormat(OptionFormat.Times);
        RetrainCooldown = FloatOptionItem.Create(Id + 11, "CovenLeaderRetrainCooldown", new(0f, 180f, 2.5f), 30f, TabGroup.CovenRoles, false).SetParent(CustomRoleSpawnChances[CustomRoles.CovenLeader])
                .SetValueFormat(OptionFormat.Seconds);
    }
    public override void Init()
    {
        retrainPlayer.Clear();
    }
    public override void Add(byte playerId)
    {
        AbilityLimit = MaxRetrains.GetInt();
        GetPlayerById(playerId)?.AddDoubleTrigger();
    }
    public override bool CanUseKillButton(PlayerControl pc) => true;
    public override void SetKillCooldown(byte id) => Main.AllPlayerKillCooldown[id] = RetrainCooldown.GetFloat();
    public override bool OnCheckMurderAsKiller(PlayerControl killer, PlayerControl target)
    {
        if (killer == null || target == null) return false;
        if (killer.CheckDoubleTrigger(target, () => { Retrain(killer, target); }))
        {
            if (CanKill(killer) && !IsAlly(killer, target))
            {
                return true;
            }
            killer.Notify(GetString("CovenDontKillOtherCoven"));
        }
        return false;
    }
    private void Retrain(PlayerControl killer, PlayerControl target)
    {
        var pendingOffers = retrainPlayer.Count(offer => offer.Value.LeaderId == killer.PlayerId && offer.Key != target.PlayerId && GetPlayerById(offer.Key).IsAlive());
        if (AbilityLimit <= pendingOffers)
        {
            killer.Notify(GetString("CovenLeaderNoRetrain"));
            return;
        }
        bool hasNecronomicon = HasNecronomicon(killer);
        bool isLoyal = target.Is(CustomRoles.Loyal);
        bool targetIsAlly = IsAlly(killer, target);
        bool isLoyalAlly = isLoyal && targetIsAlly && IsAlly(killer, killer);
        if (!hasNecronomicon && killer.IsPlayerCoven() &&
            (!target.IsPlayerCoven() || (IndependentCoven.Enabled && !targetIsAlly) || (isLoyal && !isLoyalAlly)))
        {
            killer.Notify(GetString("CovenLeaderRetrainNonCoven"));
            return;
        }

        bool retrainImmediately = (!isLoyal || isLoyalAlly) &&
            ((hasNecronomicon && isLoyalAlly) || IsHelper(killer, target));
        if (hasNecronomicon && !retrainImmediately)
        {
            killer.Notify(GetString("CovenLeaderRetrainNonHelper"));
            return;
        }

        var roleList = CustomRolesHelper.AllRoles.Where(role => (role.IsCoven() && (role.IsEnable() && !role.RoleExist(countDead: true)))).ToList();
        var selectedRole = roleList.RandomElement();
        // if every enabled coven role is already in the game then use one of them anyways
        if (selectedRole == CustomRoles.Crewmate || selectedRole == CustomRoles.CrewmateTOHE)
            selectedRole = CustomRolesHelper.AllRoles.Where(role => (role.IsCoven() && (role.IsEnable()))).ToList().RandomElement();
        killer.ResetKillCooldown();
        killer.SetKillCooldown();
        if (retrainImmediately)
        {
            Logger.Info($"Coven Leader directly Retraining [{target.PlayerId}]{target.GetNameWithRole()} => {selectedRole}", "CovenLeader");
            target.Notify(string.Format(GetString("CovenLeaderRetrainInGameNotif"), CustomRoles.CovenLeader.ToColoredString(), selectedRole.ToColoredString()));
            killer.Notify(string.Format(GetString("CovenLeaderRetrainInGame"), target.GetRealName(), selectedRole.ToColoredString()));
            target.GetRoleClass()?.OnRemove(target.PlayerId);
            target.RpcChangeRoleBasis(selectedRole);
            target.RpcSetCustomRole(selectedRole);
            target.GetRoleClass()?.OnAdd(target.PlayerId);
            if (IndependentCoven.Enabled) IndependentCoven.Recruit(killer, target);
            retrainPlayer.Remove(target.PlayerId);
            AbilityLimit--;
            return;
        }
        retrainPlayer[target.PlayerId] = (killer.PlayerId, selectedRole);
        killer.Notify(GetString("CovenLeaderRetrain"));
    }
    public override void OnMeetingHudStart(PlayerControl pc)
    {
        if (!pc.IsAlive()) return;
        foreach (var offer in retrainPlayer.Where(offer => offer.Value.LeaderId == pc.PlayerId))
        {
            SendMessage(string.Format(GetString("RetrainNotification"), CustomRoles.CovenLeader.ToColoredString(), offer.Value.Role.ToColoredString()), offer.Key);
        }
    }

    public static bool HandleRetrainVote(PlayerControl voter, bool accept)
    {
        if (!retrainPlayer.Remove(voter.PlayerId, out var offer)) return false;
        var leader = GetPlayerById(offer.LeaderId);
        if (!leader.IsAlive() || leader.GetRoleClass() is not CovenLeader leaderRole) return false;

        if (accept)
        {
            Logger.Info($"Coven Leader Retraining [{voter.PlayerId}]{voter.GetNameWithRole()} => {offer.Role}", "CastVotePatch");
            voter.GetRoleClass()?.OnRemove(voter.PlayerId);
            voter.RpcChangeRoleBasis(offer.Role);
            voter.RpcSetCustomRole(offer.Role);
            voter.GetRoleClass()?.OnAdd(voter.PlayerId);
            if (leader.GetBetrayalAddon() != CustomRoles.NotAssigned) voter.RpcSetCustomRole(leader.GetBetrayalAddon());
            if (IndependentCoven.Enabled) IndependentCoven.Recruit(leader, voter);
            leaderRole.AbilityLimit--;
            SendMessage(string.Format(GetString("CovenLeaderAcceptRetrain"), offer.Role.ToColoredString()), leader.PlayerId);
            SendMessage(string.Format(GetString("RetrainAcceptOffer"), CustomRoles.CovenLeader.ToColoredString(), offer.Role.ToColoredString()), voter.PlayerId);
        }
        else
        {
            SendMessage(string.Format(GetString("CovenLeaderDeclineRetrain"), offer.Role.ToColoredString()), leader.PlayerId);
            SendMessage(string.Format(GetString("RetrainDeclineOffer"), CustomRoles.CovenLeader.ToColoredString()), voter.PlayerId);
        }
        return true;
    }

    public override void SetAbilityButtonText(HudManager hud, byte playerId)
    {
        if (!HasNecronomicon(playerId))
        {
            hud.KillButton.OverrideText(GetString("CovenLeaderKillButton"));
        }
    }

    private bool IsHelper(PlayerControl covenLeader, PlayerControl target)
    {
        var covenList = Main.AllPlayerControls.Where(x => IsAlly(covenLeader, x)).ToList();
        return (target.Is(CustomRoles.Enchanted) && (!IndependentCoven.Enabled || IsAlly(covenLeader, target))) || (target.Is(CustomRoles.Romantic) && Romantic.BetPlayer.TryGetValue(target.PlayerId, out var romanticTarget) && covenList.Contains(GetPlayerById(romanticTarget))) || (target.GetRoleClass() is Lawyer lawyer && covenList.Any(x => x.PlayerId == lawyer.GetTargetId())) || (target.GetRoleClass() is Medic medic && covenList.Any(x => medic.IsProtect(x.PlayerId))) || (target.Is(CustomRoles.Lovers) && covenList.Where(x => x.Is(CustomRoles.Lovers)).Any()) || (target.Is(CustomRoles.Monarch) && covenList.Where(x => x.Is(CustomRoles.Knighted)).Any()) || (target.Is(CustomRoles.Follower) && Follower.BetPlayer.TryGetValue(target.PlayerId, out var followerTarget) && covenList.Contains(GetPlayerById(followerTarget))) || (target.Is(CustomRoles.SchrodingersCat) && SchrodingersCat.teammate.TryGetValue(target.PlayerId, out var catTeammate) && covenList.Contains(GetPlayerById(catTeammate))) || (target.Is(CustomRoles.Crusader) && (target.GetRoleClass() is Crusader crus && covenList.Where(x => crus.ForCrusade.Contains(x.PlayerId)).Any())) ||
            /* converters */(target.Is(CustomRoles.CursedSoul) && covenLeader.Is(CustomRoles.Soulless)) || (target.Is(CustomRoles.Admirer) && covenLeader.Is(CustomRoles.Admired)) || (target.Is(CustomRoles.Cultist) && covenLeader.Is(CustomRoles.Charmed)) || (target.Is(CustomRoles.Jackal) && covenLeader.Is(CustomRoles.Recruit)) || (target.Is(CustomRoles.Gangster) && covenLeader.Is(CustomRoles.Madmate)) || (target.Is(CustomRoles.Infectious) && covenLeader.Is(CustomRoles.Infected)) || (target.Is(CustomRoles.Virus) && covenLeader.Is(CustomRoles.Contagious));

    }
}
