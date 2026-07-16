using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

internal static class UnityTextCatalogReader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
    };

    public static UnityTextCatalog Build(
        string dataDirectory,
        string managedDirectory,
        string classPackagePath,
        IEnumerable<string> assetFiles
    )
    {
        var strings = new SortedDictionary<string, string>(
            StringComparer.Ordinal
        );
        var sources = new SortedDictionary<string, string>(
            StringComparer.Ordinal
        );
        foreach (var assetFile in assetFiles.Order(StringComparer.Ordinal))
        {
            var assetPath = Path.Combine(dataDirectory, assetFile);
            if (!File.Exists(assetPath))
            {
                throw new LocalizerException(
                    $"Unity text asset not found: {assetPath}"
                );
            }

            sources.Add(assetFile, Sha256(File.ReadAllBytes(assetPath)));
            foreach (
                var entry in ReadAsset(
                    assetPath,
                    assetFile,
                    managedDirectory,
                    classPackagePath
                )
            )
            {
                if (!strings.TryAdd(entry.Id, entry.Text))
                {
                    throw new LocalizerException(
                        $"Duplicate Unity text ID: {entry.Id}"
                    );
                }
            }
        }

        return new UnityTextCatalog
        {
            Meta = new UnityTextCatalogMeta
            {
                Version = 1,
                SourceLocale = "en-US",
                SourceAssetsSha256 = sources,
                StringCount = strings.Count,
                IdFormat =
                    "unity_<asset filename>_<16-digit uppercase PathID>",
            },
            Strings = strings,
        };
    }

    public static string Render(UnityTextCatalog catalog) =>
        JsonSerializer.Serialize(catalog, JsonOptions) + "\n";

    private static IEnumerable<UnityTextEntry> ReadAsset(
        string assetPath,
        string assetFile,
        string managedDirectory,
        string classPackagePath
    )
    {
        var manager = CreateManager(classPackagePath, managedDirectory);
        try
        {
            var instance = manager.LoadAssetsFile(assetPath, false);
            manager.LoadClassDatabaseFromPackage(
                instance.file.Metadata.UnityVersion
            );
            foreach (
                var info in instance.file.AssetInfos.Where(
                    candidate =>
                        candidate.TypeId
                        == (int)AssetClassID.MonoBehaviour
                )
            )
            {
                var value = ReadMonoBehaviour(manager, instance, info);
                if (!TryGetTextField(value, out var textField))
                {
                    continue;
                }

                var text = textField.AsString;
                if (string.IsNullOrEmpty(text))
                {
                    continue;
                }

                yield return new UnityTextEntry(
                    UnityTextId.Create(assetFile, info.PathId),
                    text
                );
            }
        }
        finally
        {
            manager.UnloadAllAssetsFiles(true);
        }
    }

    internal static AssetsManager CreateManager(
        string classPackagePath,
        string managedDirectory
    )
    {
        if (!File.Exists(classPackagePath))
        {
            throw new LocalizerException(
                $"Unity class database not found: {classPackagePath}"
            );
        }

        if (!Directory.Exists(managedDirectory))
        {
            throw new LocalizerException(
                $"Managed directory not found: {managedDirectory}"
            );
        }

        var manager = new AssetsManager
        {
            MonoTempGenerator = new MonoCecilTempGenerator(
                managedDirectory
            ),
        };
        manager.LoadClassPackage(classPackagePath);
        return manager;
    }

    internal static AssetTypeValueField ReadMonoBehaviour(
        AssetsManager manager,
        AssetsFileInstance instance,
        AssetFileInfo info
    )
    {
        try
        {
            return manager.GetBaseField(
                instance,
                info,
                AssetReadFlags.None
            );
        }
        catch (Exception exception)
        {
            throw new LocalizerException(
                $"Unable to read MonoBehaviour PathID {info.PathId}: "
                    + exception.Message
            );
        }
    }

    internal static bool TryGetTextField(
        AssetTypeValueField value,
        out AssetTypeValueField textField
    )
    {
        if (TryGetTextMeshProTextField(value, out textField))
        {
            return true;
        }

        return TryGetNguiTextField(value, out textField);
    }

    private static bool TryGetTextMeshProTextField(
        AssetTypeValueField value,
        out AssetTypeValueField textField
    )
    {
        textField = value["m_text"];
        return !textField.IsDummy
            && textField.TemplateField.ValueType
                == AssetValueType.String
            && !value["m_fontAsset"].IsDummy
            && !value["m_fontSize"].IsDummy;
    }

    private static bool TryGetNguiTextField(
        AssetTypeValueField value,
        out AssetTypeValueField textField
    )
    {
        textField = value["mText"];
        return !textField.IsDummy
            && textField.TemplateField.ValueType
                == AssetValueType.String
            && !value["mTrueTypeFont"].IsDummy
            && !value["mFontSize"].IsDummy;
    }

    private static string Sha256(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private readonly record struct UnityTextEntry(
        string Id,
        string Text
    );
}

internal static class UnityTextAssetRewriter
{
    public static UnityTextRewriteResult Rewrite(
        string sourcePath,
        string outputPath,
        string assetFile,
        string managedDirectory,
        string classPackagePath,
        IReadOnlyDictionary<string, string> sourceStrings,
        IReadOnlyDictionary<string, string> translations
    )
    {
        sourcePath = Path.GetFullPath(sourcePath);
        outputPath = Path.GetFullPath(outputPath);
        if (string.Equals(sourcePath, outputPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new LocalizerException(
                "Refusing to overwrite the original Unity text asset in place"
            );
        }

        var replacements = ResolveReplacements(
            assetFile,
            sourceStrings,
            translations
        );
        if (replacements.Count == 0)
        {
            throw new LocalizerException(
                $"No Unity text translations selected for {assetFile}"
            );
        }

        var outputDirectory = Path.GetDirectoryName(outputPath);
        if (string.IsNullOrEmpty(outputDirectory))
        {
            throw new LocalizerException(
                $"Invalid output Unity text asset path: {outputPath}"
            );
        }

        Directory.CreateDirectory(outputDirectory);
        var temporaryPath =
            outputPath + $".{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            var manager = UnityTextCatalogReader.CreateManager(
                classPackagePath,
                managedDirectory
            );
            try
            {
                var instance = manager.LoadAssetsFile(sourcePath, false);
                manager.LoadClassDatabaseFromPackage(
                    instance.file.Metadata.UnityVersion
                );
                foreach (var (pathId, replacement) in replacements)
                {
                    var info = instance.file.GetAssetInfo(pathId)
                        ?? throw new LocalizerException(
                            $"Unity text PathID not found: "
                                + $"{assetFile}/{pathId}"
                        );
                    if (
                        info.TypeId
                        != (int)AssetClassID.MonoBehaviour
                    )
                    {
                        throw new LocalizerException(
                            $"Unity text PathID is not a MonoBehaviour: "
                                + $"{assetFile}/{pathId}"
                        );
                    }

                    var value =
                        UnityTextCatalogReader.ReadMonoBehaviour(
                            manager,
                            instance,
                            info
                        );
                    if (
                        !UnityTextCatalogReader.TryGetTextField(
                            value,
                            out var textField
                        )
                    )
                    {
                        throw new LocalizerException(
                            $"Unity text field not found: "
                                + $"{assetFile}/{pathId}"
                        );
                    }

                    if (
                        !string.Equals(
                            textField.AsString,
                            replacement.Source,
                            StringComparison.Ordinal
                        )
                    )
                    {
                        throw new LocalizerException(
                            $"Unity source text changed: "
                                + replacement.Id
                        );
                    }

                    textField.AsString = replacement.Text;
                    info.SetNewData(value);
                }

                using var writer = new AssetsFileWriter(temporaryPath);
                instance.file.Write(writer);
            }
            finally
            {
                manager.UnloadAllAssetsFiles(true);
            }

            ValidateOutput(
                sourcePath,
                temporaryPath,
                assetFile,
                managedDirectory,
                classPackagePath,
                replacements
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
        return new UnityTextRewriteResult(
            replacements.Count,
            Convert.ToHexString(
                SHA256.HashData(outputBytes)
            ).ToLowerInvariant()
        );
    }

    public static IReadOnlyDictionary<string, string> SelectTranslations(
        string assetFile,
        IReadOnlyDictionary<string, string> translations
    ) =>
        translations
            .Where(
                item =>
                    UnityTextId.TryParse(
                        item.Key,
                        out var parsedAssetFile,
                        out _
                    )
                    && string.Equals(
                        parsedAssetFile,
                        assetFile,
                        StringComparison.Ordinal
                    )
            )
            .ToDictionary(
                item => item.Key,
                item => item.Value,
                StringComparer.Ordinal
            );

    private static SortedDictionary<long, UnityTextReplacement>
        ResolveReplacements(
            string assetFile,
            IReadOnlyDictionary<string, string> sourceStrings,
            IReadOnlyDictionary<string, string> translations
        )
    {
        var replacements =
            new SortedDictionary<long, UnityTextReplacement>();
        foreach (var (id, translatedText) in translations)
        {
            if (
                !UnityTextId.TryParse(
                    id,
                    out var parsedAssetFile,
                    out var pathId
                )
            )
            {
                throw new LocalizerException(
                    $"Invalid Unity text ID: {id}"
                );
            }

            if (
                !string.Equals(
                    parsedAssetFile,
                    assetFile,
                    StringComparison.Ordinal
                )
            )
            {
                continue;
            }

            if (!sourceStrings.TryGetValue(id, out var sourceText))
            {
                throw new LocalizerException(
                    $"Unity translation ID is not in the catalog: {id}"
                );
            }

            if (
                !replacements.TryAdd(
                    pathId,
                    new UnityTextReplacement(
                        id,
                        sourceText,
                        translatedText
                    )
                )
            )
            {
                throw new LocalizerException(
                    $"Duplicate Unity text PathID: {assetFile}/{pathId}"
                );
            }
        }

        return replacements;
    }

    private static void ValidateOutput(
        string sourcePath,
        string outputPath,
        string assetFile,
        string managedDirectory,
        string classPackagePath,
        IReadOnlyDictionary<long, UnityTextReplacement> replacements
    )
    {
        var sourceManager = UnityTextCatalogReader.CreateManager(
            classPackagePath,
            managedDirectory
        );
        var outputManager = UnityTextCatalogReader.CreateManager(
            classPackagePath,
            managedDirectory
        );
        try
        {
            var source = sourceManager.LoadAssetsFile(sourcePath, false);
            using var outputStream = File.OpenRead(outputPath);
            var output = outputManager.LoadAssetsFile(
                outputStream,
                sourcePath,
                false,
                null
            );
            sourceManager.LoadClassDatabaseFromPackage(
                source.file.Metadata.UnityVersion
            );
            outputManager.LoadClassDatabaseFromPackage(
                output.file.Metadata.UnityVersion
            );

            var sourceInfos = source.file.AssetInfos.ToDictionary(
                info => info.PathId
            );
            var outputInfos = output.file.AssetInfos.ToDictionary(
                info => info.PathId
            );
            if (!sourceInfos.Keys.Order().SequenceEqual(outputInfos.Keys.Order()))
            {
                throw new LocalizerException(
                    $"Unity asset PathID set changed: {assetFile}"
                );
            }

            foreach (var (pathId, sourceInfo) in sourceInfos)
            {
                var outputInfo = outputInfos[pathId];
                if (sourceInfo.TypeId != outputInfo.TypeId)
                {
                    throw new LocalizerException(
                        $"Unity text rewrite changed the type of "
                            + $"{assetFile}/{pathId}"
                    );
                }

                if (!replacements.ContainsKey(pathId))
                {
                    var sourceBytes = ReadRawAsset(
                        sourcePath,
                        source.file,
                        sourceInfo
                    );
                    var outputBytes = ReadRawAsset(
                        outputPath,
                        output.file,
                        outputInfo
                    );
                    if (!sourceBytes.AsSpan().SequenceEqual(outputBytes))
                    {
                        throw new LocalizerException(
                            $"Unity text rewrite unexpectedly changed "
                                + $"{assetFile}/{pathId}"
                        );
                    }

                    continue;
                }

                var value =
                    UnityTextCatalogReader.ReadMonoBehaviour(
                        outputManager,
                        output,
                        outputInfo
                    );
                if (
                    !UnityTextCatalogReader.TryGetTextField(
                        value,
                        out var textField
                    )
                    || !string.Equals(
                        textField.AsString,
                        replacements[pathId].Text,
                        StringComparison.Ordinal
                    )
                )
                {
                    throw new LocalizerException(
                        $"Re-read Unity text does not match: "
                            + $"{assetFile}/{pathId}"
                    );
                }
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
        var bytes = new byte[checked((int)info.ByteSize)];
        using var stream = File.OpenRead(path);
        stream.Position = info.GetAbsoluteByteOffset(file);
        stream.ReadExactly(bytes);
        return bytes;
    }

    private readonly record struct UnityTextReplacement(
        string Id,
        string Source,
        string Text
    );
}

static class UnityTextId
{
    public static string Create(string assetFile, long pathId) =>
        $"unity_{assetFile}_{pathId:X16}";

    public static bool TryParse(
        string id,
        out string assetFile,
        out long pathId
    )
    {
        const string prefix = "unity_";
        assetFile = "";
        pathId = 0;
        if (!id.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var separator = id.LastIndexOf('_');
        if (separator <= prefix.Length || separator == id.Length - 1)
        {
            return false;
        }

        assetFile = id[prefix.Length..separator];
        return long.TryParse(
            id.AsSpan(separator + 1),
            NumberStyles.AllowHexSpecifier,
            CultureInfo.InvariantCulture,
            out pathId
        ) && pathId > 0;
    }
}

sealed class UnityTextCatalog
{
    public required UnityTextCatalogMeta Meta { get; init; }

    public required SortedDictionary<string, string> Strings { get; init; }
}

sealed class UnityTextCatalogMeta
{
    public required int Version { get; init; }

    public required string SourceLocale { get; init; }

    public required SortedDictionary<string, string> SourceAssetsSha256
    {
        get;
        init;
    }

    public required int StringCount { get; init; }

    public required string IdFormat { get; init; }
}

readonly record struct UnityTextRewriteResult(
    int ReplacementCount,
    string Sha256
);
