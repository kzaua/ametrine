using System;
using System.Runtime.InteropServices;
using Epic.OnlineServices;
using Epic.OnlineServices.Connect;

namespace ItchAccount;

/// 托管侧 EOS Connect 登录：替代旧版 neonau_* native 接口（新版游戏已剥离符号）。
/// 直接调 Bindings 原生 EOS_Connect_Login，手填 CredentialsInternal/LoginOptionsInternal 内存。
public static class ManagedConnect
{
    private static bool _pending;
    private static string _pendingToken = "";
    private static long _lastRetry;
    private static bool _waiting;
    private static long _loginStart;

    public static void Login(string idToken)
    {
        try
        {
            var eos = NativeLogin.Find();
            if (eos == null) { ScheduleRetry(idToken, "no EOSManager"); return; }
            var platform = eos.PlatformInterface;
            if (platform == null) { ScheduleRetry(idToken, "no platform"); return; }
            var connect = platform.GetConnectInterface();
            if (connect == null) { ScheduleRetry(idToken, "no connect"); return; }

            var handle = Il2CppInterop.Runtime.IL2CPP.Il2CppObjectBaseToPtr(connect);
            if (handle == IntPtr.Zero) { ScheduleRetry(idToken, "no handle"); return; }

            var tokenPtr = Marshal.StringToHGlobalAnsi(idToken);
            try
            {
                // CredentialsInternal: ApiVersion(4) + pad(4) + Token(8) + Type(4) + pad = 24
                var credsMem = Marshal.AllocHGlobal(24);
                Marshal.WriteInt32(credsMem, 1);                       // m_ApiVersion
                Marshal.WriteIntPtr(credsMem + 8, tokenPtr);           // m_Token
                Marshal.WriteInt32(credsMem + 16, (int)ExternalCredentialType.EpicIdToken); // m_Type

                var opts = new LoginOptionsInternal();
                opts.m_ApiVersion = 1;
                opts.m_Credentials = credsMem;
                opts.m_UserLoginInfo = IntPtr.Zero;

                _pending = false;
                _waiting = true;
                _loginStart = DateTime.UtcNow.Ticks;
                Plugin.L.LogInfo("[MC] Login EpicIdToken len=" + idToken.Length);
                Bindings.EOS_Connect_Login(handle, ref opts, IntPtr.Zero, default(OnLoginCallbackInternal));
            }
            finally { Marshal.FreeHGlobal(tokenPtr); }
        }
        catch (Exception e)
        {
            Plugin.L.LogError("[MC] login: " + e);
            ScheduleRetry(idToken, "exception");
        }
    }

    /// EOS 平台可能还没初始化完，挂起并延迟重试。
    private static void ScheduleRetry(string idToken, string why)
    {
        _pending = true;
        _pendingToken = idToken;
        _lastRetry = DateTime.UtcNow.Ticks;
        Plugin.L.LogInfo("[MC] 延迟重试（" + why + "）");
    }

    public static void RetryIfPending()
    {
        if (!_pending || _pendingToken.Length == 0) return;
        if (DateTime.UtcNow.Ticks - _lastRetry < TimeSpan.TicksPerSecond * 2) return;
        _lastRetry = DateTime.UtcNow.Ticks;
        Login(_pendingToken);
    }

    /// 每帧轮询登录结果（Login 无回调时用）。返回 true 表示已处理。
    public static void PollResult()
    {
        if (!_waiting || NativeLogin.ConnectOk) return;
        try
        {
            var eos = NativeLogin.Find();
            if (eos == null) return;
            var platform = eos.PlatformInterface;
            if (platform == null) return;
            var connect = platform.GetConnectInterface();
            if (connect == null) return;

            int count = connect.GetLoggedInUsersCount();
            if (count > 0)
            {
                string puid = "";
                var user = connect.GetLoggedInUserByIndex(0);
                if (user != null)
                {
                    try { puid = user.ToString(); } catch { }
                    if (!user.IsValid()) { Plugin.L.LogInfo("[MC] 用户无效，继续等"); return; }
                }
                _waiting = false;
                Plugin.L.LogInfo("[MC] 轮询到登录用户 count=" + count + " puid=" + puid);
                NativeLogin.ConnectOk = true;
                NativeLogin.ConnectUid = puid;
                NativeLogin.PuidString = puid;
                NativeLogin.FinishFlow();
                EpicLogin.Status = "游戏内登录成功";
            }
            else if (DateTime.UtcNow.Ticks - _loginStart > TimeSpan.TicksPerSecond * 30)
            {
                _waiting = false;
                Plugin.L.LogError("[MC] 登录超时（30 秒无用户）");
            }
        }
        catch (Exception e) { Plugin.L.LogError("[MC] poll: " + e); }
    }
}
