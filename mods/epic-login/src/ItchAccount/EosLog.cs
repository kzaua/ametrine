using System;
using System.Runtime.InteropServices;

namespace ItchAccount;

/// 把 EOS SDK 内部日志接到 BepInEx 日志里，便于定位 EOS_Connect_Login 的真实失败原因
public static class EosLog
{
    [StructLayout(LayoutKind.Sequential)]
    private struct LogMessage
    {
        public IntPtr Category;
        public IntPtr Message;
        public int Level;
    }

    private static LogCbFn _keepAlive;
    private static bool _inited;

    public static void Init()
    {
        if (_inited) return;
        _inited = true;
        try
        {
            IntPtr h = IntPtr.Zero;
            foreach (var name in new[] { "libEOSSDK.so", "EOSSDK" })
            {
                try { h = NativeLibrary.Load(name); } catch { h = IntPtr.Zero; }
                if (h != IntPtr.Zero) break;
            }
            if (h == IntPtr.Zero)
            {
                Plugin.L.LogWarning("[EOS] libEOSSDK.so 加载不到，日志钩子跳过");
                return;
            }

            IntPtr pLevel, pCb;
            if (!NativeLibrary.TryGetExport(h, "EOS_Logging_SetLogLevel", out pLevel) ||
                !NativeLibrary.TryGetExport(h, "EOS_Logging_SetCallback", out pCb))
            {
                Plugin.L.LogWarning("[EOS] 找不到 Logging 导出符号");
                return;
            }

            _keepAlive = new LogCbFn(OnMessage);
            var cbPtr = Marshal.GetFunctionPointerForDelegate(_keepAlive);
            var setLevel = Marshal.GetDelegateForFunctionPointer<SetLevelFn>(pLevel);
            var setCb = Marshal.GetDelegateForFunctionPointer<SetCbFn>(pCb);
            for (int cat = 0; cat <= 30; cat++) { try { setLevel(cat, 500); } catch { } } // 逐类开 Verbose
            setCb(cbPtr);
            Plugin.L.LogInfo("[EOS] verbose 日志已接管");
        }
        catch (Exception e)
        {
            Plugin.L.LogError("[EOS] 钩子失败: " + e.Message);
        }
    }

    private static void OnMessage(IntPtr msg)
    {
        if (msg == IntPtr.Zero) return;
        try
        {
            var m = Marshal.PtrToStructure<LogMessage>(msg);
            string cat = m.Category == IntPtr.Zero ? "?" : Marshal.PtrToStringAnsi(m.Category);
            string text = m.Message == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(m.Message);
            Plugin.L.LogInfo("[EOS:" + cat + "] " + text);
        }
        catch { }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void LogCbFn(IntPtr msg);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SetCbFn(IntPtr cb);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SetLevelFn(int category, int level);
}


