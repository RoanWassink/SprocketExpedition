using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace SprocketExpedition.Game;

// Local content-addressed storage. Large community pools stay on disk; verified
// bytes are not retained by the catalogue. Recheck before native load.
internal static class CampaignBlueprintBlob
{
    // Character checks reject obsolete identities without storing a legacy ID.
    private static bool OldKey(string name) => name.Length >= 4
        && char.ToUpperInvariant(name[0]) == 'R' && char.ToUpperInvariant(name[1]) == 'O'
        && char.ToUpperInvariant(name[2]) == 'A' && char.ToUpperInvariant(name[3]) == 'N';
    internal const long MaximumBytes = 64L * 1024 * 1024;
    internal static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    internal static string PathFor(string root, string hash)
    {
        if (hash.Length != 64 || hash.Any(c => !((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))))
            throw new InvalidDataException("Invalid blueprint blob identity.");
        return Path.Combine(root, "blueprint-blobs", hash + ".blueprint");
    }
    internal static byte[] Read(string path, string hash)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length is < 1 or > MaximumBytes) throw new InvalidDataException("Pinned blueprint is missing or too large.");
        var bytes = File.ReadAllBytes(path);
        if (Hash(bytes) != hash) throw new InvalidDataException("Pinned blueprint byte hash changed.");
        CheckKeys(bytes);
        return bytes;
    }
    internal static void CheckKeys(byte[] bytes)
    {
        // Opaque synthetic payloads remain supported by the managed archive tests.
        var start = bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf ? 3 : 0;
        while (start < bytes.Length && char.IsWhiteSpace((char)bytes[start])) start++;
        if (start == bytes.Length || bytes[start] != (byte)'{') return;
        // Forward-only Utf8JsonReader avoids allocating a full JsonDocument DOM
        // across multi-megabyte blueprints while still validating the full JSON stream.
        var reader = new System.Text.Json.Utf8JsonReader(bytes.AsSpan(start));
        while (reader.Read())
        {
            if (reader.TokenType != System.Text.Json.JsonTokenType.PropertyName) continue;
            if (!reader.HasValueSequence)
            {
                var span = reader.ValueSpan;
                if (span.Length >= 4 && span.IndexOf((byte)'\\') < 0)
                {
                    if ((span[0] | 0x20) == 'r' && (span[1] | 0x20) == 'o'
                        && (span[2] | 0x20) == 'a' && (span[3] | 0x20) == 'n')
                        throw new InvalidDataException("Blueprint contains an old mod key: " + reader.GetString());
                    continue;
                }
                if (span.Length < 4 && span.IndexOf((byte)'\\') < 0) continue;
            }
            var name = reader.GetString();
            if (name != null && OldKey(name))
                throw new InvalidDataException("Blueprint contains an old mod key: " + name);
        }
    }
    internal static bool TryCommunity(string markerPath, string libraryRoot, out string? blobPath)
    {
        blobPath = null;
        try
        {
            var hash = Path.GetFileNameWithoutExtension(markerPath);
            var path = PathFor(libraryRoot, hash);
            _ = Read(markerPath, hash);
            if (!TryRead(path, hash, out _))
                throw new InvalidDataException("Community blob is missing or unreadable.");
            blobPath = path;
            return true;
        }
        catch (Exception ex)
        {
            CampaignReadSafety.Skipped("community-marker", markerPath, ex.Message);
            return false;
        }
    }
    internal static bool TryRead(string path, string hash, out byte[]? bytes)
    {
        bytes = null;
        try { bytes = Read(path, hash); return true; }
        catch (Exception ex) { CampaignReadSafety.Skipped("blob", path, ex.Message); return false; }
    }
    internal static string Write(string root, string hash, byte[] bytes)
    {
        if (bytes.LongLength is < 1 or > MaximumBytes || Hash(bytes) != hash) throw new InvalidDataException("Invalid pinned blueprint bytes.");
        var path = PathFor(root, hash);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path)) { _ = Read(path, hash); return path; }
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { output.Write(bytes); output.Flush(true); }
            File.Move(temporary, path);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return path;
    }
    internal static byte[] SupportClone(byte[] bytes, string name)
    {
        var root = JsonNode.Parse(bytes) ?? throw new InvalidDataException("Support blueprint has no JSON document.");
        var header = root["header"]?.AsObject() ?? throw new InvalidDataException("Support blueprint has no native header.");
        header["name"] = "Expedition support " + Hash(bytes)[..8] + " | " + name;
        return System.Text.Encoding.UTF8.GetBytes(root.ToJsonString());
    }
}
