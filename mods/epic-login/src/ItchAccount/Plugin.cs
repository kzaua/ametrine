using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;

namespace ItchAccount;

[BepInPlugin("dev.bepx.itchaccount", "ItchAccount", "1.1.0")]
public class Plugin : BasePlugin
{
    public static Plugin Instance;
    public static ManualLogSource L;

    public static ConfigEntry<string> KeyEntry;
    public static ConfigEntry<bool> OfflineEntry;
    public static ConfigEntry<string> OAuthClientId;
    public static ConfigEntry<int> OAuthPort;

    public static string KeyPath => Path.Combine(Paths.BepInExRootPath, "itch_key.txt");

    public override void Load()
    {
        Instance = this;
        L = Log;
        KeyEntry = Config.Bind("Account", "ItchApiKey", "", "itch.io API key or OAuth access token");
        OfflineEntry = Config.Bind("Account", "Offline", false, "Offline mode: do not inject itch credentials");
        OAuthClientId = Config.Bind("OAuth", "ClientId", "", "itch.io OAuth application client_id");
        OAuthPort = Config.Bind("OAuth", "Port", 39123, "Loopback port for OAuth redirect (any free port)");

        SyncKeyFile();
        try { ItchOAuth.EnsureServer(OAuthPort?.Value ?? 39123); } catch { }

        EosLog.Init();
        try
        {
            EpicLogin.LoadJwtFromFile();
            if (EpicLogin.HasToken) { ManagedConnect.Login(NativeLogin.JwtString); }
            EpicLogin.DumpResults();
        }
        catch { }

        AddComponent<OAuthPump>();
        AddComponent<MenuWatcher>();
        AddComponent<NetProbe>();
        Harmony.CreateAndPatchAll(typeof(TabGatePatch), "dev.bepx.itchaccount");
        Harmony.CreateAndPatchAll(typeof(EosCapturePatch1), "dev.bepx.itchaccount");
        Harmony.CreateAndPatchAll(typeof(EosCapturePatch2), "dev.bepx.itchaccount");
        try { NativeLogin.TryPatch(); } catch { }
        try { Harmony.CreateAndPatchAll(typeof(GuardAuthPlatform), "dev.bepx.itchaccount"); L.LogInfo("[Patch] guard-auth ok"); }
        catch (System.Exception ex) { L.LogWarning("[Patch] guard-auth fail: " + ex.Message); }
        try { if (System.IO.File.Exists(System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "gpgs_skip.txt"))) GpgsSkip.Install(); } catch { }
        // OfflineLoginSkip 已移除：它会让游戏的登录状态机停在 Loading 永不完成
        L.LogInfo("ItchAccount loaded, key file = " + KeyPath);
    }

    public static void StartOAuth()
    {
        try
        {
            string cid = (OAuthClientId?.Value ?? "").Trim();
            if (cid.Length == 0)
            {
                L.LogError("[OAuth] client_id 未配置");
                return;
            }
            int port = OAuthPort?.Value ?? 39123;
            ItchOAuth.EnsureServer(port);
            string url = ItchOAuth.BuildUrl(cid, port);
            L.LogInfo("[OAuth] open " + url);
            Application.OpenURL(url);
        }
        catch (Exception e)
        {
            L.LogError("[OAuth] start failed: " + e);
        }
    }

    public static void SyncKeyFile()
    {
        try
        {
            string key = (KeyEntry?.Value ?? "").Trim();
            string write = (OfflineEntry != null && OfflineEntry.Value) ? "" : key;
            File.WriteAllText(KeyPath, write);
            L.LogInfo("itch_key.txt synced, len=" + write.Length + ", offline=" + (OfflineEntry?.Value ?? false));
        }
        catch (Exception e)
        {
            L.LogError("sync key failed: " + e);
        }
    }

    public static void SetKey(string key)
    {
        key = (key ?? "").Trim();
        KeyEntry.Value = key;
        if (key.Length > 0 && OfflineEntry.Value) OfflineEntry.Value = false;
        SyncKeyFile();
    }

    public static void ToggleOffline()
    {
        OfflineEntry.Value = !OfflineEntry.Value;
        SyncKeyFile();
    }

    public static bool HasKey => (KeyEntry?.Value ?? "").Trim().Length >= 16;

    public static string MaskedKey
    {
        get
        {
            string k = (KeyEntry?.Value ?? "").Trim();
            if (k.Length < 8) return "未设置";
            return k.Substring(0, 4) + "…" + k.Substring(k.Length - 4);
        }
    }

    public static void OpenItchKeyPage()
    {
        try
        {
            Application.OpenURL("https://itch.io/user/settings/api-keys");
        }
        catch (Exception e)
        {
            L.LogError("open url failed: " + e);
        }
    }

    public static void ImportFromClipboard()
    {
        try
        {
            string text = GUIUtility.systemCopyBuffer;
            L.LogInfo("clipboard len=" + (text?.Length ?? 0));
            if (string.IsNullOrWhiteSpace(text)) return;
            string best = "";
            foreach (var token in text.Split(new[] { ' ', '\n', '\r', '\t', '"', '\'' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = token.Trim();
                if (t.Length >= 16 && t.Length <= 128 && IsKeyLike(t) && t.Length > best.Length) best = t;
            }
            if (best.Length == 0) best = text.Trim();
            SetKey(best);
        }
        catch (Exception e)
        {
            L.LogError("clipboard failed: " + e);
        }
    }

    private static bool IsKeyLike(string s)
    {
        foreach (char c in s)
        {
            bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_' || c == '-';
            if (!ok) return false;
        }
        return true;
    }
}

public class OAuthPump : MonoBehaviour
{    public OAuthPump(IntPtr ptr) : base(ptr) { }

    private void Update()
    {
        try
        {
            string token = ItchOAuth.PendingToken;
            if (!string.IsNullOrEmpty(token))
            {
                ItchOAuth.PendingToken = null;
                Plugin.L.LogInfo("[OAuth] applying token");
                Plugin.SetKey(token);
            }
            string pending = EpicLogin.PendingExchangeCode;
            if (pending != null && _req == null)
            {
                EpicLogin.PendingExchangeCode = null;
                StartExchange(pending);
            }
            if (_req != null && _req.isDone)
            {
                var r = _req;
                _req = null;
                string text = r.downloadHandler != null ? r.downloadHandler.text : "";
                int status = (int)r.responseCode;
                string err = r.error ?? "";
                try { r.Dispose(); } catch { }
                if (!string.IsNullOrEmpty(err) && status == 0) EpicLogin.OnExchangeDone("{" + err + "}", 0);
                else EpicLogin.OnExchangeDone(text, status);
            }
        }
        catch { }
    }

    private static UnityEngine.Networking.UnityWebRequest _req;

    private static void StartExchange(string authCode)
    {
        string body = "grant_type=authorization_code"
                    + "&code=" + Uri.EscapeDataString(authCode)
                    + "&redirect_uri=" + Uri.EscapeDataString(EpicLogin.Redirect)
                    + "&client_id=" + Uri.EscapeDataString(EpicLogin.ClientId)
                    + "&code_verifier=" + Uri.EscapeDataString(EpicLogin.Verifier ?? "");
        byte[] raw = System.Text.Encoding.UTF8.GetBytes(body);
        var req = new UnityEngine.Networking.UnityWebRequest("https://api.epicgames.dev/epic/oauth/v2/token", "POST");
        req.uploadHandler = new UnityEngine.Networking.UploadHandlerRaw(raw);
        req.downloadHandler = new UnityEngine.Networking.DownloadHandlerBuffer();
        req.SetRequestHeader("Content-Type", "application/x-www-form-urlencoded");
        req.SetRequestHeader("Authorization", EpicLogin.BasicAuth);
        req.timeout = 30;
        req.SendWebRequest();
        _req = req;
        Plugin.L.LogInfo("[Epic] exchange request sent");
    }
}

public class MenuWatcher : MonoBehaviour
{
    private float _next;
    private bool _autoEpic;
    private bool _jwtLoaded;
    private bool _connectTried;
    private bool _refreshTried;
    private bool _auth2Tried;
    private bool _idsLogged;
    private bool _forceTried;
    private float _nextForce = 45f;

    public MenuWatcher(IntPtr ptr) : base(ptr) { }

    private void Update()
    {
        try
        {
            float t = Time.realtimeSinceStartup;
            if (!_jwtLoaded && t > 2f)
            {
                _jwtLoaded = true;
                EpicLogin.LoadJwtFromFile();
            }
            if (_jwtLoaded) { }
            if (!_connectTried && t > 5f && (File.Exists(Path.Combine(Paths.BepInExRootPath, "epic_connect.txt")) || File.Exists(Path.Combine(Paths.BepInExRootPath, "epic_prov.txt"))))
            {
                _connectTried = true;
                Plugin.L.LogInfo("[Epic] manual connect probe");
                if (File.Exists(Path.Combine(Paths.BepInExRootPath, "epic_types.txt"))) EpicLogin.StartSweep();
                else EpicLogin.TestConnect();
            }
            EpicLogin.TickSweep();
            EpicLogin.TickAuthSweep();
            EpicLogin.TickAuthSweep2();
            if (!_auth2Tried && t > 7f)
            {
                _auth2Tried = true;
                string p2 = Path.Combine(Paths.BepInExRootPath, "epic_auth3.txt");
                if (File.Exists(p2))
                {
                    string tk = File.ReadAllText(p2).Trim();
                    EpicLogin.LogSdkVersion();
                    Plugin.L.LogInfo("[EOS] ids " + NativeLogin.Ids());
                    Plugin.L.LogInfo("[Auth2] token from file len=" + tk.Length);
                    EpicLogin.StartAuthSweep2(tk);
                }
            }
            if (!_refreshTried && t > 6f)
            {
                string rp = Path.Combine(Paths.BepInExRootPath, "epic_refresh.txt");
                if (File.Exists(rp))
                {
                    _refreshTried = true;
                    string tok = File.ReadAllText(rp).Trim();
                    Plugin.L.LogInfo("[Epic] refresh login probe len=" + tok.Length);
                    EpicLogin.StartAuthSweep(tok);
                }
            }
            if (t < 3f || t < _next) return;
            _next = t + 1f;
            var arr = Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<OptionsMenuBehaviour>());
            if (arr != null)
            {
                for (int i = 0; i < arr.Length; i++)
                {
                    var item = arr[i];
                    if (item == null) continue;
                    var menu = item.TryCast<OptionsMenuBehaviour>();
                    if (menu != null) AccountTab.Install(menu);
                }
            }
            if (!_idsLogged && t > 25f) { _idsLogged = true; Plugin.L.LogInfo("[EOS] ids(late) " + NativeLogin.Ids()); }
            if (t > _nextForce)
            {
                _nextForce = t + 20f;
                string trig = Path.Combine(Paths.BepInExRootPath, "epic_connect.txt");
                if (File.Exists(trig))
                {
                    try { File.Delete(trig); } catch { }
                    Plugin.L.LogInfo("[Trigger] manual Connect");
                    EpicLogin.TestConnect();
                }
                string fin = Path.Combine(Paths.BepInExRootPath, "epic_finish.txt");
                if (File.Exists(fin))
                {
                    try { File.Delete(fin); } catch { }
                    Plugin.L.LogInfo("[Trigger] manual FinishFlow");
                    NativeLogin.FinishFlow();
                }
                NativeLogin.TryPatch();
                NativeLogin.Probe();
                NativeLogin.ForceLogin();
                if (!NativeLogin.ConnectOk && EpicLogin.HasToken) { Plugin.L.LogInfo("[Trigger] auto Connect（有已保存 token）"); EpicLogin.TestConnect(); }
                if (NativeLogin.ConnectOk && !NativeLogin.FinishCalled)
                {
                    NativeLogin.FinishCalled = true;
                    Plugin.L.LogInfo("[Trigger] auto FinishFlow");
                    NativeLogin.FinishFlow();
                }
            }
            AccountTab.Tick();
            WebLogin.Poll();
            if (!_autoEpic && t > 8f && File.Exists(Path.Combine(Paths.BepInExRootPath, "epic_auto.txt")))
            {
                _autoEpic = true;
                Plugin.L.LogInfo("[Epic] auto trigger");
                if (File.Exists(Path.Combine(Paths.BepInExRootPath, "epic_legacy.txt"))) EpicLogin.LegacyLogin();
                else EpicLogin.BeginWeb();
            }
            EpicLogin.Poll();
        }
        catch (Exception e)
        {
            Plugin.L.LogError("[Account] scan: " + e.Message);
        }
    }
}

[HarmonyPatch(typeof(OptionsMenuBehaviour), "OpenTabGroup")]
public static class TabGatePatch
{
    [HarmonyPostfix]
    public static void Postfix(OptionsMenuBehaviour __instance, int index)
    {
        AccountTab.Install(__instance);
        AccountTab.OnNativeTabOpened(__instance, index);
    }
}










