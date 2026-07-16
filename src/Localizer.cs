using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;

return LocalizerApp.Run(args);

internal static class LocalizerApp
{
    private static readonly JsonWriterOptions JsonOptions = new()
    {
        Indented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static int Run(string[] args)
    {
        try
        {
            var root = FindProjectRoot();
            var command = args.Length == 0 ? "help" : args[0].ToLowerInvariant();
            var commandArgs = args.Skip(1).ToArray();

            return command switch
            {
                "extract" => Extract(root, commandArgs),
                "check" => Check(root, commandArgs),
                "verify" => Verify(root, commandArgs),
                "usage" => Usage(root, commandArgs),
                "generate-font" => GenerateFont(root, commandArgs),
                "build" => Build(root, commandArgs),
                "help" or "--help" or "-h" => ShowHelp(),
                _ => throw new LocalizerException($"Unknown command: {command}"),
            };
        }
        catch (Exception exception) when (
            exception is LocalizerException
                or IOException
                or UnauthorizedAccessException
                or JsonException
                or OverflowException
        )
        {
            Console.Error.WriteLine($"Error: {exception.Message}");
            return 1;
        }
    }

    private static int Extract(string root, string[] args)
    {
        if (args.Length is < 1 or > 3)
        {
            throw new LocalizerException(
                "extract requires a game ID and optionally accepts a platform and output JSON path"
            );
        }

        var profile = GameProfile.Load(root, args[0]);
        var platform = profile.ResolvePlatform(args.Length >= 2 ? args[1] : null);
        var paths = new GamePaths(root, profile, platform);
        var outputPath = args.Length == 3
            ? Path.GetFullPath(args[2], Environment.CurrentDirectory)
            : paths.CatalogPath;
        var catalog = CatalogReader.Build(paths.AssemblyPath);
        WriteAtomically(outputPath, Render(catalog));
        Console.WriteLine(
            $"{profile.Id}/{platform}: extracted {catalog.Strings.Count} strings to {outputPath}"
        );

        var unityTextAssets =
            profile.Platforms[platform].UnityTextAssets;
        if (unityTextAssets.Count != 0)
        {
            var unityCatalog = UnityTextCatalogReader.Build(
                paths.DataDirectory,
                paths.ManagedDirectory,
                paths.UnityClassDatabasePath,
                unityTextAssets
            );
            WriteAtomically(
                paths.UnityCatalogPath,
                UnityTextCatalogReader.Render(unityCatalog)
            );
            Console.WriteLine(
                $"{profile.Id}/{platform}: extracted "
                    + $"{unityCatalog.Strings.Count} Unity text strings to "
                    + paths.UnityCatalogPath
            );
        }
        return 0;
    }

    private static int Check(string root, string[] args)
    {
        if (args.Length is < 1 or > 2)
        {
            throw new LocalizerException(
                "check requires a game ID and optionally accepts a catalog JSON path"
            );
        }

        var profile = GameProfile.Load(root, args[0]);
        if (args.Length == 2 && profile.Platforms.ContainsKey(args[1]))
        {
            throw new LocalizerException(
                $"check always uses default_platform '{profile.DefaultPlatform}'; "
                    + $"run 'verify {profile.Id}' to compare platforms"
            );
        }

        var platform = profile.DefaultPlatform;
        var paths = new GamePaths(root, profile, platform);
        var outputPath = args.Length == 2
            ? Path.GetFullPath(args[1], Environment.CurrentDirectory)
            : paths.CatalogPath;
        if (!File.Exists(outputPath))
        {
            throw new LocalizerException($"Catalog file not found: {outputPath}");
        }

        var expected = Render(CatalogReader.Build(paths.AssemblyPath));
        var actual = File.ReadAllText(outputPath, Encoding.UTF8);
        if (!string.Equals(actual, expected, StringComparison.Ordinal))
        {
            throw new LocalizerException($"Catalog is out of date: {outputPath}");
        }

        var unityTextAssets =
            profile.Platforms[platform].UnityTextAssets;
        if (unityTextAssets.Count != 0)
        {
            if (!File.Exists(paths.UnityCatalogPath))
            {
                throw new LocalizerException(
                    $"Unity text catalog file not found: "
                        + paths.UnityCatalogPath
                );
            }

            var expectedUnityCatalog = UnityTextCatalogReader.Render(
                UnityTextCatalogReader.Build(
                    paths.DataDirectory,
                    paths.ManagedDirectory,
                    paths.UnityClassDatabasePath,
                    unityTextAssets
                )
            );
            var actualUnityCatalog = File.ReadAllText(
                paths.UnityCatalogPath,
                Encoding.UTF8
            );
            if (
                !string.Equals(
                    actualUnityCatalog,
                    expectedUnityCatalog,
                    StringComparison.Ordinal
                )
            )
            {
                throw new LocalizerException(
                    $"Unity text catalog is out of date: "
                        + paths.UnityCatalogPath
                );
            }
        }

        Console.WriteLine($"{profile.Id}/{platform}: catalog check passed");
        return 0;
    }

    private static int Verify(string root, string[] args)
    {
        if (args.Length != 1)
        {
            throw new LocalizerException("verify requires exactly one game ID");
        }

        var profile = GameProfile.Load(root, args[0]);
        var assemblyPaths = profile.Platforms.Keys.ToDictionary(
            platform => platform,
            platform => new GamePaths(root, profile, platform).AssemblyPath,
            StringComparer.Ordinal
        );

        var catalogs = assemblyPaths.ToDictionary(
            item => item.Key,
            item => CatalogReader.Build(item.Value),
            StringComparer.Ordinal
        );
        var reference = catalogs[profile.DefaultPlatform];
        var failed = false;

        foreach (var (platform, catalog) in catalogs)
        {
            var stringsEqual = reference.Strings.SequenceEqual(catalog.Strings);
            var heapEqual = string.Equals(
                reference.Meta.UserStringsSha256,
                catalog.Meta.UserStringsSha256,
                StringComparison.Ordinal
            );
            Console.WriteLine(
                $"{platform}: count={catalog.Strings.Count}, "
                    + $"strings_equal={stringsEqual}, heap_equal={heapEqual}"
            );
            failed |= !stringsEqual || !heapEqual;
        }

        if (failed)
        {
            throw new LocalizerException($"Platform strings differ for {profile.DisplayName}");
        }

        Console.WriteLine(
            $"Platform string verification passed for {profile.DisplayName}; "
                + $"{profile.DefaultPlatform} is the default reference"
        );
        return 0;
    }

    private static int Usage(string root, string[] args)
    {
        if (args.Length is < 2 or > 3)
        {
            throw new LocalizerException(
                "usage requires a game ID and string ID and optionally accepts a platform"
            );
        }

        var profile = GameProfile.Load(root, args[0]);
        var id = args[1];
        var platform = profile.ResolvePlatform(args.Length == 3 ? args[2] : null);
        var paths = new GamePaths(root, profile, platform);
        var catalog = CatalogReader.Build(paths.AssemblyPath);
        if (!catalog.Strings.TryGetValue(id, out var text))
        {
            throw new LocalizerException($"String ID not found: {id}");
        }

        var usages = CecilAssembly.FindUsages(paths.AssemblyPath, text);
        Console.WriteLine($"{id}: {EscapeForConsole(text)}");
        foreach (var usage in usages)
        {
            Console.WriteLine($"  {usage.Method} IL_{usage.Offset:X4}");
        }

        if (usages.Count == 0)
        {
            throw new LocalizerException("The string is not used by any ldstr instruction");
        }

        return 0;
    }

    private static int GenerateFont(string root, string[] args)
    {
        if (args.Length is < 1 or > 3)
        {
            throw new LocalizerException(
                "generate-font requires a game ID and optionally accepts a locale and platform"
            );
        }

        var profile = GameProfile.Load(root, args[0]);
        var locale = args.Length >= 2
            ? ValidateLocale(args[1])
            : "zh-CN";
        var platform = profile.ResolvePlatform(
            args.Length >= 3 ? args[2] : null
        );
        var platformProfile = profile.Platforms[platform];
        var target =
            platformProfile.TextMeshProFont
            ?? throw new LocalizerException(
                $"TextMesh Pro font generation is not configured for "
                    + $"{profile.Id}/{platform}"
            );
        var paths = new GamePaths(root, profile, platform);

        var catalog = TranslationReader.Read(paths.CatalogPath);
        var translations = TranslationReader.Read(
            paths.LocaleStringsPath(locale)
        );
        TranslationValidator.ValidateProtectedStrings(
            profile,
            catalog,
            translations
        );
        TranslationValidator.ValidateCatalogEntries(
            "Assembly",
            catalog,
            translations
        );
        var requiredTexts = catalog.Values
            .Concat(translations.Values)
            .ToList();

        if (platformProfile.UnityTextAssets.Count != 0)
        {
            var unityCatalog = TranslationReader.Read(
                paths.UnityCatalogPath
            );
            var unityTranslations = TranslationReader.Read(
                paths.LocaleUnityStringsPath(locale)
            );
            TranslationValidator.ValidateCatalogEntries(
                "Unity text",
                unityCatalog,
                unityTranslations
            );
            requiredTexts.AddRange(unityCatalog.Values);
            requiredTexts.AddRange(unityTranslations.Values);
        }

        var result = TextMeshProFontGenerator.Generate(
            paths.SourceAssetPath(target.AssetFile),
            paths.UnityFontPath(locale),
            paths.TextMeshProFontMetricsPath(locale),
            paths.TextMeshProFontAtlasPath(locale),
            paths.UnityClassDatabasePath,
            paths.ManagedDirectory,
            target,
            requiredTexts
        );
        Console.WriteLine(
            $"{profile.Id}/{platform}/{locale}: preserved "
                + $"{result.SourceGlyphCount} original glyphs and generated "
                + $"{result.GeneratedGlyphCount} glyphs"
        );
        Console.WriteLine(
            $"TextMesh Pro font: {result.GlyphCount} glyphs, "
                + $"{result.AtlasWidth}x{result.AtlasHeight}"
        );
        Console.WriteLine(
            $"Metrics: {paths.TextMeshProFontMetricsPath(locale)}"
        );
        Console.WriteLine($"SHA-256: {result.MetricsSha256}");
        Console.WriteLine(
            $"Atlas: {paths.TextMeshProFontAtlasPath(locale)}"
        );
        Console.WriteLine($"SHA-256: {result.AtlasSha256}");
        return 0;
    }

    private static int Build(string root, string[] args)
    {
        if (args.Length is < 1 or > 4)
        {
            throw new LocalizerException(
                "build requires a game ID and optionally accepts a locale, platform, and output DLL path"
            );
        }

        var profile = GameProfile.Load(root, args[0]);
        if (!profile.BuildEnabled)
        {
            throw new LocalizerException(
                $"Complete patch builds are not enabled for {profile.DisplayName}"
            );
        }

        var locale = args.Length >= 2 ? ValidateLocale(args[1]) : "zh-CN";
        var platform = profile.ResolvePlatform(args.Length >= 3 ? args[2] : null);
        if (!profile.Platforms[platform].HasPatchTargets)
        {
            throw new LocalizerException(
                $"Patch targets are not configured for "
                    + $"{profile.Id}/{platform}"
            );
        }

        var paths = new GamePaths(root, profile, platform);
        var localePath = paths.LocaleStringsPath(locale);
        var outputPath = args.Length >= 4
            ? Path.GetFullPath(args[3], Environment.CurrentDirectory)
            : paths.DistAssemblyPath(locale);

        var catalog = CatalogReader.Build(paths.AssemblyPath);
        var translations = TranslationReader.Read(localePath);
        TranslationValidator.ValidateProtectedStrings(
            profile,
            catalog.Strings,
            translations
        );
        var unityTextAssets =
            profile.Platforms[platform].UnityTextAssets;
        UnityTextCatalog? unityCatalog = null;
        IReadOnlyDictionary<string, string> unityTranslations =
            new SortedDictionary<string, string>(
                StringComparer.Ordinal
            );
        if (unityTextAssets.Count != 0)
        {
            unityCatalog = UnityTextCatalogReader.Build(
                paths.DataDirectory,
                paths.ManagedDirectory,
                paths.UnityClassDatabasePath,
                unityTextAssets
            );
            unityTranslations = TranslationReader.Read(
                paths.LocaleUnityStringsPath(locale)
            );
            TranslationValidator.ValidateCatalogEntries(
                "Unity text",
                unityCatalog.Strings,
                unityTranslations
            );
        }

        var result = AssemblyRewriter.Rewrite(
            paths.AssemblyPath,
            outputPath,
            catalog.Strings,
            translations
        );

        Console.WriteLine(
            $"{profile.Id}/{platform}/{locale}: "
                + $"wrote {result.TranslatedStringCount} translated strings and "
                + $"replaced {result.ReplacementCount} ldstr instructions"
        );
        Console.WriteLine($"Assembly verification: {result.LiteralCount} ldstr instructions");
        Console.WriteLine($"Output: {outputPath}");
        Console.WriteLine($"SHA-256: {result.Sha256}");

        var fontTarget = profile.Platforms[platform].UnityFont;
        if (fontTarget is not null)
        {
            var outputDirectory = Path.GetDirectoryName(outputPath)!;
            var assetsOutputPath = Path.Combine(
                outputDirectory,
                fontTarget.AssetFile
            );
            var fontResult = UnityFontRewriter.Rewrite(
                paths.SourceAssetPath(fontTarget.AssetFile),
                assetsOutputPath,
                paths.UnityFontPath(locale),
                paths.UnityClassDatabasePath,
                fontTarget.PathId
            );
            Console.WriteLine(
                $"Font: {fontResult.FontName} "
                    + $"{fontResult.OriginalFontBytes} -> {fontResult.NewFontBytes} bytes"
            );
            Console.WriteLine($"Output: {assetsOutputPath}");
            Console.WriteLine($"SHA-256: {fontResult.Sha256}");
        }

        var textMeshProFontTarget =
            profile.Platforms[platform].TextMeshProFont;
        if (textMeshProFontTarget is not null)
        {
            var outputDirectory = Path.GetDirectoryName(outputPath)!;
            var assetsOutputPath = Path.Combine(
                outputDirectory,
                textMeshProFontTarget.AssetFile
            );
            var textMeshProFontResult = TextMeshProFontRewriter.Rewrite(
                paths.SourceAssetPath(textMeshProFontTarget.AssetFile),
                assetsOutputPath,
                paths.TextMeshProFontMetricsPath(locale),
                paths.TextMeshProFontAtlasPath(locale),
                paths.UnityClassDatabasePath,
                paths.ManagedDirectory,
                textMeshProFontTarget,
                translations.Values.Concat(
                    unityTranslations.Values
                )
            );
            Console.WriteLine(
                $"TextMesh Pro font: "
                    + $"{textMeshProFontResult.GlyphCount} glyphs, "
                    + $"{textMeshProFontResult.AtlasWidth}x"
                    + $"{textMeshProFontResult.AtlasHeight}"
            );
            Console.WriteLine($"Output: {assetsOutputPath}");
            Console.WriteLine(
                $"SHA-256: {textMeshProFontResult.Sha256}"
            );
        }

        if (unityCatalog is not null)
        {
            foreach (var assetFile in unityTextAssets)
            {
                var selectedTranslations =
                    UnityTextAssetRewriter.SelectTranslations(
                        assetFile,
                        unityTranslations
                    );
                if (selectedTranslations.Count == 0)
                {
                    continue;
                }

                var assetsOutputPath = paths.DistAssetPath(
                    locale,
                    assetFile
                );
                if (args.Length >= 4)
                {
                    assetsOutputPath = Path.Combine(
                        Path.GetDirectoryName(outputPath)!,
                        assetFile
                    );
                }

                var unityTextResult =
                    UnityTextAssetRewriter.Rewrite(
                        paths.SourceAssetPath(assetFile),
                        assetsOutputPath,
                        assetFile,
                        paths.ManagedDirectory,
                        paths.UnityClassDatabasePath,
                        unityCatalog.Strings,
                        selectedTranslations
                    );
                Console.WriteLine(
                    $"Unity text: {assetFile}, "
                        + $"{unityTextResult.ReplacementCount} replacements"
                );
                Console.WriteLine($"Output: {assetsOutputPath}");
                Console.WriteLine(
                    $"SHA-256: {unityTextResult.Sha256}"
                );
            }
        }
        return 0;
    }

    private static int ShowHelp()
    {
        Console.WriteLine(
            """
            Usage:
              dotnet run --project src/Localizer.csproj -- extract       <game ID> [platform] [output JSON]
              dotnet run --project src/Localizer.csproj -- check         <game ID> [catalog JSON]
              dotnet run --project src/Localizer.csproj -- verify        <game ID>
              dotnet run --project src/Localizer.csproj -- usage         <game ID> <string ID> [platform]
              dotnet run --project src/Localizer.csproj -- generate-font <game ID> [locale] [platform]
              dotnet run --project src/Localizer.csproj -- build         <game ID> [locale] [platform] [output DLL]

            check always uses default_platform. Other commands use it when the platform is omitted.
            The locale defaults to zh-CN.
            Original files belong under work/originals/<game ID>/<platform>/; the tool discovers the Unity Data directory automatically.
            """
        );
        return 0;
    }

    private static string ValidateLocale(string locale)
    {
        if (
            string.IsNullOrWhiteSpace(locale)
            || locale.Any(
                character =>
                    !char.IsAsciiLetterOrDigit(character)
                    && character != '-'
                    && character != '_'
            )
        )
        {
            throw new LocalizerException($"Invalid locale: {locale}");
        }

        return locale;
    }

    private static string EscapeForConsole(string text) =>
        text.Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);

    private static string FindProjectRoot()
    {
        foreach (var candidate in ProjectRootCandidates())
        {
            if (
                Directory.Exists(Path.Combine(candidate, "work", "originals"))
                && Directory.Exists(Path.Combine(candidate, "catalog"))
                && Directory.Exists(Path.Combine(candidate, "profiles"))
            )
            {
                return candidate;
            }
        }

        throw new LocalizerException("Project root not found; run the tool from the repository directory");
    }

    private static IEnumerable<string> ProjectRootCandidates()
    {
        yield return Path.GetFullPath(Environment.CurrentDirectory);

        var sourceDirectory = Path.GetDirectoryName(SourceFilePath());
        if (!string.IsNullOrEmpty(sourceDirectory))
        {
            yield return Path.GetFullPath(sourceDirectory);
            var parentDirectory = Directory.GetParent(sourceDirectory);
            if (parentDirectory is not null)
            {
                yield return parentDirectory.FullName;
            }
        }
    }

    private static string SourceFilePath([CallerFilePath] string path = "") => path;

    private static string Render(Catalog catalog)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, JsonOptions))
        {
            writer.WriteStartObject();
            writer.WritePropertyName("meta");
            writer.WriteStartObject();
            writer.WriteNumber("version", catalog.Meta.Version);
            writer.WriteString("source_locale", catalog.Meta.SourceLocale);
            writer.WriteString("source_assembly", catalog.Meta.SourceAssembly);
            writer.WriteString(
                "source_assembly_sha256",
                catalog.Meta.SourceAssemblySha256
            );
            writer.WriteString("user_strings_sha256", catalog.Meta.UserStringsSha256);
            writer.WriteNumber("string_count", catalog.Meta.StringCount);
            writer.WriteString("id_format", catalog.Meta.IdFormat);
            writer.WriteEndObject();

            writer.WritePropertyName("strings");
            writer.WriteStartObject();
            foreach (var (id, text) in catalog.Strings)
            {
                writer.WriteString(id, text);
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private static void WriteAtomically(string path, string contents)
    {
        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(directory))
        {
            throw new LocalizerException($"Invalid output path: {path}");
        }

        Directory.CreateDirectory(directory);
        var temporaryPath = path + ".tmp";
        File.WriteAllText(temporaryPath, contents, new UTF8Encoding(false));
        File.Move(temporaryPath, path, true);
    }
}

static class CatalogReader
{
    public static Catalog Build(string assemblyPath)
    {
        if (!File.Exists(assemblyPath))
        {
            throw new LocalizerException($"DLL not found: {assemblyPath}");
        }

        var assembly = File.ReadAllBytes(assemblyPath);
        var heap = ManagedPeReader.ReadUserStringHeap(assembly);
        var strings = UserStringReader.Extract(heap);
        return new Catalog
        {
            Meta = new CatalogMeta
            {
                Version = 1,
                SourceLocale = "en-US",
                SourceAssembly = Path.GetFileName(assemblyPath),
                SourceAssemblySha256 = Sha256(assembly),
                UserStringsSha256 = Sha256(heap),
                StringCount = strings.Count,
                IdFormat = "us_<8-digit uppercase #US offset>",
            },
            Strings = strings,
        };
    }

    private static string Sha256(byte[] data) =>
        Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
}

static class TranslationReader
{
    public static SortedDictionary<string, string> Read(string path)
    {
        if (!File.Exists(path))
        {
            throw new LocalizerException($"Translation file not found: {path}");
        }

        using var document = JsonDocument.Parse(
            File.ReadAllBytes(path),
            new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
            }
        );
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new LocalizerException("Translation file root must be a JSON object");
        }

        if (
            !document.RootElement.TryGetProperty("strings", out var stringsElement)
            || stringsElement.ValueKind != JsonValueKind.Object
        )
        {
            throw new LocalizerException("Translation file must contain a strings object");
        }

        var translations = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in stringsElement.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.String)
            {
                throw new LocalizerException($"Translation value must be a string: {property.Name}");
            }

            if (!translations.TryAdd(property.Name, property.Value.GetString()!))
            {
                throw new LocalizerException($"Duplicate translation ID: {property.Name}");
            }
        }

        return translations;
    }
}

static class TranslationValidator
{
    public static void ValidateProtectedStrings(
        GameProfile profile,
        IReadOnlyDictionary<string, string> sourceStrings,
        IReadOnlyDictionary<string, string> translations
    )
    {
        foreach (var id in profile.ProtectedStringIds)
        {
            if (!sourceStrings.TryGetValue(id, out var sourceText))
            {
                throw new LocalizerException(
                    $"Protected string ID is not in the catalog: {profile.Id}/{id}"
                );
            }

            if (
                translations.TryGetValue(id, out var translatedText)
                && !string.Equals(
                    sourceText,
                    translatedText,
                    StringComparison.Ordinal
                )
            )
            {
                throw new LocalizerException(
                    $"Protected runtime string must remain unchanged: {id}"
                );
            }
        }
    }

    public static void ValidateCatalogEntries(
        string label,
        IReadOnlyDictionary<string, string> sourceStrings,
        IReadOnlyDictionary<string, string> translations
    )
    {
        var missingIds = translations.Keys.Where(
            id => !sourceStrings.ContainsKey(id)
        ).ToArray();
        if (missingIds.Length != 0)
        {
            throw new LocalizerException(
                $"{label} translation IDs are not in the catalog: "
                    + string.Join(", ", missingIds)
            );
        }
    }
}

static class CecilAssembly
{
    public static List<CecilStringUsage> FindUsages(string assemblyPath, string text)
    {
        using var resolver = CreateResolver(assemblyPath);
        using var assembly = Read(assemblyPath, resolver);
        var usages = new List<CecilStringUsage>();
        foreach (var method in Methods(assembly))
        {
            foreach (var instruction in method.Body.Instructions)
            {
                if (
                    instruction.OpCode.Code == Code.Ldstr
                    && instruction.Operand is string value
                    && string.Equals(value, text, StringComparison.Ordinal)
                )
                {
                    usages.Add(new CecilStringUsage(method.FullName, instruction.Offset));
                }
            }
        }

        return usages;
    }

    public static List<string> ReadLiteralStrings(string assemblyPath)
    {
        using var resolver = CreateResolver(assemblyPath);
        using var assembly = Read(assemblyPath, resolver);
        return ReadLiteralStrings(assembly);
    }

    public static List<string> ReadLiteralStrings(AssemblyDefinition assembly)
    {
        var strings = new List<string>();
        foreach (var method in Methods(assembly))
        {
            foreach (var instruction in method.Body.Instructions)
            {
                if (
                    instruction.OpCode.Code == Code.Ldstr
                    && instruction.Operand is string value
                )
                {
                    strings.Add(value);
                }
            }
        }

        return strings;
    }

    public static IEnumerable<MethodDefinition> Methods(AssemblyDefinition assembly)
    {
        foreach (var type in AllTypes(assembly))
        {
            foreach (var method in type.Methods)
            {
                if (method.HasBody)
                {
                    yield return method;
                }
            }
        }
    }

    public static IEnumerable<TypeDefinition> AllTypes(AssemblyDefinition assembly)
    {
        foreach (var module in assembly.Modules)
        {
            foreach (var type in Types(module.Types))
            {
                yield return type;
            }
        }
    }

    public static DefaultAssemblyResolver CreateResolver(string assemblyPath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(assemblyPath));
        if (string.IsNullOrEmpty(directory))
        {
            throw new LocalizerException($"Invalid DLL path: {assemblyPath}");
        }

        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(directory);
        return resolver;
    }

    public static AssemblyDefinition Read(
        string assemblyPath,
        IAssemblyResolver resolver
    ) =>
        AssemblyDefinition.ReadAssembly(
            assemblyPath,
            new ReaderParameters
            {
                AssemblyResolver = resolver,
                InMemory = true,
                ReadingMode = ReadingMode.Immediate,
                ReadSymbols = false,
            }
        );

    private static IEnumerable<TypeDefinition> Types(
        IEnumerable<TypeDefinition> roots
    )
    {
        foreach (var type in roots)
        {
            yield return type;
            foreach (var nestedType in Types(type.NestedTypes))
            {
                yield return nestedType;
            }
        }
    }
}

static class AssemblyRewriter
{
    public static RewriteResult Rewrite(
        string sourcePath,
        string outputPath,
        IReadOnlyDictionary<string, string> sourceStrings,
        IReadOnlyDictionary<string, string> translations
    )
    {
        sourcePath = Path.GetFullPath(sourcePath);
        outputPath = Path.GetFullPath(outputPath);
        if (string.Equals(sourcePath, outputPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new LocalizerException("Refusing to overwrite the original DLL in place");
        }

        var translationsBySource = new Dictionary<string, Translation>(
            StringComparer.Ordinal
        );
        foreach (var (id, translatedText) in translations)
        {
            if (!sourceStrings.TryGetValue(id, out var sourceText))
            {
                throw new LocalizerException($"Translation ID is not in the catalog: {id}");
            }

            if (
                !translationsBySource.TryAdd(
                    sourceText,
                    new Translation(id, translatedText)
                )
            )
            {
                throw new LocalizerException($"Catalog contains duplicate source text; cannot rewrite safely: {id}");
            }
        }

        using var resolver = CecilAssembly.CreateResolver(sourcePath);
        using var assembly = CecilAssembly.Read(sourcePath, resolver);
        if (assembly.Name.HasPublicKey)
        {
            throw new LocalizerException("Rewriting strong-name-signed assemblies is not supported");
        }

        var appliedIds = new HashSet<string>(StringComparer.Ordinal);
        var replacementCount = 0;
        foreach (var method in CecilAssembly.Methods(assembly))
        {
            foreach (var instruction in method.Body.Instructions)
            {
                if (
                    instruction.OpCode.Code != Code.Ldstr
                    || instruction.Operand is not string sourceText
                    || !translationsBySource.TryGetValue(
                        sourceText,
                        out var translation
                    )
                )
                {
                    continue;
                }

                instruction.Operand = translation.Text;
                appliedIds.Add(translation.Id);
                replacementCount++;
            }
        }

        var missingIds = translations.Keys.Where(id => !appliedIds.Contains(id)).ToArray();
        if (missingIds.Length != 0)
        {
            throw new LocalizerException(
                "The following translations were not found in ldstr instructions: "
                    + string.Join(", ", missingIds)
            );
        }

        var expectedStrings = CecilAssembly.ReadLiteralStrings(assembly);
        var outputDirectory = Path.GetDirectoryName(outputPath);
        if (string.IsNullOrEmpty(outputDirectory))
        {
            throw new LocalizerException($"Invalid output DLL path: {outputPath}");
        }

        Directory.CreateDirectory(outputDirectory);
        var temporaryPath =
            outputPath + $".{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            assembly.Write(
                temporaryPath,
                new WriterParameters { WriteSymbols = false }
            );
            var actualStrings = CecilAssembly.ReadLiteralStrings(temporaryPath);
            if (!expectedStrings.SequenceEqual(actualStrings, StringComparer.Ordinal))
            {
                throw new LocalizerException("Rewritten DLL string verification failed");
            }

            _ = CatalogReader.Build(temporaryPath);
            File.Move(temporaryPath, outputPath, true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }

        var outputBytes = File.ReadAllBytes(outputPath);
        var sha256 = Convert.ToHexString(SHA256.HashData(outputBytes)).ToLowerInvariant();
        return new RewriteResult(
            translations.Count,
            replacementCount,
            expectedStrings.Count,
            sha256
        );
    }

    private readonly record struct Translation(string Id, string Text);
}

readonly record struct CecilStringUsage(string Method, int Offset);

readonly record struct RewriteResult(
    int TranslatedStringCount,
    int ReplacementCount,
    int LiteralCount,
    string Sha256
);

static class ManagedPeReader
{
    public static byte[] ReadUserStringHeap(byte[] data)
    {
        RequireRange(data, 0, 0x40);
        if (data[0] != (byte)'M' || data[1] != (byte)'Z')
        {
            throw new LocalizerException("Input file is not a PE file");
        }

        var peOffset = ToInt(ReadUInt32(data, 0x3C));
        RequireRange(data, peOffset, 24);
        if (
            data[peOffset] != (byte)'P'
            || data[peOffset + 1] != (byte)'E'
            || data[peOffset + 2] != 0
            || data[peOffset + 3] != 0
        )
        {
            throw new LocalizerException("Missing PE signature");
        }

        var coffOffset = peOffset + 4;
        var sectionCount = ReadUInt16(data, coffOffset + 2);
        var optionalSize = ReadUInt16(data, coffOffset + 16);
        var optionalOffset = coffOffset + 20;
        var optionalMagic = ReadUInt16(data, optionalOffset);

        int dataDirectoryOffset;
        int directoryCountOffset;
        switch (optionalMagic)
        {
            case 0x10B:
                dataDirectoryOffset = optionalOffset + 96;
                directoryCountOffset = optionalOffset + 92;
                break;
            case 0x20B:
                dataDirectoryOffset = optionalOffset + 112;
                directoryCountOffset = optionalOffset + 108;
                break;
            default:
                throw new LocalizerException(
                    $"Unsupported PE optional header: 0x{optionalMagic:X}"
                );
        }

        if (ReadUInt32(data, directoryCountOffset) <= 14)
        {
            throw new LocalizerException("PE file has no CLR data directory");
        }

        var cliDirectoryOffset = dataDirectoryOffset + 14 * 8;
        var cliRva = ReadUInt32(data, cliDirectoryOffset);
        if (cliRva == 0)
        {
            throw new LocalizerException("PE file is not a managed .NET assembly");
        }

        var sections = new List<PeSection>(sectionCount);
        var sectionTableOffset = optionalOffset + optionalSize;
        for (var index = 0; index < sectionCount; index++)
        {
            var sectionOffset = sectionTableOffset + index * 40;
            RequireRange(data, sectionOffset, 40);
            sections.Add(
                new PeSection(
                    ReadUInt32(data, sectionOffset + 12),
                    ReadUInt32(data, sectionOffset + 8),
                    ReadUInt32(data, sectionOffset + 20),
                    ReadUInt32(data, sectionOffset + 16)
                )
            );
        }

        var cliOffset = RvaToFileOffset(cliRva, sections);
        if (ReadUInt32(data, cliOffset) < 0x48)
        {
            throw new LocalizerException("Incomplete CLR header");
        }

        var metadataRva = ReadUInt32(data, cliOffset + 8);
        var metadataOffset = RvaToFileOffset(metadataRva, sections);
        RequireRange(data, metadataOffset, 20);
        if (
            data[metadataOffset] != (byte)'B'
            || data[metadataOffset + 1] != (byte)'S'
            || data[metadataOffset + 2] != (byte)'J'
            || data[metadataOffset + 3] != (byte)'B'
        )
        {
            throw new LocalizerException("Missing CLR metadata signature");
        }

        var versionLength = ToInt(ReadUInt32(data, metadataOffset + 12));
        var streamHeaderOffset = Align4(
            checked(metadataOffset + 16 + versionLength)
        );
        var streamCount = ReadUInt16(data, streamHeaderOffset + 2);
        var cursor = streamHeaderOffset + 4;
        var streams = new Dictionary<string, (int Offset, int Size)>(
            StringComparer.Ordinal
        );

        for (var index = 0; index < streamCount; index++)
        {
            RequireRange(data, cursor, 9);
            var relativeOffset = ToInt(ReadUInt32(data, cursor));
            var size = ToInt(ReadUInt32(data, cursor + 4));
            var nameStart = cursor + 8;
            var nameEnd = FindNull(data, nameStart);
            var name = Encoding.ASCII.GetString(data, nameStart, nameEnd - nameStart);
            streams[name] = (checked(metadataOffset + relativeOffset), size);
            cursor = Align4(nameEnd + 1);
        }

        if (!streams.TryGetValue("#US", out var userStrings))
        {
            throw new LocalizerException("Assembly has no #US string heap");
        }

        RequireRange(data, userStrings.Offset, userStrings.Size);
        return data.AsSpan(userStrings.Offset, userStrings.Size).ToArray();
    }

    private static int RvaToFileOffset(uint rva, IEnumerable<PeSection> sections)
    {
        foreach (var section in sections)
        {
            var mappedSize = Math.Max(section.VirtualSize, section.RawSize);
            var end = (ulong)section.VirtualAddress + mappedSize;
            if (rva < section.VirtualAddress || rva >= end)
            {
                continue;
            }

            var delta = rva - section.VirtualAddress;
            if (delta >= section.RawSize)
            {
                throw new LocalizerException($"RVA 0x{rva:X} has no file data");
            }

            return ToInt(checked(section.RawOffset + delta));
        }

        throw new LocalizerException($"RVA 0x{rva:X} is not in any PE section");
    }

    private static ushort ReadUInt16(byte[] data, int offset)
    {
        RequireRange(data, offset, sizeof(ushort));
        return BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset));
    }

    private static uint ReadUInt32(byte[] data, int offset)
    {
        RequireRange(data, offset, sizeof(uint));
        return BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));
    }

    private static int FindNull(byte[] data, int start)
    {
        for (var index = start; index < data.Length; index++)
        {
            if (data[index] == 0)
            {
                return index;
            }
        }

        throw new LocalizerException("CLR stream name is not null-terminated");
    }

    private static void RequireRange(byte[] data, int offset, int size)
    {
        if (offset < 0 || size < 0 || offset > data.Length - size)
        {
            throw new LocalizerException($"Unexpected end of file at 0x{offset:X}");
        }
    }

    private static int Align4(int value) => checked((value + 3) & ~3);

    private static int ToInt(uint value) => checked((int)value);

    private readonly record struct PeSection(
        uint VirtualAddress,
        uint VirtualSize,
        uint RawOffset,
        uint RawSize
    );
}

static class UserStringReader
{
    public static SortedDictionary<string, string> Extract(byte[] heap)
    {
        if (heap.Length == 0 || heap[0] != 0)
        {
            throw new LocalizerException("#US string heap is missing its reserved zero byte");
        }

        var strings = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var offset = 1;
        while (offset < heap.Length)
        {
            if (heap[offset] == 0 && IsAllZero(heap, offset))
            {
                break;
            }

            var (payloadSize, prefixSize) = ReadCompressedUInt(heap, offset);
            if (payloadSize == 0)
            {
                throw new LocalizerException($"#US+0x{offset:X} is an invalid empty record");
            }

            var payloadStart = checked(offset + prefixSize);
            var payloadEnd = checked(payloadStart + payloadSize);
            if (payloadEnd > heap.Length)
            {
                throw new LocalizerException($"#US+0x{offset:X} record is truncated");
            }

            var textByteCount = payloadSize - 1;
            if (textByteCount % 2 != 0)
            {
                throw new LocalizerException($"#US+0x{offset:X} has an odd UTF-16 byte count");
            }

            var text = Encoding.Unicode.GetString(heap, payloadStart, textByteCount);
            var id = $"us_{offset:X8}";
            if (!strings.TryAdd(id, text))
            {
                throw new LocalizerException($"Duplicate string ID: {id}");
            }

            offset = payloadEnd;
        }

        return strings;
    }

    private static (int Value, int Size) ReadCompressedUInt(byte[] data, int offset)
    {
        if (offset >= data.Length)
        {
            throw new LocalizerException("Truncated compressed integer");
        }

        var first = data[offset];
        if (first < 0x80)
        {
            return (first, 1);
        }

        if (first < 0xC0)
        {
            RequireAvailable(data, offset, 2);
            return ((((first & 0x3F) << 8) | data[offset + 1]), 2);
        }

        if (first < 0xE0)
        {
            RequireAvailable(data, offset, 4);
            var value =
                ((first & 0x1F) << 24)
                | (data[offset + 1] << 16)
                | (data[offset + 2] << 8)
                | data[offset + 3];
            return (value, 4);
        }

        throw new LocalizerException($"Invalid compressed integer at #US+0x{offset:X}");
    }

    private static void RequireAvailable(byte[] data, int offset, int size)
    {
        if (offset < 0 || size < 0 || offset > data.Length - size)
        {
            throw new LocalizerException("Truncated compressed integer");
        }
    }

    private static bool IsAllZero(byte[] data, int start)
    {
        for (var index = start; index < data.Length; index++)
        {
            if (data[index] != 0)
            {
                return false;
            }
        }

        return true;
    }
}

sealed class Catalog
{
    public required CatalogMeta Meta { get; init; }

    public required SortedDictionary<string, string> Strings { get; init; }
}

sealed class CatalogMeta
{
    public required int Version { get; init; }

    public required string SourceLocale { get; init; }

    public required string SourceAssembly { get; init; }

    public required string SourceAssemblySha256 { get; init; }

    public required string UserStringsSha256 { get; init; }

    public required int StringCount { get; init; }

    public required string IdFormat { get; init; }
}

sealed class LocalizerException(string message) : Exception(message);
