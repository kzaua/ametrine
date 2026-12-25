using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace ItchAccount
{
    // 可选补丁：让 GPGS 登录立即失败，避免游戏在 0% 等 Play 服务请求无限挂起。
    // 只有 BepInEx 根目录存在 gpgs_skip.txt 时才装上，便于回滚。
    public static class GpgsSkip
    {
        public static void Install()
        {
            try
            {
                Type t = AccessTools.TypeByName("GooglePlayGames.PlayGamesPlatform");
                if (t == null) { Plugin.L.LogWarning("[GPGS] 找不到 PlayGamesPlatform"); return; }
                Harmony h = new Harmony("dev.bepx.itchaccount.gpgs");
                MethodInfo prefix = typeof(GpgsSkip).GetMethod(nameof(Prefix), BindingFlags.Static | BindingFlags.Public);
                int n = 0;
                foreach (MethodInfo m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(x => x.Name == "Authenticate"))
                {
                    try { h.Patch(m, new HarmonyMethod(prefix)); n++; }
                    catch (Exception e) { Plugin.L.LogWarning("[GPGS] patch " + m + ": " + e.Message); }
                }
                Plugin.L.LogInfo("[GPGS] 已接管 " + n + " 个 Authenticate 重载");
            }
            catch (Exception e) { Plugin.L.LogWarning("[GPGS] install: " + e.Message); }
        }

        public static bool Prefix(MethodBase __originalMethod, object[] __args)
        {
            string sig = string.Join(",", __args.Select(a => a == null ? "null" : a.GetType().Name));
            Plugin.L.LogInfo("[GPGS] 跳过 " + __originalMethod.Name + "(" + sig + ")");
            try
            {
                foreach (object a in __args)
                {
                    if (a == null) continue;
                    string tn = a.GetType().Name;
                    if (!tn.StartsWith("Action")) continue;
                    MethodInfo inv = a.GetType().GetMethod("Invoke");
                    if (inv == null) continue;
                    ParameterInfo[] ps = inv.GetParameters();
                    object[] cargs = new object[ps.Length];
                    for (int i = 0; i < ps.Length; i++)
                    {
                        Type pt = ps[i].ParameterType;
                        if (pt == typeof(bool)) cargs[i] = false;
                        else if (pt == typeof(string)) cargs[i] = "failed";
                        else if (pt.IsEnum) cargs[i] = Enum.ToObject(pt, 1);
                        else cargs[i] = null;
                    }
                    inv.Invoke(a, cargs);
                    Plugin.L.LogInfo("[GPGS] 已回调 " + tn);
                }
            }
            catch (Exception e) { Plugin.L.LogWarning("[GPGS] callback: " + e.Message); }
            return false;
        }
    }
}
