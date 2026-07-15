using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using AssetsTools.NET;
using AssetsTools.NET.Extra;
using Mono.Cecil;
using Mono.Cecil.Cil;

return LocalizerApp.Run(args);

static class LocalizerApp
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
            var command = args.Length == 0 ? "extract" : args[0].ToLowerInvariant();
            var commandArgs = args.Skip(1).ToArray();

            return command switch
            {
                "extract" => Extract(root, commandArgs),
                "check" => Check(root, commandArgs),
                "verify" => Verify(root, commandArgs),
                "usage" => Usage(root, commandArgs),
                "build" => Build(root, commandArgs),
                "help" or "--help" or "-h" => ShowHelp(),
                _ => throw new LocalizerException($"未知命令：{command}"),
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
            Console.Error.WriteLine($"错误：{exception.Message}");
            return 1;
        }
    }

    private static int Extract(string root, string[] args)
    {
        var (assemblyPath, outputPath) = ResolvePaths(root, args);
        var catalog = CatalogReader.Build(assemblyPath);
        WriteAtomically(outputPath, Render(catalog));
        Console.WriteLine($"已提取 {catalog.Strings.Count} 条文本：{outputPath}");
        return 0;
    }

    private static int Check(string root, string[] args)
    {
        var (assemblyPath, outputPath) = ResolvePaths(root, args);
        if (!File.Exists(outputPath))
        {
            throw new LocalizerException($"目录文件不存在：{outputPath}");
        }

        var expected = Render(CatalogReader.Build(assemblyPath));
        var actual = File.ReadAllText(outputPath, Encoding.UTF8);
        if (!string.Equals(actual, expected, StringComparison.Ordinal))
        {
            throw new LocalizerException($"目录不是最新结果：{outputPath}");
        }

        Console.WriteLine("目录校验通过");
        return 0;
    }

    private static int Verify(string root, string[] args)
    {
        if (args.Length != 0)
        {
            throw new LocalizerException("verify 命令不接受额外参数");
        }

        var assemblyPaths = new[] { "macos", "windows", "linux" }.ToDictionary(
            platform => platform,
            platform => PlatformAssembly(root, platform),
            StringComparer.Ordinal
        );

        var catalogs = assemblyPaths.ToDictionary(
            item => item.Key,
            item => CatalogReader.Build(item.Value),
            StringComparer.Ordinal
        );
        var reference = catalogs["macos"];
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
            throw new LocalizerException("三平台文本不一致");
        }

        Console.WriteLine("三平台文本验证通过，Mac 为默认基准");
        return 0;
    }

    private static int Usage(string root, string[] args)
    {
        if (args.Length is < 1 or > 2)
        {
            throw new LocalizerException("usage 需要字符串 ID，并可选接受一个平台");
        }

        var id = args[0];
        var platform = args.Length == 2 ? NormalizePlatform(args[1]) : "macos";
        var assemblyPath = PlatformAssembly(root, platform);
        var catalog = CatalogReader.Build(assemblyPath);
        if (!catalog.Strings.TryGetValue(id, out var text))
        {
            throw new LocalizerException($"字符串 ID 不存在：{id}");
        }

        var usages = CecilAssembly.FindUsages(assemblyPath, text);
        Console.WriteLine($"{id}: {EscapeForConsole(text)}");
        foreach (var usage in usages)
        {
            Console.WriteLine($"  {usage.Method} IL_{usage.Offset:X4}");
        }

        if (usages.Count == 0)
        {
            throw new LocalizerException("该字符串没有在任何 ldstr 指令中使用");
        }

        return 0;
    }

    private static int Build(string root, string[] args)
    {
        if (args.Length > 3)
        {
            throw new LocalizerException(
                "build 最多接受语言、平台和输出 DLL 路径三个参数"
            );
        }

        var locale = args.Length >= 1 ? ValidateLocale(args[0]) : "zh-CN";
        var platform = args.Length >= 2 ? NormalizePlatform(args[1]) : "macos";
        var assemblyPath = PlatformAssembly(root, platform);
        var localePath = Path.Combine(root, "locales", locale, "strings.json");
        var outputPath = args.Length >= 3
            ? Path.GetFullPath(args[2], Environment.CurrentDirectory)
            : Path.Combine(
                root,
                "dist",
                locale,
                platform,
                "Assembly-CSharp.dll"
            );

        var catalog = CatalogReader.Build(assemblyPath);
        var translations = TranslationReader.Read(localePath);
        var result = AssemblyRewriter.Rewrite(
            assemblyPath,
            outputPath,
            catalog.Strings,
            translations
        );

        Console.WriteLine(
            $"{platform}/{locale}: 已回写 {result.TranslatedStringCount} 条译文，"
                + $"替换 {result.ReplacementCount} 处 ldstr"
        );
        Console.WriteLine($"程序集验证：{result.LiteralCount} 处 ldstr");
        Console.WriteLine($"输出：{outputPath}");
        Console.WriteLine($"SHA-256：{result.Sha256}");

        var fontPath = Path.Combine(root, "assets", "fonts", $"{locale}.ttf");
        if (File.Exists(fontPath))
        {
            var outputDirectory = Path.GetDirectoryName(outputPath)!;
            var assetsOutputPath = Path.Combine(
                outputDirectory,
                "sharedassets0.assets"
            );
            var fontResult = UnityFontRewriter.Rewrite(
                Path.Combine(
                    PlatformDataDirectory(root, platform),
                    "sharedassets0.assets"
                ),
                assetsOutputPath,
                fontPath,
                Path.Combine(root, "assets", "classdata.tpk")
            );
            Console.WriteLine(
                $"字体：{fontResult.FontName} "
                    + $"{fontResult.OriginalFontBytes} -> {fontResult.NewFontBytes} bytes"
            );
            Console.WriteLine($"输出：{assetsOutputPath}");
            Console.WriteLine($"SHA-256：{fontResult.Sha256}");
        }
        return 0;
    }

    private static int ShowHelp()
    {
        Console.WriteLine(
            """
            用法：
              dotnet run --project Localizer.csproj --artifacts-path work/build -- extract [Assembly-CSharp.dll] [输出 JSON]
              dotnet run --project Localizer.csproj --artifacts-path work/build -- check   [Assembly-CSharp.dll] [输出 JSON]
              dotnet run --project Localizer.csproj --artifacts-path work/build -- verify
              dotnet run --project Localizer.csproj --artifacts-path work/build -- usage <字符串 ID> [macos|windows|linux]
              dotnet run --project Localizer.csproj --artifacts-path work/build -- build [语言] [macos|windows|linux] [输出 DLL]

            不提供路径时，extract/check 默认使用 work/originals/macos 下的 DLL，
            输出为 catalog/strings.json。build 默认生成 zh-CN/macos 补丁到 dist。
            """
        );
        return 0;
    }

    private static (string AssemblyPath, string OutputPath) ResolvePaths(
        string root,
        string[] args
    )
    {
        if (args.Length > 2)
        {
            throw new LocalizerException("extract/check 最多接受 DLL 路径和输出路径两个参数");
        }

        var assemblyPath = args.Length >= 1
            ? Path.GetFullPath(args[0], Environment.CurrentDirectory)
            : DefaultMacAssembly(root);
        var outputPath = args.Length >= 2
            ? Path.GetFullPath(args[1], Environment.CurrentDirectory)
            : Path.Combine(root, "catalog", "strings.json");
        return (assemblyPath, outputPath);
    }

    private static string DefaultMacAssembly(string root) =>
        Path.Combine(
            root,
            "work",
            "originals",
            "macos",
            "emily is away.app",
            "Contents",
            "Resources",
            "Data",
            "Managed",
            "Assembly-CSharp.dll"
        );

    private static string PlatformAssembly(string root, string platform) =>
        platform switch
        {
            "macos" => DefaultMacAssembly(root),
            "windows" or "linux" => Path.Combine(
                root,
                "work",
                "originals",
                platform,
                "emily is away_Data",
                "Managed",
                "Assembly-CSharp.dll"
            ),
            _ => throw new LocalizerException($"不支持的平台：{platform}"),
        };

    private static string PlatformDataDirectory(string root, string platform) =>
        platform switch
        {
            "macos" => Path.Combine(
                root,
                "work",
                "originals",
                "macos",
                "emily is away.app",
                "Contents",
                "Resources",
                "Data"
            ),
            "windows" or "linux" => Path.Combine(
                root,
                "work",
                "originals",
                platform,
                "emily is away_Data"
            ),
            _ => throw new LocalizerException($"不支持的平台：{platform}"),
        };

    private static string NormalizePlatform(string platform)
    {
        var normalized = platform.ToLowerInvariant();
        return normalized is "macos" or "windows" or "linux"
            ? normalized
            : throw new LocalizerException($"不支持的平台：{platform}");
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
            throw new LocalizerException($"语言代码无效：{locale}");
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
            )
            {
                return candidate;
            }
        }

        throw new LocalizerException("找不到项目根目录，请从仓库目录运行工具");
    }

    private static IEnumerable<string> ProjectRootCandidates()
    {
        yield return Path.GetFullPath(Environment.CurrentDirectory);

        var sourceDirectory = Path.GetDirectoryName(SourceFilePath());
        if (!string.IsNullOrEmpty(sourceDirectory))
        {
            yield return Path.GetFullPath(sourceDirectory);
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
            throw new LocalizerException($"输出路径无效：{path}");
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
            throw new LocalizerException($"DLL 不存在：{assemblyPath}");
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
            throw new LocalizerException($"翻译文件不存在：{path}");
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
            throw new LocalizerException("翻译文件根节点必须是 JSON 对象");
        }

        if (
            !document.RootElement.TryGetProperty("strings", out var stringsElement)
            || stringsElement.ValueKind != JsonValueKind.Object
        )
        {
            throw new LocalizerException("翻译文件必须包含 strings 对象");
        }

        var translations = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in stringsElement.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.String)
            {
                throw new LocalizerException($"译文必须是字符串：{property.Name}");
            }

            if (!translations.TryAdd(property.Name, property.Value.GetString()!))
            {
                throw new LocalizerException($"重复的翻译 ID：{property.Name}");
            }
        }

        return translations;
    }
}

static class UnityFontRewriter
{
    private const long FontPathId = 38;

    public static FontRewriteResult Rewrite(
        string sourcePath,
        string outputPath,
        string fontPath,
        string classPackagePath
    )
    {
        sourcePath = Path.GetFullPath(sourcePath);
        outputPath = Path.GetFullPath(outputPath);
        fontPath = Path.GetFullPath(fontPath);
        classPackagePath = Path.GetFullPath(classPackagePath);
        if (string.Equals(sourcePath, outputPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new LocalizerException("拒绝原地覆盖原版 Unity 资源");
        }

        if (!File.Exists(classPackagePath))
        {
            throw new LocalizerException($"类数据库不存在：{classPackagePath}");
        }

        if (!File.Exists(fontPath))
        {
            throw new LocalizerException($"字体文件不存在：{fontPath}");
        }

        var fontBytes = File.ReadAllBytes(fontPath);
        if (!IsSupportedFont(fontBytes))
        {
            throw new LocalizerException("字体不是有效的 TTF/OTF 文件");
        }

        var outputDirectory = Path.GetDirectoryName(outputPath);
        if (string.IsNullOrEmpty(outputDirectory))
        {
            throw new LocalizerException($"输出 Unity 资源路径无效：{outputPath}");
        }

        Directory.CreateDirectory(outputDirectory);
        var temporaryPath =
            outputPath + $".{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        var originalFontBytes = 0;
        var fontName = "";
        try
        {
            var manager = new AssetsManager();
            try
            {
                manager.LoadClassPackage(classPackagePath);
                var fileInstance = manager.LoadAssetsFile(sourcePath, false);
                var assetsFile = fileInstance.file;
                manager.LoadClassDatabaseFromPackage(
                    assetsFile.Metadata.UnityVersion
                );
                var fontInfo = assetsFile.GetAssetInfo(FontPathId);
                if (
                    fontInfo is null
                    || fontInfo.TypeId != (int)AssetClassID.Font
                )
                {
                    throw new LocalizerException(
                        $"PathID {FontPathId} 不是预期的 Unity Font 资源"
                    );
                }

                var template = manager.GetTemplateBaseField(fileInstance, fontInfo);
                PrepareFontTemplate(template);
                var baseField = ReadWithTemplate(
                    manager,
                    fileInstance,
                    fontInfo,
                    template
                );
                var fontData = baseField["m_FontData.Array"];
                if (
                    fontData.IsDummy
                    || fontData.TemplateField.ValueType
                        != AssetValueType.ByteArray
                )
                {
                    throw new LocalizerException(
                        "Unity Font 缺少 m_FontData.Array"
                    );
                }

                fontName = baseField["m_Name"].AsString;
                originalFontBytes = fontData.AsByteArray.Length;
                fontData.AsByteArray = fontBytes;
                fontInfo.SetNewData(baseField);
                using var writer = new AssetsFileWriter(temporaryPath);
                assetsFile.Write(writer);
            }
            finally
            {
                manager.UnloadAllAssetsFiles(true);
            }

            ValidateOutput(
                sourcePath,
                temporaryPath,
                classPackagePath,
                fontBytes
            );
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
        return new FontRewriteResult(
            fontName,
            originalFontBytes,
            fontBytes.Length,
            Convert.ToHexString(SHA256.HashData(outputBytes)).ToLowerInvariant()
        );
    }

    private static void PrepareFontTemplate(AssetTypeTemplateField template)
    {
        var fontData = template.Children.SingleOrDefault(
            field => field.Name == "m_FontData"
        );
        var array = fontData?.Children.SingleOrDefault(
            field => field.Name == "Array"
        );
        if (array is null)
        {
            throw new LocalizerException("Unity Font 模板缺少 m_FontData.Array");
        }

        array.ValueType = AssetValueType.ByteArray;
    }

    private static void ValidateOutput(
        string sourcePath,
        string outputPath,
        string classPackagePath,
        byte[] expectedFont
    )
    {
        var sourceManager = new AssetsManager();
        var outputManager = new AssetsManager();
        try
        {
            sourceManager.LoadClassPackage(classPackagePath);
            outputManager.LoadClassPackage(classPackagePath);
            var sourceInstance = sourceManager.LoadAssetsFile(sourcePath, false);
            var outputInstance = outputManager.LoadAssetsFile(outputPath, false);
            sourceManager.LoadClassDatabaseFromPackage(
                sourceInstance.file.Metadata.UnityVersion
            );
            outputManager.LoadClassDatabaseFromPackage(
                outputInstance.file.Metadata.UnityVersion
            );

            var sourceInfos = sourceInstance.file.AssetInfos.ToDictionary(
                info => info.PathId
            );
            var outputInfos = outputInstance.file.AssetInfos.ToDictionary(
                info => info.PathId
            );
            if (!sourceInfos.Keys.Order().SequenceEqual(outputInfos.Keys.Order()))
            {
                throw new LocalizerException("字体回写后的 Unity 资源集合发生变化");
            }

            foreach (var (pathId, sourceInfo) in sourceInfos)
            {
                var outputInfo = outputInfos[pathId];
                if (sourceInfo.TypeId != outputInfo.TypeId)
                {
                    throw new LocalizerException(
                        $"字体回写改变了 PathID {pathId} 的类型"
                    );
                }

                if (pathId == FontPathId)
                {
                    continue;
                }

                var sourceBytes = ReadRawAsset(
                    sourcePath,
                    sourceInstance.file,
                    sourceInfo
                );
                var outputBytes = ReadRawAsset(
                    outputPath,
                    outputInstance.file,
                    outputInfo
                );
                if (!sourceBytes.AsSpan().SequenceEqual(outputBytes))
                {
                    throw new LocalizerException(
                        $"字体回写意外改变了 PathID {pathId}"
                    );
                }
            }

            var outputFontInfo = outputInfos[FontPathId];
            var template = outputManager.GetTemplateBaseField(
                outputInstance,
                outputFontInfo
            );
            PrepareFontTemplate(template);
            var outputFont = ReadWithTemplate(
                outputManager,
                outputInstance,
                outputFontInfo,
                template
            );
            var actualFont = outputFont["m_FontData.Array"].AsByteArray;
            if (!expectedFont.AsSpan().SequenceEqual(actualFont))
            {
                throw new LocalizerException("回读的 Unity 字体数据与输入不一致");
            }
        }
        finally
        {
            sourceManager.UnloadAllAssetsFiles(true);
            outputManager.UnloadAllAssetsFiles(true);
        }
    }

    private static byte[] ReadRawAsset(
        string path,
        AssetsFile file,
        AssetFileInfo info
    )
    {
        var size = checked((int)info.ByteSize);
        var bytes = new byte[size];
        using var stream = File.OpenRead(path);
        stream.Position = info.GetAbsoluteByteOffset(file);
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static AssetTypeValueField ReadWithTemplate(
        AssetsManager manager,
        AssetsFileInstance fileInstance,
        AssetFileInfo info,
        AssetTypeTemplateField template
    )
    {
        lock (fileInstance.LockReader)
        {
            return template.MakeValue(
                fileInstance.file.Reader,
                info.GetAbsoluteByteOffset(fileInstance.file),
                manager.GetRefTypeManager(fileInstance)
            );
        }
    }

    private static bool IsSupportedFont(byte[] bytes) =>
        bytes.Length >= 12
        && (
            bytes.AsSpan(0, 4).SequenceEqual(new byte[] { 0, 1, 0, 0 })
            || bytes.AsSpan(0, 4).SequenceEqual("OTTO"u8)
            || bytes.AsSpan(0, 4).SequenceEqual("true"u8)
        );
}

readonly record struct FontRewriteResult(
    string FontName,
    int OriginalFontBytes,
    int NewFontBytes,
    string Sha256
);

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
            throw new LocalizerException($"DLL 路径无效：{assemblyPath}");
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
            throw new LocalizerException("拒绝原地覆盖原版 DLL");
        }

        var translationsBySource = new Dictionary<string, Translation>(
            StringComparer.Ordinal
        );
        foreach (var (id, translatedText) in translations)
        {
            if (!sourceStrings.TryGetValue(id, out var sourceText))
            {
                throw new LocalizerException($"翻译 ID 不在公共目录中：{id}");
            }

            if (
                !translationsBySource.TryAdd(
                    sourceText,
                    new Translation(id, translatedText)
                )
            )
            {
                throw new LocalizerException($"公共目录存在重复原文，无法安全回写：{id}");
            }
        }

        using var resolver = CecilAssembly.CreateResolver(sourcePath);
        using var assembly = CecilAssembly.Read(sourcePath, resolver);
        if (assembly.Name.HasPublicKey)
        {
            throw new LocalizerException("不支持回写已强名签名的程序集");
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
                "以下译文未在 ldstr 中找到：" + string.Join(", ", missingIds)
            );
        }

        var expectedStrings = CecilAssembly.ReadLiteralStrings(assembly);
        var outputDirectory = Path.GetDirectoryName(outputPath);
        if (string.IsNullOrEmpty(outputDirectory))
        {
            throw new LocalizerException($"输出 DLL 路径无效：{outputPath}");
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
                throw new LocalizerException("回写后的 DLL 文本验证失败");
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
            throw new LocalizerException("输入文件不是 PE 文件");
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
            throw new LocalizerException("缺少 PE 签名");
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
                    $"不支持的 PE 可选头：0x{optionalMagic:X}"
                );
        }

        if (ReadUInt32(data, directoryCountOffset) <= 14)
        {
            throw new LocalizerException("PE 文件没有 CLR 数据目录");
        }

        var cliDirectoryOffset = dataDirectoryOffset + 14 * 8;
        var cliRva = ReadUInt32(data, cliDirectoryOffset);
        if (cliRva == 0)
        {
            throw new LocalizerException("PE 文件不是托管 .NET 程序集");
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
            throw new LocalizerException("CLR 头不完整");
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
            throw new LocalizerException("缺少 CLR 元数据签名");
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
            throw new LocalizerException("程序集没有 #US 字符串堆");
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
                throw new LocalizerException($"RVA 0x{rva:X} 没有文件数据");
            }

            return ToInt(checked(section.RawOffset + delta));
        }

        throw new LocalizerException($"RVA 0x{rva:X} 不在任何 PE 节区中");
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

        throw new LocalizerException("CLR 流名称没有终止符");
    }

    private static void RequireRange(byte[] data, int offset, int size)
    {
        if (offset < 0 || size < 0 || offset > data.Length - size)
        {
            throw new LocalizerException($"文件在 0x{offset:X} 处意外结束");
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
            throw new LocalizerException("#US 字符串堆没有保留零字节");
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
                throw new LocalizerException($"#US+0x{offset:X} 是无效空记录");
            }

            var payloadStart = checked(offset + prefixSize);
            var payloadEnd = checked(payloadStart + payloadSize);
            if (payloadEnd > heap.Length)
            {
                throw new LocalizerException($"#US+0x{offset:X} 记录不完整");
            }

            var textByteCount = payloadSize - 1;
            if (textByteCount % 2 != 0)
            {
                throw new LocalizerException($"#US+0x{offset:X} 的 UTF-16 字节数为奇数");
            }

            var text = Encoding.Unicode.GetString(heap, payloadStart, textByteCount);
            var id = $"us_{offset:X8}";
            if (!strings.TryAdd(id, text))
            {
                throw new LocalizerException($"重复字符串 ID：{id}");
            }

            offset = payloadEnd;
        }

        return strings;
    }

    private static (int Value, int Size) ReadCompressedUInt(byte[] data, int offset)
    {
        if (offset >= data.Length)
        {
            throw new LocalizerException("压缩整数不完整");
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

        throw new LocalizerException($"#US+0x{offset:X} 的压缩整数无效");
    }

    private static void RequireAvailable(byte[] data, int offset, int size)
    {
        if (offset < 0 || size < 0 || offset > data.Length - size)
        {
            throw new LocalizerException("压缩整数不完整");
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
