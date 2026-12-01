using System.Text.Json;
using System.Text.Json.Serialization;

namespace SprocketExpedition.Game;

// Explicit disk contract: managed scalars only, never Tank.Content/Bytes or native wrappers.
internal sealed record CampaignCardMetadata(string Name, string Date, string Era, decimal Price, int? MassKg);

internal sealed class CampaignCardMetadataCache<T> where T : class
{
    private const int SchemaVersion = 2;
    private sealed record Entry(
        long Length,
        long ModifiedTicks,
        string Hash,
        T? Value,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long BlobLength = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? PartGuids = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SkipReason = null);
    private sealed record Document(int SchemaVersion, string Context, Dictionary<string, Entry> Entries);
    private readonly Dictionary<string, Entry> entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> visited = new(StringComparer.OrdinalIgnoreCase);
    private readonly string? file;
    private readonly Action<string>? log;
    private string context = string.Empty;
    private bool initialized, dirty;
    private int loaded, invalidated;
    private readonly HashSet<string> reasons = new();
    internal int Reused { get; private set; }
    internal int SkippedCached { get; private set; }

    internal CampaignCardMetadataCache(string? file = null, Action<string>? log = null)
    {
        // Persistence is intentionally limited to the audited scalar DTO.
        if (file != null && typeof(T) != typeof(CampaignCardMetadata))
            throw new ArgumentException("Only scalar card metadata may be persisted.");
        this.file = file; this.log = log;
    }
    internal void SetContext(string nativeEraSignature, string? hintAlternative = null)
    {
        visited.Clear(); Reused = 0; SkippedCached = 0;
        if (!initialized)
        {
            initialized = true;
            context = nativeEraSignature;
            if (file == null) return;
            try
            {
                if (!File.Exists(file)) { dirty = true; reasons.Add("new"); return; }
                if (new FileInfo(file).Length > 32 * 1024 * 1024) throw new InvalidDataException();
                var document = JsonSerializer.Deserialize<Document>(File.ReadAllBytes(file)) ?? throw new InvalidDataException();
                if (document.Entries == null || document.Entries.Count > 20000) throw new InvalidDataException();
                if (document.SchemaVersion != SchemaVersion || (document.Context != context
                    && (hintAlternative == null || document.Context != hintAlternative)))
                {
                    invalidated += document.Entries.Count; dirty = true;
                    reasons.Add(document.SchemaVersion != SchemaVersion ? "schema" : "context (era/game)");
                    return;
                }
                context = document.Context;
                foreach (var item in document.Entries)
                {
                    if (!Path.IsPathFullyQualified(item.Key) || item.Value == null || item.Value.Length < 1
                        || item.Value.ModifiedTicks < 0 || item.Value.BlobLength < 0)
                        throw new InvalidDataException();
                    if (item.Value.SkipReason != null)
                    {
                        if (item.Value.Value != null || string.IsNullOrWhiteSpace(item.Value.SkipReason))
                            throw new InvalidDataException();
                        entries.Add(item.Key, item.Value);
                        continue;
                    }
                    if (item.Value.Hash?.Length != 64 || item.Value.Hash.Any(c => !Uri.IsHexDigit(c))
                        || item.Value.Value is not CampaignCardMetadata card || string.IsNullOrWhiteSpace(card.Name)
                        || string.IsNullOrWhiteSpace(card.Date) || string.IsNullOrWhiteSpace(card.Era) || card.Price <= 0)
                        throw new InvalidDataException();
                    entries.Add(item.Key, item.Value);
                }
                loaded = entries.Count;
            }
            catch (Exception ex)
            {
                entries.Clear(); loaded = 0; dirty = true;
                reasons.Add("unreadable/corrupt " + ex.GetType().Name);
            }
            return;
        }
        if (context == nativeEraSignature || context == hintAlternative) return;
        invalidated += entries.Count; dirty = true; reasons.Add("context (era/game)");
        entries.Clear(); context = nativeEraSignature;
    }
    internal bool TryGet(string path, long length, long modifiedTicks, string hash, out T value)
    {
        visited.Add(path);
        if (entries.TryGetValue(path, out var entry) && entry.SkipReason == null && entry.Value != null
            && entry.Length == length && entry.ModifiedTicks == modifiedTicks && entry.Hash == hash)
        { value = entry.Value; Reused++; return true; }
        if (entries.Remove(path)) { invalidated++; dirty = true; reasons.Add("file identity (length/mtime/SHA256)"); }
        value = null!;
        return false;
    }

    // Fast path: avoids File.ReadAllBytes / SHA-256 / JSON parse / VehicleCard.LoadVehicleCard
    // whenever file identity (length + mtime + optional blob length) and required part GUIDs match.
    // Exact SHA-256 + CheckKeys validation still runs whenever a blueprint is pinned or spawned.
    internal bool TryGetFast(string path, long length, long modifiedTicks,
        IReadOnlySet<string>? knownParts, long expectedBlobLength,
        out string hash, out T? value, out string? skipReason)
    {
        visited.Add(path);
        hash = string.Empty;
        value = null;
        skipReason = null;
        if (!entries.TryGetValue(path, out var entry)) return false;
        if (entry.Length != length || entry.ModifiedTicks != modifiedTicks
            || (expectedBlobLength > 0 && entry.BlobLength != expectedBlobLength))
        {
            entries.Remove(path); invalidated++; dirty = true;
            reasons.Add("file identity (length/mtime/blob)");
            return false;
        }
        if (entry.SkipReason != null)
        {
            // If this tank was skipped only because of missing mod parts, check whether
            // those parts have since been installed. If so, re-validate it.
            if (entry.SkipReason == "unknown-parts" && knownParts != null
                && entry.PartGuids is { Length: > 0 } missing && missing.All(knownParts.Contains))
            {
                entries.Remove(path); invalidated++; dirty = true;
                reasons.Add("installed parts");
                return false;
            }
            skipReason = entry.SkipReason;
            SkippedCached++;
            return true;
        }
        if (entry.Value == null) return false;
        // Per-entry part validation: adding a new mod never invalidates cached tanks;
        // removing a mod immediately invalidates only tanks that actually use its parts.
        if (knownParts == null) return false;
        if (entry.PartGuids == null || !entry.PartGuids.All(knownParts.Contains))
        {
            entries.Remove(path); invalidated++; dirty = true;
            reasons.Add("removed/unchecked parts");
            return false;
        }
        hash = entry.Hash;
        value = entry.Value;
        Reused++;
        return true;
    }

    internal void Store(string path, long length, long modifiedTicks, string hash, T value)
        => StoreFast(path, length, modifiedTicks, hash, value, partGuids: null, blobLength: 0);

    internal void StoreFast(string path, long length, long modifiedTicks, string hash, T value,
        string[]? partGuids = null, long blobLength = 0)
    {
        visited.Add(path); dirty = true;
        entries[path] = new Entry(length, modifiedTicks, hash, value, blobLength, partGuids, null);
    }

    internal void StoreSkip(string path, long length, long modifiedTicks, string skipReason,
        string[]? partGuids = null, long blobLength = 0)
    {
        if (string.IsNullOrWhiteSpace(skipReason)) return;
        visited.Add(path); dirty = true;
        entries[path] = new Entry(length, modifiedTicks, string.Empty, null, blobLength, partGuids, skipReason);
    }

    internal void Save()
    {
        if (file == null) return;
        string? temporary = null;
        try
        {
            foreach (var path in entries.Keys.Where(p => !visited.Contains(p) && !File.Exists(p)).ToArray())
            { entries.Remove(path); invalidated++; dirty = true; reasons.Add("removed"); }
            if (dirty)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(output, new Document(SchemaVersion, context, entries));
                    output.Flush(true);
                }
                if (File.Exists(file)) File.Replace(temporary, file, null);
                else File.Move(temporary, file);
                dirty = false;
            }
        }
        catch (Exception ex) { reasons.Add("store unavailable " + ex.GetType().Name); }
        finally
        {
            try { if (temporary != null && File.Exists(temporary)) File.Delete(temporary); } catch { }
            try { log?.Invoke($"Expedition card cache: loaded={loaded} stored={(dirty ? 0 : entries.Count)} reused={Reused} skippedCached={SkippedCached} invalidated={invalidated} ({(reasons.Count == 0 ? "unchanged" : string.Join("; ", reasons))})"); } catch { }
            reasons.Clear(); loaded = 0; invalidated = 0;
        }
    }
}
