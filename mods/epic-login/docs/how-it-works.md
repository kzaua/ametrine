# 逆向记录：Epic 登录是怎么接上的

这里记录在 Among Us Android（v19.1a / build 7794 / arm64）上实测确认过的东西，方便后来者少走弯路。

## 1. EOS_Auth 这条路走不通

`EOS_Auth_Login` 只认 EOS 自己 mint 的 id token。把 Epic OAuth 的 id_token 直接喂进去，不管 `Type`（0 = Epic / 其它）、`Id`（AccountId 或 PUID）、`ApiVersion` 1/3、token 带不带 `pfdid`/`pfsid`，全部返回：

```
1008 WrongClient
```

不用再试了。

## 2. EOS_Connect 可以

```
EOS_Connect_Login(Type = 16, Token = <Epic id_token>)
```

稳定返回 `rc=0`，拿到 `ProductUserId`（形如 `00029cf342f149b39e1ddd5cab6e2f0a`）。

- Connect 不要求 token 带 `pfdid`。
- 注意：必须等游戏自己的 EOS 平台初始化完成（即原生登录流程已经跑起来）再调，否则 `EOSManager.ProductUserId` 会抛 `NullReferenceException`。

## 3. 让游戏认账

调完 Connect 之后，用游戏自己的方法收尾：

```
EOSManager.FinishInitialLoginFlowAndDisplayLoginSuccess()
```

只有全量账号首登才会出现 `Choose a Friend Code` + "You've successfully signed into your account!"，可以拿它当成功判据。

不要调 `EndFinalPartsOfLoginFlowFullAccount()`：IL2CPP 下会 NullRef 并把游戏打回 0% 重启。

## 4. getter 不需要补丁

`ProductUserId` / `HasFinishedLoginFlow` 这些 getter 没有补丁也能读到正确值——因为我们用的是游戏同一个 EOS 平台句柄，Connect 之后 SDK 自己的状态就变了。

顺带一提：Harmony 在这些 Il2Cpp 方法上大概率装不上（`IL Compile Error (unknown location)`），带委托参数的方法（比如 GPGS 的 7 个 `Authenticate` 重载）一个都打不上。看到这行日志就说明补丁没生效，别误判成"读到了值就代表补丁成功"。

## 5. 启动卡 0% 的原因

游戏启动时会等 Google Play 的请求。如果这个请求**一直挂着不返回**，进度就停在 0%，既不报错也不继续。

实测结论：

- 把插件整个移除，照样卡 0% → 与插件无关。
- 用一个"连接立即断开"的本地代理（对所有 CONNECT 直接 destroy）接上，0% 立刻通过，进主菜单时只弹一个「Google Play Store Account Error … age restrictions」，点 Continue 就能玩。
- 也就是说：网络**快速失败**没问题，**挂住**才会卡。

这个现象在部分网络环境下才会出现，不同设备/网络表现不一样。

## 6. WebView 回跳

- 授权 URL 用 PKCE，`redirect_uri` 是 `eos.<client_id>://epic/auth`。
- 这个 scheme 系统不会路由，所以在 WebView 的 `shouldOverrideUrlLoading` 里拦 `eos.` 前缀，把 `code` 抠出来写文件，C# 侧轮询读取。
- 换票：`POST https://api.epicgames.dev/epic/oauth/v2/token`，`grant_type=authorization_code`，Basic auth 用 `client_id:client_secret`。

## 7. 原生登录浮层

账户页会同时存在游戏自己的 `SignInScreen`。如果不处理，点我们按钮的位置可能被原生浮层接走（表现为点了弹出 Google 授权）。

处理方式：打开账户页时调 `AccountManager.signInScreen.OnClose()` 并 `SetActive(false)`。

## 8. 原生登录失败

自签名 APK 的 GPGS token 与 Play 后台登记的签名不匹配，EOS 会拒绝 → 游戏走 `AbortToMainMenuThrowError` 弹 Innersloth 错误。

拦截它并调用 `EOSManager.PlayOffline()` 可以转成离线继续，不会卡住。（本机不弹 GMS，这个分支未实测到。）
