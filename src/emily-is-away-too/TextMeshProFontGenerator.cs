using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using static StbTrueTypeSharp.StbTrueType;

internal static class TextMeshProFontGenerator
{
    private const int AtlasWidth = 4096;
    private const int AtlasHeight = 4096;
    private const int FontEmSize = 64;
    private const int GlyphMargin = 2;
    private const int SdfPadding = 5;
    private const int SdfOnEdgeValue = 128;
    private const int SdfSpread = 5;
    private const int WeightPixels = 1;
    private const double OriginalGlyphScale =
        0.5582955879885926;

    public static unsafe TextMeshProFontGenerationResult Generate(
        string sourceAssetPath,
        string fontPath,
        string metricsOutputPath,
        string atlasOutputPath,
        string classPackagePath,
        string managedDirectory,
        TextMeshProFontProfile target,
        IEnumerable<string> requiredTexts
    )
    {
        sourceAssetPath = Path.GetFullPath(sourceAssetPath);
        fontPath = Path.GetFullPath(fontPath);
        metricsOutputPath = Path.GetFullPath(metricsOutputPath);
        atlasOutputPath = Path.GetFullPath(atlasOutputPath);
        RequireFile(fontPath, "source font");

        var source = TextMeshProFontRewriter.ReadSource(
            sourceAssetPath,
            classPackagePath,
            managedDirectory,
            target
        );
        var sourceGlyphs = source.Metrics.Glyphs.ToDictionary(
            glyph => glyph.Id
        );
        var requiredCodePoints = CollectCodePoints(
            requiredTexts,
            sourceGlyphs.Keys
        );
        var sourceAtlas = FlipVertically(
            source.AtlasBytes,
            source.Metrics.AtlasWidth,
            source.Metrics.AtlasHeight
        );
        var glyphBitmaps = sourceGlyphs.Values
            .OrderBy(glyph => glyph.Id)
            .Select(
                glyph =>
                    CopySourceGlyph(
                        sourceAtlas,
                        source.Metrics.AtlasWidth,
                        source.Metrics.AtlasHeight,
                        glyph
                    )
            )
            .ToList();

        var fontBytes = File.ReadAllBytes(fontPath);
        using var font =
            CreateFont(fontBytes, 0)
            ?? throw new LocalizerException(
                $"Font is not a valid TTF/OTF file: {fontPath}"
            );
        var scale = stbtt_ScaleForMappingEmToPixels(
            font,
            FontEmSize
        );
        var generatedCount = 0;
        foreach (
            var codePoint in requiredCodePoints.Where(
                codePoint => !sourceGlyphs.ContainsKey(codePoint)
            )
        )
        {
            glyphBitmaps.Add(GenerateGlyph(font, scale, codePoint));
            generatedCount++;
        }

        var atlas = new byte[checked(AtlasWidth * AtlasHeight)];
        var metricsById = PackGlyphs(glyphBitmaps, atlas);
        var metrics = new TextMeshProFontMetrics
        {
            SchemaVersion = 1,
            AtlasWidth = AtlasWidth,
            AtlasHeight = AtlasHeight,
            GradientScale = SdfPadding + 1,
            Face = CopyFace(
                source.Metrics.Face,
                metricsById.Count
            ),
            Glyphs = metricsById.Values.ToList(),
        };
        metrics.Validate(metricsOutputPath);
        metrics.ValidateCoverage(requiredTexts);

        var unityAtlas = FlipVertically(
            atlas,
            AtlasWidth,
            AtlasHeight
        );
        WriteOutputsAtomically(
            metricsOutputPath,
            metrics.Render(),
            atlasOutputPath,
            unityAtlas
        );

        return new TextMeshProFontGenerationResult(
            sourceGlyphs.Count,
            generatedCount,
            metrics.Glyphs.Count,
            AtlasWidth,
            AtlasHeight,
            Sha256(File.ReadAllBytes(metricsOutputPath)),
            Sha256(File.ReadAllBytes(atlasOutputPath))
        );
    }

    private static SortedSet<int> CollectCodePoints(
        IEnumerable<string> texts,
        IEnumerable<int> sourceCodePoints
    )
    {
        var codePoints = new SortedSet<int>(sourceCodePoints);
        foreach (var text in texts)
        {
            foreach (var rune in text.EnumerateRunes())
            {
                if (!Rune.IsControl(rune))
                {
                    codePoints.Add(rune.Value);
                }
            }
        }

        return codePoints;
    }

    private static GlyphBitmap CopySourceGlyph(
        byte[] sourceAtlas,
        int atlasWidth,
        int atlasHeight,
        TextMeshProGlyphMetric metric
    )
    {
        if (metric.Id == 32)
        {
            return new GlyphBitmap(
                metric.Id,
                1,
                1,
                [0],
                0,
                0,
                metric.XAdvance * OriginalGlyphScale
            );
        }

        var x = RequirePixelValue(metric.X, "source glyph x", metric.Id);
        var y = RequirePixelValue(metric.Y, "source glyph y", metric.Id);
        var sourceWidth = checked((int)Math.Ceiling(metric.Width));
        var sourceHeight = checked((int)Math.Ceiling(metric.Height));
        if (
            sourceWidth <= 0
            || sourceHeight <= 0
            || x < 0
            || y < 0
            || x + sourceWidth > atlasWidth
            || y + sourceHeight > atlasHeight
        )
        {
            throw new LocalizerException(
                $"Original TMP glyph U+{metric.Id:X4} is outside its atlas"
            );
        }

        var sourcePixels = new byte[checked(sourceWidth * sourceHeight)];
        for (var row = 0; row < sourceHeight; row++)
        {
            Buffer.BlockCopy(
                sourceAtlas,
                checked((y + row) * atlasWidth + x),
                sourcePixels,
                row * sourceWidth,
                sourceWidth
            );
        }

        var width = Math.Max(
            1,
            checked(
                (int)Math.Round(
                    metric.Width * OriginalGlyphScale
                )
            )
        );
        var height = Math.Max(
            1,
            checked(
                (int)Math.Round(
                    metric.Height * OriginalGlyphScale
                )
            )
        );
        return new GlyphBitmap(
            metric.Id,
            width,
            height,
            ResizeNearest(
                sourcePixels,
                sourceWidth,
                sourceHeight,
                width,
                height
            ),
            metric.XOffset * OriginalGlyphScale,
            metric.YOffset * OriginalGlyphScale,
            metric.XAdvance * OriginalGlyphScale
        );
    }

    private static unsafe GlyphBitmap GenerateGlyph(
        stbtt_fontinfo font,
        float scale,
        int codePoint
    )
    {
        if (stbtt_FindGlyphIndex(font, codePoint) == 0)
        {
            throw new LocalizerException(
                $"Source font is missing U+{codePoint:X4}"
            );
        }

        var advance = 0;
        var leftSideBearing = 0;
        stbtt_GetCodepointHMetrics(
            font,
            codePoint,
            &advance,
            &leftSideBearing
        );

        var width = 0;
        var height = 0;
        var xOffset = 0;
        var yOffset = 0;
        var distanceScale =
            (float)SdfOnEdgeValue / SdfSpread;
        var pointer = stbtt_GetCodepointSDF(
            font,
            scale,
            codePoint,
            SdfPadding,
            SdfOnEdgeValue,
            distanceScale,
            &width,
            &height,
            &xOffset,
            &yOffset
        );
        if (pointer == null || width <= 0 || height <= 0)
        {
            if (pointer != null)
            {
                stbtt_FreeSDF(pointer, null);
            }

            throw new LocalizerException(
                $"Source font could not render U+{codePoint:X4}"
            );
        }

        var pixels = new byte[checked(width * height)];
        try
        {
            Marshal.Copy((nint)pointer, pixels, 0, pixels.Length);
        }
        finally
        {
            stbtt_FreeSDF(pointer, null);
        }

        var weightOffset = checked(
            (int)Math.Round(distanceScale * WeightPixels)
        );
        for (var index = 0; index < pixels.Length; index++)
        {
            pixels[index] = checked(
                (byte)Math.Min(byte.MaxValue, pixels[index] + weightOffset)
            );
        }

        return new GlyphBitmap(
            codePoint,
            width,
            height,
            pixels,
            xOffset,
            -yOffset,
            advance * scale
        );
    }

    private static SortedDictionary<int, TextMeshProGlyphMetric> PackGlyphs(
        IEnumerable<GlyphBitmap> glyphs,
        byte[] atlas
    )
    {
        var result = new SortedDictionary<int, TextMeshProGlyphMetric>();
        var x = GlyphMargin;
        var y = GlyphMargin;
        var rowHeight = 0;
        foreach (var glyph in glyphs)
        {
            if (glyph.Width + GlyphMargin * 2 > AtlasWidth)
            {
                throw new LocalizerException(
                    $"TMP glyph U+{glyph.Id:X4} is wider than the atlas"
                );
            }

            if (x + glyph.Width + GlyphMargin > AtlasWidth)
            {
                x = GlyphMargin;
                y = checked(y + rowHeight + GlyphMargin);
                rowHeight = 0;
            }

            if (y + glyph.Height + GlyphMargin > AtlasHeight)
            {
                throw new LocalizerException(
                    $"TMP atlas {AtlasWidth}x{AtlasHeight} is too small"
                );
            }

            for (var row = 0; row < glyph.Height; row++)
            {
                Buffer.BlockCopy(
                    glyph.Pixels,
                    row * glyph.Width,
                    atlas,
                    checked((y + row) * AtlasWidth + x),
                    glyph.Width
                );
            }

            if (
                !result.TryAdd(
                    glyph.Id,
                    new TextMeshProGlyphMetric
                    {
                        Id = glyph.Id,
                        X = x,
                        Y = y,
                        Width = glyph.Width,
                        Height = glyph.Height,
                        XOffset = glyph.XOffset,
                        YOffset = glyph.YOffset,
                        XAdvance = glyph.XAdvance,
                    }
                )
            )
            {
                throw new LocalizerException(
                    $"Duplicate TMP glyph U+{glyph.Id:X4}"
                );
            }

            x = checked(x + glyph.Width + GlyphMargin);
            rowHeight = Math.Max(rowHeight, glyph.Height);
        }

        return result;
    }

    private static TextMeshProFaceMetrics CopyFace(
        TextMeshProFaceMetrics source,
        int characterCount
    ) =>
        new()
        {
            Name = source.Name,
            PointSize = source.PointSize * OriginalGlyphScale,
            Scale = source.Scale,
            CharacterCount = characterCount,
            LineHeight = source.LineHeight * OriginalGlyphScale,
            Baseline = source.Baseline * OriginalGlyphScale,
            Ascender = source.Ascender * OriginalGlyphScale,
            Descender = source.Descender * OriginalGlyphScale,
            CenterLine = source.CenterLine * OriginalGlyphScale,
            SuperscriptOffset =
                source.SuperscriptOffset * OriginalGlyphScale,
            SubscriptOffset =
                source.SubscriptOffset * OriginalGlyphScale,
            SubSize = source.SubSize,
            Underline = source.Underline * OriginalGlyphScale,
            UnderlineThickness =
                source.UnderlineThickness * OriginalGlyphScale,
            TabWidth = source.TabWidth * OriginalGlyphScale,
            Padding = source.Padding,
            AtlasWidth = AtlasWidth,
            AtlasHeight = AtlasHeight,
        };

    private static byte[] ResizeNearest(
        byte[] source,
        int sourceWidth,
        int sourceHeight,
        int targetWidth,
        int targetHeight
    )
    {
        var result = new byte[checked(targetWidth * targetHeight)];
        for (var y = 0; y < targetHeight; y++)
        {
            var sourceY = Math.Min(
                sourceHeight - 1,
                checked((int)((long)y * sourceHeight / targetHeight))
            );
            for (var x = 0; x < targetWidth; x++)
            {
                var sourceX = Math.Min(
                    sourceWidth - 1,
                    checked((int)((long)x * sourceWidth / targetWidth))
                );
                result[y * targetWidth + x] =
                    source[sourceY * sourceWidth + sourceX];
            }
        }

        return result;
    }

    private static byte[] FlipVertically(
        byte[] source,
        int width,
        int height
    )
    {
        if (source.Length != checked(width * height))
        {
            throw new LocalizerException(
                $"Alpha8 atlas byte count does not match {width}x{height}"
            );
        }

        var result = new byte[source.Length];
        for (var row = 0; row < height; row++)
        {
            Buffer.BlockCopy(
                source,
                row * width,
                result,
                checked((height - row - 1) * width),
                width
            );
        }

        return result;
    }

    private static int RequirePixelValue(
        double value,
        string label,
        int codePoint
    )
    {
        var rounded = Math.Round(value);
        if (
            value < int.MinValue
            || value > int.MaxValue
            || Math.Abs(value - rounded) > 0.001
        )
        {
            throw new LocalizerException(
                $"{label} is not an integer for U+{codePoint:X4}: {value}"
            );
        }

        return checked((int)rounded);
    }

    private static void WriteOutputsAtomically(
        string metricsPath,
        string metrics,
        string atlasPath,
        byte[] atlas
    )
    {
        var metricsDirectory = Path.GetDirectoryName(metricsPath);
        var atlasDirectory = Path.GetDirectoryName(atlasPath);
        if (
            string.IsNullOrEmpty(metricsDirectory)
            || string.IsNullOrEmpty(atlasDirectory)
        )
        {
            throw new LocalizerException(
                "Invalid TMP font package output path"
            );
        }

        Directory.CreateDirectory(metricsDirectory);
        Directory.CreateDirectory(atlasDirectory);
        var suffix =
            $".{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        var metricsTemporaryPath = metricsPath + suffix;
        var atlasTemporaryPath = atlasPath + suffix;
        try
        {
            File.WriteAllText(
                metricsTemporaryPath,
                metrics,
                new UTF8Encoding(false)
            );
            using (
                var output = new FileStream(
                    atlasTemporaryPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None
                )
            )
            using (
                var gzip = new GZipStream(
                    output,
                    CompressionLevel.SmallestSize,
                    false
                )
            )
            {
                gzip.Write(atlas);
            }

            File.Move(metricsTemporaryPath, metricsPath, true);
            File.Move(atlasTemporaryPath, atlasPath, true);
        }
        finally
        {
            if (File.Exists(metricsTemporaryPath))
            {
                File.Delete(metricsTemporaryPath);
            }

            if (File.Exists(atlasTemporaryPath))
            {
                File.Delete(atlasTemporaryPath);
            }
        }
    }

    private static void RequireFile(string path, string label)
    {
        if (!File.Exists(path))
        {
            throw new LocalizerException($"{label} not found: {path}");
        }
    }

    private static string Sha256(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private sealed record GlyphBitmap(
        int Id,
        int Width,
        int Height,
        byte[] Pixels,
        double XOffset,
        double YOffset,
        double XAdvance
    );
}

internal readonly record struct TextMeshProFontGenerationResult(
    int SourceGlyphCount,
    int GeneratedGlyphCount,
    int GlyphCount,
    int AtlasWidth,
    int AtlasHeight,
    string MetricsSha256,
    string AtlasSha256
);
