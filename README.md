# Emily Is Away Community Localization

**English** | [简体中文](README.zh-CN.md)

Localization project for *Emily Is Away*, with support for Windows, macOS, and Linux.

## Languages

- Simplified Chinese (`zh-CN`)

## Installation

- macOS: [`Assembly-CSharp.dll`](dist/zh-CN/macos/Assembly-CSharp.dll) · [`sharedassets0.assets`](dist/zh-CN/macos/sharedassets0.assets)
- Windows: [`Assembly-CSharp.dll`](dist/zh-CN/windows/Assembly-CSharp.dll) · [`sharedassets0.assets`](dist/zh-CN/windows/sharedassets0.assets)
- Linux: [`Assembly-CSharp.dll`](dist/zh-CN/linux/Assembly-CSharp.dll) · [`sharedassets0.assets`](dist/zh-CN/linux/sharedassets0.assets)

Back up the original files, then copy both files from `dist/<locale>/<platform>/` into the matching game directory:

- `Assembly-CSharp.dll`: replace the file under the game's `Managed` directory.
- `sharedassets0.assets`: replace the file under the game's data directory.

## Translating

English source strings are stored in `catalog/strings.json`. Translations are stored in `locales/<locale>/strings.json`.

Some catalog entries are internal identifiers and should not be translated without checking their usage.

## Building

### Requirements

- .NET 10 SDK
- Your own copy of the game for each platform you want to build

Place the original game files in the following structure:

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

### Extracting strings

Run the following command from the repository root:

```bash
dotnet run --project Localizer.csproj --artifacts-path work/build -- extract
```

This reads the macOS `Assembly-CSharp.dll` by default and writes the English catalog to `catalog/strings.json`. To use another assembly or output file, pass both paths after `extract`.

After updating the original game files, check whether the catalog is still current:

```bash
dotnet run --project Localizer.csproj --artifacts-path work/build -- check
```

If all three platform copies are available, verify that they contain the same source strings:

```bash
dotnet run --project Localizer.csproj --artifacts-path work/build -- verify
```

Add translations to `locales/<locale>/strings.json` before building.

### Building replacement packages

Build each platform separately:

```bash
dotnet run --project Localizer.csproj --artifacts-path work/build -- build zh-CN macos
dotnet run --project Localizer.csproj --artifacts-path work/build -- build zh-CN windows
dotnet run --project Localizer.csproj --artifacts-path work/build -- build zh-CN linux
```

The tool rewrites the strings in `Assembly-CSharp.dll`. If `assets/fonts/<locale>.ttf` exists, it also embeds that font into `sharedassets0.assets`.

Generated files are written to separate platform directories:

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

Each platform directory is one replacement package. Keep the packages separate because their Unity asset files are platform-specific.

## Credits

- [AssetsTools.NET](https://www.nuget.org/packages/AssetsTools.NET/)
- [Mono.Cecil](https://www.nuget.org/packages/Mono.Cecil/)
- [Fusion Pixel Font](https://github.com/TakWolf/fusion-pixel-font)
