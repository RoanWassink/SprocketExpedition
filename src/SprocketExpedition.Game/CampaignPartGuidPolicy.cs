using System.Text.Json;

namespace SprocketExpedition.Game;

// Parse the actual part field, including malformed GUIDs. Never truncate or
// normalise identifiers before looking them up in the native database.
internal static class CampaignPartGuidPolicy
{
    internal const string Version = "exact-object-guids-v2";

    internal static string[] DistinctGuids(string json)
    {
        using var document = JsonDocument.Parse(json);
        var objects = document.RootElement.GetProperty("objects");
        if (objects.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Blueprint objects must be an array.");
        return objects.EnumerateArray().Select(part =>
        {
            if (!part.TryGetProperty("guid", out var guid) || guid.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("Part GUID is missing or is not a string.");
            return guid.GetString()!;
        }).Distinct(StringComparer.Ordinal).OrderBy(g => g, StringComparer.Ordinal).ToArray();
    }

    internal static string[] Unknown(string json, IReadOnlySet<string> known) =>
        DistinctGuids(json).Where(guid => !known.Contains(guid)).ToArray();
}
