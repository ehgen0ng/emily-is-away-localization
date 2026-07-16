# Emily Is Away Series Community Localization

[English](README.md) | **简体中文**

《Emily Is Away》系列的多语言本地化项目，面向 Windows、macOS 和 Linux。

## 语言

- 简体中文（`zh-CN`）

## 支持的游戏

| 游戏 ID | 游戏 | 平台 |
| --- | --- | --- |
| `emily-is-away` | *Emily Is Away* | Windows、macOS、Linux |
| `emily-is-away-too` | *Emily Is Away Too* | Windows、macOS、Linux |

## 参考原版版本

### Emily Is Away

替换文件基于 Steam 公共分支 Build ID `6565354`（发布于 `2021-04-22`）构建。

| 平台 | Depot ID | Manifest ID |
| --- | --- | --- |
| Windows | `417861` | `4561235979045053570` |
| macOS | `417862` | `8379438066850904767` |
| Linux | `417863` | `1262150709753568877` |

### Emily Is Away Too

替换文件基于 Steam 公共分支 Build ID `6565616`（发布于 `2021-04-22`）构建。

| 平台 | Depot ID | Manifest ID |
| --- | --- | --- |
| Windows | `523781` | `852571854959755491` |
| macOS | `523782` | `4312305818811120470` |
| Linux | `523783` | `2457903101054137375` |

## 安装

### Emily Is Away

- macOS：[`Assembly-CSharp.dll`](dist/emily-is-away/zh-CN/macos/Assembly-CSharp.dll) · [`sharedassets0.assets`](dist/emily-is-away/zh-CN/macos/sharedassets0.assets) · [`level0`](dist/emily-is-away/zh-CN/macos/level0) · [`level1`](dist/emily-is-away/zh-CN/macos/level1) · [`level2`](dist/emily-is-away/zh-CN/macos/level2)
- Windows：[`Assembly-CSharp.dll`](dist/emily-is-away/zh-CN/windows/Assembly-CSharp.dll) · [`sharedassets0.assets`](dist/emily-is-away/zh-CN/windows/sharedassets0.assets) · [`level0`](dist/emily-is-away/zh-CN/windows/level0) · [`level1`](dist/emily-is-away/zh-CN/windows/level1) · [`level2`](dist/emily-is-away/zh-CN/windows/level2)
- Linux：[`Assembly-CSharp.dll`](dist/emily-is-away/zh-CN/linux/Assembly-CSharp.dll) · [`sharedassets0.assets`](dist/emily-is-away/zh-CN/linux/sharedassets0.assets) · [`level0`](dist/emily-is-away/zh-CN/linux/level0) · [`level1`](dist/emily-is-away/zh-CN/linux/level1) · [`level2`](dist/emily-is-away/zh-CN/linux/level2)

### Emily Is Away Too

- macOS：[`Assembly-CSharp.dll`](dist/emily-is-away-too/zh-CN/macos/Assembly-CSharp.dll) · [`resources.assets`](dist/emily-is-away-too/zh-CN/macos/resources.assets) · [`level1`](dist/emily-is-away-too/zh-CN/macos/level1) · [`level2`](dist/emily-is-away-too/zh-CN/macos/level2) · [`level3`](dist/emily-is-away-too/zh-CN/macos/level3) · [`level4`](dist/emily-is-away-too/zh-CN/macos/level4)
- Windows：[`Assembly-CSharp.dll`](dist/emily-is-away-too/zh-CN/windows/Assembly-CSharp.dll) · [`resources.assets`](dist/emily-is-away-too/zh-CN/windows/resources.assets) · [`level1`](dist/emily-is-away-too/zh-CN/windows/level1) · [`level2`](dist/emily-is-away-too/zh-CN/windows/level2) · [`level3`](dist/emily-is-away-too/zh-CN/windows/level3) · [`level4`](dist/emily-is-away-too/zh-CN/windows/level4)
- Linux：[`Assembly-CSharp.dll`](dist/emily-is-away-too/zh-CN/linux/Assembly-CSharp.dll) · [`resources.assets`](dist/emily-is-away-too/zh-CN/linux/resources.assets) · [`level1`](dist/emily-is-away-too/zh-CN/linux/level1) · [`level2`](dist/emily-is-away-too/zh-CN/linux/level2) · [`level3`](dist/emily-is-away-too/zh-CN/linux/level3) · [`level4`](dist/emily-is-away-too/zh-CN/linux/level4)

请先备份原文件，再将 `dist/<游戏 ID>/<语言>/<平台>/` 中的文件复制到对应的 *Emily Is Away* 或 *Emily Is Away Too* 安装目录：

- `Assembly-CSharp.dll`：覆盖所选 *Emily Is Away* 或 *Emily Is Away Too* 安装目录中 `Managed` 下的同名文件。
- Unity `.assets` 和 `level*` 文件：覆盖所选 *Emily Is Away* 或 *Emily Is Away Too* 安装目录中 Data 下的同名文件。

## 翻译

*Emily Is Away* 与 *Emily Is Away Too* 使用相互独立的目录，两者不能混用字符串 ID。`strings.json` 来自程序集代码；`unity-strings.json` 在 *Emily Is Away* 中来自 NGUI 序列化标签，在 *Emily Is Away Too* 中来自 TextMesh Pro 序列化文本：

```text
catalog/<游戏 ID>/strings.json
catalog/<游戏 ID>/unity-strings.json
locales/<游戏 ID>/<语言>/strings.json
locales/<游戏 ID>/<语言>/unity-strings.json
```

当前路径为：

```text
catalog/
├── emily-is-away/
│   ├── strings.json
│   └── unity-strings.json
└── emily-is-away-too/
    ├── strings.json
    └── unity-strings.json

locales/
├── emily-is-away/zh-CN/
│   ├── locale.json
│   ├── strings.json
│   └── unity-strings.json
└── emily-is-away-too/zh-CN/
    ├── locale.json
    ├── strings.json
    └── unity-strings.json
```

## 源码结构

```text
src/
├── Localizer.csproj
├── Localizer.cs
├── GamePaths.cs
├── GameProfile.cs
├── Directory.Build.props
├── UnityTextAssets.cs
├── emily-is-away/
│   └── UnityFontRewriter.cs
└── emily-is-away-too/
    ├── TextMeshProFontRewriter.cs
    └── TextMeshProFontGenerator.cs
```

## 构建

### 准备环境

- .NET 10 SDK
- 待处理平台的 Steam 原版游戏文件

将 Steam 原版游戏文件放入以下路径：

```text
work/originals/
├── emily-is-away/
│   ├── macos/
│   ├── windows/
│   └── linux/
└── emily-is-away-too/
    ├── macos/
    ├── windows/
    └── linux/
```

平台目录内部可以保留原始游戏结构。工具会递归查找 `Managed/Assembly-CSharp.dll`；如果 Depot 还附带另一款 Unity 游戏，则选择距离平台根目录最近且唯一的 Data 目录。

### 提取与检查文本

在项目根目录运行：

```bash
dotnet run --project src/Localizer.csproj -- extract emily-is-away macos
dotnet run --project src/Localizer.csproj -- check emily-is-away

dotnet run --project src/Localizer.csproj -- extract emily-is-away-too macos
dotnet run --project src/Localizer.csproj -- check emily-is-away-too
```

### 验证 Emily Is Away 与 Emily Is Away Too 三平台程序集

准备 *Emily Is Away* 与 *Emily Is Away Too* 的 macOS、Windows 和 Linux 原版后，运行以下命令，确认三份 *Emily Is Away* 程序集相互一致、三份 *Emily Is Away Too* 程序集相互一致，包括提取出的字符串集合与 `#US` 字符串堆：

```bash
dotnet run --project src/Localizer.csproj -- verify emily-is-away
dotnet run --project src/Localizer.csproj -- verify emily-is-away-too
```

### 生成 Emily Is Away Too 字体资源

*Emily Is Away Too* 使用 TextMesh Pro 字体资源。修改 `font.ttf`、程序集翻译或 Unity 场景翻译后，运行：

```bash
dotnet run --project src/Localizer.csproj -- generate-font emily-is-away-too zh-CN macos
```

生成器读取：

```text
assets/fonts/emily-is-away-too/zh-CN/font.ttf
catalog/emily-is-away-too/
locales/emily-is-away-too/zh-CN/
work/originals/emily-is-away-too/macos/
```

并生成：

```text
assets/fonts/emily-is-away-too/zh-CN/metrics.json
assets/fonts/emily-is-away-too/zh-CN/atlas-alpha8.bin.gz
```

生成过程会保留原版 TextMesh Pro 英文字形，并补充 `catalog/` 与 `locales/` 中全部文本需要的字形。

### 生成替换包

以下命令分别生成 *Emily Is Away* 与 *Emily Is Away Too* 的 macOS、Windows 和 Linux 替换包：

```bash
dotnet run --project src/Localizer.csproj -- build emily-is-away zh-CN macos
dotnet run --project src/Localizer.csproj -- build emily-is-away zh-CN windows
dotnet run --project src/Localizer.csproj -- build emily-is-away zh-CN linux

dotnet run --project src/Localizer.csproj -- build emily-is-away-too zh-CN macos
dotnet run --project src/Localizer.csproj -- build emily-is-away-too zh-CN windows
dotnet run --project src/Localizer.csproj -- build emily-is-away-too zh-CN linux
```

`build` 命令先将代码译文写入 `Assembly-CSharp.dll`，再按下列说明处理 *Emily Is Away* 或 *Emily Is Away Too* 的 Unity 资源：

- *Emily Is Away*：将 `assets/fonts/emily-is-away/<语言>/font.ttf` 写入 `sharedassets0.assets`，再将 `unity-strings.json` 译文写入 `level0`、`level1` 和 `level2`。
- *Emily Is Away Too*：将 `metrics.json` 和 `atlas-alpha8.bin.gz` 写入 `resources.assets`，并将 `unity-strings.json` 译文写入 `level*`。

AssetsTools.NET 的类型数据库与 MonoBehaviour 读取扩展位于 `lib/AssetsTools.NET/`。

生成结果位于：

```text
dist/<游戏 ID>/<语言>/<平台>/
```

## 致谢

- [AssetsTools.NET](https://www.nuget.org/packages/AssetsTools.NET/)
- [Mono.Cecil](https://www.nuget.org/packages/Mono.Cecil/)
- [StbTrueTypeSharp](https://www.nuget.org/packages/StbTrueTypeSharp/)
- [Fusion Pixel Font](https://github.com/TakWolf/fusion-pixel-font)
