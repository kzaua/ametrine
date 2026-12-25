using HarmonyLib;
using UnityEngine;

namespace ItchAccount;

/// 直接调用游戏自己的登录入口 EOSManager.LoginFromAccountTab()。
/// 由游戏生成授权 URL（自带 PKCE verifier）、自己开浏览器、自己处理回跳，
/// 我们只负责触发，不介入任何凭据。
public static class NativeLogin
{
    public static EOSManager Eos;

    public static void Capture(EOSManager e)
    {
        if (e != null) Eos = e;
    }

    public static bool ConnectOk;
    public static bool FinishCalled;
    public static string ConnectUid = "";
    public static string PuidString = "";
    public static string JwtString = "";

    public static void Probe()
    {
        var e = Find();
        if (e == null) { Plugin.L.LogInfo("[Force] no EOSManager"); return; }
        string puid = "?"; string fin = "?";
        try { puid = (e.ProductUserId ?? ""); } catch (System.Exception ex) { puid = "ERR:" + ex.GetType().Name + "(" + ex.Message + ")"; }
        try { fin = e.HasFinishedLoginFlow().ToString(); } catch (System.Exception ex) { fin = "ERR:" + ex.GetType().Name; }
        string lff = "?", hr = "?", sf = "?";
        try { lff = e.loginFlowFinished.ToString(); } catch { }
        try { hr = e.hasRunLoginFlow.ToString(); } catch { }
        try { sf = e.silentLoginFailed.ToString(); } catch { }
        Plugin.L.LogInfo("[Force] puid='" + puid + "' len=" + puid.Length + " finished=" + fin + " lff=" + lff + " hasRun=" + hr + " silentFail=" + sf);
    }

    public static void FinishFlow()
    {
        try
        {
            var e = Find();
            if (e == null) { Plugin.L.LogError("[Force] no EOSManager"); return; }
            Plugin.L.LogInfo("[Finish] before: linked=" + SafeInt(() => (int)e.numLinkedAccounts));
            try { e.FinishInitialLoginFlowAndDisplayLoginSuccess(); Plugin.L.LogInfo("[Finish] FinishInitialLoginFlowAndDisplayLoginSuccess ok"); }
            catch (System.Exception ex) { Plugin.L.LogWarning("[Finish] finish: " + ex.Message); }
            Plugin.L.LogInfo("[Finish] after: linked=" + SafeInt(() => (int)e.numLinkedAccounts));
            RefreshAccountUI();
        }
        catch (System.Exception ex) { Plugin.L.LogError("[Finish] " + ex); }
    }

    private static string SafeInt(System.Func<int> f) { try { return f().ToString(); } catch { return "?"; } }
    private static string SafeStr(System.Func<string> f) { try { return f() ?? "null"; } catch { return "?"; } }

    public static void ForceLogin()
    {
        try
        {
            var e = Find();
            if (e == null) { Plugin.L.LogError("[Force] no EOSManager"); return; }
            if (!ConnectOk) { Plugin.L.LogWarning("[Force] Connect 还没成功，跳过"); return; }

            try { e.loginFlowFinished = true; } catch (System.Exception ex) { Plugin.L.LogWarning("[Force] set lff: " + ex.Message); }
            try { e.hasRunLoginFlow = true; } catch (System.Exception ex) { Plugin.L.LogWarning("[Force] set hr: " + ex.Message); }
            try { e.silentLoginFailed = false; } catch { }
            try { e.attemptAuthAgain = false; } catch { }
            Plugin.L.LogInfo("[Force] flags set (connectUid=" + ConnectUid + ")");

            string puid2 = "";
            try { puid2 = e.ProductUserId ?? ""; Plugin.L.LogInfo("[Force] after-set puid='" + puid2 + "'"); }
            catch (System.Exception ex) { Plugin.L.LogWarning("[Force] after-set puid: " + ex.Message); }

            if (false) {
            try { e.EndFinalPartsOfLoginFlowFullAccount(); Plugin.L.LogInfo("[Force] EndFinalPartsOfLoginFlowFullAccount ok"); }
            catch (System.Exception ex) { Plugin.L.LogWarning("[Force] endflow: " + ex.Message); }
            }

            RefreshAccountUI();
        }
        catch (System.Exception ex) { Plugin.L.LogError("[Force] " + ex); }
    }

    public static bool PatchDone;
    public static int PatchTries;

    public static void TryPatch()
    {
        if (PatchDone) return;
        PatchTries++;
        bool ok1 = false, ok2 = false;
        try { Harmony.CreateAndPatchAll(typeof(PatchPuid), "dev.bepx.itchaccount.puid"); ok1 = true; }
        catch (System.Exception ex) { if (PatchTries % 5 == 1) Plugin.L.LogWarning("[Patch] puid 重试: " + ex.Message); }
        try { Harmony.CreateAndPatchAll(typeof(PatchFinished), "dev.bepx.itchaccount.fin"); ok2 = true; }
        catch (System.Exception ex) { if (PatchTries % 5 == 1) Plugin.L.LogWarning("[Patch] finished 重试: " + ex.Message); }
        if (ok1 && ok2) { PatchDone = true; Plugin.L.LogInfo("[Patch] getter 补丁已装在第 " + PatchTries + " 次"); }
    }

    // ---- 让游戏在任何地方读到的“当前账号”都等于我们 Connect 出来的 Epic 账号 ----
    [HarmonyPatch(typeof(EOSManager), "get_ProductUserId")]
    public static class PatchPuid
    {
        [HarmonyPrefix]
        public static bool Prefix(ref string __result)
        {
            if (!ConnectOk) return true;
            __result = PuidString;
            return false;
        }
    }

    [HarmonyPatch(typeof(EOSManager), "HasFinishedLoginFlow")]
    public static class PatchFinished
    {
        [HarmonyPostfix]
        public static void Postfix(ref bool __result)
        {
            if (ConnectOk) __result = true;
        }
    }

    [HarmonyPatch(typeof(EOSManager), "get_UserIDToken")]
    public static class PatchIdToken
    {
        [HarmonyPrefix]
        public static bool Prefix(ref string __result)
        {
            if (!ConnectOk) return true;
            __result = JwtString;
            return false;
        }
    }

    private static string SafeBool(System.Func<bool> f) { try { return f().ToString(); } catch { return "?"; } }

    public static void RefreshAccountUI()
    {
        try
        {
            var arr = Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<AccountManager>());
            int n = arr == null ? 0 : arr.Length;
            Plugin.L.LogInfo("[Force] AccountManager count=" + n);
            for (int i = 0; i < n; i++)
            {
                var item = arr[i];
                if (item == null) continue;
                var am = item.TryCast<AccountManager>();
                if (am == null) continue;
                try { am.UpdateVisuals(); Plugin.L.LogInfo("[Force] UpdateVisuals ok #" + i); } catch (System.Exception ex) { Plugin.L.LogWarning("[Force] uv: " + ex.Message); }
                try { am.UpdateAccountInfoDisplays(); } catch { }
            }
        }
        catch (System.Exception ex) { Plugin.L.LogError("[Force] ui " + ex.Message); }
    }

    public static EOSManager Find()
    {
        if (Eos != null) return Eos;
        try
        {
            var arr = Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<EOSManager>());
            int n = arr == null ? 0 : arr.Length;
            for (int i = 0; i < n; i++)
            {
                var item = arr[i];
                if (item == null) continue;
                var c = item.TryCast<EOSManager>();
                if (c != null) { Eos = c; return c; }
            }
        }
        catch { }
        return Eos;
    }

    public static string Ids()
    {
        var e = Find();
        if (e == null) return "no-instance";
        try
        {
            string cid = ""; string sec = ""; string pid = ""; string sid = ""; string did = "";
            try { cid = e.ClientId ?? ""; } catch { }
            try { sec = e.ClientSecret ?? ""; } catch { }
            try { pid = e.ProductId ?? ""; } catch { }
            try { sid = e.SandboxId ?? ""; } catch { }
            try { did = e.DeploymentId ?? ""; } catch { }
            return "client=" + cid + " secretLen=" + sec.Length + " product=" + pid + " sandbox=" + sid + " deployment=" + did;
        }
        catch (System.Exception ex) { return "err " + ex.Message; }
    }

    public static void Login()
    {
        try
        {
            EOSManager e = Eos;
            if (e == null)
            {
                var arr = Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<EOSManager>());
                int n = arr == null ? 0 : arr.Length;
                Plugin.L.LogInfo("[Native] scan EOSManager objects=" + n);
                for (int i = 0; i < n; i++)
                {
                    var item = arr[i];
                    if (item == null) continue;
                    var c = item.TryCast<EOSManager>();
                    if (c != null) { e = c; break; }
                }
            }
            if (e == null) { Plugin.L.LogError("[Native] EOSManager 未找到"); return; }
            Eos = e;

            string puid = "";
            string jwt = "";
            bool fin = false;
            try { puid = e.ProductUserId ?? ""; } catch { }
            try { jwt = e.UserIDToken ?? ""; } catch { }
            try { fin = e.HasFinishedLoginFlow(); } catch { }
            Plugin.L.LogInfo("[Native] before: finished=" + fin + " puidLen=" + puid.Length + " jwtLen=" + jwt.Length);

            Plugin.L.LogInfo("[Native] -> LoginFromAccountTab()");
            e.LoginFromAccountTab();
            Plugin.L.LogInfo("[Native] <- LoginFromAccountTab returned");
        }
        catch (System.Exception ex)
        {
            Plugin.L.LogError("[Native] " + ex);
        }
    }
}

// 不再拦认证（拦了会卡在 Loading）；改为把“报错退出”改成“游客继续”
[HarmonyPatch(typeof(EOSManager), "AbortToMainMenuThrowError")]
public static class GuardAuthPlatform
{
    [HarmonyPrefix]
    public static bool Prefix(EOSManager __instance)
    {
        try
        {
            Plugin.L.LogInfo("[Guard] 原本要弹 Innersloth 错误，改为离线继续");
            if (NativeLogin.ConnectOk) return false;
            try { __instance.silentLoginFailed = true; } catch { }
            try { __instance.PlayOffline(); Plugin.L.LogInfo("[Guard] 已走 PlayOffline()"); }
            catch (System.Exception ex) { Plugin.L.LogWarning("[Guard] PlayOffline: " + ex.Message); }
        }
        catch (System.Exception ex) { Plugin.L.LogWarning("[Guard] " + ex.Message); }
        return false;
    }
}

[HarmonyPatch(typeof(EOSManager), "StartInitialLoginFlow")]
public static class EosCapturePatch1
{
    [HarmonyPrefix]
    public static void Prefix(EOSManager __instance) { NativeLogin.Capture(__instance); }
}

[HarmonyPatch(typeof(EOSManager), "LoginFromAccountTab")]
public static class EosCapturePatch2
{
    [HarmonyPrefix]
    public static void Prefix(EOSManager __instance) { NativeLogin.Capture(__instance); }
}
