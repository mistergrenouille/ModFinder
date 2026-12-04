namespace ModFinder;

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Globalization;
using System.Text.RegularExpressions;

/// <summary>
/// Downloads and indexes the official ExileData community export for Path of Exile 2.
/// The importer deliberately discovers item classes and modifier pools from the data;
/// it does not hard-code a list of tablet types or special-case Waystones.
/// </summary>
public sealed class ExileDataImporter
{
    private const string IndexUrl = "https://data.exiledata.dev/index.json";
    private const string GameId = "poe2";
    private const long MaximumArchiveBytes = 64L * 1024 * 1024;

    private static readonly HttpClient Http = CreateHttpClient();

    private readonly string cacheRoot;

    public ExileDataImporter(string? cacheDirectory = null)
    {
        // Store the dataset alongside the running GameHelper2 installation,
        // not in the user's Windows AppData profile. AppContext.BaseDirectory
        // resolves-the GameHelper2 application folder at runtime.
        cacheRoot = cacheDirectory ??
            Path.Combine(
                AppContext.BaseDirectory,
                "ModFinderData",
                "ExileData",
                GameId);
    }

    /// <summary>
    /// Loads the newest complete dataset already extracted in the local GameHelper2
    /// data folder. This avoids downloading the archive again after GameHelper restarts.
    /// </summary>
    public async Task<ExileDataSnapshot?> LoadCachedLatestAsync(
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(cacheRoot))
            return null;

        string[] required =
        [
            "base_items", "item_classes", "mods", "mods_by_base",
            "stats", "tags", "tag_details",
            "stat_value_handlers", "stat_translations/stat_descriptions", "stat_translations/map_stat_descriptions", "stat_translations/tablet_stat_descriptions", "stat_translations/monster_stat_descriptions", "stat_translations/sanctum_relic_stat_descriptions", "keywords"
        ];

        var candidates = Directory.GetDirectories(cacheRoot)
            .Select(path => new
            {
                Path = path,
                Name = Path.GetFileName(path)
            })
            .Where(item => Version.TryParse(item.Name, out _))
            .Where(item => required.All(name => File.Exists(Path.Combine(item.Path, name + ".json"))))
            .OrderByDescending(item => Version.Parse(item.Name))
            .ToList();

        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                progress?.Report($"Loading cached ExileData {candidate.Name}…");
                var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

                foreach (var name in required)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    files[name] = await File.ReadAllBytesAsync(
                        Path.Combine(candidate.Path, name + ".json"),
                        cancellationToken).ConfigureAwait(false);
                }

                return BuildSnapshot(candidate.Name, files);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or FormatException or ArgumentException)
            {
                progress?.Report($"Cached ExileData {candidate.Name} could not be loaded ({ex.Message}); trying an older cache…");
            }
        }

        return null;
    }

    /// <summary>
    /// Checks the published index first. If the newest dataset is already cached,
    /// loads it without downloading; otherwise downloads and imports the newer patch.
    /// If the network check fails, falls back to the newest complete local cache.
    /// </summary>
    public async Task<ExileDataSnapshot?> LoadLatestOrUpdateAsync(
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            progress?.Report("Checking for a newer published ExileData dataset…");

            using var response = await Http.GetAsync(
                IndexUrl,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var index = JsonNode.Parse(json) as JsonObject
                ?? throw new InvalidDataException("ExileData index is not a JSON object.");
            var game = index["games"]?[GameId] as JsonObject
                ?? throw new InvalidDataException("ExileData index does not contain a PoE2 dataset.");
            var latestVersion = ReadRequiredString(game, "latest");

            var cachedPath = GetCompleteCachedDatasetPath(latestVersion);
            if (cachedPath != null)
            {
                progress?.Report($"ExileData {latestVersion} is already cached; loading local files…");
                return await LoadCachedDatasetAsync(latestVersion, cachedPath, progress, cancellationToken)
                    .ConfigureAwait(false);
            }

            progress?.Report($"A newer ExileData dataset is available ({latestVersion}); downloading it…");
            return await ImportLatestAsync(progress, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            progress?.Report($"Could not check ExileData updates ({ex.Message}); trying the local cache…");
            var cached = await LoadCachedLatestAsync(progress, cancellationToken).ConfigureAwait(false);
            if (cached != null)
                return cached;

            throw;
        }
    }

    private string? GetCompleteCachedDatasetPath(string version)
    {
        var path = Path.Combine(cacheRoot, version);
        string[] required =
        [
            "base_items", "item_classes", "mods", "mods_by_base",
            "stats", "tags", "tag_details",
            "stat_value_handlers", "stat_translations/stat_descriptions",
            "stat_translations/map_stat_descriptions", "stat_translations/tablet_stat_descriptions",
            "stat_translations/monster_stat_descriptions", "stat_translations/sanctum_relic_stat_descriptions", "keywords"
        ];

        return required.All(name => File.Exists(Path.Combine(path, name + ".json")))
            ? path
            : null;
    }

    private async Task<ExileDataSnapshot> LoadCachedDatasetAsync(
        string version,
        string directory,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        string[] required =
        [
            "base_items", "item_classes", "mods", "mods_by_base",
            "stats", "tags", "tag_details",
            "stat_value_handlers",
            "stat_translations/stat_descriptions",
            "stat_translations/map_stat_descriptions",
            "stat_translations/tablet_stat_descriptions",
            "stat_translations/monster_stat_descriptions", "stat_translations/sanctum_relic_stat_descriptions",
            "keywords"
        ];

        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in required)
        {
            cancellationToken.ThrowIfCancellationRequested();
            files[name] = await File.ReadAllBytesAsync(
                Path.Combine(directory, name + ".json"),
                cancellationToken).ConfigureAwait(false);
        }

        progress?.Report($"Building the ExileData {version} index from cache…");
        return BuildSnapshot(version, files);
    }

    /// <summary>
    /// Fetches the published index, downloads the latest PoE2 dataset archive,
    /// verifies its published SHA-256 and size, then loads the modifier-related files.
    /// </summary>
    public async Task<ExileDataSnapshot> ImportLatestAsync(
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        progress?.Report("Checking the ExileData dataset index…");

        using var indexResponse = await Http.GetAsync(
            IndexUrl,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);

        indexResponse.EnsureSuccessStatusCode();

        var indexJson = await indexResponse.Content
            .ReadAsStringAsync(cancellationToken)
            .ConfigureAwait(false);

        var index = JsonNode.Parse(indexJson)?.AsObject()
            ?? throw new InvalidDataException("ExileData index is not a JSON object.");

        var game = index["games"]?[GameId]?.AsObject()
            ?? throw new InvalidDataException("ExileData index does not contain a PoE2 dataset.");

        var version = ReadRequiredString(game, "latest");
        var versionEntry = FindVersionEntry(game, version);
        var archive = versionEntry["archive"]?.AsObject()
            ?? throw new InvalidDataException($"Dataset {version} has no archive metadata.");

        var archivePath = ReadRequiredString(archive, "path");
        var expectedSha256 = ReadRequiredString(archive, "sha256").ToLowerInvariant();
        var expectedBytes = ReadRequiredInt64(archive, "bytes");

        if (expectedBytes <= 0 || expectedBytes > MaximumArchiveBytes)
            throw new InvalidDataException(
                $"Dataset archive size {expectedBytes:N0} is outside the accepted limit.");

        var archiveUri = new Uri($"https://data.exiledata.dev/{GameId}/{version}/{Uri.EscapeDataString(archivePath)}");

        progress?.Report($"Downloading PoE2 dataset {version}…");

        using var archiveResponse = await Http.GetAsync(
            archiveUri,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);

        archiveResponse.EnsureSuccessStatusCode();

        await using var networkStream = await archiveResponse.Content
            .ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);

        using var archiveBuffer = new MemoryStream(
            checked((int)Math.Min(expectedBytes, int.MaxValue)));

        await CopyWithLimitAsync(
            networkStream,
            archiveBuffer,
            MaximumArchiveBytes,
            cancellationToken).ConfigureAwait(false);

        var archiveBytes = archiveBuffer.ToArray();

        if (archiveBytes.LongLength != expectedBytes)
            throw new InvalidDataException(
                $"Archive size mismatch. Expected {expectedBytes:N0} bytes, received {archiveBytes.LongLength:N0}.");

        var actualSha256 = Convert.ToHexString(SHA256.HashData(archiveBytes)).ToLowerInvariant();

        if (!CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(actualSha256),
                Convert.FromHexString(expectedSha256)))
        {
            throw new InvalidDataException(
                $"Dataset SHA-256 mismatch. Expected {expectedSha256}, received {actualSha256}.");
        }

        progress?.Report("Archive checksum verified. Reading dataset files…");

        var versionDirectory = Path.Combine(cacheRoot, version);
        Directory.CreateDirectory(versionDirectory);

        var extracted = ReadRequiredFilesFromArchive(archiveBytes);
        VerifyManifestChecksums(extracted);

        // Parse and join the complete dataset before persisting it. A malformed
        // export must not leave a directory that looks like a complete cache.
        var snapshot = BuildSnapshot(version, extracted);

        foreach (var pair in extracted)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await WriteAtomicallyAsync(
                Path.Combine(versionDirectory, pair.Key + ".json"),
                pair.Value,
                cancellationToken).ConfigureAwait(false);
        }

        progress?.Report(
            $"Imported ExileData {version}: {snapshot.Bases.Count:N0} bases, " +
            $"{snapshot.Modifiers.Count:N0} modifiers, {snapshot.ModifierPools.Count:N0} base modifier pools.");

        return snapshot;
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(3)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ModFinder/ExileDataImporter");
        return client;
    }

    private static JsonObject FindVersionEntry(JsonObject game, string version)
    {
        if (game["versions"] is not JsonArray versions)
            throw new InvalidDataException("ExileData index has no versions array.");

        foreach (var node in versions)
        {
            if (node is JsonObject entry &&
                string.Equals(GetString(entry, "gameVersion"), version, StringComparison.Ordinal))
                return entry;
        }

        throw new InvalidDataException($"Latest dataset {version} is missing from the versions list.");
    }

    private static Dictionary<string, byte[]> ReadRequiredFilesFromArchive(byte[] archiveBytes)
    {
        string[] required =
        [
            "base_items",
            "item_classes",
            "mods",
            "mods_by_base",
            "stats",
            "tags",
            "tag_details",
            "stat_value_handlers",
            "stat_translations/stat_descriptions",
            "stat_translations/map_stat_descriptions",
            "stat_translations/tablet_stat_descriptions",
            "stat_translations/monster_stat_descriptions", "stat_translations/sanctum_relic_stat_descriptions",
            "keywords"
        ];

        var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        using var stream = new MemoryStream(archiveBytes, writable: false);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);

        foreach (var fileName in required)
        {
            var entry = FindJsonEntry(zip, fileName);
            if (entry == null)
                throw new InvalidDataException(
                    $"ExileData archive is missing required file '{fileName}.json'.");

            using var input = entry.Open();
            using var output = new MemoryStream();
            input.CopyTo(output);
            result[fileName] = output.ToArray();
        }

        // The manifest is used for per-file verification when its published schema
        // exposes file paths and SHA-256 values. The archive checksum is always verified.
        var manifestEntry = FindJsonEntry(zip, "manifest");
        if (manifestEntry != null)
        {
            using var input = manifestEntry.Open();
            using var output = new MemoryStream();
            input.CopyTo(output);
            result["manifest"] = output.ToArray();
        }

        return result;
    }

    private static ZipArchiveEntry? FindJsonEntry(ZipArchive zip, string fileName)
    {
        // The archive may put all files beneath a version/game directory.
        // Exclude normalized records at any depth: for example,
        // "poe2-0.5.5.10/normalized/base_items.json" is still a normalized array,
        // not the raw game-export object used by the cross-file joins below.
        static bool IsNormalized(ZipArchiveEntry entry) =>
            entry.FullName.Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Any(segment => string.Equals(segment, "normalized", StringComparison.OrdinalIgnoreCase));

        var candidates = zip.Entries
            .Where(e => !IsNormalized(e))
            .ToArray();

        return candidates.FirstOrDefault(e =>
                   string.Equals(e.FullName, fileName + ".min.json", StringComparison.OrdinalIgnoreCase))
               ?? candidates.FirstOrDefault(e =>
                   string.Equals(e.FullName, fileName + ".json", StringComparison.OrdinalIgnoreCase))
               ?? candidates.FirstOrDefault(e =>
                   e.FullName.EndsWith("/" + fileName + ".min.json", StringComparison.OrdinalIgnoreCase))
               ?? candidates.FirstOrDefault(e =>
                   e.FullName.EndsWith("/" + fileName + ".json", StringComparison.OrdinalIgnoreCase));
    }

    private static void VerifyManifestChecksums(IReadOnlyDictionary<string, byte[]> files)
    {
        if (!files.TryGetValue("manifest", out var manifestBytes))
            return;

        JsonNode? manifest;
        try
        {
            manifest = JsonNode.Parse(manifestBytes);
        }
        catch (JsonException)
        {
            throw new InvalidDataException("ExileData manifest.json is malformed.");
        }

        if (manifest == null)
            throw new InvalidDataException("ExileData manifest.json is empty.");

        foreach (var file in files.Where(p => p.Key != "manifest"))
        {
            var expected = FindManifestHash(manifest, file.Key);
            if (expected == null)
                continue; // Archive-level SHA-256 still protects every byte in the ZIP.

            var actual = Convert.ToHexString(SHA256.HashData(file.Value)).ToLowerInvariant();
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(
                    $"Manifest SHA-256 mismatch for {file.Key}.json.");
        }
    }

    private static string? FindManifestHash(JsonNode node, string fileName)
    {
        if (node is JsonObject obj)
        {
            var path = GetString(obj, "path") ??
                       GetString(obj, "file") ??
                       GetString(obj, "name");

            if (path != null &&
                (path.EndsWith("/" + fileName + ".json", StringComparison.OrdinalIgnoreCase) ||
                 path.EndsWith("/" + fileName + ".min.json", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(path, fileName + ".json", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(path, fileName + ".min.json", StringComparison.OrdinalIgnoreCase)))
            {
                return GetString(obj, "sha256") ?? GetString(obj, "sha256Hex");
            }

            foreach (var child in obj)
            {
                if (child.Value == null) continue;
                var found = FindManifestHash(child.Value, fileName);
                if (found != null) return found;
            }
        }
        else if (node is JsonArray array)
        {
            foreach (var child in array)
            {
                if (child == null) continue;
                var found = FindManifestHash(child, fileName);
                if (found != null) return found;
            }
        }

        return null;
    }

    private static ExileDataSnapshot BuildSnapshot(
        string version,
        IReadOnlyDictionary<string, byte[]> files)
    {
        var basesJson = ParseObject(files["base_items"], "base_items.json");
        var classesJson = ParseObject(files["item_classes"], "item_classes.json");
        var modsJson = ParseObject(files["mods"], "mods.json");
        var poolsJson = ParseObject(files["mods_by_base"], "mods_by_base.json");
        var statsJson = ParseObject(files["stats"], "stats.json");
        var tagsJson = ParseObject(files["tags"], "tags.json");
        var tagDetailsJson = ParseObject(files["tag_details"], "tag_details.json");
        var statValueHandlersJson = ParseObject(files["stat_value_handlers"], "stat_value_handlers.json");
        // Item modifier stat descriptions are split across several files.
        // Map and tablet modifier stats in particular are not guaranteed to
        // appear in the generic stat_descriptions export.
        var statDescriptionFiles = new[]
        {
            "stat_translations/stat_descriptions",
            "stat_translations/map_stat_descriptions",
            "stat_translations/tablet_stat_descriptions",
            "stat_translations/monster_stat_descriptions", "stat_translations/sanctum_relic_stat_descriptions"
        };
        var statDescriptions = new JsonArray();
        foreach (var fileName in statDescriptionFiles)
        {
            if (!files.TryGetValue(fileName, out var bytes))
                continue;

            var parsed = ParseArray(bytes, fileName + ".json");
            foreach (var entry in parsed)
                statDescriptions.Add(entry?.DeepClone());
        }
        var keywordsJson = ParseObject(files["keywords"], "keywords.json");

        var modifiers = modsJson.ToDictionary(
            pair => pair.Key,
            pair => new ExileDataModifier(pair.Key, (JsonObject)pair.Value!.DeepClone()),
            StringComparer.Ordinal);

        var pools = FlattenModifierPools(poolsJson);
        var bases = BuildBaseIndex(basesJson, classesJson, poolsJson, pools);

        return new ExileDataSnapshot(
            version,
            DateTimeOffset.UtcNow,
            bases,
            modifiers,
            pools,
            CloneObjectMap(classesJson),
            CloneObjectMap(statsJson),
            CloneObjectMap(tagsJson),
            CloneObjectMap(tagDetailsJson),
            CloneObjectMap(keywordsJson),
            BuildStatTranslationIndex(statDescriptions),
            CloneObjectMap(statValueHandlersJson));
    }

    private static Dictionary<string, ExileDataBase> BuildBaseIndex(
        JsonObject basesJson,
        JsonObject classesJson,
        JsonObject poolsJson,
        IReadOnlyList<ExileDataModifierPool> pools)
    {
        var result = new Dictionary<string, ExileDataBase>(StringComparer.Ordinal);

        // Index pools once. Filtering all ~86k pools separately for every base
        // creates hundreds of millions of comparisons and can make GH2 appear frozen.
        var poolsByClassAndTags = pools
            .GroupBy(pool => (pool.ItemClass, pool.BaseTagsKey))
            .ToDictionary(
                group => group.Key,
                group => group.ToArray());

        foreach (var pair in basesJson)
        {
            if (pair.Value is not JsonObject raw)
                continue;

            // Unreleased bases are intentionally excluded from the ModFinder
            // catalog. Keep entries with a missing/unknown state rather than
            // accidentally hiding valid content if an older dataset omits it.
            var releaseState = GetString(raw, "release_state");
            if (string.Equals(releaseState, "unreleased", StringComparison.OrdinalIgnoreCase))
                continue;

            var classId = GetString(raw, "item_class") ?? string.Empty;
            var className = classId;
            var classPluralName = classId;
            var classDisplayName = classId;

            if (classesJson[classId] is JsonObject classInfo)
            {
                className = GetString(classInfo, "name") ??
                            GetString(classInfo, "plural_name") ??
                            classId;
                classPluralName = GetString(classInfo, "plural_name") ?? className;
                classDisplayName = GetString(classInfo, "category") ??
                                   GetString(classInfo, "display_name") ??
                                   classId;
            }

            var tags = ReadStringArray(raw["tags"]);
            var tagKey = string.Join(",", tags);

            // ExileData's join is class.name + base.tags.join(","). Some
            // classes expose a plural pool key instead, so test all known
            // class identifiers and prefer the key containing this exact tag set.
            var classCandidates = new[] { className, classPluralName, classId }
                .Where(candidate => !string.IsNullOrWhiteSpace(candidate))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            var poolClassKey = classCandidates.FirstOrDefault(candidate =>
                poolsJson[candidate] is JsonObject candidatePools &&
                candidatePools[tagKey] is JsonObject)
                ?? classCandidates.FirstOrDefault(candidate => poolsJson[candidate] is JsonObject)
                ?? className;
            var classPoolNode = poolsJson[poolClassKey] as JsonObject;
            var classKeyFound = classPoolNode != null;
            var tagKeyFound = classPoolNode?[tagKey] is JsonObject;
            poolsByClassAndTags.TryGetValue((poolClassKey, tagKey), out var matchingPools);
            matchingPools ??= [];

            var implicitIds = ReadImplicitModifierIds(raw["implicits"]);

            result[pair.Key] = new ExileDataBase(
                pair.Key,
                GetString(raw, "name") ?? pair.Key,
                classId,
                className,
                classDisplayName,
                tags,
                implicitIds,
                matchingPools,
                classKeyFound,
                tagKeyFound,
                poolClassKey,
                (JsonObject)raw.DeepClone());
        }

        return result;
    }

    private static List<ExileDataModifierPool> FlattenModifierPools(JsonObject poolsJson)
    {
        var result = new List<ExileDataModifierPool>();

        foreach (var classEntry in poolsJson)
        {
            if (classEntry.Value is not JsonObject tagSets)
                continue;

            foreach (var tagEntry in tagSets)
            {
                if (tagEntry.Value is not JsonObject groups)
                    continue;

                FlattenPoolNode(
                    groups,
                    classEntry.Key,
                    tagEntry.Key,
                    new List<string>(),
                    result);
            }
        }

        return result;
    }

    private static void FlattenPoolNode(
        JsonNode node,
        string itemClass,
        string baseTagsKey,
        List<string> groupPath,
        List<ExileDataModifierPool> output)
    {
        if (node is JsonObject obj)
        {
            foreach (var child in obj)
            {
                if (child.Value == null) continue;

                groupPath.Add(child.Key);
                FlattenPoolNode(
                    child.Value,
                    itemClass,
                    baseTagsKey,
                    groupPath,
                    output);
                groupPath.RemoveAt(groupPath.Count - 1);
            }
            return;
        }

        if (node is JsonValue value &&
            value.TryGetValue<int>(out var requiredLevel) &&
            groupPath.Count > 0)
        {
            var modId = groupPath[^1];
            // Keep every pool reference, including unresolved IDs. Dropping
            // unknown IDs here would make the validation count falsely report zero.
            output.Add(new ExileDataModifierPool(
                itemClass,
                baseTagsKey,
                groupPath.Count > 1 ? groupPath[0] : string.Empty,
                groupPath.Count > 2 ? groupPath[1] : string.Empty,
                modId,
                requiredLevel,
                string.Join("/", groupPath)));
        }
    }

    private static string[] ReadImplicitModifierIds(JsonNode? node)
    {
        var result = new List<string>();
        CollectIds(node, result);
        return result.Distinct(StringComparer.Ordinal).ToArray();
    }

    private static void CollectIds(JsonNode? node, List<string> output)
    {
        if (node == null) return;

        if (node is JsonValue value && value.TryGetValue<string>(out var text))
        {
            if (!string.IsNullOrWhiteSpace(text))
                output.Add(text);
            return;
        }

        if (node is JsonObject obj)
        {
            var id = GetString(obj, "id") ?? GetString(obj, "mod");
            if (!string.IsNullOrWhiteSpace(id))
            {
                output.Add(id);
                return;
            }

            foreach (var child in obj)
                CollectIds(child.Value, output);
        }
        else if (node is JsonArray array)
        {
            foreach (var child in array)
                CollectIds(child, output);
        }
    }

    private static JsonArray ParseArray(byte[] bytes, string label)
    {
        try
        {
            return JsonNode.Parse(bytes) as JsonArray
                ?? throw new InvalidDataException($"{label} is not a JSON array.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Could not parse {label}.", ex);
        }
    }

    private static Dictionary<string, JsonObject> BuildStatTranslationIndex(JsonArray descriptions)
    {
        var result = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var node in descriptions)
        {
            if (node is not JsonObject entry || entry["ids"] is not JsonArray ids)
                continue;

            foreach (var idNode in ids)
            {
                if (idNode is JsonValue value &&
                    value.TryGetValue<string>(out var id) &&
                    !string.IsNullOrWhiteSpace(id))
                {
                    // A stat ID can occur in more than one description table.
                    // The generic table is loaded first, followed by specialised
                    // map/tablet/monster/relic tables. Keep the latest usable
                    // English entry so a generic placeholder cannot shadow the
                    // dedicated item-class translation.
                    if (!result.TryGetValue(id, out var existing) ||
                        HasUsableEnglishTranslation(entry) ||
                        !HasUsableEnglishTranslation(existing))
                    {
                        result[id] = (JsonObject)entry.DeepClone();
                    }
                }
            }
        }

        return result;
    }

    private static bool HasUsableEnglishTranslation(JsonObject entry)
    {
        if (entry["English"] is not JsonArray variants)
            return false;

        return variants.OfType<JsonObject>().Any(variant =>
            variant["string"] is JsonValue value &&
            value.TryGetValue<string>(out var text) &&
            !string.IsNullOrWhiteSpace(text));
    }

    private static JsonObject ParseObject(byte[] bytes, string label)
    {
        try
        {
            var root = JsonNode.Parse(bytes);

            if (root is JsonObject obj)
                return obj;

            // Some ExileData game exports (notably tags.json) are JSON arrays,
            // not dictionaries. Normalize arrays into a keyed object so the
            // rest of the importer can retain their records without assuming
            // every source file has the same root shape.
            if (root is JsonArray array)
            {
                var result = new JsonObject();
                var index = 0;

                foreach (var node in array)
                {
                    if (node == null)
                    {
                        index++;
                        continue;
                    }

                    string? key = null;
                    if (node is JsonObject record)
                    {
                        key = GetString(record, "id")
                              ?? GetString(record, "name")
                              ?? GetString(record, "tag")
                              ?? GetString(record, "key");
                    }
                    else if (node is JsonValue value &&
                             value.TryGetValue<string>(out var text))
                    {
                        key = text;
                    }

                    key ??= $"#{index}";
                    if (!result.ContainsKey(key))
                        result[key] = node.DeepClone();

                    index++;
                }

                return result;
            }

            var rootType = root switch
            {
                null => "null",
                JsonValue => "value",
                _ => root.GetType().Name
            };

            throw new InvalidDataException(
                $"{label} has a JSON root type of '{rootType}', which is not supported.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Could not parse {label}.", ex);
        }
    }

    private static Dictionary<string, JsonObject> CloneObjectMap(JsonObject source) =>
        source
            .Where(pair => pair.Value is JsonObject)
            .ToDictionary(
                pair => pair.Key,
                pair => (JsonObject)pair.Value!.DeepClone(),
                StringComparer.Ordinal);

    private static string[] ReadStringArray(JsonNode? node)
    {
        if (node is not JsonArray array) return [];

        return array
            .Select(value => value is JsonValue jsonValue &&
                            jsonValue.TryGetValue<string>(out var text)
                ? text
                : null)
            .Where(text => !string.IsNullOrWhiteSpace(text))
            .Cast<string>()
            .ToArray();
    }

    private static string ReadRequiredString(JsonObject obj, string property) =>
        GetString(obj, property) ??
        throw new InvalidDataException($"ExileData index is missing '{property}'.");

    private static long ReadRequiredInt64(JsonObject obj, string property)
    {
        if (obj[property] is JsonValue value && value.TryGetValue<long>(out var number))
            return number;
        throw new InvalidDataException($"ExileData index has no valid '{property}' value.");
    }

    private static string? GetString(JsonObject obj, string property)
    {
        if (obj[property] is JsonValue value && value.TryGetValue<string>(out var text))
            return text;
        return null;
    }

    private static async Task CopyWithLimitAsync(
        Stream source,
        Stream destination,
        long maximumBytes,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        long total = 0;

        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0) break;

            total += read;
            if (total > maximumBytes)
                throw new InvalidDataException("ExileData archive exceeded the configured download limit.");

            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static async Task WriteAtomicallyAsync(
        string path,
        byte[] bytes,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var temporaryPath = path + ".tmp";
        await File.WriteAllBytesAsync(temporaryPath, bytes, cancellationToken).ConfigureAwait(false);
        File.Move(temporaryPath, path, overwrite: true);
    }
}

/// <summary>
/// Immutable-by-convention imported dataset. Raw JSON is retained for fields not yet
/// modelled by Mod Finder, preventing data loss when ExileData adds fields.
/// </summary>
public sealed class ExileDataSnapshot
{
    public string GameVersion { get; }
    public DateTimeOffset ImportedAt { get; }
    public IReadOnlyDictionary<string, ExileDataBase> Bases { get; }
    public IReadOnlyDictionary<string, ExileDataModifier> Modifiers { get; }
    public IReadOnlyList<ExileDataModifierPool> ModifierPools { get; }
    public IReadOnlyDictionary<string, JsonObject> ItemClasses { get; }
    public IReadOnlyDictionary<string, JsonObject> Stats { get; }
    public IReadOnlyDictionary<string, JsonObject> Tags { get; }
    public IReadOnlyDictionary<string, JsonObject> TagDetails { get; }
    public IReadOnlyDictionary<string, JsonObject> Keywords { get; }
    public IReadOnlyDictionary<string, JsonObject> StatTranslations { get; }
    public IReadOnlyDictionary<string, JsonObject> StatValueHandlers { get; }

    public int BasesWithModifierPools => Bases.Values.Count(itemBase => itemBase.ModifierPools.Count > 0);
    public int BasesWithoutModifierPools => Bases.Count - BasesWithModifierPools;
    public int ImplicitReferenceCount => Bases.Values.Sum(itemBase => itemBase.ImplicitModifierIds.Count);
    public int UnresolvedExplicitModifierReferences =>
        ModifierPools.Count(pool => !Modifiers.ContainsKey(pool.ModifierId));
    public int UnresolvedImplicitModifierReferences =>
        Bases.Values.Sum(itemBase => itemBase.ImplicitModifierIds.Count(id => !Modifiers.ContainsKey(id)));

    internal ExileDataSnapshot(
        string gameVersion,
        DateTimeOffset importedAt,
        IReadOnlyDictionary<string, ExileDataBase> bases,
        IReadOnlyDictionary<string, ExileDataModifier> modifiers,
        IReadOnlyList<ExileDataModifierPool> modifierPools,
        IReadOnlyDictionary<string, JsonObject> itemClasses,
        IReadOnlyDictionary<string, JsonObject> stats,
        IReadOnlyDictionary<string, JsonObject> tags,
        IReadOnlyDictionary<string, JsonObject> tagDetails,
        IReadOnlyDictionary<string, JsonObject> keywords,
        IReadOnlyDictionary<string, JsonObject> statTranslations,
        IReadOnlyDictionary<string, JsonObject> statValueHandlers)
    {
        GameVersion = gameVersion;
        ImportedAt = importedAt;
        Bases = bases;
        Modifiers = modifiers;
        ModifierPools = modifierPools;
        ItemClasses = itemClasses;
        Stats = stats;
        Tags = tags;
        TagDetails = tagDetails;
        Keywords = keywords;
        StatTranslations = statTranslations;
        StatValueHandlers = statValueHandlers;
    }

    /// <summary>
    /// Renders stat ids with ExileData English descriptions. Unknown translations
    /// remain visible as raw stat ids and ranges. Some extracted modifier records
    /// omit the percent marker from stat ids even though the corresponding
    /// stat-description key includes it; in that case, try the exact equivalent
    /// percent-marked key, but only when that key exists in the translation index.
    /// </summary>
    public IReadOnlyList<string> FormatModifierStats(ExileDataModifier modifier)
    {
        return FormatModifierStatsCore(modifier, null, null);
    }

    /// <summary>
    /// Formats modifier descriptions while omitting selected stat IDs from the
    /// rendered text. The modifier itself remains selectable and matchable.
    /// </summary>
    public IReadOnlyList<string> FormatModifierStats(
        ExileDataModifier modifier,
        IReadOnlySet<string> excludedStatIds)
    {
        ArgumentNullException.ThrowIfNull(excludedStatIds);
        return FormatModifierStatsCore(modifier, null, excludedStatIds);
    }

    /// <summary>
    /// Formats a modifier's stat descriptions using its live rolled values.
    /// Runtime values are paired by index only when the complete vector length
    /// exactly matches the modifier's ExileData stat array length.
    /// </summary>
    public IReadOnlyList<string> FormatModifierStats(
        ExileDataModifier modifier,
        IReadOnlyList<int> runtimeValues)
    {
        return FormatModifierStatsCore(modifier, runtimeValues, null);
    }

    private IReadOnlyList<string> FormatModifierStatsCore(
        ExileDataModifier modifier,
        IReadOnlyList<int>? runtimeValues,
        IReadOnlySet<string>? excludedStatIds)
    {
        var lines = new List<string>();
        if (modifier.Raw["stats"] is not JsonArray statsArray)
            return lines;

        // Never guess at positional mapping when the runtime and database
        // vectors disagree. The live inspector will still show raw values.
        if (runtimeValues != null && runtimeValues.Count != statsArray.Count)
            return [$"Runtime/stat count mismatch ({runtimeValues.Count}/{statsArray.Count}); values not mapped."];

        var statsById = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        var statIndexesById = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < statsArray.Count; index++)
        {
            if (statsArray[index] is JsonObject stat &&
                stat["id"] is JsonValue idNode &&
                idNode.TryGetValue<string>(out var id) &&
                !string.IsNullOrWhiteSpace(id) &&
                !statsById.ContainsKey(id))
            {
                statsById[id] = stat;
                statIndexesById[id] = index;
            }
        }

        var renderedIds = new HashSet<string>(StringComparer.Ordinal);
        for (var statIndex = 0; statIndex < statsArray.Count; statIndex++)
        {
            if (statsArray[statIndex] is not JsonObject stat)
                continue;

            var statId = ReadString(stat, "id");
            if (string.IsNullOrWhiteSpace(statId) || !renderedIds.Add(statId))
                continue;

            var canonicalStatId = statId
                .Replace("_+_", "_+%_", StringComparison.Ordinal)
                .Replace("_-_", "_-%_", StringComparison.Ordinal);
            if (excludedStatIds != null &&
                (excludedStatIds.Contains(statId) || excludedStatIds.Contains(canonicalStatId)))
                continue;

            // These fixed zero-value companion stats add noise to compound
            // Tablet descriptions (for example, "0% increased Waystones found").
            var statMin = SafeReadNumber(stat["min"]);
            var statMax = SafeReadNumber(stat["max"]);
            if (statMin == 0d && statMax == 0d)
                continue;

            // This is an intentional placeholder stat used by the game to
            // suppress a normal display line; it is not a player-facing effect.
            if (string.Equals(statId, "dummy_stat_display_nothing", StringComparison.Ordinal))
                continue;

            if (!TryGetStatTranslation(statId, out var translation))
            {
                if (TryFormatKnownTabletStat(statId, statMin, statMax, out var knownTabletLine))
                {
                    lines.Add(knownTabletLine);
                }
                else if (runtimeValues != null &&
                    TryFormatKnownMapStat(statId, runtimeValues[statIndex], out var knownMapLine))
                {
                    lines.Add(knownMapLine);
                }
                else
                {
                    lines.Add($"Untranslated stat: {statId}{FormatRawRange(statMin, statMax)}");
                }
                continue;
            }

            var translationIds = ReadStringArray(translation["ids"]);
            if (translationIds.Count > 1)
            {
                if (translationIds.All(statsById.ContainsKey))
                {
                    var groupedStats = translationIds.Select(id => statsById[id]).ToArray();
                    var groupedRuntimeValues = runtimeValues == null
                        ? null
                        : translationIds.Select(id => runtimeValues[statIndexesById[id]]).ToArray();
                    var groupedLine = RenderTranslation(translation, groupedStats, groupedRuntimeValues);
                    if (!string.IsNullOrWhiteSpace(groupedLine))
                    {
                        lines.Add(groupedLine);
                        foreach (var id in translationIds)
                            renderedIds.Add(id);
                        continue;
                    }
                }

                if (TryFormatKnownTabletStat(statId, statMin, statMax, out var groupedFallbackLine))
                {
                    // Some description entries group multiple stat IDs, but a
                    // modifier can contain only one member of that group. When
                    // the companion stats are absent, render the known
                    // single-stat Tablet fallback instead of dropping the line.
                    lines.Add(groupedFallbackLine);
                }
                else
                {
                    lines.Add($"Grouped stat translation unavailable: {string.Join(", ", translationIds)}");
                }
                continue;
            }

            var line = RenderTranslation(
                translation,
                [stat],
                runtimeValues == null ? null : [runtimeValues[statIndex]]);
            if (!string.IsNullOrWhiteSpace(line))
            {
                lines.Add(line);
            }
            else if (TryFormatKnownTabletStat(statId, statMin, statMax, out var knownTabletLine))
            {
                // A translation entry can exist but still be unusable: its
                // conditions may not match this stat's range, or its template
                // may not be renderable by our supported formatter. In that
                // case, try the stable stat-ID fallback before labelling the
                // modifier untranslated.
                lines.Add(knownTabletLine);
            }
            else if (runtimeValues != null &&
                     TryFormatKnownMapStat(statId, runtimeValues[statIndex], out var knownMapLine))
            {
                lines.Add(knownMapLine);
            }
            else
            {
                lines.Add($"Untranslated stat: {statId}{FormatRawRange(statMin, statMax)}");
            }
        }

        return lines;
    }

    private static bool TryFormatKnownTabletStat(string statId, double? min, double? max, out string line)
    {
        var roll = FormatKnownRollRange(min, max);
        line = statId switch
        {
            "map_number_of_additional_mods" when roll.Length > 0 =>
                $"Map has {roll} additional random Modifiers",
            "map_ritual_additional_reward_rerolls" when roll.Length > 0 =>
                $"Ritual Altars in Area allow {roll} additional Favour rerolls",
            "map_expedition_first_X_unearth_runic_monsters_are_rare" when roll.Length > 0 =>
                $"The first {roll} unearthed Runic Monsters will be Rare Monsters in Map",
            "map_expedition_num_buried_strongboxes_+" when roll.Length > 0 =>
                $"Expeditions contain {roll} buried Strongboxes in Map",
            "map_expedition_num_frozen_bosses_+" when roll.Length > 0 =>
                $"Expeditions contain {roll} additional Bosses encased in ice in Map",
            "map_expedition_num_sentinels_+" when roll.Length > 0 =>
                $"Expeditions contain {roll} Additional Verisium Sentries in Map",
            "map_expedition_num_vaal_relics_+" when roll.Length > 0 =>
                $"Expeditions contain {roll} Vaal Relics in Map",
            _ => string.Empty
        };
        return line.Length > 0;
    }

    private static string FormatKnownRollRange(double? min, double? max)
    {
        if (min.HasValue && max.HasValue)
            return min.Value == max.Value
                ? min.Value.ToString("0.##", CultureInfo.InvariantCulture)
                : $"{min.Value.ToString("0.##", CultureInfo.InvariantCulture)}-{max.Value.ToString("0.##", CultureInfo.InvariantCulture)}";
        if (min.HasValue) return min.Value.ToString("0.##", CultureInfo.InvariantCulture);
        if (max.HasValue) return max.Value.ToString("0.##", CultureInfo.InvariantCulture);
        return string.Empty;
    }

    // ExileData 0.5.5.10 does not provide English stat-description entries
    // for several player-visible map bonus stats. These stable stat IDs are
    // confirmed by the exported modifier records and rendered map-mod text.
    // Keep the fallback keyed by stat ID (not modifier name) so it applies
    // consistently wherever these stats occur.
    private static bool TryFormatKnownMapStat(string statId, int value, out string line)
    {
        var canonicalId = statId
            .Replace("_+_", "_+%_", StringComparison.Ordinal)
            .Replace("_-_", "_-%_", StringComparison.Ordinal);

        var number = value.ToString(CultureInfo.InvariantCulture);
        line = canonicalId switch
        {
            "map_map_item_drop_chance_+%_final_from_map" =>
                $"{number}% more Waystones found in Area",
            "map_pack_size_+%_final_from_map" =>
                $"{number}% more Pack size",
            "map_item_drop_rarity_+%_final_from_map" =>
                $"{number}% more Rarity of Items found in this Area",
            "map_monster_rarity_+%_final_from_map" =>
                $"{number}% more Monster Rarity",
            "map_monster_potency_+%_final_from_map" =>
                $"Monsters have {number}% more Effectiveness",
            _ => string.Empty
        };

        return line.Length > 0;
    }

    private bool TryGetStatTranslation(string statId, out JsonObject translation)
    {
        if (StatTranslations.TryGetValue(statId, out translation!))
            return true;

        // Some ExileData modifier stat IDs omit '%' after a '+' or '-'
        // marker while stat_descriptions uses the canonical percent form.
        // This is a conservative alias: it is accepted only if the exact
        // candidate exists in the loaded translation index.
        var percentMarked = statId
            .Replace("_+_", "_+%_", StringComparison.Ordinal)
            .Replace("_-_", "_-%_", StringComparison.Ordinal);

        if (!string.Equals(percentMarked, statId, StringComparison.Ordinal) &&
            StatTranslations.TryGetValue(percentMarked, out translation!))
            return true;

        translation = null!;
        return false;
    }

    private string? RenderTranslation(JsonObject translation, IReadOnlyList<JsonObject> statValues, IReadOnlyList<int>? runtimeValues = null)
    {
        if (translation["English"] is not JsonArray variants)
            return null;

        var mins = statValues.Select(stat => SafeReadNumber(stat["min"])).ToArray();
        var maxs = statValues.Select(stat => SafeReadNumber(stat["max"])).ToArray();

        foreach (var variantNode in variants)
        {
            if (variantNode is not JsonObject variant ||
                variant["string"] is not JsonValue stringNode ||
                !stringNode.TryGetValue<string>(out var template) ||
                string.IsNullOrWhiteSpace(template))
                continue;

            if (!ConditionsMatch(variant["condition"], mins, maxs))
                continue;

            var formats = ReadNestedStringArray(variant["format"]);
            var handlers = ReadNestedStringArray(variant["index_handlers"]);
            var rendered = template;

            for (var index = 0; index < statValues.Count; index++)
            {
                var format = index < formats.Count ? formats[index].FirstOrDefault() ?? "#" : "#";
                var indexHandlers = index < handlers.Count ? handlers[index] : [];
                var value = runtimeValues != null && index < runtimeValues.Count
                    ? FormatStatValue(ApplyHandlers(runtimeValues[index], indexHandlers), format,
                        GetHandlerPrecision(indexHandlers).Precision, GetHandlerPrecision(indexHandlers).Fixed)
                    : FormatStatRange(mins[index], maxs[index], format, indexHandlers);
                rendered = rendered.Replace("{" + index.ToString(CultureInfo.InvariantCulture) + "}", value, StringComparison.Ordinal);
            }

            return ReplaceMarkup(rendered);
        }

        return null;
    }

    private bool ConditionsMatch(JsonNode? conditionsNode, IReadOnlyList<double?> mins, IReadOnlyList<double?> maxs)
    {
        if (conditionsNode is not JsonArray conditions || conditions.Count == 0)
            return true;

        for (var index = 0; index < conditions.Count && index < mins.Count; index++)
        {
            if (conditions[index] is not JsonObject condition)
                continue;

            bool Matches(double? value)
            {
                if (!value.HasValue)
                    return true;

                var matches = true;
                var lower = SafeReadNumber(condition["min"]);
                var upper = SafeReadNumber(condition["max"]);
                if (lower.HasValue && value.Value < lower.Value) matches = false;
                if (upper.HasValue && value.Value > upper.Value) matches = false;

                if (condition["negated"] is JsonValue negatedNode &&
                    negatedNode.TryGetValue<bool>(out var negated) && negated)
                    matches = !matches;

                return matches;
            }

            if (!Matches(mins[index]) || !Matches(maxs[index]))
                return false;
        }

        return true;
    }

    private string FormatStatRange(double? min, double? max, string format, IReadOnlyList<string> handlerNames)
    {
        var (precision, fixedPrecision) = GetHandlerPrecision(handlerNames);
        var formattedMin = min.HasValue
            ? FormatStatValue(ApplyHandlers(min.Value, handlerNames), format, precision, fixedPrecision)
            : null;
        var formattedMax = max.HasValue
            ? FormatStatValue(ApplyHandlers(max.Value, handlerNames), format, precision, fixedPrecision)
            : null;

        if (formattedMin == null) return formattedMax ?? string.Empty;
        if (formattedMax == null || formattedMin == formattedMax) return formattedMin;
        return $"{formattedMin}-{formattedMax}";
    }

    private (int? Precision, bool Fixed) GetHandlerPrecision(IReadOnlyList<string> handlerNames)
    {
        int? precision = null;
        var fixedPrecision = false;

        foreach (var handlerName in handlerNames)
        {
            if (!StatValueHandlers.TryGetValue(handlerName, out var handler))
                continue;

            var handlerPrecision = SafeReadNumber(handler["precision"]);
            if (handlerPrecision.HasValue)
                precision = Math.Clamp((int)handlerPrecision.Value, 0, 8);

            if (handler["fixed"] is JsonValue fixedNode &&
                fixedNode.TryGetValue<bool>(out var fixedValue))
                fixedPrecision = fixedValue;
        }

        return (precision, fixedPrecision);
    }

    private double ApplyHandlers(double value, IReadOnlyList<string> handlerNames)
    {
        foreach (var handlerName in handlerNames)
        {
            if (!StatValueHandlers.TryGetValue(handlerName, out var handler))
                continue;

            var type = ReadString(handler, "type");
            if (type is "noop" or "string" or "relational")
                continue;

            var addend = SafeReadNumber(handler["addend"]);
            var multiplier = SafeReadNumber(handler["multiplier"]);
            var divisor = SafeReadNumber(handler["divisor"]);

            if (addend.HasValue) value += addend.Value;
            if (multiplier.HasValue) value *= multiplier.Value;
            if (divisor.HasValue && divisor.Value != 0) value /= divisor.Value;
        }

        return value;
    }

    private static string FormatStatValue(double value, string format, int? precision, bool fixedPrecision)
    {
        if (string.Equals(format, "ignore", StringComparison.OrdinalIgnoreCase))
            return string.Empty;

        var numberFormat = precision.HasValue
            ? fixedPrecision
                ? "F" + precision.Value.ToString(CultureInfo.InvariantCulture)
                : precision.Value == 0 ? "0" : "0." + new string('#', precision.Value)
            : "0.########";

        var number = value.ToString(numberFormat, CultureInfo.InvariantCulture);
        return format.Contains("+#", StringComparison.Ordinal) && value >= 0 ? "+" + number : number;
    }

    private static string FormatRawRange(double? min, double? max)
    {
        if (min.HasValue && max.HasValue)
            return min.Value == max.Value
                ? $" ({min.Value.ToString(CultureInfo.InvariantCulture)})"
                : $" ({min.Value.ToString(CultureInfo.InvariantCulture)} to {max.Value.ToString(CultureInfo.InvariantCulture)})";
        if (min.HasValue) return $" (min {min.Value.ToString(CultureInfo.InvariantCulture)})";
        if (max.HasValue) return $" (max {max.Value.ToString(CultureInfo.InvariantCulture)})";
        return string.Empty;
    }

    private static IReadOnlyList<IReadOnlyList<string>> ReadNestedStringArray(JsonNode? node)
    {
        if (node is not JsonArray array)
            return [];

        var result = new List<IReadOnlyList<string>>();
        foreach (var item in array)
        {
            if (item is JsonArray nested)
                result.Add(nested.Select(ReadStringValue).Where(value => value != null).Cast<string>().ToArray());
            else
            {
                var value = ReadStringValue(item);
                result.Add(value == null ? [] : [value]);
            }
        }

        return result;
    }

    private static string? ReadStringValue(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static double? SafeReadNumber(JsonNode? node)
    {
        if (node is not JsonValue)
            return null;

        return double.TryParse(node.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    private static string? ReadString(JsonObject obj, string key) =>
        obj[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static IReadOnlyList<string> ReadStringArray(JsonNode? node)
    {
        if (node is not JsonArray array)
            return [];

        return array.Select(ReadStringValue).Where(value => value != null).Cast<string>().ToArray();
    }

    private string ReplaceMarkup(string text) =>
        Regex.Replace(text, @"\[(?<key>[^\[\]|]+)(?:\|(?<display>[^\[\]]+))?\]", match =>
        {
            var explicitDisplay = match.Groups["display"];
            if (explicitDisplay.Success)
                return explicitDisplay.Value;

            var key = match.Groups["key"].Value.Trim();
            if (Keywords.TryGetValue(key, out var keyword))
            {
                var term = ReadString(keyword, "term");
                if (!string.IsNullOrWhiteSpace(term))
                    return term;
            }

            // Keep unknown keyword IDs visible but readable; do not invent a
            // translation or use the keyword definition as modifier text.
            var readable = Regex.Replace(key, @"(?<=[a-z0-9])(?=[A-Z])", " ");
            return readable.Replace('_', ' ').Replace('-', ' ');
        });

    public IReadOnlyList<string> FormatModifierText(ExileDataModifier modifier) =>
        modifier.Text.Select(ReplaceMarkup).ToArray();

    public IEnumerable<ExileDataModifier> GetExplicitModifiers(string baseId)
    {
        if (!Bases.TryGetValue(baseId, out var itemBase))
            return [];

        return itemBase.ModifierPools
            .Select(pool => pool.ModifierId)
            .Distinct(StringComparer.Ordinal)
            .Where(Modifiers.ContainsKey)
            .Select(id => Modifiers[id]);
    }

    public IEnumerable<ExileDataModifier> GetImplicitModifiers(string baseId)
    {
        if (!Bases.TryGetValue(baseId, out var itemBase))
            return [];

        return itemBase.ImplicitModifierIds
            .Where(Modifiers.ContainsKey)
            .Select(id => Modifiers[id]);
    }
}

public sealed record ExileDataBase(
    string Id,
    string Name,
    string ItemClassId,
    string ItemClassName,
    string ItemClassDisplayName,
    IReadOnlyList<string> Tags,
    IReadOnlyList<string> ImplicitModifierIds,
    IReadOnlyList<ExileDataModifierPool> ModifierPools,
    bool PoolClassKeyFound,
    bool PoolTagKeyFound,
    string PoolClassKey,
    JsonObject Raw);

public sealed record ExileDataModifier(
    string Id,
    JsonObject Raw)
{
    public string Name
    {
        get
        {
            var name = ReadString(Raw, "name");
            return string.IsNullOrWhiteSpace(name) ? Id : name;
        }
    }
    public string GenerationType => ReadString(Raw, "generation_type") ?? string.Empty;
    public string Domain => ReadString(Raw, "domain") ?? string.Empty;
    public int RequiredLevel => ReadInt(Raw, "required_level");
    public IReadOnlyList<string> Text => ReadArray(Raw["text"]);
    public IReadOnlyList<string> Tags => ReadArray(Raw["tags"]);
    public IReadOnlyList<string> Groups => ReadArray(Raw["groups"]);
    public IReadOnlyList<string> StatIds => ReadStatIds(Raw["stats"]);
    public IReadOnlyList<string> StatSummaries => ReadStatSummaries(Raw["stats"]);

    private static IReadOnlyList<string> ReadStatIds(JsonNode? node)
    {
        if (node is not JsonArray array)
            return [];

        return array
            .OfType<JsonObject>()
            .Select(stat => ReadString(stat, "id"))
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Cast<string>()
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static IReadOnlyList<string> ReadStatSummaries(JsonNode? node)
    {
        if (node is not JsonArray array)
            return [];

        var result = new List<string>();
        foreach (var entry in array)
        {
            if (entry is not JsonObject stat)
                continue;

            var id = ReadString(stat, "id");
            if (string.IsNullOrWhiteSpace(id))
                continue;

            var min = ReadNumber(stat, "min");
            var max = ReadNumber(stat, "max");
            result.Add(min.HasValue && max.HasValue
                ? $"{id} ({min.Value}–{max.Value})"
                : id);
        }

        return result;
    }

    private static double? ReadNumber(JsonObject obj, string key)
    {
        if (obj[key] is not JsonValue value)
            return null;

        if (value.TryGetValue<double>(out var number))
            return number;

        if (value.TryGetValue<int>(out var integer))
            return integer;

        return null;
    }

    private static string? ReadString(JsonObject obj, string key) =>
        obj[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static int ReadInt(JsonObject obj, string key) =>
        obj[key] is JsonValue value && value.TryGetValue<int>(out var number) ? number : 0;

    private static IReadOnlyList<string> ReadArray(JsonNode? node)
    {
        if (node is not JsonArray array) return [];
        return array
            .Select(value => value is JsonValue jsonValue &&
                            jsonValue.TryGetValue<string>(out var text) ? text : null)
            .Where(text => !string.IsNullOrWhiteSpace(text))
            .Cast<string>()
            .ToArray();
    }
}

public sealed record ExileDataModifierPool(
    string ItemClass,
    string BaseTagsKey,
    string PrimaryGroup,
    string SecondaryGroup,
    string ModifierId,
    int RequiredLevel,
    string GroupPath);
