using Hazel;
using System;
using TOHE.Roles.Core.AssignManager;

namespace TOHE;

internal static class IndependentCoven
{
    internal enum BookRule { MeetingOrder, MostKills, FewestKills, Random }

    internal static bool Enabled { get; private set; }
    private static readonly Dictionary<byte, byte> RecruitGroups = [];
    private static readonly HashSet<byte> BookHolders = [];
    private static byte lastInBookOrder;
    private static long lastBookCheck;

    internal static bool IsSelected(int seed) => Options.CurrentGameMode == CustomGameMode.Standard
        && Options.IndependentCovenEnabled.GetBool()
        && new AssignmentRandom(seed, AssignmentStreams.IndependentCoven).Roll(Options.IndependentCovenChance.GetInt());

    internal static void Reset()
    {
        Enabled = false;
        RecruitGroups.Clear();
        BookHolders.Clear();
        lastInBookOrder = byte.MaxValue;
        lastBookCheck = 0;
    }

    internal static void Start(int seed)
    {
        Enabled = IsSelected(seed);
        if (!Enabled) return;

        CustomRpcTransport.Send(CustomRPC.IndependentCovenMode, writer => writer.Write(Enabled));
    }

    internal static void ReceiveMode(MessageReader reader) => Enabled = reader.ReadBoolean();

    internal static byte? GroupOf(PlayerControl player) => player != null
        && Main.PlayerStates.TryGetValue(player.PlayerId, out var state) ? GroupOf(state) : null;

    internal static byte? GroupOf(PlayerState state, bool onlyMainRole = false)
    {
        if (!Enabled) return null;
        bool coven = state.MainRole.IsCoven() || state.IsNecromancer;
        if (onlyMainRole) return coven ? state.PlayerId : null;

        if (state.SubRoles.Any(role => role == CustomRoles.Admired
            || role.IsConverted() && role is not (CustomRoles.Enchanted or CustomRoles.Soulless))) return null;

        return coven || state.SubRoles.Contains(CustomRoles.Enchanted)
            ? RecruitGroups.GetValueOrDefault(state.PlayerId, state.PlayerId) : null;
    }

    internal static bool AreAllies(PlayerControl first, PlayerControl second) => GroupOf(first) is byte group && GroupOf(second) == group;

    internal static void Recruit(PlayerControl recruiter, PlayerControl target)
    {
        if (GroupOf(recruiter) is not byte group) return;

        RecruitGroups[target.PlayerId] = group;
        var writer = CustomRpcTransport.Start(CustomRPC.IndependentCovenRecruit, SendOption.Reliable);
        writer.Write(target.PlayerId);
        writer.Write(group);
        CustomRpcTransport.Finish(writer);
    }

    internal static void ReceiveRecruit(MessageReader reader)
    {
        byte playerId = reader.ReadByte();
        RecruitGroups[playerId] = reader.ReadByte();
    }

    internal static void RemoveRecruit(byte playerId) => RecruitGroups.Remove(playerId);

    internal static bool CanHoldBook(PlayerControl player) => GroupOf(player).HasValue
        && (player.IsPlayerCoven() || player.IsNecromancerState());

    internal static bool HasBook(byte playerId) => BookHolders.Contains(playerId);

    internal static void UpdateBooks(bool redistribute = false)
    {
        if (!Enabled || !AmongUsClient.Instance.AmHost) return;

        long now = Utils.GetTimeStamp();
        if (!redistribute && lastBookCheck == now) return;
        lastBookCheck = now;

        int capacity = Options.IndependentCovenBookEnabled.GetBool() ? Options.IndependentCovenBookCount.GetInt() : 0;
        if (capacity == 0 && BookHolders.Count == 0) return;

        var eligible = Main.AllAlivePlayerControls.Where(CanHoldBook).OrderBy(player => player.PlayerId).ToArray();
        int count = Math.Min(capacity, eligible.Length);
        var next = redistribute ? [] : eligible.Where(player => HasBook(player.PlayerId)).Take(count).Select(player => player.PlayerId).ToHashSet();
        if (next.Count < count)
        {
            var available = eligible.Where(player => !next.Contains(player.PlayerId));
            var rule = (BookRule)Options.IndependentCovenBookRule.GetValue();
            var ordered = rule switch
            {
                BookRule.MostKills => available.OrderByDescending(player => Main.PlayerStates[player.PlayerId].GetKillCount(ExcludeSelfKill: true)),
                BookRule.FewestKills => available.OrderBy(player => Main.PlayerStates[player.PlayerId].GetKillCount(ExcludeSelfKill: true)),
                BookRule.Random => available.Shuffle(),
                _ => available.OrderBy(player => player.PlayerId <= lastInBookOrder),
            };

            foreach (var holder in ordered.Take(count - next.Count).ToArray())
            {
                next.Add(holder.PlayerId);
                if (rule == BookRule.MeetingOrder) lastInBookOrder = holder.PlayerId;
            }
        }

        if (BookHolders.SetEquals(next)) return;
        var changed = BookHolders.ToHashSet();
        changed.SymmetricExceptWith(next);
        BookHolders.Clear();
        BookHolders.UnionWith(next);
        CustomRpcTransport.Send(CustomRPC.IndependentCovenBooks, writer =>
        {
            writer.Write((byte)BookHolders.Count);
            foreach (byte id in BookHolders) writer.Write(id);
        });

        foreach (byte id in changed)
        {
            var player = Utils.GetPlayerById(id);
            if (player == null || !player.IsAlive()) continue;
            player.ResetKillCooldown();
            player.MarkDirtySettings();
            if (HasBook(id)) player.Notify(Translator.GetString("NecronomiconNotification"));
            if (GameStates.IsInTask) Utils.NotifyRoles(SpecifyTarget: player);
        }
        Logger.Info($"Holders: {string.Join(", ", BookHolders.OrderBy(id => id))}", "IndependentCovenBook");
    }

    internal static void ReceiveBooks(MessageReader reader)
    {
        byte count = reader.ReadByte();
        if (count != reader.BytesRemaining) return;

        BookHolders.Clear();
        for (int i = 0; i < count; i++) BookHolders.Add(reader.ReadByte());
    }

    internal static void Win(byte group)
    {
        CustomWinnerHolder.ResetAndSetWinner(CustomWinner.Coven);
        CustomWinnerHolder.WinnerIds.UnionWith(Main.AllPlayerControls
            .Where(player => GroupOf(player) == group).Select(player => player.PlayerId));
    }
}
