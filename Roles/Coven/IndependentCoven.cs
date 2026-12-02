using Hazel;
using TOHE.Roles.Core.AssignManager;

namespace TOHE;

internal static class IndependentCoven
{
    internal static bool Enabled { get; private set; }
    private static readonly Dictionary<byte, byte> RecruitGroups = [];

    internal static bool IsSelected(int seed) => Options.CurrentGameMode == CustomGameMode.Standard
        && Options.IndependentCovenEnabled.GetBool()
        && new AssignmentRandom(seed, AssignmentStreams.IndependentCoven).Roll(Options.IndependentCovenChance.GetInt());

    internal static void Reset()
    {
        Enabled = false;
        RecruitGroups.Clear();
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

    internal static void Win(byte group)
    {
        CustomWinnerHolder.ResetAndSetWinner(CustomWinner.Coven);
        CustomWinnerHolder.WinnerIds.UnionWith(Main.AllPlayerControls
            .Where(player => GroupOf(player) == group).Select(player => player.PlayerId));
    }
}
