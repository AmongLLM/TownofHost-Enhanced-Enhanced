using BepInEx.Unity.IL2CPP.Utils.Collections;
using Hazel;
using InnerNet;
using System.Collections;
using TOHE.Patches;
using UnityEngine;

namespace TOHE;

internal static class IntroChatMeeting
{
    private static OfficialSessionContext context;
    private static MeetingHud meeting;

    internal static bool IsActive => meeting is not null && context.IsCurrent();

    internal static bool IsTemporary(MeetingHud instance) =>
        IsActive && instance.Pointer == meeting.Pointer;

    internal static void Start()
    {
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInGame || GameStates.IsMeeting || IsActive) return;

        StartLocal();
        foreach (var player in Main.AllPlayerControls)
        {
            if (player.AmOwner || player.Data == null || player.Data.Disconnected) continue;
            if (player.IsModded())
            {
                var writer = CustomRpcTransport.Start(CustomRPC.ShowChat, SendOption.Reliable, player.OwnerId);
                writer.WritePacked(player.OwnerId);
                writer.Write(true);
                CustomRpcTransport.Finish(writer);
            }
            else
            {
                SendToVanilla(player);
            }
        }
    }

    internal static void StartLocal()
    {
        if (!GameStates.IsInGame || GameStates.IsMeeting || IsActive) return;

        var hud = HudManager.Instance;
        context = OfficialSessionContext.Capture();
        meeting = Object.Instantiate(hud.MeetingPrefab);
        // Skip the meeting-start hooks and use the native close and exile flow.
        meeting.enabled = false;
        meeting.DespawnOnDestroy = false;
        meeting.ServerStart(PlayerControl.LocalPlayer.PlayerId);
        meeting.Close();
        hud.Chat.SetVisible(true);
        AmongUsClient.Instance.StartCoroutine(WaitForEnd(context).WrapToIl2Cpp());
    }

    private static IEnumerator WaitForEnd(OfficialSessionContext session)
    {
        while (session.IsCurrent() && (meeting != null || ExileController.Instance != null))
            yield return null;

        if (!session.IsCurrent()) yield break;
        meeting = null;
        if (!AmongUsClient.Instance.AmHost || GameStates.IsEnded) yield break;

        if (Options.CurrentGameMode == CustomGameMode.FFA) FFAManager.FinishOpeningExile();
        if (Options.CurrentGameMode == CustomGameMode.Speedrun) SpeedrunManager.BeginGameplayIfReady();
    }

    private static void SendToVanilla(PlayerControl player)
    {
        // Vanilla enables chat in MeetingHud.Start. Processing Close in the
        // same packet lets Start enable chat after Close changes visibility.
        var client = AmongUsClient.Instance;
        var meetingNetId = client.NetIdCnt++;
        using var owner = new OfficialPacketBuilder.BoundedWriter(SendOption.Reliable);
        var writer = owner.Writer;
        writer.StartMessage(6);
        writer.Write(client.GameId);
        writer.WritePacked(player.OwnerId);

        writer.StartMessage((byte)GameDataTag.SpawnFlag);
        writer.WritePacked(HudManager.Instance.MeetingPrefab.SpawnId);
        writer.WritePacked(-2); // Owned by host
        writer.Write((byte)SpawnFlags.None);
        writer.WritePacked(1);
        writer.WritePacked(meetingNetId);

        // Initial state creates the voting areas and identifies the reporter.
        writer.StartMessage(1);
        writer.WritePacked(1);
        writer.StartMessage(player.PlayerId);
        writer.Write(byte.MaxValue); // No vote
        writer.Write(true); // Reporter
        writer.EndMessage();
        writer.WritePacked(0); // Judge overrules
        writer.EndMessage();
        writer.EndMessage();

        writer.StartMessage((byte)GameDataTag.RpcFlag);
        writer.WritePacked(meetingNetId);
        writer.Write((byte)RpcCalls.CloseMeeting);
        writer.EndMessage();
        writer.EndMessage();

        if (OfficialAnticheatPolicy.Enabled) OfficialPacketBuilder.SendCompleted(writer);
        else OfficialNetworkSend.Send(client, writer);
    }
}
