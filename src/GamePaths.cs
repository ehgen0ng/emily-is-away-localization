internal sealed class GamePaths
{
    public GamePaths(string root, GameProfile profile, string platform)
    {
        Root = Path.GetFullPath(root);
        Profile = profile;
        Platform = profile.ResolvePlatform(platform);
        OriginalPlatformDirectory = Path.Combine(
            Root,
            "work",
            "originals",
            profile.Id,
            Platform
        );
        DataDirectory = FindUnityDataDirectory(OriginalPlatformDirectory);
        AssemblyPath = Path.Combine(
            DataDirectory,
            "Managed",
            "Assembly-CSharp.dll"
        );
        ManagedDirectory = Path.Combine(DataDirectory, "Managed");
        CatalogPath = Path.Combine(
            Root,
            "catalog",
            profile.Id,
            "strings.json"
        );
        UnityCatalogPath = Path.Combine(
            Root,
            "catalog",
            profile.Id,
            "unity-strings.json"
        );
    }

    public string Root { get; }

    public GameProfile Profile { get; }

    public string Platform { get; }

    public string OriginalPlatformDirectory { get; }

    public string DataDirectory { get; }

    public string AssemblyPath { get; }

    public string ManagedDirectory { get; }

    public string CatalogPath { get; }

    public string UnityCatalogPath { get; }

    public string UnityClassDatabasePath =>
        Path.Combine(
            Root,
            "lib",
            "AssetsTools.NET",
            "ClassData.tpk"
        );

    public string LocaleStringsPath(string locale) =>
        Path.Combine(Root, "locales", Profile.Id, locale, "strings.json");

    public string LocaleUnityStringsPath(string locale) =>
        Path.Combine(
            Root,
            "locales",
            Profile.Id,
            locale,
            "unity-strings.json"
        );

    public string DistDirectory(string locale) =>
        Path.Combine(Root, "dist", Profile.Id, locale, Platform);

    public string DistAssemblyPath(string locale) =>
        Path.Combine(DistDirectory(locale), "Assembly-CSharp.dll");

    public string DistAssetPath(string locale, string assetFile) =>
        Path.Combine(DistDirectory(locale), assetFile);

    public string UnityFontPath(string locale) =>
        Path.Combine(
            Root,
            "assets",
            "fonts",
            Profile.Id,
            locale,
            "font.ttf"
        );

    public string TextMeshProFontMetricsPath(string locale) =>
        Path.Combine(
            Root,
            "assets",
            "fonts",
            Profile.Id,
            locale,
            "metrics.json"
        );

    public string TextMeshProFontAtlasPath(string locale) =>
        Path.Combine(
            Root,
            "assets",
            "fonts",
            Profile.Id,
            locale,
            "atlas-alpha8.bin.gz"
        );

    public string SourceAssetPath(string assetFile) =>
        Path.Combine(DataDirectory, assetFile);

    private static string FindUnityDataDirectory(string platformDirectory)
    {
        if (!Directory.Exists(platformDirectory))
        {
            throw new LocalizerException(
                $"Original game platform directory not found: {platformDirectory}"
            );
        }

        var candidates = new HashSet<string>(StringComparer.Ordinal);
        AddCandidate(platformDirectory, candidates);
        AddCandidate(Path.Combine(platformDirectory, "Data"), candidates);

        foreach (
            var assemblyPath in Directory.EnumerateFiles(
                platformDirectory,
                "Assembly-CSharp.dll",
                SearchOption.AllDirectories
            )
        )
        {
            var managedDirectory = Path.GetDirectoryName(assemblyPath);
            if (
                string.IsNullOrEmpty(managedDirectory)
                || !string.Equals(
                    Path.GetFileName(managedDirectory),
                    "Managed",
                    StringComparison.Ordinal
                )
            )
            {
                continue;
            }

            var dataDirectory = Path.GetDirectoryName(managedDirectory);
            if (!string.IsNullOrEmpty(dataDirectory))
            {
                candidates.Add(Path.GetFullPath(dataDirectory));
            }
        }

        if (candidates.Count == 0)
        {
            throw new LocalizerException(
                "Unity Data directory not found. Ensure the platform directory contains "
                    + "exactly one Managed/Assembly-CSharp.dll: "
                    + platformDirectory
            );
        }

        if (candidates.Count > 1)
        {
            var nearestCandidates = candidates
                .GroupBy(
                    candidate =>
                        Path.GetRelativePath(
                            platformDirectory,
                            candidate
                        )
                        .Split(
                            Path.DirectorySeparatorChar,
                            StringSplitOptions.RemoveEmptyEntries
                        )
                        .Length
                )
                .OrderBy(group => group.Key)
                .First()
                .Order(StringComparer.Ordinal)
                .ToList();
            if (nearestCandidates.Count == 1)
            {
                return nearestCandidates[0];
            }

            throw new LocalizerException(
                "Multiple equally near Unity Data directories found; "
                    + "unable to determine which one to use: "
                    + string.Join(", ", nearestCandidates)
            );
        }

        return candidates.Single();
    }

    private static void AddCandidate(
        string dataDirectory,
        HashSet<string> candidates
    )
    {
        if (
            File.Exists(
                Path.Combine(
                    dataDirectory,
                    "Managed",
                    "Assembly-CSharp.dll"
                )
            )
        )
        {
            candidates.Add(Path.GetFullPath(dataDirectory));
        }
    }
}
