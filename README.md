# LiteTranslator

![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D6?style=flat-square)
![Framework](https://img.shields.io/badge/.NET-6.0%20WPF-512BD4?style=flat-square)
![Dependencies](https://img.shields.io/badge/NuGet%20Deps-0-10B981?style=flat-square)
![License](https://img.shields.io/badge/License-GPL--3.0-blue?style=flat-square)

一款专为 Windows 打造的轻量置顶划词翻译工具（C# WPF / .NET 6，零第三方 NuGet 依赖）。支持极窄紧凑窗口（最小 `210 × 150`）、7 大翻译与词典引擎、英/美双音标与 `0%–1000%` 防爆音朗读、原生分层真透明、原创 `10×9` 图标组合及自定义壁纸裁剪与自动连播。

---

## 功能演示视频 ⚠️ 务必在看完视频后使用

https://github.com/user-attachments/assets/565675a4-9f52-4741-a4c2-319bd4513032

---

## 下载与安装（Releases）

请前往右侧 **[Releases](https://github.com/kerosumu/LiteTranslator/releases/latest)** 下载：

| 压缩包 | 是否需要预装 .NET 6 | 适用场景 |
| :--- | :---: | :--- |
| `LiteTranslator_v1.0.0.zip` | **不需要**（自带完整运行库） | 解压后直接双击 `LiteTranslator.exe` 即用，推荐绝大多数用户 |
| `LiteTranslator_without.NET6_v1.0.0.zip` | **需要**（.NET 6 Desktop Runtime） | 体积更小，适合本机已安装 .NET 6 桌面运行环境的用户 |
| `使用说明.pdf` | — | 4 页实机原窗口高清图解手册（含示例空白背景） |

### 卸载与数据隔离
- 个人设置（含 API Key）、查词历史与图标缓存均仅保存在本机 `%APPDATA%\LiteTranslator\` 目录，不会污染程序文件夹。
- 双击目录内的 `卸载LiteTranslator.bat` 可交互式卸载，并自由选择是否保留 `settings.json` 与 `gemini_history.json`。

---

## 核心功能亮点（欢迎在Issue中提出修改意见与需求）

- **7 大引擎一键切换**：Google、百度、有道、DeepL、牛津词典、柯林斯词典、Gemini（桌面查重直达 & API 双模式）。
- **3 种划词触发 & PDF 断行合并**：划词自动翻译、划词后单击右键、全局快捷键（默认 `Alt+Q`），无损保护剪贴板。
- **双音标朗读与防爆音音量**：支持单词/短语/整句/长段落连播，独立音量 `0%–1000%`（4× 过采样限幅）。
- **窗口选项**：可以自定义窗口透明度 `20%–100%`，不影响被覆盖网页和文档的正常阅读。可以自定义应用壁纸并自由选区，双击窗口边缘自动匹配图片宽高。
- **数据隔离与安全卸载**：配置与密钥仅存本机 `%APPDATA%\LiteTranslator\`，卸载时可选择是否保留。

---

## 从源码构建与自检

需要 **.NET 6 SDK（Windows）**：

```powershell
# 1. 构建自带 .NET 6 运行库的独立单文件版
dotnet publish LiteTranslator.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
  -o .\publish_sc

# 2. 构建轻量版（需目标电脑预装 .NET 6 Desktop Runtime）
dotnet publish LiteTranslator.csproj -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
  -o .\publish_net6

# 3. 运行 51 项自动化自检
.\publish_sc\LiteTranslator.exe --self-test
```

---

## 开源协议

本项目基于 **[GNU General Public License v3.0 (GPL-3.0)](./LICENSE)** 开源发布。

- Copyright (C) 2026 **kerosumu**
- 你可以自由使用、学习、修改与再分发本项目；若对代码进行修改并对外分发，**必须同样以 GPL-3.0 协议公开完整衍生源码**并保留原作者署名与免责声明。

---

## 免责声明与商标归属

1. 本软件为个人免费开源学习与效率工具，按“现状（AS IS）”提供，**不附带任何明示或暗示担保**；使用过程中产生的网络流量、API 调用费用或其它后果由使用者自行承担。
2. 本项目**不内置、不存储、不分发任何第三方词典数据库或受版权保护的插画壁纸**。内置示例背景与默认矢量图标均为原创素材；用户自行上传的自定义壁纸版权归原权利人所有。
3. 所有翻译与词典结果均由用户本机实时向对应平台发起单次请求获取。建议有高频或稳定需求的用户配置各平台官方 API Key，并严格遵守各服务商的使用条款（Terms of Service）。
4. 本项目与 Google、百度、有道、DeepL、Oxford University Press、HarperCollins 等均**无任何官方隶属、授权或合作关系**；界面中涉及的相关服务名称与简化标识仅作指代性说明，其商标权归各自权利人所有。
5. 若任何权利人认为本仓库内容存在权益争议，请通过 GitHub Issues 联系 **`@kerosumu`**，核实后将第一时间配合移除或调整。
