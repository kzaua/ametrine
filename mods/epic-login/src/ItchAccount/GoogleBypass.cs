using GooglePlayGames.BasicApi;
using HarmonyLib;

namespace ItchAccount;

// 离线模式：完全不碰 Google/EOS，直接把登录流程标记为结束，让 UI 继续。
[HarmonyPatch(typeof(EOSManager), "AuthWithCorrectPlatformImpl")]
public static class OfflineLoginSkip
{
    [HarmonyPrefix]
    public static bool Prefix(EOSManager __instance)
    {
        try
        {
            if (Plugin.OfflineEntry != null && Plugin.OfflineEntry.Value)
            {
                Plugin.L.LogInfo("[Auth] offline mode: skip auth/EOS");
                __instance.hasRunLoginFlow = true;
                __instance.loginFlowFinished = true;
                __instance.silentLoginFailed = true;
                return false;
            }
        }
        catch (System.Exception e)
        {
            Plugin.L.LogError("[Auth] offline skip: " + e.Message);
        }
        return true;
    }
}

