using static TOHE.Translator;

namespace TOHE.Roles.Core.AssignManager;

// Lobby draft flow based on Town of Next: Edited. Only the host owns the hands and picks.
internal static class RoleDraft
{
    private sealed record Session(RoleAssignmentRequest Input, int? NextSeed, Dictionary<byte, uint> PlayerNetIds,
        Dictionary<byte, CustomRoles[]> Hands, Dictionary<AssignmentTeam, int> FactionSlots)
    {
        internal Dictionary<byte, CustomRoles> Picks { get; } = [];

        internal bool Contains(PlayerControl player)
            => PlayerNetIds.TryGetValue(player.PlayerId, out uint netId) && netId == player.NetId;
    }

    private const int ClearPick = 11;
    private static OptionItem enabled;
    private static OptionItem choicesPerPlayer;
    private static OptionItem useSpawnChances;
    private static OptionItem invalidateOnJoin;
    private static Session session;

    internal static int? RoundSeed => session != null && enabled.GetBool() && session.NextSeed == RoundAssignment.NextSeed
        ? session.Input.Seed : null;

    internal static void SetupOptions()
    {
        enabled = BooleanOptionItem.Create(61000, "RoleDraft", false, TabGroup.ModSettings, false)
            .SetGameMode(CustomGameMode.Standard).SetHeader(true);
        choicesPerPlayer = IntegerOptionItem.Create(61002, "RoleDraftCount", new(1, 10, 1), 3, TabGroup.ModSettings, false)
            .SetGameMode(CustomGameMode.Standard).SetParent(enabled);
        useSpawnChances = BooleanOptionItem.Create(61004, "RoleDraftUseChances", false, TabGroup.ModSettings, false)
            .SetGameMode(CustomGameMode.Standard).SetParent(enabled);
        invalidateOnJoin = BooleanOptionItem.Create(61006, "RoleDraftInvalidateOnJoin", true, TabGroup.ModSettings, false)
            .SetGameMode(CustomGameMode.Standard).SetParent(enabled);
    }

    internal static void Reset() => session = null;

    internal static void PlayerJoined(PlayerControl player, bool canReceiveChat = false)
    {
        if (session == null || session.Contains(player) || !GameStates.IsLobby || !GameStates.IsNormalGame
            || Options.CurrentGameMode != CustomGameMode.Standard || !enabled.GetBool()) return;

        if (invalidateOnJoin.GetBool())
        {
            Reset();
            NotifyInvalidated("RoleDraftInvalidatedByJoin");
        }
        else if (canReceiveChat)
            Reply(player, GetString("RoleDraftLateJoin"));
    }

    internal static void PlayerLeft(PlayerControl player)
    {
        if (session == null || !session.Contains(player)) return;

        session.PlayerNetIds.Remove(player.PlayerId);
        session.Hands.Remove(player.PlayerId);
        session.Picks.Remove(player.PlayerId);
    }

    internal static void Start(PlayerControl sender)
    {
        if (!CheckLobby(sender)) return;

        var players = RoleAssignmentCatalog.GetPlayers();
        bool useVariableImpostors = Options.UseVariableImp.GetBool();
        int seed = RoundAssignment.NextSeed ?? RoundAssignment.CreateSeed();
        var input = RoleAssignmentCatalog.Capture(seed, players, useVariableImpostors,
            Main.NormalOptions.NumImpostors);
        var participants = input.Players.Where(player => !player.Preset.HasValue).ToArray();
        if (participants.Length == 0)
        {
            Reply(sender, GetString("RoleDraftNoParticipants"));
            return;
        }

        // The normal allocator determines how many places each faction can actually fill.
        int configuredImpostors = input.Quotas[AssignmentTeam.Impostor];
        var preview = RoleAssign.AssignWithImpostorFallback(input, useVariableImpostors);
        input.Quotas[AssignmentTeam.Impostor] = configuredImpostors;
        var factionCounts = preview.Values.ToLookup(RoleAssignmentCatalog.TeamOf);
        var factionSlots = input.Quotas.Keys.ToDictionary(team => team, team => factionCounts[team].Count());
        var random = new AssignmentRandom(input.Seed, AssignmentStreams.DraftPools);
        var reserved = input.Players.Where(player => player.Preset.HasValue)
            .Select(player => player.Preset.Value).ToHashSet();
        var pools = input.Candidates.Where(candidate => candidate.Count > 0 && !reserved.Contains(candidate.Role)
            && (!useSpawnChances.GetBool() || random.Roll(candidate.Chance)))
            .ToLookup(candidate => candidate.Team, candidate => candidate.Role);
        var hands = new Dictionary<byte, CustomRoles[]>();
        int handSize = choicesPerPlayer.GetInt();
        foreach (var faction in participants.GroupBy(player => RoleAssignmentCatalog.TeamOf(preview[player.PlayerId])))
        {
            var roles = pools[faction.Key].ToList();
            if (roles.Count < faction.Count() * handSize)
            {
                Reply(sender, GetString("RoleDraftNotEnoughRoles"));
                return;
            }

            random.Shuffle(roles);
            int offset = 0;
            foreach (var player in faction)
            {
                hands.Add(player.PlayerId, roles.GetRange(offset, handSize).ToArray());
                offset += handSize;
            }
        }

        session = new(input, RoundAssignment.NextSeed, players.ToDictionary(pc => pc.PlayerId, pc => pc.NetId),
            hands, factionSlots);
        foreach (var player in players)
        {
            if (hands.TryGetValue(player.PlayerId, out var hand)) SendHand(player, hand);
        }
        Utils.SendMessage(GetString("RoleDraftStarted"), title: GetString("RoleDraft"), noReplay: true);
    }

    internal static void HandlePick(PlayerControl sender, string[] args, bool describe)
    {
        if (!CheckLobby(sender)) return;
        if (session != null && !session.Contains(sender))
        {
            PlayerJoined(sender, canReceiveChat: true);
            return;
        }
        if (session == null || !session.Hands.TryGetValue(sender.PlayerId, out var hand))
        {
            Reply(sender, GetString("RoleDraftNoPool"));
            return;
        }
        if (!describe && args.Length == 1)
        {
            SendHand(sender, hand);
            return;
        }
        if (args.Length != 2 || !int.TryParse(args[1], out int index)
            || ((index != ClearPick || describe) && (index < 1 || index > hand.Length)))
        {
            Reply(sender, GetString("RoleDraftInvalidChoice"));
            return;
        }
        if (!describe && index == ClearPick)
        {
            session.Picks.Remove(sender.PlayerId);
            Reply(sender, GetString("RoleDraftCleared"));
            return;
        }

        var role = hand[index - 1];
        if (describe)
        {
            Utils.SendMessage(role.GetInfoLong(), sender.PlayerId, role.GetRoleTitle(), noReplay: true);
            if (ChatCommands.GetRoleSettingsMessage(role) is { } settings)
                Utils.SendMessage(settings.Text, sender.PlayerId, settings.Title, noReplay: true);
        }
        else
        {
            session.Picks[sender.PlayerId] = role;
            Reply(sender, string.Format(GetString("RoleDraftSelected"), role.ToColoredString()));
        }
    }

    internal static RoleAssignmentRequest Consume(RoleAssignmentRequest current, PlayerControl[] players)
    {
        var draft = session;
        Reset();
        if (draft == null || !enabled.GetBool()) return null;

        var originalIds = players.Where(draft.Contains).Select(pc => pc.PlayerId).ToHashSet();
        if (invalidateOnJoin.GetBool() && originalIds.Count != players.Length)
        {
            NotifyInvalidated("RoleDraftInvalidatedByJoin");
            return null;
        }

        var original = draft.Input;
        // Explicit presets can change the remaining faction slots or reserve an offered role.
        var originalPresets = original.Players.Where(p => p.Preset.HasValue && originalIds.Contains(p.PlayerId));
        var currentPresets = current.Players.Where(p => p.Preset.HasValue && (originalIds.Contains(p.PlayerId) || p.Team != AssignmentTeam.None));
        if (original.Seed != current.Seed
            || !originalPresets.SequenceEqual(currentPresets)
            || !original.Candidates.SequenceEqual(current.Candidates)
            || !original.Replacements.SequenceEqual(current.Replacements)
            || original.Quotas.Any(quota => current.Quotas[quota.Key] != quota.Value))
        {
            NotifyInvalidated();
            return null;
        }

        // Leave room for the reserved factions even if every remaining player already picked.
        var roster = current.Players.Select(player => originalIds.Contains(player.PlayerId)
            && draft.Picks.TryGetValue(player.PlayerId, out var role)
            ? new RoleAssignmentPlayer(player.PlayerId, role, RoleAssignmentCatalog.TeamOf(role)) : player).ToArray();
        int availableFactionSeats = roster.Count(player => !player.Preset.HasValue || draft.FactionSlots.ContainsKey(player.Team));
        int crewPicksToRelease = draft.FactionSlots.Values.Sum() - availableFactionSeats;
        if (crewPicksToRelease > 0)
        {
            var crewPicks = Enumerable.Range(0, roster.Length)
                .Where(i => roster[i].Team == AssignmentTeam.Crewmate && !current.Players[i].Preset.HasValue).ToList();
            new AssignmentRandom(current.Seed, AssignmentStreams.Players).Shuffle(crewPicks);
            foreach (int i in crewPicks.Take(crewPicksToRelease))
            {
                roster[i] = current.Players[i];
                Reply(players[i], GetString("RoleDraftPickReleased"));
            }
        }

        return new()
        {
            Seed = current.Seed,
            Players = roster,
            Candidates = current.Candidates,
            Quotas = draft.FactionSlots,
            Replacements = current.Replacements
        };
    }

    internal static void NotifyInvalidated(string key = "RoleDraftInvalidated")
        => Utils.SendMessage(GetString(key), title: GetString("RoleDraft"), noReplay: true);

    private static bool CheckLobby(PlayerControl sender)
    {
        string error = !GameStates.IsLobby ? "Message.OnlyCanUseInLobby"
            : !GameStates.IsNormalGame || Options.CurrentGameMode != CustomGameMode.Standard ? "RoleDraftWrongMode"
            : !enabled.GetBool() ? "RoleDraftDisabled" : null;
        if (error == null) return true;
        Reply(sender, GetString(error));
        return false;
    }

    private static void Reply(PlayerControl player, string message)
        => Utils.SendMessage(message, player.PlayerId, GetString("RoleDraft"), noReplay: true);

    private static void SendHand(PlayerControl player, CustomRoles[] hand)
    {
        var list = string.Join("\n", hand.Select((role, index) => $"{index + 1}. {role.ToColoredString()}"));
        Reply(player, string.Format(GetString("RoleDraftPool"), list));
    }
}
