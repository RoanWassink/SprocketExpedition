namespace SprocketExpedition.Game;

// Pure policy for player-friendly custom tank placement:
// - Drop-in folders (custom-tanks / custom-tanks-dangerous) accept normal .blueprint files.
// - Configurable SourceFactions scans one or more Sprocket factions directly.
// - Explicit user tanks override older community pool copies with the same design name.
// - Autosave.blueprint is skipped in every faction and drop-in folder.
internal static class CampaignCustomTankPolicy
{
    internal const string DefaultSourceFactions = "Expedition Spawns";
    internal const string CustomFolderName = "custom-tanks";
    internal const string DangerousCustomFolderName = "custom-tanks-dangerous";

    internal static string[] ParseSourceFactions(string? configured)
    {
        if (configured == null) return new[] { DefaultSourceFactions };
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in configured.Split(new[] { ';', ',', '|' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var name = part.Trim();
            if (name.Length == 0) continue;
            if (name.Contains("..", StringComparison.Ordinal)
                || name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0)
                continue;
            if (seen.Add(name)) result.Add(name);
        }
        return result.ToArray();
    }

    internal static bool ShouldSkipBlueprintFile(string path)
    {
        var file = Path.GetFileName(path);
        return string.IsNullOrWhiteSpace(file)
            || string.Equals(file, "Autosave.blueprint", StringComparison.OrdinalIgnoreCase);
    }

    internal static string NormalizeDesignName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? string.Empty : name.Trim();

    internal static bool IsSupersededByName(string? designName, IReadOnlySet<string> priorityNames)
    {
        var key = NormalizeDesignName(designName);
        return key.Length > 0 && priorityNames.Contains(key);
    }

    // For unconfigured extra factions (e.g. Directed mode scanning other Sprocket factions),
    // keep only a strictly newer file when the community pool already supplies that name.
    internal static bool ShouldExtraFactionSupersedeCommunity(
        long extraFileModifiedTicks,
        long communityFileModifiedTicks) =>
        extraFileModifiedTicks > communityFileModifiedTicks;

    internal static void EnsureDropInFolders(string customDirectory, string dangerousDirectory)
    {
        try
        {
            Directory.CreateDirectory(customDirectory);
            Directory.CreateDirectory(dangerousDirectory);
            var readme = Path.Combine(customDirectory, "README.txt");
            if (!File.Exists(readme))
            {
                File.WriteAllText(readme,
                    "Sprocket Expedition - Easy Custom Tanks\n"
                    + "=======================================\n\n"
                    + "Drop any normal Sprocket .blueprint file directly into this folder.\n"
                    + "- No hashes, scripts, or content-library blobs required.\n"
                    + "- Overwrite a file to update that tank for your next New Game.\n"
                    + "- Tanks placed here automatically replace older copies with the same\n"
                    + "  design name in community-blueprints.\n"
                    + "- Put boss-tier or overpowered tanks in ..\\custom-tanks-dangerous\\\n"
                    + "  to restrict them to Dangerous encounters.\n"
                    + "- Tip: You can also list your own Sprocket faction(s) under\n"
                    + "  [Campaign] SourceFactions in BepInEx\\config\\sprocket.expedition.cfg\n"
                    + "  (for example: SourceFactions = Expedition Spawns;MyFaction).\n");
            }
        }
        catch
        {
            // Read-only or restricted config folder must never block catalogue startup.
        }
    }
}
