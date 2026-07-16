# Emily Is Away Series Community Localization

**English** | [简体中文](README.zh-CN.md)

Community localization project for the *Emily Is Away* series on Windows, macOS, and Linux.

## Languages

- Simplified Chinese (`zh-CN`)

## Supported games

| Game ID | Game | Platforms |
| --- | --- | --- |
| `emily-is-away` | *Emily Is Away* | Windows, macOS, Linux |
| `emily-is-away-too` | *Emily Is Away Too* | Windows, macOS, Linux |

## Reference game builds

### Emily Is Away

The replacement files are built for Steam public Build ID `6565354`, published on `2021-04-22`.

| Platform | Depot ID | Manifest ID |
| --- | --- | --- |
| Windows | `417861` | `4561235979045053570` |
| macOS | `417862` | `8379438066850904767` |
| Linux | `417863` | `1262150709753568877` |

### Emily Is Away Too

The replacement files are built for Steam public Build ID `6565616`, published on `2021-04-22`.

| Platform | Depot ID | Manifest ID |
| --- | --- | --- |
| Windows | `523781` | `852571854959755491` |
| macOS | `523782` | `4312305818811120470` |
| Linux | `523783` | `2457903101054137375` |

## Installation

### Emily Is Away

- macOS: [`Assembly-CSharp.dll`](dist/emily-is-away/zh-CN/macos/Assembly-CSharp.dll) · [`sharedassets0.assets`](dist/emily-is-away/zh-CN/macos/sharedassets0.assets) · [`level0`](dist/emily-is-away/zh-CN/macos/level0) · [`level1`](dist/emily-is-away/zh-CN/macos/level1) · [`level2`](dist/emily-is-away/zh-CN/macos/level2)
- Windows: [`Assembly-CSharp.dll`](dist/emily-is-away/zh-CN/windows/Assembly-CSharp.dll) · [`sharedassets0.assets`](dist/emily-is-away/zh-CN/windows/sharedassets0.assets) · [`level0`](dist/emily-is-away/zh-CN/windows/level0) · [`level1`](dist/emily-is-away/zh-CN/windows/level1) · [`level2`](dist/emily-is-away/zh-CN/windows/level2)
- Linux: [`Assembly-CSharp.dll`](dist/emily-is-away/zh-CN/linux/Assembly-CSharp.dll) · [`sharedassets0.assets`](dist/emily-is-away/zh-CN/linux/sharedassets0.assets) · [`level0`](dist/emily-is-away/zh-CN/linux/level0) · [`level1`](dist/emily-is-away/zh-CN/linux/level1) · [`level2`](dist/emily-is-away/zh-CN/linux/level2)

### Emily Is Away Too

- macOS: [`Assembly-CSharp.dll`](dist/emily-is-away-too/zh-CN/macos/Assembly-CSharp.dll) · [`resources.assets`](dist/emily-is-away-too/zh-CN/macos/resources.assets) · [`level1`](dist/emily-is-away-too/zh-CN/macos/level1) · [`level2`](dist/emily-is-away-too/zh-CN/macos/level2) · [`level3`](dist/emily-is-away-too/zh-CN/macos/level3) · [`level4`](dist/emily-is-away-too/zh-CN/macos/level4)
- Windows: [`Assembly-CSharp.dll`](dist/emily-is-away-too/zh-CN/windows/Assembly-CSharp.dll) · [`resources.assets`](dist/emily-is-away-too/zh-CN/windows/resources.assets) · [`level1`](dist/emily-is-away-too/zh-CN/windows/level1) · [`level2`](dist/emily-is-away-too/zh-CN/windows/level2) · [`level3`](dist/emily-is-away-too/zh-CN/windows/level3) · [`level4`](dist/emily-is-away-too/zh-CN/windows/level4)
- Linux: [`Assembly-CSharp.dll`](dist/emily-is-away-too/zh-CN/linux/Assembly-CSharp.dll) · [`resources.assets`](dist/emily-is-away-too/zh-CN/linux/resources.assets) · [`level1`](dist/emily-is-away-too/zh-CN/linux/level1) · [`level2`](dist/emily-is-away-too/zh-CN/linux/level2) · [`level3`](dist/emily-is-away-too/zh-CN/linux/level3) · [`level4`](dist/emily-is-away-too/zh-CN/linux/level4)

Back up the original files, then copy files from `dist/<game-id>/<locale>/<platform>/` into the matching *Emily Is Away* or *Emily Is Away Too* installation:

- `Assembly-CSharp.dll`: replace the file under the selected title's `Managed` directory.
- Unity `.assets` and `level*` files: replace files with the same names under the selected title's Data directory.

## Translating

*Emily Is Away* and *Emily Is Away Too* have isolated catalog and locale directories. String IDs must not be shared between them. `strings.json` comes from assembly code. `unity-strings.json` comes from serialized NGUI labels in *Emily Is Away* and serialized TextMesh Pro text in *Emily Is Away Too*:

```text
catalog/<game-id>/strings.json
catalog/<game-id>/unity-strings.json
locales/<game-id>/<locale>/strings.json
locales/<game-id>/<locale>/unity-strings.json
```

Current paths:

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

## Source layout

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

## Building

### Requirements

- .NET 10 SDK
- Steam game files for each platform you want to process

Place the Steam game files under these paths:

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

The original game layout can remain under each platform directory. The tool recursively finds `Managed/Assembly-CSharp.dll`; if a depot contains an additional Unity game, it selects the unique Data directory nearest to the platform root.

### Extracting and checking strings

Run these commands from the repository root:

```bash
dotnet run --project src/Localizer.csproj -- extract emily-is-away macos
dotnet run --project src/Localizer.csproj -- check emily-is-away

dotnet run --project src/Localizer.csproj -- extract emily-is-away-too macos
dotnet run --project src/Localizer.csproj -- check emily-is-away-too
```

### Verifying Emily Is Away and Emily Is Away Too assemblies

After preparing the macOS, Windows, and Linux copies of *Emily Is Away* and *Emily Is Away Too*, run these commands to confirm that the three *Emily Is Away* assemblies match one another and that the three *Emily Is Away Too* assemblies match one another in extracted strings and the `#US` heap:

```bash
dotnet run --project src/Localizer.csproj -- verify emily-is-away
dotnet run --project src/Localizer.csproj -- verify emily-is-away-too
```

### Generating font assets for Emily Is Away Too

*Emily Is Away Too* uses TextMesh Pro font assets. Run this command after changing `font.ttf`, assembly translations, or serialized Unity scene translations:

```bash
dotnet run --project src/Localizer.csproj -- generate-font emily-is-away-too zh-CN macos
```

The generator reads:

```text
assets/fonts/emily-is-away-too/zh-CN/font.ttf
catalog/emily-is-away-too/
locales/emily-is-away-too/zh-CN/
work/originals/emily-is-away-too/macos/
```

and writes:

```text
assets/fonts/emily-is-away-too/zh-CN/metrics.json
assets/fonts/emily-is-away-too/zh-CN/atlas-alpha8.bin.gz
```

It preserves the original TextMesh Pro Latin glyphs and adds every glyph required by all text under `catalog/` and `locales/`.

### Building replacement packages

These commands build the macOS, Windows, and Linux packages for *Emily Is Away* and *Emily Is Away Too*:

```bash
dotnet run --project src/Localizer.csproj -- build emily-is-away zh-CN macos
dotnet run --project src/Localizer.csproj -- build emily-is-away zh-CN windows
dotnet run --project src/Localizer.csproj -- build emily-is-away zh-CN linux

dotnet run --project src/Localizer.csproj -- build emily-is-away-too zh-CN macos
dotnet run --project src/Localizer.csproj -- build emily-is-away-too zh-CN windows
dotnet run --project src/Localizer.csproj -- build emily-is-away-too zh-CN linux
```

The `build` command first rewrites code strings in `Assembly-CSharp.dll`, then performs the Unity resource work listed below for *Emily Is Away* or *Emily Is Away Too*:

- *Emily Is Away*: writes `assets/fonts/emily-is-away/<locale>/font.ttf` into `sharedassets0.assets`, then writes `unity-strings.json` translations into `level0`, `level1`, and `level2`.
- *Emily Is Away Too*: writes `metrics.json` and `atlas-alpha8.bin.gz` into `resources.assets`, then writes `unity-strings.json` translations into the `level*` files.

The AssetsTools.NET class database and MonoBehaviour reader extension live under `lib/AssetsTools.NET/`.

Generated files are written to:

```text
dist/<game-id>/<locale>/<platform>/
```

## Credits

- [AssetsTools.NET](https://www.nuget.org/packages/AssetsTools.NET/)
- [Mono.Cecil](https://www.nuget.org/packages/Mono.Cecil/)
- [StbTrueTypeSharp](https://www.nuget.org/packages/StbTrueTypeSharp/)
- [Fusion Pixel Font](https://github.com/TakWolf/fusion-pixel-font)
