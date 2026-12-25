using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace ItchAccount;

// itch.io OAuth（隐式模式）本地回环接收端。
// 浏览器授权后跳回 http://127.0.0.1:port/callback#access_token=...&state=...
// 浏览器不会把 #fragment 发给服务器，所以 /callback 返回一段 JS，把 hash 转成 query 再打到 /token。
public static class ItchOAuth
{
    public static volatile string PendingToken;
    public static volatile string EpicPendingCode;
    public static volatile string PendingState;
    public static volatile string LastError;
    public static volatile bool ServerRunning;

    private static TcpListener _listener;
    private static int _port;

    public static string RedirectUri => "http://127.0.0.1:" + _port + "/callback";

    public static string BuildUrl(string clientId, int port)
    {
        _port = port;
        PendingState = Guid.NewGuid().ToString("N").Substring(0, 12);
        return "https://itch.io/user/oauth"
             + "?client_id=" + Uri.EscapeDataString(clientId)
             + "&scope=" + Uri.EscapeDataString("profile:me")
             + "&response_type=token"
             + "&redirect_uri=" + Uri.EscapeDataString(RedirectUri)
             + "&state=" + PendingState;
    }

    public static void EnsureServer(int port)
    {
        if (ServerRunning) return;
        _port = port;
        try
        {
            _listener = new TcpListener(IPAddress.Loopback, port);
            _listener.Start();
            ServerRunning = true;
            var t = new Thread(AcceptLoop) { IsBackground = true };
            t.Start();
            Plugin.L.LogInfo("[OAuth] loopback listening on 127.0.0.1:" + port);
        }
        catch (Exception e)
        {
            LastError = e.Message;
            Plugin.L.LogError("[OAuth] listen failed: " + e);
        }
    }

    private static void AcceptLoop()
    {
        while (ServerRunning)
        {
            try
            {
                using (var client = _listener.AcceptTcpClient())
                using (var stream = client.GetStream())
                {
                    client.ReceiveTimeout = 5000;
                    var buf = new byte[8192];
                    int n = stream.Read(buf, 0, buf.Length);
                    if (n <= 0) continue;
                    string req = Encoding.ASCII.GetString(buf, 0, n);
                    string first = req.Split('\n')[0];
                    string path = "/";
                    var parts = first.Split(' ');
                    if (parts.Length >= 2) path = parts[1];

                    string body;
                    if (path.StartsWith("/callback"))
                    {
                        body = "<!doctype html><meta charset=utf-8><body style='background:#111;color:#eee;font-family:sans-serif'>"
                             + "<h3>itch.io 授权完成</h3><p>正在返回游戏…</p>"
                             + "<script>location.replace('/token?'+location.hash.substring(1));</script></body>";
                    }
                    else if (path.StartsWith("/token"))
                    {
                        var q = ParseQuery(path);
                        string token = q.ContainsKey("access_token") ? q["access_token"] : null;
                        string state = q.ContainsKey("state") ? q["state"] : null;
                        string err = q.ContainsKey("error") ? q["error"] : null;
                        body = "<!doctype html><meta charset=utf-8><body style='background:#111;color:#eee;font-family:sans-serif'>"
                             + "<h3>完成</h3><p>可以切回 Among Us 了。</p></body>";
                        if (!string.IsNullOrEmpty(err))
                        {
                            LastError = err;
                            Plugin.L.LogError("[OAuth] denied: " + err);
                        }
                        else if (!string.IsNullOrEmpty(token))
                        {
                            if (!string.IsNullOrEmpty(PendingState) && state != PendingState)
                            {
                                LastError = "state mismatch";
                                Plugin.L.LogError("[OAuth] state mismatch");
                            }
                            else
                            {
                                PendingToken = token;
                                Plugin.L.LogInfo("[OAuth] token received, len=" + token.Length);
                            }
                        }
                    }
                    else if (path.StartsWith("/epic"))
                    {
                        var q = ParseQuery(path);
                        string code = "";
                        if (q.ContainsKey("u"))
                        {
                            try
                            {
                                var u = new Uri(q["u"]);
                                string qs = u.Query;
                                foreach (var kv in qs.TrimStart('?').Split('&'))
                                {
                                    if (kv.StartsWith("code=")) { code = Uri.UnescapeDataString(kv.Substring(5)); }
                                }
                            }
                            catch (Exception ex) { Plugin.L.LogError("[Epic] uri parse: " + ex.Message); }
                        }
                        if (code.Length == 0 && q.ContainsKey("code")) code = q["code"];
                        if (code.Length > 0)
                        {
                            EpicPendingCode = code;
                            Plugin.L.LogInfo("[Epic] code via helper, len=" + code.Length);
                        }
                        body = "<!doctype html><meta charset=utf-8><body style='background:#111;color:#eee'><h3>已回传游戏</h3><p>可以切回 Among Us 了。</p></body>";
                    }
                    else body = "not found";

                    var bytes = Encoding.UTF8.GetBytes(body);
                    string header = "HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: "
                                  + bytes.Length + "\r\nConnection: close\r\n\r\n";
                    var hb = Encoding.ASCII.GetBytes(header);
                    stream.Write(hb, 0, hb.Length);
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush();
                }
            }
            catch (Exception e)
            {
                if (ServerRunning) Plugin.L.LogError("[OAuth] accept: " + e.Message);
                Thread.Sleep(200);
            }
        }
    }

    private static Dictionary<string, string> ParseQuery(string path)
    {
        var d = new Dictionary<string, string>();
        int i = path.IndexOf('?');
        if (i < 0) return d;
        string q = path.Substring(i + 1);
        foreach (var kv in q.Split('&'))
        {
            if (kv.Length == 0) continue;
            int eq = kv.IndexOf('=');
            string k = eq < 0 ? kv : kv.Substring(0, eq);
            string v = eq < 0 ? "" : kv.Substring(eq + 1);
            try { v = Uri.UnescapeDataString(v.Replace("+", " ")); } catch { }
            d[k] = v;
        }
        return d;
    }
}

