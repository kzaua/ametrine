using System;
using System.Collections;
using System.IO;
using BepInEx;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using UnityEngine;
using UnityEngine.Networking;

namespace ItchAccount;

// 在游戏进程内测 itch.io 连通性（只有游戏进程走加速器）
public class NetProbe : MonoBehaviour
{
    public NetProbe(IntPtr ptr) : base(ptr) { }

    private void Start()
    {
        try { StartCoroutine(Probe().WrapToIl2Cpp()); }
        catch (Exception e) { Plugin.L.LogError("[Net] start: " + e.Message); }
    }

    private IEnumerator Probe()
    {
        yield return null;
        yield return Hit("https://www.baidu.com/", null);
        yield return Hit("https://api.epicgames.dev/", null);
        yield return Hit("https://itch.io/", null);
        yield return Hit("https://api.itch.io/", null);
        yield return Hit("https://itch.io/login", "itch_login.html");
        yield return Hit("https://itch.io/user/settings/api-keys", "itch_keys.html");
    }

    private IEnumerator Hit(string url, string dump)
    {
        UnityWebRequest req = null;
        try
        {
            req = UnityWebRequest.Get(url);
            req.timeout = 15;
            req.SetRequestHeader("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
        }
        catch (Exception e)
        {
            Plugin.L.LogError("[Net] " + url + " setup: " + e.Message);
            yield break;
        }

        yield return req.SendWebRequest();

        try
        {
            string body = null;
            int len = 0;
            if (req.downloadHandler != null)
            {
                body = req.downloadHandler.text;
                len = body == null ? 0 : body.Length;
            }
            Plugin.L.LogInfo("[Net] " + url + " code=" + req.responseCode + " err=" + (req.error ?? "-") + " len=" + len + " final=" + req.url);

            var h = req.GetResponseHeaders();
            if (h != null)
            {
                foreach (var kv in h) Plugin.L.LogInfo("[Net]   hdr " + kv.Key + ": " + kv.Value);
            }

            if (dump != null && body != null && body.Length > 0)
            {
                File.WriteAllText(Path.Combine(Paths.BepInExRootPath, dump), body);
                Plugin.L.LogInfo("[Net] dumped " + dump + " (" + body.Length + ")");
            }
        }
        catch (Exception e)
        {
            Plugin.L.LogError("[Net] " + url + " read: " + e.Message);
        }

        try { req.Dispose(); } catch { }
    }
}
