using System.Text.Json;
using Sprocket.Vehicles;
using Sprocket.Vehicles.PartImporting;

namespace SprocketExpedition.Game;

// 0.3.2 (2026-11-01): a design that uses a part from another mod (AGCP's APS
// launchers) fails native InstantiateStructured, spawns without crew and the
// native battle ends in an instant VICTORY. Reject such designs up front by
// checking every objects[].guid against the live native part database.
internal static class CampaignPartCheck
{
    private static readonly HashSet<string> reportedDesigns = new(StringComparer.Ordinal);
    private static IntPtr database;
    private static HashSet<string>? known;

    internal static bool Ready
    {
        get { try { return KnownGuids() != null; } catch { return false; } }
    }
    internal static string CacheSignature
    {
        get
        {
            try
            {
                if (KnownGuids() is { } guids)
                    return CampaignPartGuidPolicy.Version + ":" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
                        string.Join("\n", guids.OrderBy(g => g, StringComparer.Ordinal)))));
            }
            catch { }
            // Never reuse an unchecked result when the native database is unavailable.
            return "unavailable-" + Guid.NewGuid().ToString("N");
        }
    }

    // An unavailable database must never admit unchecked designs.
    private static HashSet<string>? KnownGuids()
    {
        var db = IVehiclePartInfoSource.Instance?.TryCast<PartInfoSource>()?.partDatabase;
        if (db?.partDefinitions == null) return null;
        if (known != null && database == db.Pointer) return known;
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in db.partDefinitions)
            if (!string.IsNullOrEmpty(part?.guid)) set.Add(part!.guid);
        if (set.Count == 0) return null;
        database = db.Pointer;
        return known = set;
    }

    internal static IReadOnlySet<string>? CurrentKnownGuids()
    {
        try { return KnownGuids(); }
        catch { return null; }
    }

    internal static void ThrowIfUnknownParts(string path) => _ = ValidateAndReadGuids(path);

    internal static string[] ValidateAndReadGuids(string path)
    {
        var guids = KnownGuids();
        if (guids == null) throw new InvalidDataException("Native part database not ready; design deferred.");
        var json = File.ReadAllText(path);
        var used = CampaignPartGuidPolicy.DistinctGuids(json);
        var missing = used.Where(guid => !guids.Contains(guid)).ToArray();
        if (missing.Length > 0)
        {
            using var document = JsonDocument.Parse(json);
            var name = document.RootElement.GetProperty("header").GetProperty("name").GetString();
            var reason = $"Design '{name}' uses unknown part GUID(s): {string.Join(" ", missing)}".Replace('\r', ' ').Replace('\n', ' ');
            var identity = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json)));
            if (reportedDesigns.Add(identity)) Plugin.Logger.LogWarning("Expedition part check: skipped " + reason);
            throw new UnknownCampaignPartsException(reason, missing);
        }
        return used;
    }
}

internal sealed class UnknownCampaignPartsException : IOException
{
    internal string[] MissingGuids { get; }
    internal UnknownCampaignPartsException(string message, string[]? missingGuids = null) : base(message)
        => MissingGuids = missingGuids ?? Array.Empty<string>();
}
