using Il2CppInterop.Runtime.InteropTypes.Arrays;
using System.Reflection;

namespace TOHE.Patches;

[HarmonyPatch(typeof(Constants), nameof(Constants.GetBroadcastVersion))]
class ServerUpdatePatch
{
    private const int ModdedRevision = 25;
    private const int RevisionsPerDay = 50;
    private static readonly MethodInfo SetOverride = AccessTools.PropertySetter(typeof(Constants), "OverrideProtocolVersionRevision");
    private static readonly MethodInfo SetRevision = AccessTools.PropertySetter(typeof(Constants), "ProtocolVersionRevisionOverride");
    private static bool CanOverrideRevision => SetOverride != null && SetRevision != null;

    internal static void ConfigureLocalVersions()
    {
        // Match the 19.x compatibility group used by Nmpostor.
        int[] versions =
        [
            Constants.GetVersion(2026, 7, 20, 0),
            Constants.GetVersion(2026, 7, 21, 0),
            Constants.GetVersion(2026, 9, 11, 0),
            Constants.GetVersion(2026, 8, 17, 0),
        ];
        int[] compatibleVersions = [.. versions, .. versions.Select(version => version + ModdedRevision)];
        Constants.CompatVersions = new Il2CppStructArray<int>(compatibleVersions);

        if (CanOverrideRevision && Constants.GetBroadcastVersion() % RevisionsPerDay < ModdedRevision)
        {
            SetRevision.Invoke(null, [ModdedRevision]);
            SetOverride.Invoke(null, [true]);
        }
    }

    static bool Prepare() => !CanOverrideRevision;

    [HarmonyPriority(Priority.Last)]
    static void Postfix(ref int __result)
    {
        if (GameStates.IsLocalGame)
        {
            Logger.Info($"IsLocalGame: {__result}", "VersionServer");
        }
        if (GameStates.IsOnlineGame)
        {
            if (__result % RevisionsPerDay < ModdedRevision) __result += ModdedRevision;
            Logger.Info($"IsOnlineGame: {__result}", "VersionServer");
        }
    }
}
[HarmonyPatch(typeof(Constants), nameof(Constants.IsVersionModded))]
public static class IsVersionModdedPatch
{
    public static bool Prefix(ref bool __result)
    {
        __result = true;
        return false;
    }
}
