using System;
using System.IO;
using BepInEx;
using UnityEngine;

namespace ItchAccount;

// 游戏内 WebView 登录：View 操作全在 Java 侧（WebLogin.dex），C# 只用原始 JNI 加载 dex 并调用静态方法。
public static class WebLogin
{
    private static IntPtr _cls = IntPtr.Zero;
    private static IntPtr _activity = IntPtr.Zero;
    private static bool _active;
    private static float _nextPoll;
    private static float _deadline;

    public static bool Active => _active;

    private static string JStr(IntPtr s)
    {
        if (s == IntPtr.Zero) return "";
        try { return AndroidJNI.GetStringUTFChars(s) ?? ""; }
        catch { return ""; }
    }

    private static bool EnsureClass()
    {
        if (_cls != IntPtr.Zero) return true;
        try
        {
            if (_activity == IntPtr.Zero)
            {
                IntPtr up = AndroidJNI.FindClass("com/unity3d/player/UnityPlayer");
                IntPtr fid = AndroidJNI.GetStaticFieldID(up, "currentActivity", "Landroid/app/Activity;");
                IntPtr actLocal = AndroidJNI.GetStaticObjectField(up, fid);
                if (actLocal != IntPtr.Zero) _activity = AndroidJNI.NewGlobalRef(actLocal);
            }
            if (_activity == IntPtr.Zero)
            {
                Plugin.L.LogError("[Web] activity null");
                return false;
            }

            IntPtr actCls = AndroidJNI.GetObjectClass(_activity);
            IntPtr mCache = AndroidJNI.GetMethodID(actCls, "getCacheDir", "()Ljava/io/File;");
            IntPtr fileObj = AndroidJNI.CallObjectMethod(_activity, mCache, new jvalue[0]);
            IntPtr fileCls = AndroidJNI.GetObjectClass(fileObj);
            IntPtr mPath = AndroidJNI.GetMethodID(fileCls, "getAbsolutePath", "()Ljava/lang/String;");
            string cacheDir = JStr(AndroidJNI.CallObjectMethod(fileObj, mPath, new jvalue[0]));
            Plugin.L.LogInfo("[Web] cacheDir=" + cacheDir);

            string src = Path.Combine(Paths.PluginPath, "WebLogin.dex");
            string dst = Path.Combine(cacheDir, "wl.dex");
            if (!File.Exists(src))
            {
                Plugin.L.LogError("[Web] dex 缺失: " + src);
                return false;
            }
            File.Copy(src, dst, true);

            IntPtr mLoader = AndroidJNI.GetMethodID(actCls, "getClassLoader", "()Ljava/lang/ClassLoader;");
            IntPtr parent = AndroidJNI.CallObjectMethod(_activity, mLoader, new jvalue[0]);

            IntPtr dclCls = AndroidJNI.FindClass("dalvik/system/DexClassLoader");
            IntPtr ctor = AndroidJNI.GetMethodID(dclCls, "<init>",
                "(Ljava/lang/String;Ljava/lang/String;Ljava/lang/String;Ljava/lang/ClassLoader;)V");
            var ca = new jvalue[4];
            ca[0].l = AndroidJNI.NewStringUTF(dst);
            ca[1].l = AndroidJNI.NewStringUTF(cacheDir);
            ca[2].l = IntPtr.Zero;
            ca[3].l = parent;
            IntPtr loader = AndroidJNI.NewObject(dclCls, ctor, ca);

            IntPtr mLoad = AndroidJNI.GetMethodID(dclCls, "loadClass", "(Ljava/lang/String;)Ljava/lang/Class;");
            var la = new jvalue[1];
            la[0].l = AndroidJNI.NewStringUTF("dev.bepx.itchext.WebLoginHelper");
            IntPtr clsLocal = AndroidJNI.CallObjectMethod(loader, mLoad, la);
            if (clsLocal == IntPtr.Zero)
            {
                Plugin.L.LogError("[Web] loadClass returned null");
                return false;
            }
            _cls = AndroidJNI.NewGlobalRef(clsLocal);
            Plugin.L.LogInfo("[Web] helper class loaded");
            return true;
        }
        catch (Exception e)
        {
            Plugin.L.LogError("[Web] load dex: " + e);
            return false;
        }
    }

    public static void Show()
    {
        string cid = (Plugin.OAuthClientId?.Value ?? "").Trim();
        if (cid.Length == 0)
        {
            Plugin.L.LogError("[Web] client_id 未配置");
            return;
        }
        int port = Plugin.OAuthPort?.Value ?? 39123;
        ShowUrl(ItchOAuth.BuildUrl(cid, port));
    }

    public static void ShowUrl(string url)
    {
        if (_active)
        {
            Plugin.L.LogInfo("[Web] already open");
            return;
        }
        try
        {
            if (!EnsureClass()) return;

            Plugin.L.LogInfo("[Web] open " + url);

            IntPtr mid = AndroidJNI.GetStaticMethodID(_cls, "show", "(Landroid/app/Activity;Ljava/lang/String;)V");
            if (mid == IntPtr.Zero) { Plugin.L.LogError("[Web] show method not found"); return; }
            var args = new jvalue[2];
            args[0].l = _activity;
            args[1].l = AndroidJNI.NewStringUTF(url);
            AndroidJNI.CallStaticVoidMethod(_cls, mid, args);

            _active = true;
            _deadline = Time.realtimeSinceStartup + 300f;
            Plugin.L.LogInfo("[Web] show called");
        }
        catch (Exception e)
        {
            Plugin.L.LogError("[Web] show: " + e);
        }
    }

    public static void Poll()
    {
        if (!_active || _cls == IntPtr.Zero) return;
        float t = Time.realtimeSinceStartup;
        if (t > _deadline)
        {
            Plugin.L.LogInfo("[Web] timeout");
            Close();
            return;
        }
        if (t < _nextPoll) return;
        _nextPoll = t + 1.5f;

        try
        {
            string url = CallString("pollUrl");
            if (!string.IsNullOrEmpty(url))
                Plugin.L.LogInfo("[Web] url=" + (url.Length > 150 ? url.Substring(0, 150) : url));

            string err = CallString("pollError");
            if (!string.IsNullOrEmpty(err))
            {
                Plugin.L.LogError("[Web] error=" + err);
                Close();
                return;
            }

            string token = CallString("pollToken");
            if (!string.IsNullOrEmpty(token) && token.Length >= 16)
            {
                Plugin.L.LogInfo("[Web] token captured, len=" + token.Length);
                Plugin.SetKey(token);
                Close();
            }
        }
        catch (Exception e)
        {
            Plugin.L.LogError("[Web] poll: " + e.Message);
        }
    }

    public static string EpicCode
    {
        get { try { return CallString("pollCode"); } catch { return ""; } }
    }

    public static void StartJavaExchange(string code, string verifier, string clientId, string secret)
    {
        try
        {
            if (!EnsureClass()) { Plugin.L.LogError("[Web] no class for exchange"); return; }
            IntPtr mid = AndroidJNI.GetStaticMethodID(_cls, "exchange",
                "(Ljava/lang/String;Ljava/lang/String;Ljava/lang/String;Ljava/lang/String;)V");
            if (mid == IntPtr.Zero) { Plugin.L.LogError("[Web] exchange method missing"); return; }
            var a = new jvalue[4];
            a[0].l = AndroidJNI.NewStringUTF(code ?? "");
            a[1].l = AndroidJNI.NewStringUTF(verifier ?? "");
            a[2].l = AndroidJNI.NewStringUTF(clientId ?? "");
            a[3].l = AndroidJNI.NewStringUTF(secret ?? "");
            AndroidJNI.CallStaticVoidMethod(_cls, mid, a);
            Plugin.L.LogInfo("[Web] java exchange started");
        }
        catch (Exception e) { Plugin.L.LogError("[Web] exchange: " + e.Message); }
    }

    public static void Close()    {
        if (!_active) return;
        _active = false;
        try
        {
            if (_cls != IntPtr.Zero)
            {
                IntPtr mid = AndroidJNI.GetStaticMethodID(_cls, "close", "()V");
                if (mid != IntPtr.Zero) AndroidJNI.CallStaticVoidMethod(_cls, mid, new jvalue[0]);
            }
            Plugin.L.LogInfo("[Web] closed");
        }
        catch (Exception e)
        {
            Plugin.L.LogError("[Web] close: " + e.Message);
        }
    }

    private static string CallString(string name)
    {
        IntPtr mid = AndroidJNI.GetStaticMethodID(_cls, name, "()Ljava/lang/String;");
        if (mid == IntPtr.Zero) return "";
        IntPtr s = AndroidJNI.CallStaticObjectMethod(_cls, mid, new jvalue[0]);
        string r = JStr(s);
        if (s != IntPtr.Zero) AndroidJNI.DeleteLocalRef(s);
        return r;
    }
}

