# Epicus

中文 | [English](README.en.md)

用 **Epic 账号**登录 Android 版《Among Us》的 BepInEx 插件。

游戏原生在 Android 上只走 Google Play 登录，这个插件在设置里加了一个「账户」标签页，用系统/游戏内的 WebView 完成 Epic OAuth 授权，再把拿到的 id_token 交给 EOS（Epic Online Services）的 Connect 接口，从而让游戏认为你已登录。

> 本仓库只放源码，**不在 Releases 里提供 APK**。

## 它能做什么

- 设置 →「账户」→「用 Epic 账号登录（浏览器内）」：全屏 WebView 打开 Epic 授权页，授权后自动抓 `code`、换 token、调 `EOS_Connect_Login`
- 有本地 token 时启动自动重连，并触发游戏自己的首登收尾（`FinishInitialLoginFlowAndDisplayLoginSuccess`）
- 打开账户页时主动关掉游戏原生的 Google 登录浮层，避免点击被穿透到 GMS
- 拦截 `AbortToMainMenuThrowError`，原生登录失败时转离线继续，不弹 Innersloth 错误

## 目录结构

```
src/ItchAccount/     C# 插件（BepInEx 6 / Harmony / Il2CppInterop）
src/WebLogin/        Java 侧全屏 WebView 与回跳拦截，编译成 dex 后随插件加载
docs/how-it-works.md 逆向过程中确认的 EOS / Epic 行为记录
```

## 构建

插件（需要 .NET 6 SDK，引用游戏自身的 Il2CppInterop 程序集）：

```bash
dotnet build src/ItchAccount/ItchAccount.csproj -c Release
```

WebView dex（需要 Android SDK build-tools 里的 `d8`）：

```bash
javac -source 8 -target 8 -d out src/WebLogin/src/dev/bepx/itchext/*.java
d8 --output . out/dev/bepx/itchext/*.class
```

产物 `ItchAccount.dll`、`WebLogin.dex` 放到设备的：

```
/sdcard/Android/data/com.innersloth.spacemafia/files/BepInEx/plugins/
```

前提是 APK 本身已经注入 BepInEx（`libdoorstop.so` + `assets/bepinex.tar.gz`）。

## 工作方式（简述）

1. 插件加载后读取 `BepInEx/epic_jwt.txt`，有 token 就直接 `EOS_Connect_Login`（`type=16`，token 为 Epic id_token）。
2. 没有 token 时，用户点账户页按钮 → 拼 PKCE 授权 URL → 交给 dex 的全屏 WebView。
3. WebView 拦截 `eos.<client_id>://epic/auth` 回跳，把 `code` 写文件，C# 侧轮询拿到后换 token。
4. 换票成功后把 id_token 交给 EOS Connect，再调游戏自己的 `FinishInitialLoginFlowAndDisplayLoginSuccess()` 完成首登。

细节和踩过的坑见 [docs/how-it-works.md](docs/how-it-works.md)。

## 配置

换票需要游戏自身 EOS 应用的 `client_secret`，**仓库里不提供**。在设备上放到：

```
/sdcard/Android/data/com.innersloth.spacemafia/files/BepInEx/epic_secret.txt
```

文件内容就是一行 secret（可从你自己安装的游戏中提取），也可以用环境变量 `EPIC_CLIENT_SECRET` 代替。缺失时插件会打 warning，点登录会直接报「缺少 epic_secret.txt」。

`client_id` 和 deployment id 是公开标识，写在源码里；它们不能当凭据用。

## 已知限制

- **启动卡 0%**：游戏启动时会等 Google Play 的请求，如果该请求一直挂着不返回就会停在 0%。网络能快速失败（或被代理立即断开）时会正常进菜单。实测与插件无关——把插件整个移除一样卡。
- token 有效期约 2 小时，过期后重走一次登录即可。
- 只在 Among Us Android v19.1a (build 7794)、arm64 上实测过。
- 依赖游戏自身的 EOS 初始化：必须在游戏自己的登录流程跑起来之后 Connect 才会生效。

## 免责声明

仅供学习与个人使用。请自行拥有游戏的正版副本；不要用本项目绕过购买、分发游戏资源或用于商业用途。

仓库不包含任何 `client_secret`、keystore 或 token；`src/` 里只有公开标识（client_id、deployment id）。运行所需的密钥请自行从本机游戏副本提取并放在 `epic_secret.txt`（见上文「配置」），不要提交到仓库。

## License

MIT
