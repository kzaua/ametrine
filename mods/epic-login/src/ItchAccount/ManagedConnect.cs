using System;
using Epic.OnlineServices;
using Epic.OnlineServices.Connect;

namespace ItchAccount;

/// 托管侧 EOS Connect 登录：替代旧版 neonau_* native 接口（新版游戏已移除）。
public static class ManagedConnect
{
    private delegate void LoginCb(ref LoginCallbackInfo data);

    public static void Login(string idToken)
    {
        try
        {
            var eos = NativeLogin.Find();
            if (eos == null) { Plugin.L.LogError("[MC] no EOSManager"); return; }
            var platform = eos.PlatformInterface;
            if (platform == null) { Plugin.L.LogError("[MC] no platform"); return; }
            var connect = platform.GetConnectInterface();
            if (connect == null) { Plugin.L.LogError("[MC] no connect"); return; }

            var creds = new Credentials();
            creds.Token = idToken;
            creds.Type = ExternalCredentialType.EpicIdToken;

            var options = new LoginOptions();
            options.Credentials = new Il2CppSystem.Nullable<Credentials>(creds);

            LoginCb mono = OnLogin;
            var cb = Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<OnLoginCallback>(mono);
            Plugin.L.LogInfo("[MC] Login EpicIdToken len=" + idToken.Length);
            connect.Login(ref options, null, cb);
        }
        catch (Exception e) { Plugin.L.LogError("[MC] login: " + e); }
    }

    private static void OnLogin(ref LoginCallbackInfo data)
    {
        try
        {
            Plugin.L.LogInfo("[MC] result=" + data.ResultCode);
            if (data.ResultCode == Result.Success)
            {
                string puid = "";
                try { puid = data.LocalUserId == null ? "" : data.LocalUserId.ToString(); } catch { }
                Plugin.L.LogInfo("[MC] Connect OK puid=" + puid);
                NativeLogin.ConnectOk = true;
                NativeLogin.ConnectUid = puid;
                NativeLogin.PuidString = puid;
                NativeLogin.FinishFlow();
                EpicLogin.Status = "游戏内登录成功";
            }
            else
            {
                EpicLogin.Status = "Connect 失败 " + data.ResultCode;
                Plugin.L.LogError("[MC] failed: " + data.ResultCode);
            }
        }
        catch (Exception e) { Plugin.L.LogError("[MC] cb: " + e); }
    }
}
