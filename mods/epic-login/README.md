# Epic 登录 Mod（fork 自 EpicUs）

用 **Epic 账号**登录 Android 版《Among Us》的 BepInEx 插件，去掉对 Google Play 登录的依赖，解决国内玩家无法登录的问题。

> 上游：[EpicUs](https://github.com/All-Of-Us-Mods 社区生态之外的第三方开源项目，MIT 许可)。本项目按其 MIT 许可 fork 并整合进 StarRipple 生态，`UPSTREAM_README.md` 保留上游原始说明。

## ⚠️ 风险与合规

- 本 mod **绕过了游戏官方 Google 登录流程**，可能违反 Among Us 服务条款，使用主账号有**封号风险**。
- 仅供**学习与个人使用**；请自行拥有正版游戏副本，勿用于商业或分发游戏资源。
- 仓库**不含**任何 `client_secret` / keystore / token，运行所需的密钥需自行从本机游戏提取。

## 前提

- 游戏 APK 已注入 BepInEx（用 StarRipple 启动器启动即可）。
- 插件部署到 `/sdcard/Android/data/com.innersloth.spacemafia/files/BepInEx/plugins/`（StarRipple 启动器会把 mod 解压到对应位置）。

## 构建

依赖：.NET 6 SDK，以及从游戏 dump 出的 Il2CppInterop 程序集（`BepInEx/core/` 与 `BepInEx/interop/`）。

```bash
# 用 -p:BepInExPayload 指向你的 payload_mod/BepInEx 目录
dotnet build src/ItchAccount/ItchAccount.csproj -c Release \
  -p:BepInExPayload=/path/to/payload_mod/BepInEx
```

WebView dex（需要 Android SDK build-tools 的 `d8`）：

```bash
javac -source 8 -target 8 -d out src/WebLogin/src/dev/bepx/itchext/*.java
d8 --output . out/dev/bepx/itchext/*.class
```

产物 `ItchAccount.dll` 与 `WebLogin.dex` 放入 `BepInEx/plugins/`。

## 配置

换票需要 Epic 的 `client_secret`（仓库不提供，需从游戏提取），放到：

```
/sdcard/Android/data/com.innersloth.spacemafia/files/BepInEx/epic_secret.txt
```

内容为一行 secret。`client_id` 与 deployment id 是公开标识，已写在源码中。

## 工作方式

1. 有本地 token 时自动 `EOS_Connect_Login` 重连；
2. 无 token 时，设置页「账户」标签用 WebView 走 Epic OAuth（PKCE），抓 `code` 换 token；
3. 调 `EOS_Connect_Login(Type=16)` 后，用游戏自身的 `FinishInitialLoginFlowAndDisplayLoginSuccess()` 完成首登。

逆向细节与踩坑记录见 [docs/how-it-works.md](docs/how-it-works.md)。

## 许可

MIT（见 `LICENSE`）。
