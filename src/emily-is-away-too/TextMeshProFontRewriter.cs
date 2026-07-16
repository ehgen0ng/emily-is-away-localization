using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

internal static class TextMeshProFontRewriter
{
    public static TextMeshProFontSource ReadSource(
        string sourcePath,
        string classPackagePath,
        string managedDirectory,
        TextMeshProFontProfile target
    )
    {
        sourcePath = Path.GetFullPath(sourcePath);
        classPackagePath = Path.GetFullPath(classPackagePath);
        managedDirectory = Path.GetFullPath(managedDirectory);
        RequireFile(sourcePath, "TMP Unity asset");
        RequireFile(classPackagePath, "class database");
        if (!Directory.Exists(managedDirectory))
        {
            throw new LocalizerException(
                $"Managed directory not found: {managedDirectory}"
            );
        }

        var manager = CreateManager(classPackagePath, managedDirectory);
        try
        {
            var instance = manager.LoadAssetsFile(sourcePath, false);
            manager.LoadClassDatabaseFromPackage(
                instance.file.Metadata.UnityVersion
            );

            var fontInfo = RequireAsset(
                instance.file,
                target.FontAssetPathId,
                "TMP font"
            );
            var font = manager.GetBaseField(
                instance,
                fontInfo,
                AssetReadFlags.None
            );

            var atlasInfo = RequireAsset(
                instance.file,
                target.AtlasPathId,
                "TMP atlas"
            );
            var atlasTemplate = PrepareTextureTemplate(
                manager.GetTemplateBaseField(
                    instance,
                    atlasInfo,
                    AssetReadFlags.SkipMonoBehaviourFields
                )
            );
            var atlas = ReadWithTemplate(
                manager,
                instance,
                atlasInfo,
                atlasTemplate
            );
            var atlasWidth = atlas["m_Width"].AsInt;
            var atlasHeight = atlas["m_Height"].AsInt;
            var atlasBytes = atlas["image data"].AsByteArray;
            if (
                atlasWidth <= 0
                || atlasHeight <= 0
                || atlas["m_TextureFormat"].AsInt != 1
                || atlas["m_MipCount"].AsInt != 1
                || atlas["m_StreamData.size"].AsUInt != 0
                || !string.IsNullOrEmpty(
                    atlas["m_StreamData.path"].AsString
                )
                || atlasBytes.Length
                    != checked(atlasWidth * atlasHeight)
            )
            {
                throw new LocalizerException(
                    "Original TMP atlas must be an inline, single-mip Alpha8 texture"
                );
            }

            var materialInfo = RequireAsset(
                instance.file,
                target.MaterialPathId,
                "TMP material"
            );
            var material = manager.GetBaseField(
                instance,
                materialInfo,
                AssetReadFlags.SkipMonoBehaviourFields
            );
            var gradientScaleValue = material[
                "m_SavedProperties.m_Floats.Array"
            ]
                .Children.SingleOrDefault(
                    item =>
                        string.Equals(
                            item["first"].AsString,
                            "_GradientScale",
                            StringComparison.Ordinal
                        )
                )?["second"].AsFloat
                ?? throw new LocalizerException(
                    "Original TMP material is missing _GradientScale"
                );
            var gradientScale = checked(
                (int)Math.Round(gradientScaleValue)
            );
            if (
                gradientScale <= 0
                || Math.Abs(gradientScaleValue - gradientScale) > 0.0001
            )
            {
                throw new LocalizerException(
                    $"Invalid original TMP gradient scale: {gradientScaleValue}"
                );
            }

            var face = font["m_fontInfo"];
            var glyphs = font["m_glyphInfoList.Array"]
                .Children.Select(
                    glyph =>
                        new TextMeshProGlyphMetric
                        {
                            Id = glyph["id"].AsInt,
                            X = glyph["x"].AsFloat,
                            Y = glyph["y"].AsFloat,
                            Width = glyph["width"].AsFloat,
                            Height = glyph["height"].AsFloat,
                            XOffset = glyph["xOffset"].AsFloat,
                            YOffset = glyph["yOffset"].AsFloat,
                            XAdvance = glyph["xAdvance"].AsFloat,
                        }
                )
                .OrderBy(glyph => glyph.Id)
                .ToList();
            var metrics = new TextMeshProFontMetrics
            {
                SchemaVersion = 1,
                AtlasWidth = atlasWidth,
                AtlasHeight = atlasHeight,
                GradientScale = gradientScale,
                Face = new TextMeshProFaceMetrics
                {
                    Name = face["Name"].AsString,
                    PointSize = face["PointSize"].AsFloat,
                    Scale = face["Scale"].AsFloat,
                    CharacterCount = glyphs.Count,
                    LineHeight = face["LineHeight"].AsFloat,
                    Baseline = face["Baseline"].AsFloat,
                    Ascender = face["Ascender"].AsFloat,
                    Descender = face["Descender"].AsFloat,
                    CenterLine = face["CenterLine"].AsFloat,
                    SuperscriptOffset =
                        face["SuperscriptOffset"].AsFloat,
                    SubscriptOffset = face["SubscriptOffset"].AsFloat,
                    SubSize = face["SubSize"].AsFloat,
                    Underline = face["Underline"].AsFloat,
                    UnderlineThickness =
                        face["UnderlineThickness"].AsFloat,
                    TabWidth = face["TabWidth"].AsFloat,
                    Padding = face["Padding"].AsFloat,
                    AtlasWidth = atlasWidth,
                    AtlasHeight = atlasHeight,
                },
                Glyphs = glyphs,
            };
            metrics.Validate(sourcePath);
            return new TextMeshProFontSource(
                metrics,
                atlasBytes.ToArray()
            );
        }
        finally
        {
            manager.UnloadAllAssetsFiles(true);
        }
    }

    public static TextMeshProFontRewriteResult Rewrite(
        string sourcePath,
        string outputPath,
        string metricsPath,
        string atlasPath,
        string classPackagePath,
        string managedDirectory,
        TextMeshProFontProfile target,
        IEnumerable<string> requiredTexts
    )
    {
        sourcePath = Path.GetFullPath(sourcePath);
        outputPath = Path.GetFullPath(outputPath);
        metricsPath = Path.GetFullPath(metricsPath);
        atlasPath = Path.GetFullPath(atlasPath);
        classPackagePath = Path.GetFullPath(classPackagePath);
        managedDirectory = Path.GetFullPath(managedDirectory);
        if (string.Equals(sourcePath, outputPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new LocalizerException(
                "Refusing to overwrite the original TMP Unity asset in place"
            );
        }

        RequireFile(sourcePath, "TMP Unity asset");
        RequireFile(metricsPath, "TMP font metrics");
        RequireFile(atlasPath, "TMP font atlas");
        RequireFile(classPackagePath, "class database");
        if (!Directory.Exists(managedDirectory))
        {
            throw new LocalizerException(
                $"Managed directory not found: {managedDirectory}"
            );
        }

        var metrics = TextMeshProFontMetrics.Load(metricsPath);
        metrics.ValidateCoverage(requiredTexts);
        var atlasBytes = ReadGzip(atlasPath);
        var expectedAtlasBytes = checked(
            metrics.AtlasWidth * metrics.AtlasHeight
        );
        if (atlasBytes.Length != expectedAtlasBytes)
        {
            throw new LocalizerException(
                $"TMP atlas byte count {atlasBytes.Length} does not match "
                    + $"{metrics.AtlasWidth}x{metrics.AtlasHeight}"
            );
        }

        var outputDirectory = Path.GetDirectoryName(outputPath);
        if (string.IsNullOrEmpty(outputDirectory))
        {
            throw new LocalizerException(
                $"Invalid output TMP Unity asset path: {outputPath}"
            );
        }

        Directory.CreateDirectory(outputDirectory);
        var temporaryPath =
            outputPath + $".{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            var manager = CreateManager(classPackagePath, managedDirectory);
            try
            {
                var instance = manager.LoadAssetsFile(sourcePath, false);
                manager.LoadClassDatabaseFromPackage(
                    instance.file.Metadata.UnityVersion
                );

                var fontInfo = RequireAsset(
                    instance.file,
                    target.FontAssetPathId,
                    "TMP font"
                );
                var font = manager.GetBaseField(
                    instance,
                    fontInfo,
                    AssetReadFlags.None
                );
                PatchFont(font, metrics);
                fontInfo.SetNewData(font);

                var atlasInfo = RequireAsset(
                    instance.file,
                    target.AtlasPathId,
                    "TMP atlas"
                );
                var atlasTemplate = PrepareTextureTemplate(
                    manager.GetTemplateBaseField(
                        instance,
                        atlasInfo,
                        AssetReadFlags.SkipMonoBehaviourFields
                    )
                );
                var atlas = ReadWithTemplate(
                    manager,
                    instance,
                    atlasInfo,
                    atlasTemplate
                );
                PatchAtlas(atlas, metrics, atlasBytes);
                atlasInfo.SetNewData(atlas);

                var materialInfo = RequireAsset(
                    instance.file,
                    target.MaterialPathId,
                    "TMP material"
                );
                var material = manager.GetBaseField(
                    instance,
                    materialInfo,
                    AssetReadFlags.SkipMonoBehaviourFields
                );
                PatchMaterial(material, metrics);
                materialInfo.SetNewData(material);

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
                classPackagePath,
                managedDirectory,
                target,
                metrics,
                atlasBytes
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
        return new TextMeshProFontRewriteResult(
            metrics.Glyphs.Count,
            metrics.AtlasWidth,
            metrics.AtlasHeight,
            Convert.ToHexString(SHA256.HashData(outputBytes)).ToLowerInvariant()
        );
    }

    private static AssetsManager CreateManager(
        string classPackagePath,
        string managedDirectory
    )
    {
        var manager = new AssetsManager
        {
            MonoTempGenerator = new MonoCecilTempGenerator(managedDirectory),
        };
        manager.LoadClassPackage(classPackagePath);
        return manager;
    }

    private static void PatchFont(
        AssetTypeValueField font,
        TextMeshProFontMetrics metrics
    )
    {
        font["fontAssetType"].AsInt = 1;
        var face = font["m_fontInfo"];
        SetFloat(face, "PointSize", metrics.Face.PointSize);
        SetFloat(face, "Scale", metrics.Face.Scale);
        face["CharacterCount"].AsInt = metrics.Glyphs.Count;
        SetFloat(face, "LineHeight", metrics.Face.LineHeight);
        SetFloat(face, "Baseline", metrics.Face.Baseline);
        SetFloat(face, "Ascender", metrics.Face.Ascender);
        SetFloat(face, "Descender", metrics.Face.Descender);
        SetFloat(face, "CenterLine", metrics.Face.CenterLine);
        SetFloat(
            face,
            "SuperscriptOffset",
            metrics.Face.SuperscriptOffset
        );
        SetFloat(face, "SubscriptOffset", metrics.Face.SubscriptOffset);
        SetFloat(face, "SubSize", metrics.Face.SubSize);
        SetFloat(face, "Underline", metrics.Face.Underline);
        SetFloat(
            face,
            "UnderlineThickness",
            metrics.Face.UnderlineThickness
        );
        SetFloat(face, "TabWidth", metrics.Face.TabWidth);
        SetFloat(face, "Padding", metrics.Face.Padding);
        SetFloat(face, "AtlasWidth", metrics.AtlasWidth);
        SetFloat(face, "AtlasHeight", metrics.AtlasHeight);

        var glyphArray = font["m_glyphInfoList.Array"];
        glyphArray.Children.Clear();
        foreach (var metric in metrics.Glyphs)
        {
            var glyph = ValueBuilder.DefaultValueFieldFromArrayTemplate(
                glyphArray
            );
            glyph["id"].AsInt = metric.Id;
            SetFloat(glyph, "x", metric.X);
            SetFloat(glyph, "y", metric.Y);
            SetFloat(glyph, "width", metric.Width);
            SetFloat(glyph, "height", metric.Height);
            SetFloat(glyph, "xOffset", metric.XOffset);
            SetFloat(glyph, "yOffset", metric.YOffset);
            SetFloat(glyph, "xAdvance", metric.XAdvance);
            glyphArray.Children.Add(glyph);
        }

        font["m_kerningInfo.kerningPairs.Array"].Children.Clear();
        font["m_kerningPair.AscII_Left"].AsInt = 0;
        font["m_kerningPair.AscII_Right"].AsInt = 0;
        SetFloat(font["m_kerningPair"], "XadvanceOffset", 0);

        var creation = font["fontCreationSettings"];
        creation["fontSizingMode"].AsInt = 0;
        creation["fontSize"].AsInt = checked((int)metrics.Face.PointSize);
        creation["fontPadding"].AsInt = metrics.GradientScale - 1;
        creation["fontPackingMode"].AsInt = 0;
        creation["fontAtlasWidth"].AsInt = metrics.AtlasWidth;
        creation["fontAtlasHeight"].AsInt = metrics.AtlasHeight;
        creation["fontCharacterSet"].AsInt = 6;
        creation["fontStyle"].AsInt = 0;
        SetFloat(creation, "fontStlyeModifier", 0);
        creation["fontRenderMode"].AsInt = 0;
        creation["fontKerning"].AsBool = false;
    }

    private static void PatchAtlas(
        AssetTypeValueField atlas,
        TextMeshProFontMetrics metrics,
        byte[] atlasBytes
    )
    {
        atlas["m_Width"].AsInt = metrics.AtlasWidth;
        atlas["m_Height"].AsInt = metrics.AtlasHeight;
        atlas["m_CompleteImageSize"].AsInt = atlasBytes.Length;
        atlas["m_TextureFormat"].AsInt = 1;
        atlas["m_MipCount"].AsInt = 1;
        atlas["m_ImageCount"].AsInt = 1;
        atlas["m_TextureDimension"].AsInt = 2;
        atlas["image data"].AsByteArray = atlasBytes;
        atlas["m_StreamData.offset"].AsUInt = 0;
        atlas["m_StreamData.size"].AsUInt = 0;
        atlas["m_StreamData.path"].AsString = "";
    }

    private static void PatchMaterial(
        AssetTypeValueField material,
        TextMeshProFontMetrics metrics
    )
    {
        var replacements = new Dictionary<string, float>(
            StringComparer.Ordinal
        )
        {
            ["_TextureWidth"] = metrics.AtlasWidth,
            ["_TextureHeight"] = metrics.AtlasHeight,
            ["_GradientScale"] = metrics.GradientScale,
        };
        var replaced = new HashSet<string>(StringComparer.Ordinal);
        foreach (
            var item in material["m_SavedProperties.m_Floats.Array"].Children
        )
        {
            var name = item["first"].AsString;
            if (replacements.TryGetValue(name, out var value))
            {
                item["second"].AsFloat = value;
                replaced.Add(name);
            }
        }

        if (!replaced.SetEquals(replacements.Keys))
        {
            throw new LocalizerException(
                "TMP material is missing one or more atlas dimension properties"
            );
        }
    }

    private static void ValidateOutput(
        string sourcePath,
        string outputPath,
        string classPackagePath,
        string managedDirectory,
        TextMeshProFontProfile target,
        TextMeshProFontMetrics metrics,
        byte[] expectedAtlas
    )
    {
        var sourceManager = CreateManager(
            classPackagePath,
            managedDirectory
        );
        var outputManager = CreateManager(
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
                    "Unity asset PathID set changed after the TMP font rewrite"
                );
            }

            var changedPathIds = new HashSet<long>
            {
                target.FontAssetPathId,
                target.AtlasPathId,
                target.MaterialPathId,
            };
            foreach (var (pathId, sourceInfo) in sourceInfos)
            {
                var outputInfo = outputInfos[pathId];
                if (sourceInfo.TypeId != outputInfo.TypeId)
                {
                    throw new LocalizerException(
                        $"TMP font rewrite changed the type of PathID {pathId}"
                    );
                }

                if (changedPathIds.Contains(pathId))
                {
                    continue;
                }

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
                        $"TMP font rewrite unexpectedly changed PathID {pathId}"
                    );
                }
            }

            var fontInfo = RequireAsset(
                output.file,
                target.FontAssetPathId,
                "TMP font"
            );
            var font = outputManager.GetBaseField(
                output,
                fontInfo,
                AssetReadFlags.None
            );
            if (
                font["m_glyphInfoList.Array"].Children.Count
                    != metrics.Glyphs.Count
                || font["m_fontInfo.CharacterCount"].AsInt
                    != metrics.Glyphs.Count
                || checked((int)font["m_fontInfo.AtlasWidth"].AsFloat)
                    != metrics.AtlasWidth
                || checked((int)font["m_fontInfo.AtlasHeight"].AsFloat)
                    != metrics.AtlasHeight
            )
            {
                throw new LocalizerException(
                    "Re-read TMP font metadata does not match the input"
                );
            }

            var atlasInfo = RequireAsset(
                output.file,
                target.AtlasPathId,
                "TMP atlas"
            );
            var atlasTemplate = PrepareTextureTemplate(
                outputManager.GetTemplateBaseField(
                    output,
                    atlasInfo,
                    AssetReadFlags.SkipMonoBehaviourFields
                )
            );
            var atlas = ReadWithTemplate(
                outputManager,
                output,
                atlasInfo,
                atlasTemplate
            );
            if (
                atlas["m_Width"].AsInt != metrics.AtlasWidth
                || atlas["m_Height"].AsInt != metrics.AtlasHeight
                || atlas["m_TextureFormat"].AsInt != 1
                || !atlas["image data"]
                    .AsByteArray.AsSpan()
                    .SequenceEqual(expectedAtlas)
            )
            {
                throw new LocalizerException(
                    "Re-read TMP atlas does not match the input"
                );
            }

            var materialInfo = RequireAsset(
                output.file,
                target.MaterialPathId,
                "TMP material"
            );
            var material = outputManager.GetBaseField(
                output,
                materialInfo,
                AssetReadFlags.SkipMonoBehaviourFields
            );
            var materialFloats = material[
                "m_SavedProperties.m_Floats.Array"
            ]
                .Children.ToDictionary(
                    item => item["first"].AsString,
                    item => item["second"].AsFloat
                );
            if (
                materialFloats["_TextureWidth"] != metrics.AtlasWidth
                || materialFloats["_TextureHeight"] != metrics.AtlasHeight
                || materialFloats["_GradientScale"] != metrics.GradientScale
            )
            {
                throw new LocalizerException(
                    "Re-read TMP material does not match the input"
                );
            }
        }
        finally
        {
            sourceManager.UnloadAllAssetsFiles(true);
            outputManager.UnloadAllAssetsFiles(true);
        }
    }

    private static AssetTypeTemplateField PrepareTextureTemplate(
        AssetTypeTemplateField template
    )
    {
        var imageData = template.Children.SingleOrDefault(
            child => child.Name == "image data"
        ) ?? throw new LocalizerException(
            "TMP atlas template is missing image data"
        );
        imageData.ValueType = AssetValueType.ByteArray;
        return template;
    }

    private static AssetTypeValueField ReadWithTemplate(
        AssetsManager manager,
        AssetsFileInstance instance,
        AssetFileInfo info,
        AssetTypeTemplateField template
    )
    {
        lock (instance.LockReader)
        {
            return template.MakeValue(
                instance.file.Reader,
                info.GetAbsoluteByteOffset(instance.file),
                manager.GetRefTypeManager(instance)
            );
        }
    }

    private static AssetFileInfo RequireAsset(
        AssetsFile file,
        long pathId,
        string label
    ) =>
        file.GetAssetInfo(pathId)
        ?? throw new LocalizerException(
            $"{label} PathID not found: {pathId}"
        );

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

    private static byte[] ReadGzip(string path)
    {
        using var input = File.OpenRead(path);
        using var gzip = new GZipStream(
            input,
            CompressionMode.Decompress
        );
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        return output.ToArray();
    }

    private static void RequireFile(string path, string label)
    {
        if (!File.Exists(path))
        {
            throw new LocalizerException($"{label} not found: {path}");
        }
    }

    private static void SetFloat(
        AssetTypeValueField field,
        string name,
        double value
    )
    {
        field[name].AsFloat = checked((float)value);
    }
}

internal readonly record struct TextMeshProFontRewriteResult(
    int GlyphCount,
    int AtlasWidth,
    int AtlasHeight,
    string Sha256
);

internal readonly record struct TextMeshProFontSource(
    TextMeshProFontMetrics Metrics,
    byte[] AtlasBytes
);

sealed class TextMeshProFontMetrics
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        AllowTrailingCommas = false,
        PropertyNameCaseInsensitive = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };
    private static readonly JsonSerializerOptions RenderJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    [JsonPropertyName("schema_version")]
    public required int SchemaVersion { get; init; }

    [JsonPropertyName("atlas_width")]
    public required int AtlasWidth { get; init; }

    [JsonPropertyName("atlas_height")]
    public required int AtlasHeight { get; init; }

    [JsonPropertyName("gradient_scale")]
    public required int GradientScale { get; init; }

    [JsonPropertyName("face")]
    public required TextMeshProFaceMetrics Face { get; init; }

    [JsonPropertyName("glyphs")]
    public required List<TextMeshProGlyphMetric> Glyphs { get; init; }

    public static TextMeshProFontMetrics Load(string path)
    {
        var metrics = JsonSerializer.Deserialize<TextMeshProFontMetrics>(
            File.ReadAllBytes(path),
            JsonOptions
        ) ?? throw new LocalizerException(
            $"TMP font metrics are empty: {path}"
        );
        metrics.Validate(path);
        return metrics;
    }

    public string Render() =>
        JsonSerializer.Serialize(this, RenderJsonOptions) + "\n";

    public void ValidateCoverage(IEnumerable<string> texts)
    {
        var glyphIds = Glyphs.Select(glyph => glyph.Id).ToHashSet();
        var missing = new SortedSet<int>();
        foreach (var text in texts)
        {
            foreach (var rune in text.EnumerateRunes())
            {
                if (
                    !Rune.IsControl(rune)
                    && !glyphIds.Contains(rune.Value)
                )
                {
                    missing.Add(rune.Value);
                }
            }
        }

        if (missing.Count != 0)
        {
            throw new LocalizerException(
                "TMP font package is missing translated characters: "
                    + string.Join(
                        ", ",
                        missing.Select(
                            value => $"U+{value:X4}"
                        )
                    )
            );
        }
    }

    internal void Validate(string path)
    {
        if (SchemaVersion != 1)
        {
            throw new LocalizerException(
                $"Unsupported TMP font metrics schema version "
                    + $"{SchemaVersion}: {path}"
            );
        }

        if (
            AtlasWidth <= 0
            || AtlasHeight <= 0
            || GradientScale <= 0
            || Glyphs.Count == 0
        )
        {
            throw new LocalizerException(
                $"Invalid TMP font metrics dimensions: {path}"
            );
        }

        var glyphIds = new HashSet<int>();
        foreach (var glyph in Glyphs)
        {
            if (
                glyph.Id < 0
                || glyph.Id > 0x10FFFF
                || !glyphIds.Add(glyph.Id)
            )
            {
                throw new LocalizerException(
                    $"Invalid or duplicate TMP glyph ID {glyph.Id}: {path}"
                );
            }
        }
    }
}

sealed class TextMeshProFaceMetrics
{
    public required string Name { get; init; }
    public required double PointSize { get; init; }
    public required double Scale { get; init; }
    public required int CharacterCount { get; init; }
    public required double LineHeight { get; init; }
    public required double Baseline { get; init; }
    public required double Ascender { get; init; }
    public required double Descender { get; init; }
    public required double CenterLine { get; init; }
    public required double SuperscriptOffset { get; init; }
    public required double SubscriptOffset { get; init; }
    public required double SubSize { get; init; }
    public required double Underline { get; init; }
    public required double UnderlineThickness { get; init; }
    public required double TabWidth { get; init; }
    public required double Padding { get; init; }
    public required double AtlasWidth { get; init; }
    public required double AtlasHeight { get; init; }
}

sealed class TextMeshProGlyphMetric
{
    [JsonPropertyName("id")]
    public required int Id { get; init; }

    [JsonPropertyName("x")]
    public required double X { get; init; }

    [JsonPropertyName("y")]
    public required double Y { get; init; }

    [JsonPropertyName("width")]
    public required double Width { get; init; }

    [JsonPropertyName("height")]
    public required double Height { get; init; }

    [JsonPropertyName("xOffset")]
    public required double XOffset { get; init; }

    [JsonPropertyName("yOffset")]
    public required double YOffset { get; init; }

    [JsonPropertyName("xAdvance")]
    public required double XAdvance { get; init; }
}
