# 星澜 StarRipple

国产开源安卓 Among Us 模组启动器 —— fork 自 [All-Of-Us-Mods/FusionCore](https://github.com/All-Of-Us-Mods/FusionCore) 并国产化。

> **许可证**：本项目 fork 自 FusionCore（**GPL-3.0**），因此整体**同样以 GPL-3.0 开源**，衍生与再分发必须遵守 GPL-3.0。
> 生态相关组件：MiraAPI（LGPL-2.1，可闭源链接）、BepInExFusion（LGPL-2.1）、MelonLoaderFusion（Apache-2.0）。

## 这是什么

一个运行在安卓上的 Unity **IL2CPP** 游戏模组加载器，相当于安卓版 BepInEx/MelonLoader。面向国内玩家，把 Among Us 等 IL2CPP 游戏的模组带到手机。

- 扫描手机上已安装的 IL2CPP Unity 游戏；
- 一键注入 .NET 10 运行时 + BepInEx 并启动游戏；
- 模组（C# 编译的 BepInEx 插件，基于 MiraAPI）放入 `StarRipple/<游戏包名>/BepInEx/plugins/` 即生效。

## 与上游 FusionCore 的差异（国产化改造）

| 项目 | FusionCore（上游） | 星澜 StarRipple |
|---|---|---|
| 包名 / applicationId | `dev.allofus.fusioncore` | `cn.starripple.launcher` |
| 应用名 | Fusion Core | 星澜 StarRipple |
| 外部 Mod 目录 | `FusionCore/` | `StarRipple/` |
| 界面语言 | 英文（附简/繁中） | 中文为主 |
| Mod 商店 | 无（仅「打开文件夹」） | 规划中：列表 + 下载 + 解压 + 版本显示 |
| 社区 / 后端 | 无 | 规划中 |

## 兼容性

- 最低支持 Android 7.0（API 24）；实际主要在 Android 11（API 30）及以上测试。
- 上游 FusionCore 使用 .NET 10.0 与重新组织的 MonoMod；若在模组中直接使用 MonoMod，需适配新版 MonoMod。
- 目前仅支持 BepInEx Fusion（BepInEx 的自定义 fork），尚无 MelonLoader 支持。
- 启动器会自动检测 Unity 版本，并下载未剥离的 `libunity.so`。

## 已知问题（继承自上游 FusionCore）

- **Android 16（API 36）兼容性**：上游 FusionCore 在 Android 16 上存在已知的启动崩溃（Among Us）与插件加载失败问题，见 [FusionCore #24](https://github.com/All-Of-Us-Mods/FusionCore/issues/24) 与 [#38](https://github.com/All-Of-Us-Mods/FusionCore/issues/38)，**均未解决**。本项目 fork 自 FusionCore，同样继承该风险。
- 上游主要在 Android 11–15 上测试；Android 7.0（API 24）仅为最低支持版本，不保证可用。
- 若遇到闪退，可尝试：关闭「下载未剥离的 libunity」、更换游戏版本、或关注上游修复进度。

## 构建

需要 Android Studio + JDK 17 + Android SDK（compileSdk 37）+ NDK + CMake 3.22.1。本仓库含大量 C++ JNI 代码，需 NDK 交叉编译 arm64-v8a。

```bash
# Windows
.\gradlew.bat :fusionApp:assembleDebug
# Linux / macOS
./gradlew :fusionApp:assembleDebug
```

> 说明：核心改动与后续功能（mod 商店、示例模组）在本仓库直接开发；APK 构建建议在 Android Studio 中进行（手机上的 proot 环境无 JDK/SDK/NDK，无法直接编译）。

## 目录结构

```
fusionApp/
  src/main/java/cn/starripple/launcher/   启动器 UI 与注入逻辑（Java/Kotlin）
  src/main/jni/                            C++ 注入核心（Fusion runtime / IL2CPP hook）
  src/main/assets/                         .NET 运行时 / BepInEx / il2cpp2mono 压缩包
  src/main/jniLibs/                        arm64-v8a 原生库
  src/main/res/                            UI 资源（中文 strings 已内置）
mods/
  epic-login/                              Epic 账号登录 mod（fork EpicUs，MIT，去掉 Google 登录依赖）
```

## 云端自动构建（GitHub Actions）

仓库已配置 `.github/workflows/build.yml`：

- **push 到 `main`** → 自动构建 Debug APK，产物可在仓库 **Actions** 页面下载；
- **打 tag（如 `v1.0.0`）** → 自动构建签名 Release APK，并创建 GitHub Release 草稿。

Release 签名需在仓库 `Settings → Secrets and variables → Actions` 配置四个密钥：`KEYSTORE_BASE64`（keystore.jks 的 base64）、`KEYSTORE_PASSWORD`、`KEY_ALIAS`、`KEY_PASSWORD`。不配置也不影响 Debug 构建。

## 上游与致谢

- [FusionCore](https://github.com/All-Of-Us-Mods/FusionCore)（GPL-3.0）—— 安卓 IL2CPP 模组框架
- [MiraAPI](https://github.com/All-Of-Us-Mods/MiraAPI)（LGPL-2.1）—— Among Us 模组开发 API
- [BepInExFusion](https://github.com/All-Of-Us-Mods/BepInExFusion) / [MelonLoaderFusion](https://github.com/All-Of-Us-Mods/MelonLoaderFusion)

本项目遵循 GPL-3.0 开源，欢迎提交 PR 一起完善。
