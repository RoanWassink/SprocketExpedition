namespace SprocketExpedition.Game;

// Managed disk-read boundary. Never call native APIs or alter rejected files here.
internal static class CampaignReadSafety
{
    internal static Action<string>? Log { get; set; }
    private static readonly HashSet<string> reported = new(StringComparer.Ordinal);
    internal static void Skipped(string what, string path, string reason)
    {
        var key = what + "\n" + path;
        lock (reported)
        {
            if (reported.Count >= 16384) return;
            if (!reported.Add(key)) return;
        }
        var line = $"Expedition skipped {what} {path}: {reason.Replace('\r', ' ').Replace('\n', ' ')}";
        try { Log?.Invoke(line); } catch { /* Diagnostics cannot break a read boundary. */ }
    }
}
