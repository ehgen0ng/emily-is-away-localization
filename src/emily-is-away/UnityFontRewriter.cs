using System.Security.Cryptography;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

internal static class UnityFontRewriter
{
    public static FontRewriteResult Rewrite(
        string sourcePath,
        string outputPath,
        string fontPath,
        string classPackagePath,
        long fontPathId
    )
    {
        sourcePath = Path.GetFullPath(sourcePath);
        outputPath = Path.GetFullPath(outputPath);
        fontPath = Path.GetFullPath(fontPath);
        classPackagePath = Path.GetFullPath(classPackagePath);
        if (string.Equals(sourcePath, outputPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new LocalizerException(
                "Refusing to overwrite the original Unity asset in place"
            );
        }

        if (!File.Exists(classPackagePath))
        {
            throw new LocalizerException(
                $"Class database not found: {classPackagePath}"
            );
        }

        if (!File.Exists(fontPath))
        {
            throw new LocalizerException($"Font file not found: {fontPath}");
        }

        var fontBytes = File.ReadAllBytes(fontPath);
        if (!IsSupportedFont(fontBytes))
        {
            throw new LocalizerException("Font is not a valid TTF/OTF file");
        }

        var outputDirectory = Path.GetDirectoryName(outputPath);
        if (string.IsNullOrEmpty(outputDirectory))
        {
            throw new LocalizerException(
                $"Invalid output Unity asset path: {outputPath}"
            );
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
                var fontInfo = assetsFile.GetAssetInfo(fontPathId);
                if (
                    fontInfo is null
                    || fontInfo.TypeId != (int)AssetClassID.Font
                )
                {
                    throw new LocalizerException(
                        $"PathID {fontPathId} is not the expected Unity Font asset"
                    );
                }

                var template = manager.GetTemplateBaseField(
                    fileInstance,
                    fontInfo
                );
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
                        "Unity Font is missing m_FontData.Array"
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
                fontBytes,
                fontPathId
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
            throw new LocalizerException(
                "Unity Font template is missing m_FontData.Array"
            );
        }

        array.ValueType = AssetValueType.ByteArray;
    }

    private static void ValidateOutput(
        string sourcePath,
        string outputPath,
        string classPackagePath,
        byte[] expectedFont,
        long fontPathId
    )
    {
        var sourceManager = new AssetsManager();
        var outputManager = new AssetsManager();
        try
        {
            sourceManager.LoadClassPackage(classPackagePath);
            outputManager.LoadClassPackage(classPackagePath);
            var sourceInstance = sourceManager.LoadAssetsFile(
                sourcePath,
                false
            );
            var outputInstance = outputManager.LoadAssetsFile(
                outputPath,
                false
            );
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
                throw new LocalizerException(
                    "Unity asset set changed after the font rewrite"
                );
            }

            foreach (var (pathId, sourceInfo) in sourceInfos)
            {
                var outputInfo = outputInfos[pathId];
                if (sourceInfo.TypeId != outputInfo.TypeId)
                {
                    throw new LocalizerException(
                        $"Font rewrite changed the type of PathID {pathId}"
                    );
                }

                if (pathId == fontPathId)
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
                        $"Font rewrite unexpectedly changed PathID {pathId}"
                    );
                }
            }

            var outputFontInfo = outputInfos[fontPathId];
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
                throw new LocalizerException(
                    "Re-read Unity font data does not match the input"
                );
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

internal readonly record struct FontRewriteResult(
    string FontName,
    int OriginalFontBytes,
    int NewFontBytes,
    string Sha256
);
