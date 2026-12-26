using System;
using System.IO;
using System.Runtime.InteropServices;
using BepInEx.Logging;

namespace ItchAccount;

// Epic 登录（游戏内 WebView 版）：
// 1) WebView 打开 www.epicgames.com/id/authorize（client_id=游戏 EOS client）
// 2) Java 侧拦 eos.<clientid>://auth/?code=... 回调，把 code 交回来
// 3) EOS_Auth_Login(ExchangeCode) 换会话 -> CopyIdToken -> libmain.so 的 g_epic_jwt
public static class EpicLogin
{
    public const string ClientId = "xyza7891qtrmoYLr86we6DlfCA1RRsp8";
    public const string Redirect = "eos.xyza7891qtrmoYLr86we6DlfCA1RRsp8://epic/auth";
    // 客户端密钥不进源码/仓库：运行时从 BepInEx 根目录的 epic_secret.txt 读，
    // 次选环境变量 EPIC_CLIENT_SECRET。缺失时登录会明确报错而不是静默失败。
    private static string _clientSecret;
    public static string ClientSecret
    {
        get
        {
            if (_clientSecret != null) return _clientSecret;
            _clientSecret = "";
            try
            {
                string p = Path.Combine(BepInEx.Paths.BepInExRootPath, "epic_secret.txt");
                if (File.Exists(p)) _clientSecret = File.ReadAllText(p).Trim();
            }
            catch { }
            if (_clientSecret.Length == 0)
            {
                try { _clientSecret = (Environment.GetEnvironmentVariable("EPIC_CLIENT_SECRET") ?? "").Trim(); } catch { }
            }
            if (_clientSecret.Length == 0) L.LogWarning("[Epic] 缺少 epic_secret.txt（BepInEx 根目录），换票会失败");
            else L.LogInfo("[Epic] client secret loaded len=" + _clientSecret.Length);
            return _clientSecret;
        }
    }
    private static string _verifier = "";

    private static string B64Url(byte[] b)
    {
        return Convert.ToBase64String(b).Replace("+", "-").Replace("/", "_").Replace("=", "");
    }

    private static string NewVerifier()
    {
        return B64Url(ManagedSha.RandomBytes(48));
    }

    private static string Challenge(string verifier)
    {
        return B64Url(ManagedSha.Sha256(System.Text.Encoding.ASCII.GetBytes(verifier)));
    }

    [DllImport("libmain.so", EntryPoint = "neonau_eos_platform")]
    private static extern IntPtr NativePlatform();

    [DllImport("libmain.so", EntryPoint = "neonau_set_epic_jwt")]
    private static extern void NativeSetJwt(string jwt);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetInterfaceFn(IntPtr platform);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int AuthLoginFn(IntPtr auth, IntPtr options, IntPtr clientData, IntPtr callback);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CopyIdTokenFn(IntPtr auth, IntPtr options, out IntPtr token);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void AuthLoginCb(IntPtr info);

    private static GetInterfaceFn _getAuth;
    private static AuthLoginFn _authLogin;
    private static CopyIdTokenFn _copyIdToken;
    private static AuthLoginCb _callback;
    private static bool _nativeReady;
    private static bool _exchanging;
    private static IntPtr _auth;

    public static string Status = "未开始";
    public static bool HasToken { get; private set; }
    public static bool WebOpen { get; private set; }

    private static ManualLogSource L => Plugin.L;

    private static bool EnsureNative()
    {
        if (_nativeReady) return true;
        try
        {
            IntPtr h = IntPtr.Zero;
            foreach (var n in new[] { "libEOSSDK.so", "EOSSDK" })
            {
                try { h = NativeLibrary.Load(n); } catch { h = IntPtr.Zero; }
                if (h != IntPtr.Zero) break;
            }
            if (h == IntPtr.Zero) { L.LogWarning("[Epic] libEOSSDK 加载失败"); return false; }

            IntPtr pGet, pLogin, pCopy;
            if (!NativeLibrary.TryGetExport(h, "EOS_Platform_GetAuthInterface", out pGet) ||
                !NativeLibrary.TryGetExport(h, "EOS_Auth_Login", out pLogin) ||
                !NativeLibrary.TryGetExport(h, "EOS_Auth_CopyIdToken", out pCopy))
            { L.LogWarning("[Epic] 缺 EOS Auth 导出"); return false; }

            _getAuth = Marshal.GetDelegateForFunctionPointer<GetInterfaceFn>(pGet);
            _authLogin = Marshal.GetDelegateForFunctionPointer<AuthLoginFn>(pLogin);
            _copyIdToken = Marshal.GetDelegateForFunctionPointer<CopyIdTokenFn>(pCopy);
            _callback = new AuthLoginCb(OnAuthLogin);

            IntPtr platform = NativePlatform();
            if (platform == IntPtr.Zero) return false;
            _auth = _getAuth(platform);
            if (_auth == IntPtr.Zero) return false;
            _nativeReady = true;
            L.LogInfo("[Epic] auth=" + _auth.ToString("X"));
            return true;
        }
        catch (Exception e) { L.LogError("[Epic] native 初始化: " + e.Message); return false; }
    }

    // ===== 回滚版：老参数（48 字节 creds / 24 字节 opts），DeviceCode -> AccountPortal =====
    public static void LegacyLogin()
    {
        if (!EnsureNative()) { Status = "等 EOS 平台"; return; }
        try
        {
            IntPtr idStr = Marshal.StringToHGlobalAnsi("");
            IntPtr empty = Marshal.StringToHGlobalAnsi("");

            IntPtr creds = Marshal.AllocHGlobal(48);
            for (int i = 0; i < 48; i++) Marshal.WriteByte(creds, i, 0);
            Marshal.WriteInt32(creds, 0, 4);
            Marshal.WriteIntPtr(creds, 8, idStr);
            Marshal.WriteIntPtr(creds, 16, empty);
            Marshal.WriteInt32(creds, 24, 3);   // DeviceCode

            IntPtr opts = Marshal.AllocHGlobal(24);
            for (int i = 0; i < 24; i++) Marshal.WriteByte(opts, i, 0);
            Marshal.WriteInt32(opts, 0, 3);
            Marshal.WriteIntPtr(opts, 8, creds);
            Marshal.WriteInt32(opts, 16, 1);

            var cbPtr = Marshal.GetFunctionPointerForDelegate(_callback);
            int r = _authLogin(_auth, opts, IntPtr.Zero, cbPtr);
            L.LogInfo("[Epic] legacy DeviceCode -> " + r);

            Marshal.WriteInt32(creds, 24, 6);   // AccountPortal
            int r2 = _authLogin(_auth, opts, IntPtr.Zero, cbPtr);
            L.LogInfo("[Epic] legacy AccountPortal -> " + r2);
            Status = "legacy " + r + "/" + r2;

            Marshal.FreeHGlobal(creds);
            Marshal.FreeHGlobal(opts);
            Marshal.FreeHGlobal(idStr);
            Marshal.FreeHGlobal(empty);
        }
        catch (Exception e) { L.LogError("[Epic] legacy: " + e.Message); }
    }
    public static string BuildUrl()
    {
        if (_verifier.Length == 0) _verifier = NewVerifier();
        return "https://epicgames.com/id/authorize?client_id=" + ClientId
             + "&response_type=code&scope=basic_profile%20offline_access%20openid"
             + "&redirect_uri=" + Uri.EscapeDataString(Redirect)
             + "&display=popup&prompt=login"
             + (File.Exists(Path.Combine(BepInEx.Paths.BepInExRootPath, "epic_nopkce.txt"))
                ? ""
                : "&code_challenge=" + Challenge(_verifier) + "&code_challenge_method=S256");
    }

    // 用户在账户页点「用 Epic 账号登录」
    public static void BeginWeb()
    {
        if (HasToken) { Status = "已登录"; return; }
        if (WebOpen) { L.LogInfo("[Epic] web already open"); return; }
        string overridePath = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "epic_url.txt");
        string url = System.IO.File.Exists(overridePath) ? System.IO.File.ReadAllText(overridePath).Trim() : BuildUrl();
        if (url.Length < 20) url = BuildUrl();
        L.LogInfo("[Epic] open webview " + url);
        Status = "等待 Epic 授权";
        WebLogin.ShowUrl(url);
        WebOpen = true;
    }

    // 每帧轮询：WebView 拿到 code 就换票
    public static void SubmitToEos(string code)
    {
        if (HasToken || code.Length < 8) return;
        if (!EnsureNative()) { Status = "等 EOS 平台"; return; }
        try
        {
            IntPtr idStr = Marshal.StringToHGlobalAnsi(code);
            IntPtr empty = Marshal.StringToHGlobalAnsi("");
            IntPtr creds = Marshal.AllocHGlobal(48);
            for (int i = 0; i < 48; i++) Marshal.WriteByte(creds, i, 0);
            Marshal.WriteInt32(creds, 0, 4);
            Marshal.WriteIntPtr(creds, 8, idStr);
            Marshal.WriteIntPtr(creds, 16, empty);
            Marshal.WriteInt32(creds, 24, 1);   // ExchangeCode
            IntPtr opts = Marshal.AllocHGlobal(24);
            for (int i = 0; i < 24; i++) Marshal.WriteByte(opts, i, 0);
            Marshal.WriteInt32(opts, 0, 3);
            Marshal.WriteIntPtr(opts, 8, creds);
            Marshal.WriteInt32(opts, 16, 1);
            var cbPtr = Marshal.GetFunctionPointerForDelegate(_callback);
            int r = _authLogin(_auth, opts, IntPtr.Zero, cbPtr);
            L.LogInfo("[Epic] EOS ExchangeCode -> " + r);
            Status = "EOS 换票返回 " + r;
            Marshal.FreeHGlobal(creds);
            Marshal.FreeHGlobal(opts);
            Marshal.FreeHGlobal(idStr);
            Marshal.FreeHGlobal(empty);
        }
        catch (Exception ex) { L.LogError("[Epic] submit: " + ex.Message); }
    }

    private static long _nextCodeCheck;

    private static string ReadCodeFile()
    {
        try
        {
            string p = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "..", "epic_code.txt");
            if (!System.IO.File.Exists(p)) return null;
            string v = System.IO.File.ReadAllText(p).Trim();
            return v.Length >= 16 ? v : null;
        }
        catch { return null; }
    }

    public static void Poll()
    {
        ManagedConnect.RetryIfPending();
        ManagedConnect.PollResult();
        string helperCode = ItchOAuth.EpicPendingCode;
        if (!string.IsNullOrEmpty(helperCode))
        {
            ItchOAuth.EpicPendingCode = null;
            SubmitToEos(helperCode);
        }
        if (_awaitJavaToken)
        {
            string tj = ReadTokenFile();
            if (tj == null)
            {
                if (DateTime.UtcNow.Ticks - _javaTokenStart > TimeSpan.TicksPerSecond * 25) { _awaitJavaToken = false; Status = "换票超时"; }
                return;
            }
            _awaitJavaToken = false;
            int bar = tj.IndexOf('|');
            int st = 0;
            int.TryParse(tj.Substring(0, bar), out st);
            OnExchangeDone(tj.Substring(bar + 1), st);
            return;
        }
        if (HasToken && NativeLogin.ConnectOk) return;
        // 优先读启动器写好的 token 文件（绕过 code 换票，避免被 DeleteTokenFile 删除）
        string preTok = ReadTokenFile();
        if (!string.IsNullOrEmpty(preTok))
        {
            int pbar = preTok.IndexOf('|');
            if (pbar > 0)
            {
                int pst = 0;
                int.TryParse(preTok.Substring(0, pbar), out pst);
                L.LogInfo("[Epic] 读取启动器写入的 token 文件");
                DeleteTokenFile();
                OnExchangeDone(preTok.Substring(pbar + 1), pst);
                return;
            }
        }
        long now = DateTime.UtcNow.Ticks;
        if (now < _nextCodeCheck) return;
        _nextCodeCheck = now + TimeSpan.TicksPerMillisecond * 300;
        string code = ReadCodeFile();
        if (string.IsNullOrEmpty(code)) code = WebLogin.EpicCode;
        if (string.IsNullOrEmpty(code)) return;

        WebOpen = false;
        WebLogin.Close();
        L.LogInfo("[Epic] code captured len=" + code.Length);
        Status = "已拿到 code，正在换票";
        Exchange(code);
    }

    public static string Verifier { get { return _verifier; } }
    public static string BasicAuth
    {
        get { return "Basic " + Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes(ClientId + ":" + ClientSecret)); }
    }
    public static string PendingExchangeCode;

    private static IntPtr _eosHandle;
    private delegate int PuToStrFn(IntPtr puid, IntPtr buf, IntPtr inoutLen);
    private delegate int ConnectLoginFn(IntPtr handle, IntPtr options, IntPtr clientData, IntPtr callback);

    public static string PuToString(IntPtr puid)
    {
        try
        {
            if (_eosHandle == IntPtr.Zero) { try { _eosHandle = NativeLibrary.Load("libEOSSDK.so"); } catch { } }
            IntPtr fn;
            if (!NativeLibrary.TryGetExport(_eosHandle, "EOS_ProductUserId_ToString", out fn)) return "";
            var f = Marshal.GetDelegateForFunctionPointer<PuToStrFn>(fn);
            IntPtr buf = Marshal.AllocHGlobal(128);
            IntPtr len = Marshal.AllocHGlobal(4);
            Marshal.WriteInt32(len, 128);
            int rc = f(puid, buf, len);
            string s = rc == 0 ? (Marshal.PtrToStringAnsi(buf) ?? "") : "";
            Marshal.FreeHGlobal(buf); Marshal.FreeHGlobal(len);
            return s;
        }
        catch { return ""; }
    }
    private delegate void ConnectCb(IntPtr info);
    private static ConnectCb _connectCb;
    private static string _jwt = "";

    public static void PushJwtToNative()
    {
        if (_jwt.Length < 20) return;
        try { NativeSetJwt(_jwt); L.LogInfo("[Epic] JWT 已提前注入 native（供游戏自身登录使用）"); }
        catch (Exception e) { L.LogError("[Epic] push jwt: " + e.Message); }
    }

    private static IntPtr _connectHandle;
    private static IntPtr ConnectHandle()
    {
        if (_connectHandle != IntPtr.Zero) return _connectHandle;
        try
        {
            if (_eosHandle == IntPtr.Zero) { try { _eosHandle = NativeLibrary.Load("libEOSSDK.so"); } catch { } }
            IntPtr fn;
            if (NativeLibrary.TryGetExport(_eosHandle, "EOS_Platform_GetConnectInterface", out fn))
            {
                var get = Marshal.GetDelegateForFunctionPointer<GetInterfaceFn>(fn);
                _connectHandle = get(NativePlatform());
                L.LogInfo("[Epic] connect handle=" + _connectHandle.ToString("X"));
            }
            else L.LogError("[Epic] no GetConnectInterface");
        }
        catch (Exception e) { L.LogError("[Epic] connect handle: " + e.Message); }
        return _connectHandle;
    }

    private static bool _earlyTried;    public static void TryEarlyConnect()
    {
        if (_earlyTried) return;
        if (_jwt.Length < 20) return;
        IntPtr pf;
        try { pf = NativePlatform(); } catch { return; }
        if (pf == IntPtr.Zero) return;
        _earlyTried = true;
        L.LogInfo("[Epic] early connect attempt");
        TestConnect();
    }

    public static void LoadJwtFromFile()
    {
        try
        {
            string p = Path.Combine(BepInEx.Paths.BepInExRootPath, "epic_jwt.txt");
            if (!File.Exists(p)) { L.LogInfo("[Epic] 无已保存 JWT"); return; }
            string j = File.ReadAllText(p).Trim();
            if (j.Length > 20) { _jwt = j; NativeLogin.JwtString = j; HasToken = true; L.LogInfo("[Epic] 载入已保存 JWT len=" + j.Length); }
        }
        catch (Exception e) { L.LogError("[Epic] 读 JWT: " + e.Message); }
    }

    private static void OnConnectLogin(IntPtr info)
    {
        try
        {
            if (info == IntPtr.Zero) { L.LogWarning("[Epic] connect cb null"); return; }
            int rc = Marshal.ReadInt32(info, 0);
            int cdata = (int)Marshal.ReadIntPtr(info, 8).ToInt64();
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < 48; i += 4) sb.Append(Marshal.ReadInt32(info, i).ToString("X8") + " ");
            L.LogInfo("[Epic] raw cb " + sb.ToString());
            try { File.AppendAllText(Path.Combine(BepInEx.Paths.BepInExRootPath, "epic_sweep.txt"), cdata + "=" + rc + "\n"); } catch { }
            IntPtr uid = Marshal.ReadIntPtr(info, 16);
            IntPtr cont = Marshal.ReadIntPtr(info, 24);
            L.LogInfo("[Epic] connect cb rc=" + rc + " type=" + cdata + " uid=" + uid.ToString("X") + " cont=" + cont.ToString("X"));
            Status = "Connect rc=" + rc;
            if (rc == 7000)
            {
                // 7000 = ExternalTokenValidationFailed：多半是 epic_type.txt 里存了错误的 credential type
                try { File.Delete(Path.Combine(BepInEx.Paths.BepInExRootPath, "epic_type.txt")); } catch { }
                Status = "登录失败(7000)：令牌校验没过，已重置类型，请重进账户页";
            }
            if (rc == 0 && uid != IntPtr.Zero)
            {
                string pstr = PuToString(uid);
                L.LogInfo("[Epic] EOS 登录成功 type=" + cdata + " PUID=" + pstr);
                NativeLogin.ConnectOk = true;
                NativeLogin.ConnectUid = uid.ToString("X");
                if (pstr.Length > 0) NativeLogin.PuidString = pstr;
                try { File.WriteAllText(Path.Combine(BepInEx.Paths.BepInExRootPath, "epic_ok.txt"), cdata + "|" + pstr); } catch { }
            }
            if (rc == 3 && cont != IntPtr.Zero && !Sweeping) CreateUser(cont);
        }
        catch (Exception e) { L.LogError("[Epic] connect cb: " + e.Message); }
    }

    private delegate void CreateUserCb(IntPtr info);
    private static CreateUserCb _createCb;
    private static IntPtr _lastContinuance;

    public static void CreateUser(IntPtr cont)
    {
        try
        {
            _lastContinuance = cont;
            IntPtr fn;
            if (!NativeLibrary.TryGetExport(_eosHandle, "EOS_Connect_CreateUser", out fn))
            { L.LogError("[Epic] no EOS_Connect_CreateUser"); return; }
            var create = Marshal.GetDelegateForFunctionPointer<ConnectLoginFn>(fn);
            if (_createCb == null) _createCb = new CreateUserCb(OnCreateUser);

            IntPtr opts = Marshal.AllocHGlobal(16);
            for (int i = 0; i < 16; i++) Marshal.WriteByte(opts, i, 0);
            Marshal.WriteInt32(opts, 0, 1);
            Marshal.WriteIntPtr(opts, 8, cont);

            L.LogInfo("[Epic] EOS_Connect_CreateUser ...");
            int r = create(ConnectHandle(), opts, IntPtr.Zero, Marshal.GetFunctionPointerForDelegate(_createCb));
            L.LogInfo("[Epic] EOS_Connect_CreateUser -> " + r);
            Marshal.FreeHGlobal(opts);
        }
        catch (Exception e) { L.LogError("[Epic] createuser: " + e.Message); }
    }

    private static void OnCreateUser(IntPtr info)
    {
        try
        {
            if (info == IntPtr.Zero) return;
            int rc = Marshal.ReadInt32(info, 0);
            IntPtr uid = Marshal.ReadIntPtr(info, 16);
            L.LogInfo("[Epic] createuser cb rc=" + rc + " uid=" + uid.ToString("X"));
            Status = "CreateUser rc=" + rc;
            if (rc == 0) { L.LogInfo("[Epic] EOS 账号已建立，重试 Connect 验证"); try { TestConnect(16); } catch { } }
        }
        catch (Exception e) { L.LogError("[Epic] createuser cb: " + e.Message); }
    }

    public static void TestConnect() { TestConnect(-1); }

    public static bool Sweeping;
    private static int[] _sweepTypes;
    private static int _sweepIdx;
    private static float _sweepNext;

    public static void StartSweep()
    {
        string p = Path.Combine(BepInEx.Paths.BepInExRootPath, "epic_types.txt");
        string s = File.Exists(p) ? File.ReadAllText(p).Trim() : "19,18,20,21,14,16,17,15";
        var list = new System.Collections.Generic.List<int>();
        foreach (var x in s.Split(',')) { int v; if (int.TryParse(x.Trim(), out v)) list.Add(v); }
        _sweepTypes = list.ToArray();
        _sweepIdx = 0;
        Sweeping = true;
        _sweepNext = 0;
        L.LogInfo("[Epic] sweep start, types=" + s);
    }

    public static void TickSweep()
    {
        if (!Sweeping) return;
        if (UnityEngine.Time.realtimeSinceStartup < _sweepNext) return;
        if (_sweepIdx >= _sweepTypes.Length) { Sweeping = false; L.LogInfo("[Epic] sweep done"); return; }
        int ty = _sweepTypes[_sweepIdx++];
        _sweepNext = UnityEngine.Time.realtimeSinceStartup + 2.5f;
        try { File.WriteAllText(Path.Combine(BepInEx.Paths.BepInExRootPath, "epic_type.txt"), ty.ToString()); } catch { }
        L.LogInfo("[Epic] sweep try type=" + ty);
        TestConnect(ty);
    }

    public static void TestConnect(int forceType)
    {
        try
        {
            if (_jwt.Length < 20) { L.LogWarning("[Epic] no jwt"); return; }
            if (!EnsureNative()) return;
            if (_eosHandle == IntPtr.Zero)
            {
                try { _eosHandle = NativeLibrary.Load("libEOSSDK.so"); } catch { }
                if (_eosHandle == IntPtr.Zero) { L.LogWarning("[Epic] connect: no EOS handle"); return; }
            }
            IntPtr fn;
            if (!NativeLibrary.TryGetExport(_eosHandle, "EOS_Connect_Login", out fn)) { L.LogWarning("[Epic] no Connect_Login"); return; }
            var login = Marshal.GetDelegateForFunctionPointer<ConnectLoginFn>(fn);
            if (_connectCb == null) _connectCb = new ConnectCb(OnConnectLogin);

            IntPtr token = Marshal.StringToHGlobalAnsi(_jwt);
            IntPtr emptyId = Marshal.StringToHGlobalAnsi("");
            int credType = 16; // EOS_ECT_EPIC_ID_TOKEN（14 是 ITCHIO_NONCE，别用）
            string tp = Path.Combine(BepInEx.Paths.BepInExRootPath, "epic_type.txt");
            try
            {
                if (File.Exists(tp))
                {
                    int v;
                    if (int.TryParse(File.ReadAllText(tp).Trim(), out v))
                    {
                        if (v == 16 || v == 17) credType = v;
                        else L.LogWarning("[Epic] 忽略 epic_type.txt 里的无效类型 " + v + "，改用 16");
                    }
                }
            }
            catch { }
            if (forceType >= 0) credType = forceType;

            IntPtr creds = Marshal.AllocHGlobal(24);
            for (int i = 0; i < 24; i++) Marshal.WriteByte(creds, i, 0);
            Marshal.WriteInt32(creds, 0, 1);
            Marshal.WriteIntPtr(creds, 8, token);
            Marshal.WriteInt32(creds, 16, credType);

            IntPtr opts = Marshal.AllocHGlobal(24);
            for (int i = 0; i < 24; i++) Marshal.WriteByte(opts, i, 0);
            Marshal.WriteInt32(opts, 0, 1);
            Marshal.WriteIntPtr(opts, 8, creds);
            IntPtr uli = IntPtr.Zero;
            try
            {
                string dnFile = Path.Combine(BepInEx.Paths.BepInExRootPath, "epic_dn.txt");
                if (File.Exists(dnFile))
                {
                    string dn = File.ReadAllText(dnFile).Trim();
                    if (dn.Length > 0 && dn.Length < 64)
                    {
                        IntPtr dnPtr = Marshal.StringToHGlobalAnsi(dn);
                        uli = Marshal.AllocHGlobal(16);
                        for (int i = 0; i < 16; i++) Marshal.WriteByte(uli, i, 0);
                        Marshal.WriteInt32(uli, 0, 1);
                        Marshal.WriteIntPtr(uli, 8, dnPtr);
                        L.LogInfo("[Epic] using display name=" + dn);
                    }
                }
            }
            catch { }
            Marshal.WriteIntPtr(opts, 16, uli);

            IntPtr platform = NativePlatform();
            L.LogInfo("[Epic] TestConnect platform=" + platform.ToString("X") + " type=" + credType + " jwt=" + _jwt.Length);
            var cbPtr = Marshal.GetFunctionPointerForDelegate(_connectCb);
            int r = login(ConnectHandle(), opts, (IntPtr)credType, cbPtr);
            L.LogInfo("[Epic] EOS_Connect_Login -> " + r);

            Marshal.FreeHGlobal(creds);
            Marshal.FreeHGlobal(opts);
            Marshal.FreeHGlobal(token);
            Marshal.FreeHGlobal(emptyId);
        }
        catch (Exception e) { L.LogError("[Epic] testconnect: " + e.Message); }
    }

    public static void OnExchangeDone(string body, int code)
    {
        L.LogInfo("[Epic] token http=" + code + " len=" + (body == null ? 0 : body.Length) + " body=" + (body != null && body.Length > 200 ? body.Substring(0, 200) : body));
        if (code != 200 || string.IsNullOrEmpty(body))
        {
            Status = "换票失败 " + code;
            return;
        }
        var m = System.Text.RegularExpressions.Regex.Match(body, "\"id_token\"\\s*:\\s*\"([^\"]+)\"");
        if (!m.Success) { Status = "无 id_token"; L.LogError("[Epic] body: " + (body.Length > 300 ? body.Substring(0, 300) : body)); return; }
        string jwt = m.Groups[1].Value;
        L.LogInfo("[Epic] id_token len=" + jwt.Length);
        _jwt = jwt;
        NativeLogin.JwtString = jwt;
        HasToken = true;
        Status = "Epic 凭据就绪";
        try { File.WriteAllText(Path.Combine(BepInEx.Paths.BepInExRootPath, "epic_jwt.txt"), jwt); } catch { }
        ManagedConnect.Login(jwt);
    }

    public static void AuthLoginToken(int type, string token)
    {
        try
        {
            if (_eosHandle == IntPtr.Zero) { try { _eosHandle = NativeLibrary.Load("libEOSSDK.so"); } catch { } }
            IntPtr fn;
            if (!NativeLibrary.TryGetExport(_eosHandle, "EOS_Auth_Login", out fn)) { L.LogError("[Epic] no Auth_Login"); return; }
            var login = Marshal.GetDelegateForFunctionPointer<ConnectLoginFn>(fn);
            if (_authCb2 == null) _authCb2 = new AuthExCb(OnAuthLogin2);
            IntPtr c = Marshal.StringToHGlobalAnsi(token);
            IntPtr creds = Marshal.AllocHGlobal(32);
            for (int i = 0; i < 32; i++) Marshal.WriteByte(creds, i, 0);
            Marshal.WriteInt32(creds, 0, 1);
            Marshal.WriteIntPtr(creds, 8, IntPtr.Zero);
            Marshal.WriteIntPtr(creds, 16, c);
            Marshal.WriteInt32(creds, 24, type);
            IntPtr opts = Marshal.AllocHGlobal(24);
            for (int i = 0; i < 24; i++) Marshal.WriteByte(opts, i, 0);
            Marshal.WriteInt32(opts, 0, 3);
            Marshal.WriteIntPtr(opts, 8, creds);
            Marshal.WriteInt32(opts, 16, 0);
            L.LogInfo("[Epic] Auth_Login type=" + type + " tokenLen=" + token.Length);
            int r = login(AuthHandle(), opts, IntPtr.Zero, Marshal.GetFunctionPointerForDelegate(_authCb2));
            L.LogInfo("[Epic] Auth_Login -> " + r);
            Marshal.FreeHGlobal(creds); Marshal.FreeHGlobal(opts); Marshal.FreeHGlobal(c);
        }
        catch (Exception e) { L.LogError("[Epic] authlogin: " + e.Message); }
    }

    public static void DumpResults()
    {
        try
        {
            if (_eosHandle == IntPtr.Zero) { try { _eosHandle = NativeLibrary.Load("libEOSSDK.so"); } catch { } }
            IntPtr fn;
            if (!NativeLibrary.TryGetExport(_eosHandle, "EOS_EResult_ToString", out fn)) { L.LogError("[Epic] no EOS_EResult_ToString"); return; }
            var tostr = Marshal.GetDelegateForFunctionPointer<ResultToStringFn>(fn);
            foreach (int v in new[] { 0, 3, 4, 7, 10, 11, 12, 44, 45, 46, 7000, 7007, 2147483647 })
            {
                IntPtr p = tostr(v);
                L.LogInfo("[Epic] res " + v + " = " + (p == IntPtr.Zero ? "(null)" : Marshal.PtrToStringAnsi(p)));
            }
        }
        catch (Exception e) { L.LogError("[Epic] dump: " + e.Message); }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr ResultToStringFn(int r);

    public static bool AuthSweeping;
    private static int _ai;
    private static float _an;
    private static readonly int[][] _combos = new int[][]
    {
        new[] { 1, 3, 0 }, new[] { 3, 3, 0 }, new[] { 1, 1, 0 }, new[] { 0, 3, 0 },
        new[] { 1, 3, unchecked((int)0xFFFFFFFF) }, new[] { 1, 3, 1 }, new[] { 3, 3, 1 }
    };

    public static void StartAuthSweep(string token)
    {
        _refreshToken = token;
        _ai = 0;
        AuthSweeping = true;
        _an = 0;
        L.LogInfo("[Epic] authsweep start");
    }

    private static string _refreshToken;

    public static void TickAuthSweep()
    {
        if (!AuthSweeping) return;
        if (UnityEngine.Time.realtimeSinceStartup < _an) return;
        if (_ai >= _combos.Length) { AuthSweeping = false; L.LogInfo("[Epic] authsweep done"); return; }
        var c = _combos[_ai++];
        _an = UnityEngine.Time.realtimeSinceStartup + 2.5f;
        int rc = AuthLoginRaw(c[0], c[1], c[2], 6, _refreshToken);
        L.LogInfo("[Epic] authsweep combo creds=" + c[0] + " opts=" + c[1] + " scope=" + c[2] + " -> " + rc);
    }

    public static int AuthLoginRaw(int credsApi, int optsApi, int scope, int type, string token)
    {
        try
        {
            if (_eosHandle == IntPtr.Zero) { try { _eosHandle = NativeLibrary.Load("libEOSSDK.so"); } catch { } }
            IntPtr fn;
            if (!NativeLibrary.TryGetExport(_eosHandle, "EOS_Auth_Login", out fn)) return -999;
            var login = Marshal.GetDelegateForFunctionPointer<ConnectLoginFn>(fn);
            if (_authCb2 == null) _authCb2 = new AuthExCb(OnAuthLogin2);
            IntPtr c = Marshal.StringToHGlobalAnsi(token);
            IntPtr creds = Marshal.AllocHGlobal(32);
            for (int i = 0; i < 32; i++) Marshal.WriteByte(creds, i, 0);
            Marshal.WriteInt32(creds, 0, credsApi);
            Marshal.WriteIntPtr(creds, 8, IntPtr.Zero);
            Marshal.WriteIntPtr(creds, 16, c);
            Marshal.WriteInt32(creds, 24, type);
            IntPtr opts = Marshal.AllocHGlobal(24);
            for (int i = 0; i < 24; i++) Marshal.WriteByte(opts, i, 0);
            Marshal.WriteInt32(opts, 0, optsApi);
            Marshal.WriteIntPtr(opts, 8, creds);
            Marshal.WriteInt32(opts, 16, scope);
            int r = login(AuthHandle(), opts, IntPtr.Zero, Marshal.GetFunctionPointerForDelegate(_authCb2));
            Marshal.FreeHGlobal(creds); Marshal.FreeHGlobal(opts); Marshal.FreeHGlobal(c);
            return r;
        }
        catch (Exception e) { L.LogError("[Epic] authraw: " + e.Message); return -998; }
    }

    private static void Exchange(string code)
    {
        try
        {
            if (ClientSecret.Length == 0)
            {
                Status = "换票失败：缺少 epic_secret.txt";
                L.LogError("[Epic] 缺少 epic_secret.txt（BepInEx 根目录），无法换票");
                return;
            }
            L.LogInfo("[Epic] code -> java exchange (skip EOS_Auth_Login)");
            Status = "正在换票";
            _pendingCode = code;
            FallbackJavaExchange(code);
        }
        catch (Exception e) { L.LogError("[Epic] exchange: " + e.Message); }
    }

    private static string _pendingCode;

    private static IntPtr _authHandle;
    private static IntPtr AuthHandle()
    {
        if (_authHandle != IntPtr.Zero) return _authHandle;
        IntPtr fn;
        if (NativeLibrary.TryGetExport(_eosHandle, "EOS_Platform_GetAuthInterface", out fn))
        {
            var get = Marshal.GetDelegateForFunctionPointer<GetInterfaceFn>(fn);
            _authHandle = get(NativePlatform());
            L.LogInfo("[Epic] auth handle=" + _authHandle.ToString("X"));
        }
        return _authHandle;
    }

    private delegate void AuthExCb(IntPtr info);
    private static AuthExCb _authCb2;

    private static int AuthExchange(string code)
    {
        if (_eosHandle == IntPtr.Zero) { try { _eosHandle = NativeLibrary.Load("libEOSSDK.so"); } catch { } }
        if (_eosHandle == IntPtr.Zero) { L.LogError("[Epic] EOS lib missing"); return -1; }
        IntPtr fn;
        if (!NativeLibrary.TryGetExport(_eosHandle, "EOS_Auth_Login", out fn)) return -1;
        var login = Marshal.GetDelegateForFunctionPointer<ConnectLoginFn>(fn);
        if (_authCb2 == null) _authCb2 = new AuthExCb(OnAuthLogin2);

        IntPtr c = Marshal.StringToHGlobalAnsi(code);
        IntPtr creds = Marshal.AllocHGlobal(32);
        for (int i = 0; i < 32; i++) Marshal.WriteByte(creds, i, 0);
        Marshal.WriteInt32(creds, 0, 1);
        Marshal.WriteIntPtr(creds, 8, IntPtr.Zero);
        Marshal.WriteIntPtr(creds, 16, c);
        Marshal.WriteInt32(creds, 24, 2); // ExchangeCode
        IntPtr opts = Marshal.AllocHGlobal(24);
        for (int i = 0; i < 24; i++) Marshal.WriteByte(opts, i, 0);
        Marshal.WriteInt32(opts, 0, 3);
        Marshal.WriteIntPtr(opts, 8, creds);
        Marshal.WriteInt32(opts, 16, 0);
        int r = login(AuthHandle(), opts, IntPtr.Zero, Marshal.GetFunctionPointerForDelegate(_authCb2));
        Marshal.FreeHGlobal(creds);
        Marshal.FreeHGlobal(opts);
        Marshal.FreeHGlobal(c);
        return r;
    }

    // ===== 修正版 EOS_Auth_Login：EOS_Auth_Credentials 是 40 字节（ApiVersion/Id/Token/Type/SystemId）=====
    public static bool AuthSweep2;
    private static string _tok2;
    private static string _accId = "";
    private static int _a2i;
    private static float _a2n;

    private static int[][] _combos2 = new int[][]
    {
        new[] { 0, 3, 3, 1 },
        new[] { 0, 1, 3, 1 },
    };

    public static void StartAuthSweep2(string token)
    {
        _tok2 = token;
        _a2i = 0;
        _a2n = 0;
        AuthSweep2 = true;
        try
        {
            string ap = Path.Combine(BepInEx.Paths.BepInExRootPath, "epic_accountid.txt");
            if (File.Exists(ap))
            {
                _accId = File.ReadAllText(ap).Trim();
                L.LogInfo("[Auth2] accId=" + _accId);
            }
        }
        catch (Exception e) { L.LogError("[Auth2] accId: " + e.Message); }
        // 若存在 epic_auth4.txt，用 "type,credsApi,optsApi,scope" 每行一条覆盖默认矩阵
        try
        {
            string p = Path.Combine(BepInEx.Paths.BepInExRootPath, "epic_auth4.txt");
            if (File.Exists(p))
            {
                var list = new System.Collections.Generic.List<int[]>();
                foreach (var line in File.ReadAllLines(p))
                {
                    var s = line.Trim();
                    if (s.Length == 0 || s.StartsWith("#")) continue;
                    var parts = s.Split(',');
                    if (parts.Length < 4) continue;
                    int a, b, c2, d, m = 0;
                    if (int.TryParse(parts[0], out a) && int.TryParse(parts[1], out b)
                        && int.TryParse(parts[2], out c2) && int.TryParse(parts[3], out d))
                    {
                        if (parts.Length >= 5) int.TryParse(parts[4], out m);
                        list.Add(new[] { a, b, c2, d, m });
                    }
                }
                if (list.Count > 0) { _combos2 = list.ToArray(); L.LogInfo("[Auth2] file combos=" + _combos2.Length); }
            }
        }
        catch (Exception e) { L.LogError("[Auth2] combos: " + e.Message); }
        L.LogInfo("[Auth2] sweep start tokenLen=" + token.Length + " combos=" + _combos2.Length);
    }

    public static void TickAuthSweep2()
    {
        if (!AuthSweep2) return;
        if (UnityEngine.Time.realtimeSinceStartup < _a2n) return;
        if (_a2i >= _combos2.Length) { AuthSweep2 = false; L.LogInfo("[Auth2] sweep done"); return; }
        var c = _combos2[_a2i++];
        _a2n = UnityEngine.Time.realtimeSinceStartup + 1.6f;
        AuthLogin2(c[0], c[1], c[2], c[3], _tok2, c.Length > 4 ? c[4] : 0);
    }

    public static void LogSdkVersion()
    {
        try
        {
            if (_eosHandle == IntPtr.Zero) { try { _eosHandle = NativeLibrary.Load("libEOSSDK.so"); } catch { } }
            IntPtr fn;
            if (!NativeLibrary.TryGetExport(_eosHandle, "EOS_GetVersion", out fn)) { L.LogInfo("[EOS] no GetVersion"); return; }
            var f = Marshal.GetDelegateForFunctionPointer<GetVersionFn>(fn);
            IntPtr vp = f();
            L.LogInfo("[EOS] sdk version = " + (vp == IntPtr.Zero ? "?" : Marshal.PtrToStringAnsi(vp)));
        }
        catch (Exception e) { L.LogError("[EOS] ver: " + e.Message); }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetVersionFn();

    private static string ResStr(int r)
    {
        try
        {
            if (_eosHandle == IntPtr.Zero) { try { _eosHandle = NativeLibrary.Load("libEOSSDK.so"); } catch { } }
            IntPtr fn;
            if (!NativeLibrary.TryGetExport(_eosHandle, "EOS_EResult_ToString", out fn)) return "?";
            var f = Marshal.GetDelegateForFunctionPointer<ResultToStringFn>(fn);
            IntPtr p = f(r);
            return p == IntPtr.Zero ? "(null)" : (Marshal.PtrToStringAnsi(p) ?? "");
        }
        catch { return "?"; }
    }

    public static void AuthLogin2(int type, int credsApi, int optsApi, int scope, string token, int idMode = 0)
    {
        try
        {
            if (_eosHandle == IntPtr.Zero) { try { _eosHandle = NativeLibrary.Load("libEOSSDK.so"); } catch { } }
            IntPtr fn;
            if (!NativeLibrary.TryGetExport(_eosHandle, "EOS_Auth_Login", out fn)) { L.LogError("[Auth2] no Auth_Login"); return; }
            var login = Marshal.GetDelegateForFunctionPointer<ConnectLoginFn>(fn);
            if (_authCb2 == null) _authCb2 = new AuthExCb(OnAuthLogin2);

            IntPtr tok = Marshal.StringToHGlobalAnsi(token ?? "");
            bool nullAll = idMode == 5;
            IntPtr idp = IntPtr.Zero;
            if (idMode == 3 && !string.IsNullOrEmpty(_accId)) idp = Marshal.StringToHGlobalAnsi(_accId);
            if (idMode == 6 && !string.IsNullOrEmpty(_accId)) idp = Marshal.StringToHGlobalAnsi(_accId);
            IntPtr creds = Marshal.AllocHGlobal(64);
            for (int i = 0; i < 64; i++) Marshal.WriteByte(creds, i, 0);
            Marshal.WriteInt32(creds, 0, credsApi);
            Marshal.WriteIntPtr(creds, 8, nullAll ? IntPtr.Zero : (idMode == 3 ? idp : ((idMode == 6) ? idp : ((idMode == 1 || idMode == 2) ? tok : IntPtr.Zero))));
            Marshal.WriteIntPtr(creds, 16, (nullAll || idMode == 6) ? IntPtr.Zero : (idMode == 1 ? IntPtr.Zero : tok));
            Marshal.WriteInt32(creds, 24, type);
            Marshal.WriteIntPtr(creds, 32, IntPtr.Zero);

            IntPtr opts = Marshal.AllocHGlobal(32);
            for (int i = 0; i < 32; i++) Marshal.WriteByte(opts, i, 0);
            Marshal.WriteInt32(opts, 0, optsApi);
            Marshal.WriteIntPtr(opts, 8, creds);
            Marshal.WriteInt32(opts, 16, scope);

            int r = login(AuthHandle(), opts, (IntPtr)type, Marshal.GetFunctionPointerForDelegate(_authCb2));
            L.LogInfo("[Auth2] type=" + type + " credsApi=" + credsApi + " optsApi=" + optsApi + " scope=" + scope + " idMode=" + idMode + " -> " + r + " (" + ResStr(r) + ")");
            Marshal.FreeHGlobal(creds); Marshal.FreeHGlobal(opts); Marshal.FreeHGlobal(tok);
            if (idp != IntPtr.Zero) Marshal.FreeHGlobal(idp);
        }
        catch (Exception e) { L.LogError("[Auth2] " + e.Message); }
    }

    private static void OnAuthLogin2(IntPtr info)
    {
        try
        {
            if (info == IntPtr.Zero) return;
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < 40; i += 4) sb.Append(Marshal.ReadInt32(info, i).ToString("X8") + " ");
            L.LogInfo("[Epic] auth cb raw " + sb.ToString());
            int rc = Marshal.ReadInt32(info, 0);
            IntPtr uid = Marshal.ReadIntPtr(info, 16);
            L.LogInfo("[Epic] auth cb rc=" + rc + " uid=" + uid.ToString("X"));
            if (rc == 0 && uid != IntPtr.Zero) CopyIdToken(uid);
            else if (rc != 0) { L.LogInfo("[Epic] auth 失败，回退"); if (!string.IsNullOrEmpty(_pendingCode)) FallbackJavaExchange(_pendingCode); }
        }
        catch (Exception e) { L.LogError("[Epic] auth cb: " + e.Message); }
    }

    private static void CopyIdToken(IntPtr accountId)
    {
        try
        {
            if (_eosHandle == IntPtr.Zero) { try { _eosHandle = NativeLibrary.Load("libEOSSDK.so"); } catch { } }
            IntPtr fn;
            if (!NativeLibrary.TryGetExport(_eosHandle, "EOS_Auth_CopyIdToken", out fn)) { L.LogError("[Epic] no CopyIdToken"); return; }
            var copy = Marshal.GetDelegateForFunctionPointer<CopyIdTokenFn>(fn);
            IntPtr opts = Marshal.AllocHGlobal(16);
            for (int i = 0; i < 16; i++) Marshal.WriteByte(opts, i, 0);
            Marshal.WriteInt32(opts, 0, 1);
            Marshal.WriteIntPtr(opts, 8, accountId);
            IntPtr tok;
            int r = copy(AuthHandle(), opts, out tok);
            L.LogInfo("[Epic] CopyIdToken -> " + r + " ptr=" + tok.ToString("X"));
            if (r == 0 && tok != IntPtr.Zero)
            {
                IntPtr jwtPtr = Marshal.ReadIntPtr(tok, 16);
                string jwt = Marshal.PtrToStringAnsi(jwtPtr) ?? "";
                L.LogInfo("[Epic] EOS id_token len=" + jwt.Length);
                if (jwt.Length > 100) AcceptJwt(jwt);
            }
            Marshal.FreeHGlobal(opts);
        }
        catch (Exception e) { L.LogError("[Epic] copyidtoken: " + e.Message); }
    }

    private static void FallbackJavaExchange(string code)
    {
        try
        {
            DeleteTokenFile();
            _javaTokenStart = DateTime.UtcNow.Ticks;
            _awaitJavaToken = true;
            WebLogin.StartJavaExchange(code, _verifier, ClientId, ClientSecret);
        }
        catch (Exception e) { L.LogError("[Epic] fallback: " + e.Message); }
    }

    private static void AcceptJwt(string jwt)
    {
        _jwt = jwt;
        NativeSetJwt(jwt);
        HasToken = true;
        Status = "Epic 凭据就绪";
        try { File.WriteAllText(Path.Combine(BepInEx.Paths.BepInExRootPath, "epic_jwt.txt"), jwt); } catch { }
        TestConnect();
    }

    private static bool _awaitJavaToken;
    private static long _javaTokenStart;

    private static string TokenFilePath
    {
        get { return System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "..", "epic_token.txt"); }
    }

    private static void DeleteTokenFile() { try { System.IO.File.Delete(TokenFilePath); } catch { } }

    private static string ReadTokenFile()
    {
        try
        {
            if (!System.IO.File.Exists(TokenFilePath)) return null;
            string v = System.IO.File.ReadAllText(TokenFilePath);
            return v.IndexOf('|') > 0 ? v : null;
        }
        catch { return null; }
    }
    private static void OnAuthLogin(IntPtr info)
    {
        try
        {
            if (info == IntPtr.Zero) return;
            int result = Marshal.ReadInt32(info, 0);
            IntPtr userId = Marshal.ReadIntPtr(info, 16);
            IntPtr pin = Marshal.ReadIntPtr(info, 24);
            L.LogInfo("[Epic] cb result=" + result + " user=" + userId.ToString("X") + " pin=" + pin.ToString("X"));

            if (result == 0 && userId != IntPtr.Zero)
            {
                IntPtr opt = Marshal.AllocHGlobal(16);
                for (int i = 0; i < 16; i++) Marshal.WriteByte(opt, i, 0);
                Marshal.WriteInt32(opt, 0, 1);
                Marshal.WriteIntPtr(opt, 8, userId);
                IntPtr tok;
                int cr = _copyIdToken(_auth, opt, out tok);
                L.LogInfo("[Epic] CopyIdToken -> " + cr);
                if (cr == 0 && tok != IntPtr.Zero)
                {
                    IntPtr jwtPtr = Marshal.ReadIntPtr(tok, 8);
                    string jwt = jwtPtr == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(jwtPtr) ?? "";
                    L.LogInfo("[Epic] jwt len=" + jwt.Length);
                    if (jwt.Length > 20) { NativeSetJwt(jwt); HasToken = true; Status = "Epic 凭据就绪"; }
                }
                Marshal.FreeHGlobal(opt);
            }
            else
            {
                Status = "登录失败 result=" + result;
            }
        }
        catch (Exception e) { L.LogError("[Epic] cb 异常: " + e.Message); }
    }
}









