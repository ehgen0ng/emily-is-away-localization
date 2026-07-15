# Emily Is Away Community Localization

[English](README.md) | **简体中文**

《Emily Is Away》的多语言本地化项目，支持 Windows、macOS 和 Linux。

## 语言

- 简体中文（`zh-CN`）

## 安装

- macOS：[`Assembly-CSharp.dll`](dist/zh-CN/macos/Assembly-CSharp.dll) · [`sharedassets0.assets`](dist/zh-CN/macos/sharedassets0.assets)
- Windows：[`Assembly-CSharp.dll`](dist/zh-CN/windows/Assembly-CSharp.dll) · [`sharedassets0.assets`](dist/zh-CN/windows/sharedassets0.assets)
- Linux：[`Assembly-CSharp.dll`](dist/zh-CN/linux/Assembly-CSharp.dll) · [`sharedassets0.assets`](dist/zh-CN/linux/sharedassets0.assets)

请先备份原文件，再将 `dist/<语言>/<平台>/` 中的两个文件复制到对应游戏目录：

- `Assembly-CSharp.dll`：覆盖游戏 `Managed` 目录中的同名文件。
- `sharedassets0.assets`：覆盖游戏数据目录中的同名文件。

## 翻译

英文原文位于 `catalog/strings.json`，译文位于 `locales/<语言>/strings.json`。

目录中也包含部分内部标识符，确认用途前不要直接翻译。

## 构建

### 准备环境

- .NET 10 SDK
- 需要构建的平台所对应的原版游戏文件

将原版游戏文件放入以下目录：

```text
work/originals/
├── macos/emily is away.app/Contents/Resources/Data/
│   ├── Managed/Assembly-CSharp.dll
│   └── sharedassets0.assets
├── windows/emily is away_Data/
│   ├── Managed/Assembly-CSharp.dll
│   └── sharedassets0.assets
└── linux/emily is away_Data/
    ├── Managed/Assembly-CSharp.dll
    └── sharedassets0.assets
```

### 提取文本

在项目根目录运行：

```bash
dotnet run --project Localizer.csproj --artifacts-path work/build -- extract
```

默认从 macOS 的 `Assembly-CSharp.dll` 提取英文文本，并写入 `catalog/strings.json`。如需指定其他程序集或输出文件，可在 `extract` 后依次传入两个路径。

更新原版游戏文件后，可检查现有目录是否仍为最新：

```bash
dotnet run --project Localizer.csproj --artifacts-path work/build -- check
```

如果已准备三平台原版，可验证三者的英文文本是否一致：

```bash
dotnet run --project Localizer.csproj --artifacts-path work/build -- verify
```

构建前，将译文填写到 `locales/<语言>/strings.json`。

### 生成替换包

三个平台需要分别构建：

```bash
dotnet run --project Localizer.csproj --artifacts-path work/build -- build zh-CN macos
dotnet run --project Localizer.csproj --artifacts-path work/build -- build zh-CN windows
dotnet run --project Localizer.csproj --artifacts-path work/build -- build zh-CN linux
```

工具会将译文写入 `Assembly-CSharp.dll`。如果存在 `assets/fonts/<语言>.ttf`，还会将该字体写入 `sharedassets0.assets`。

生成结果按平台分别存放：

```text
dist/zh-CN/
├── macos/
│   ├── Assembly-CSharp.dll
│   └── sharedassets0.assets
├── windows/
│   ├── Assembly-CSharp.dll
│   └── sharedassets0.assets
└── linux/
    ├── Assembly-CSharp.dll
    └── sharedassets0.assets
```

每个平台目录就是一份替换包。各平台的 Unity 资源文件不同，不要合并或混用。

## 致谢

- [AssetsTools.NET](https://www.nuget.org/packages/AssetsTools.NET/)
- [Mono.Cecil](https://www.nuget.org/packages/Mono.Cecil/)
- [Fusion Pixel Font](https://github.com/TakWolf/fusion-pixel-font)
