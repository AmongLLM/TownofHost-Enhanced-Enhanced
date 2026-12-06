using AmongUs.GameOptions;

namespace TOHE.Roles.Core.AssignManager;

// Compatibility facade for chat presets and the vanilla/desync role bridge.
public static class RoleAssign
{
    public static Dictionary<byte, CustomRoles> SetRoles = [];
    public static Dictionary<byte, CustomRoles> RoleResult = [];
    public static CustomRoles[] AllRoles => [.. RoleResult.OrderBy(p => p.Key).Select(p => p.Value)];

    public static void StartSelect()
    {
        var players = RoleAssignmentCatalog.GetPlayers();
        bool standard = Options.CurrentGameMode == CustomGameMode.Standard;
        int seed = RoundAssignment.Begin(players.Select(pc => pc.PlayerId), standard ? RoleDraft.RoundSeed : null);
        IndependentCoven.Start(seed);
        if (Options.CurrentGameMode == CustomGameMode.FFA)
            RoleResult = players.ToDictionary(pc => pc.PlayerId, _ => CustomRoles.Killer);
        else if (Options.CurrentGameMode == CustomGameMode.CandR)
            RoleResult = CopsAndRobbersManager.SetRoles();
        else if (Options.CurrentGameMode == CustomGameMode.Speedrun)
            RoleResult = players.ToDictionary(pc => pc.PlayerId,
                pc => (pc.AmOwner && Main.EnableGM.Value) || TOHE.Modules.PlayerTagFiles.IsGameMaster(pc)
                    ? CustomRoles.GM : CustomRoles.Runner);
        else
        {
            bool useVariableImpostors = standard && Options.UseVariableImp.GetBool();
            var request = RoleAssignmentCatalog.Capture(seed, players, useVariableImpostors,
                Main.RealOptionsData.GetInt(Int32OptionNames.NumImpostors));
            Dictionary<byte, CustomRoles> roles = null;
            if (standard && RoleDraft.Consume(request, players) is { } draftedRequest)
            {
                var draftedRoles = AssignWithImpostorFallback(draftedRequest, useVariableImpostors);
                if (NeedsImpostor(draftedRequest, useVariableImpostors, draftedRoles.Values))
                    RoleDraft.NotifyInvalidated();
                else
                {
                    request = draftedRequest;
                    roles = draftedRoles;
                }
            }
            RoundAssignment.RoleInput = request;
            RoleResult = roles ?? AssignWithImpostorFallback(request, useVariableImpostors);
        }
        // Consume presets only after a complete, successful allocation.
        SetRoles.Clear();
        foreach (var (id, role) in RoleResult)
            Logger.Info($"PlayerId={id} => {role}", "RoleAssign");
    }

    internal static Dictionary<byte, CustomRoles> AssignWithImpostorFallback(RoleAssignmentRequest request, bool useVariableImpostors)
    {
        var roles = RoleAssignmentEngine.Assign(request);
        if (request.Players.Any(player => !player.Preset.HasValue) && NeedsImpostor(request, useVariableImpostors, roles.Values))
        {
            request.Quotas[AssignmentTeam.Impostor] = 1;
            roles = RoleAssignmentEngine.Assign(request);
        }
        return roles;
    }

    private static bool NeedsImpostor(RoleAssignmentRequest request, bool useVariableImpostors, ICollection<CustomRoles> roles)
        => useVariableImpostors && request.Quotas[AssignmentTeam.Impostor] == 0
            && (Options.ImpRolesMinPlayer.GetInt() != 0 || Options.ImpRolesMaxPlayer.GetInt() != 0)
            && !Options.NoGameEnd.GetBool()
            && WouldEndWithoutImpostors(roles, IndependentCoven.IsSelected(request.Seed));

    private static bool WouldEndWithoutImpostors(ICollection<CustomRoles> roles, bool independentCoven)
    {
        // Preview the standard living-player check before roles and add-ons are applied.
        if (roles.Contains(CustomRoles.Sunnyboy) && roles.Count(role => role != CustomRoles.GM) > 1) return false;

        var factions = roles.Select(role => role.GetCountTypes()).ToLookup(type => type);
        if (factions.Contains(CountTypes.Impostor)) return false;
        if (independentCoven && factions[CountTypes.Coven].Skip(1).Any()) return false;

        var neutralFactions = factions.Where(faction => faction.Key is not (CountTypes.Crew or CountTypes.None or CountTypes.OutOfGame))
            .ToArray();
        return neutralFactions.Length == 0
            || (neutralFactions.Length == 1 && (neutralFactions[0].Key == CountTypes.Coven || neutralFactions[0].Key.GetNeutralWinningRole().HasValue)
                && neutralFactions[0].Count() >= factions[CountTypes.Crew].Count());
    }

    public static int AddScientistNum;
    public static int AddEngineerNum;
    public static int AddShapeshifterNum;
    public static int AddNoisemakerNum;
    public static int AddPhantomNum;
    public static int AddTrackerNum;
    public static int AddDetectiveNum;
    public static int AddJudgeNum;
    public static int AddViperNum;
    public static void CalculateVanillaRoleCount()
    {
        // Calculate the number of base roles
        AddEngineerNum = 0;
        AddScientistNum = 0;
        AddShapeshifterNum = 0;
        AddNoisemakerNum = 0;
        AddPhantomNum = 0;
        AddTrackerNum = 0;
        AddDetectiveNum = 0;
        AddJudgeNum = 0;
        AddViperNum = 0;
        foreach (var role in AllRoles)
        {
            switch (role.GetVNRole())
            {
                case CustomRoles.Scientist:
                    AddScientistNum++;
                    break;
                case CustomRoles.Engineer:
                    AddEngineerNum++;
                    break;
                case CustomRoles.Shapeshifter:
                    AddShapeshifterNum++;
                    break;
                case CustomRoles.Noisemaker:
                    AddNoisemakerNum++;
                    break;
                case CustomRoles.Phantom:
                    AddPhantomNum++;
                    break;
                case CustomRoles.Tracker:
                    AddTrackerNum++;
                    break;
                case CustomRoles.DetectiveVanilla:
                    AddDetectiveNum++;
                    break;
                case CustomRoles.JudgeVanilla:
                    AddJudgeNum++;
                    break;
                case CustomRoles.Viper:
                    AddViperNum++;
                    break;
            }
        }
    }
}
