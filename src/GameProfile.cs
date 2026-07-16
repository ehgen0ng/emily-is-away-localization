using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed class GameProfile
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        AllowTrailingCommas = false,
        PropertyNameCaseInsensitive = false,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public required int SchemaVersion { get; init; }

    public required string Id { get; init; }

    public required string DisplayName { get; init; }

    public required bool BuildEnabled { get; init; }

    public required string DefaultPlatform { get; init; }

    public List<string> ProtectedStringIds { get; init; } = [];

    public required Dictionary<string, GamePlatformProfile> Platforms { get; init; }

    public static GameProfile Load(string root, string gameId)
    {
        gameId = ValidateId(gameId, "game ID");
        var path = Path.Combine(root, "profiles", $"{gameId}.json");
        if (!File.Exists(path))
        {
            throw new LocalizerException($"Game profile not found: {path}");
        }

        var profile = JsonSerializer.Deserialize<GameProfile>(
            File.ReadAllBytes(path),
            JsonOptions
        ) ?? throw new LocalizerException($"Game profile is empty: {path}");
        profile.Validate(gameId, path);
        return profile;
    }

    public string ResolvePlatform(string? requestedPlatform)
    {
        var platform = string.IsNullOrWhiteSpace(requestedPlatform)
            ? DefaultPlatform
            : requestedPlatform.ToLowerInvariant();
        platform = ValidateId(platform, "platform");
        if (!Platforms.ContainsKey(platform))
        {
            throw new LocalizerException(
                $"{DisplayName} does not support platform '{platform}'. Available platforms: "
                    + string.Join(", ", Platforms.Keys.Order(StringComparer.Ordinal))
            );
        }

        return platform;
    }

    public static string ValidateId(string value, string label)
    {
        if (
            string.IsNullOrWhiteSpace(value)
            || value.Any(
                character =>
                    !char.IsAsciiLetterOrDigit(character)
                    && character != '-'
                    && character != '_'
            )
        )
        {
            throw new LocalizerException($"Invalid {label}: {value}");
        }

        return value;
    }

    private void Validate(string requestedId, string path)
    {
        if (SchemaVersion != 1)
        {
            throw new LocalizerException(
                $"Unsupported game profile schema version {SchemaVersion}: {path}"
            );
        }

        if (!string.Equals(Id, requestedId, StringComparison.Ordinal))
        {
            throw new LocalizerException(
                $"Game profile ID does not match its filename: {Id} != {requestedId}"
            );
        }

        _ = ValidateId(Id, "game ID");
        if (string.IsNullOrWhiteSpace(DisplayName))
        {
            throw new LocalizerException($"Game profile is missing display_name: {path}");
        }

        if (Platforms is null || Platforms.Count == 0)
        {
            throw new LocalizerException($"Game profile has no platform configuration: {path}");
        }

        foreach (var (platform, configuration) in Platforms)
        {
            if (configuration is null)
            {
                throw new LocalizerException($"Platform configuration cannot be null: {Id}/{platform}");
            }

            var normalized = ValidateId(platform, "platform").ToLowerInvariant();
            if (!string.Equals(platform, normalized, StringComparison.Ordinal))
            {
                throw new LocalizerException($"Platform names must be lowercase: {platform}");
            }

            configuration.Validate(Id, platform);
        }

        var normalizedDefault = ValidateId(DefaultPlatform, "default platform")
            .ToLowerInvariant();
        if (!string.Equals(DefaultPlatform, normalizedDefault, StringComparison.Ordinal))
        {
            throw new LocalizerException("default_platform must be lowercase");
        }

        if (!Platforms.ContainsKey(DefaultPlatform))
        {
            throw new LocalizerException(
                $"default_platform is not listed in platforms: {DefaultPlatform}"
            );
        }

        var protectedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in ProtectedStringIds)
        {
            if (
                id.Length != 11
                || !id.StartsWith("us_", StringComparison.Ordinal)
                || !id.AsSpan(3).ToString().All(Uri.IsHexDigit)
            )
            {
                throw new LocalizerException(
                    $"Invalid protected string ID: {Id}/{id}"
                );
            }

            if (!protectedIds.Add(id))
            {
                throw new LocalizerException(
                    $"Duplicate protected string ID: {Id}/{id}"
                );
            }
        }
    }
}

sealed class GamePlatformProfile
{
    public UnityFontProfile? UnityFont { get; init; }

    public TextMeshProFontProfile? TextMeshProFont { get; init; }

    public List<string> UnityTextAssets { get; init; } = [];

    public bool HasPatchTargets =>
        UnityFont is not null
        || TextMeshProFont is not null
        || UnityTextAssets.Count != 0;

    public void Validate(string gameId, string platform)
    {
        if (UnityFont is not null)
        {
            ValidateAssetFile(
                UnityFont.AssetFile,
                $"font asset filename: {gameId}/{platform}"
            );

            if (UnityFont.PathId <= 0)
            {
                throw new LocalizerException(
                    $"Invalid font PathID: {gameId}/{platform}/{UnityFont.PathId}"
                );
            }
        }

        if (TextMeshProFont is not null)
        {
            ValidateAssetFile(
                TextMeshProFont.AssetFile,
                $"TMP font asset filename: {gameId}/{platform}"
            );
            if (
                TextMeshProFont.FontAssetPathId <= 0
                || TextMeshProFont.AtlasPathId <= 0
                || TextMeshProFont.MaterialPathId <= 0
            )
            {
                throw new LocalizerException(
                    $"Invalid TMP font PathID configuration: {gameId}/{platform}"
                );
            }

            if (
                new[]
                {
                    TextMeshProFont.FontAssetPathId,
                    TextMeshProFont.AtlasPathId,
                    TextMeshProFont.MaterialPathId,
                }.Distinct().Count() != 3
            )
            {
                throw new LocalizerException(
                    $"TMP font PathIDs must be distinct: {gameId}/{platform}"
                );
            }

        }

        var assetFiles = new HashSet<string>(StringComparer.Ordinal);
        foreach (var assetFile in UnityTextAssets)
        {
            ValidateAssetFile(
                assetFile,
                $"Unity text asset filename: {gameId}/{platform}"
            );
            if (!assetFiles.Add(assetFile))
            {
                throw new LocalizerException(
                    $"Duplicate Unity text asset filename: {gameId}/{platform}/{assetFile}"
                );
            }
        }
    }

    private static void ValidateAssetFile(string assetFile, string label)
    {
        if (
            string.IsNullOrWhiteSpace(assetFile)
            || Path.IsPathRooted(assetFile)
            || !string.Equals(
                assetFile,
                Path.GetFileName(assetFile),
                StringComparison.Ordinal
            )
        )
        {
            throw new LocalizerException($"Invalid {label}: {assetFile}");
        }
    }
}

sealed class UnityFontProfile
{
    public required string AssetFile { get; init; }

    public required long PathId { get; init; }
}

sealed class TextMeshProFontProfile
{
    public required string AssetFile { get; init; }

    public required long FontAssetPathId { get; init; }

    public required long AtlasPathId { get; init; }

    public required long MaterialPathId { get; init; }
}
