using AmongUs.GameOptions;
using Hazel;
using InnerNet;
using static TOHE.Options;
using static TOHE.Translator;
using static TOHE.Utils;
using static UnityEngine.GraphicsBuffer;

namespace TOHE;
public abstract class CovenManager : RoleBase // NO, THIS IS NOT A ROLE
{
    public static byte necroHolder = byte.MaxValue;
    public enum VisOptionList
    {
        On,
        CovenPerRole
    }
    public enum VentOptionList
    {
        On,
        CovenPerRole
    }

    private static readonly Dictionary<CustomRoles, OptionItem> CovenImpVisOptions = [];
    private static readonly Dictionary<CustomRoles, OptionItem> CovenVentOptions = [];

    public static readonly Dictionary<byte, byte> necroVotes = [];
    public static void RunSetUpImpVisOptions(int Id)
    {
        foreach (var cov in CustomRolesHelper.AllRoles.Where(x => x.IsCoven()).ToArray())
        {
            SetUpImpVisOption(cov, Id, true, CovenImpVisMode);
            Id++;
        }
    }
    public static void RunSetUpVentOptions(int Id)
    {
        foreach (var cov in CustomRolesHelper.AllRoles.Where(x => x.IsCoven()).ToArray())
        {
            SetUpVentOption(cov, Id, true, CovenVentMode);
            Id++;
        }
    }
    private static void SetUpImpVisOption(CustomRoles role, int Id, bool defaultValue = true, OptionItem parent = null)
    {
        var roleName = GetRoleName(role);
        Dictionary<string, string> replacementDic = new() { { "%role%", ColorString(GetRoleColor(role), roleName) } };
        CovenImpVisOptions[role] = BooleanOptionItem.Create(Id, "%role%HasImpVis", defaultValue, TabGroup.CovenRoles, false).SetParent(parent);
        CovenImpVisOptions[role].ReplacementDictionary = replacementDic;
    }
    private static void SetUpVentOption(CustomRoles role, int Id, bool defaultValue = true, OptionItem parent = null)
    {
        var roleName = GetRoleName(role);
        Dictionary<string, string> replacementDic = new() { { "%role%", ColorString(GetRoleColor(role), roleName) } };
        CovenVentOptions[role] = BooleanOptionItem.Create(Id, "%role%CanVent", defaultValue, TabGroup.CovenRoles, false).SetParent(parent);
        CovenVentOptions[role].ReplacementDictionary = replacementDic;
    }
    private static void SendRPC(byte playerId)
    {
        var writer = CustomRpcTransport.Start(CustomRPC.Necronomicon, SendOption.Reliable);
        writer.Write(playerId);
        CustomRpcTransport.Finish(writer);
    }
    public static void ReceiveNecroRPC(MessageReader reader)
    {
        byte NecroId = reader.ReadByte();
        necroHolder = NecroId;
    }
    public override void ApplyGameOptions(IGameOptions opt, byte playerId)
    {
        if (!CovenHasImpVis.GetBool())
            opt.SetVision(false);
        else if (CovenImpVisMode.GetValue() == 0)
            opt.SetVision(true);
        else
        {
            CovenImpVisOptions.TryGetValue(GetPlayerById(playerId).GetCustomRole(), out var option);
            opt.SetVision(option.GetBool());
        }
    }
    public override bool CanUseImpostorVentButton(PlayerControl pc)
    {
        if (!CovenCanVent.GetBool())
            return false;
        else if (CovenVentMode.GetValue() == 0)
            return true;
        else
        {
            CovenVentOptions.TryGetValue(pc.GetCustomRole(), out var option);
            return option.GetBool();
        }
    }
    internal static bool CanHoldNecronomicon(PlayerControl player) =>
        player.IsAlive() && !player.IsDisconnected()
        && (player.IsPlayerCoven() || player.IsNecromancerState())
        && (player.IsPlayerCovenTeam() || player.Is(CustomRoles.Soulless));

    internal static bool IsAlly(PlayerControl actor, PlayerControl target) => target != null &&
        (IndependentCoven.Enabled ? IndependentCoven.AreAllies(actor, target) : target.IsPlayerCovenTeam());

    public static void GiveNecronomicon()
    {
        if (IndependentCoven.Enabled) return;
        var pcList = Main.AllAlivePlayerControls.Where(CanHoldNecronomicon).ToList();
        if (pcList.Any())
        {
            byte rp = pcList.RandomElement().PlayerId;
            necroHolder = rp;
            GetPlayerById(necroHolder).Notify(GetString("NecronomiconNotification"));
            SendRPC(necroHolder);
        }
        else if (necroHolder != byte.MaxValue)
        {
            necroHolder = byte.MaxValue;
            SendRPC(necroHolder);
        }
    }
    public static void GiveNecronomicon(byte target)
    {
        if (IndependentCoven.Enabled) return;
        necroHolder = target;
        GetPlayerById(necroHolder).Notify(GetString("NecronomiconNotification"));
        SendRPC(necroHolder);
    }
    public static void GiveNecronomicon(PlayerControl target)
    {
        if (IndependentCoven.Enabled) return;
        necroHolder = target.PlayerId;
        GetPlayerById(necroHolder).Notify(GetString("NecronomiconNotification"));
        SendRPC(necroHolder);
    }
    public static void CheckNecroVotes()
    {
        if (IndependentCoven.Enabled)
        {
            necroVotes.Clear();
            return;
        }
        foreach (var vote in necroVotes.ToArray())
        {
            if (!CanHoldNecronomicon(GetPlayerById(vote.Key)) || !CanHoldNecronomicon(GetPlayerById(vote.Value)))
                necroVotes.Remove(vote.Key);
        }

        if (necroVotes.Count == 0) return;
        if (necroVotes.Count == 1)
        {
            byte soloVote = necroVotes[necroVotes.Keys.First()];
            GiveNecronomicon(soloVote);
            Logger.Info($"Only one vote for Necronomicon, giving to {GetPlayerById(soloVote)?.GetRealName()}", "Coven");
            necroVotes.Clear();
            return;
        }
        Dictionary<byte, int> voteCount = [];
        byte lastResult = byte.MinValue;
        foreach (byte voter in necroVotes.Keys)
        {
            if (!voteCount.ContainsKey(necroVotes[voter]))
                voteCount.Add(necroVotes[voter], 0);
        }
        foreach (byte voter in necroVotes.Keys)
        {
            voteCount[necroVotes[voter]]++;
            Logger.Info($"{voteCount[necroVotes[voter]]} votes tallied for {GetPlayerById(necroVotes[voter])?.GetRealName()} Necronomicon", "Coven");
        }
        byte currentResult = voteCount.Keys.First();
        foreach (byte vote in voteCount.Keys)
        {
            if (voteCount[vote] >= voteCount[currentResult] && currentResult != vote)
            {
                lastResult = currentResult;
                currentResult = vote;
                Logger.Info($"{GetPlayerById(currentResult).GetRealName()} has more votes than {GetPlayerById(lastResult).GetRealName()}", "Coven");
            }
        }
        if (voteCount.ContainsKey(lastResult) && voteCount[currentResult] == voteCount[lastResult] && currentResult != lastResult)
        {
            Logger.Info($"{GetPlayerById(currentResult).GetRealName()} and {GetPlayerById(lastResult).GetRealName()} had equal Necronomicon votes, not changing Necronomicon", "Coven");
        }
        else
        {
            GiveNecronomicon(currentResult);
            Logger.Info($"{GetPlayerById(currentResult).GetRealName()} had the most Necronomicon votes, giving them Necronomicon", "Coven");
        }
        necroVotes.Clear();
    }

    public static void NecronomiconCheck()
    {
        if (IndependentCoven.Enabled)
        {
            IndependentCoven.UpdateBooks();
            return;
        }
        if (!CanHoldNecronomicon(GetPlayerById(necroHolder)))
        {
            GiveNecronomicon();
        }
    }
    internal static bool CanKill(PlayerControl pc) => HasNecronomicon(pc) || IndependentCoven.Enabled && IndependentCoven.CanHoldBook(pc);

    internal static string GetNecronomiconMark(PlayerControl seer, PlayerControl target) =>
        HasNecronomicon(target) && (seer == target ||
            seer.IsPlayerCoven() && target.IsPlayerCoven() &&
            (!IndependentCoven.Enabled || IndependentCoven.AreAllies(seer, target)))
            ? ColorString(GetRoleColor(CustomRoles.Coven), "♣") : string.Empty;

    public static bool HasNecronomicon(PlayerControl pc) => pc != null && HasNecronomicon(pc.PlayerId);
    public static bool HasNecronomicon(byte playerId) => IndependentCoven.Enabled
        ? IndependentCoven.HasBook(playerId) : necroHolder == playerId;

}
