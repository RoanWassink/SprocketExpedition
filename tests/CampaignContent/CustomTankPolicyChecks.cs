using SprocketExpedition.Game;

internal static class CustomTankPolicyChecks
{
    internal static void Run(string tempRoot)
    {
        static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }

        // Default and parsed SourceFactions.
        var def = CampaignCustomTankPolicy.ParseSourceFactions(null);
        Check(def.Length == 1 && def[0] == "Expedition Spawns",
            "null SourceFactions defaults to Expedition Spawns");
        var empty = CampaignCustomTankPolicy.ParseSourceFactions("   ");
        Check(empty.Length == 0,
            "explicitly empty SourceFactions disables faction scanning");
        var multi = CampaignCustomTankPolicy.ParseSourceFactions("Expedition Spawns; MyFaction ; myfaction | ../Escape ; Bad/Path ; SecondFaction");
        Check(multi.SequenceEqual(new[] { "Expedition Spawns", "MyFaction", "SecondFaction" }),
            "SourceFactions deduplicates case-insensitively and rejects traversal/path separators");

        // Autosave skip in every folder.
        Check(CampaignCustomTankPolicy.ShouldSkipBlueprintFile(@"C:\Factions\Default\Blueprints\Vehicles\Autosave.blueprint")
            && CampaignCustomTankPolicy.ShouldSkipBlueprintFile("autosave.blueprint")
            && !CampaignCustomTankPolicy.ShouldSkipBlueprintFile("T-72A.blueprint"),
            "Autosave.blueprint is skipped case-insensitively while real tanks pass");

        // Name-based superseding (custom-tanks / SourceFactions replace older community pool entries).
        var priority = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "T-72A", "Challenger 1 Mk.3" };
        Check(CampaignCustomTankPolicy.IsSupersededByName("T-72A", priority)
            && CampaignCustomTankPolicy.IsSupersededByName("  t-72a  ", priority)
            && !CampaignCustomTankPolicy.IsSupersededByName("T-72B", priority)
            && !CampaignCustomTankPolicy.IsSupersededByName("", priority),
            "priority names supersede matching community designs case-insensitively");

        // Extra-faction timestamp check (only strictly newer extra faction replaces community).
        Check(CampaignCustomTankPolicy.ShouldExtraFactionSupersedeCommunity(200, 100)
            && !CampaignCustomTankPolicy.ShouldExtraFactionSupersedeCommunity(100, 100)
            && !CampaignCustomTankPolicy.ShouldExtraFactionSupersedeCommunity(50, 100),
            "unconfigured extra faction only supersedes community when strictly newer");

        // Drop-in folder scaffolding creates both folders and README.txt without overwriting.
        var customDir = Path.Combine(tempRoot, "dropin-test", "custom-tanks");
        var dangerousDir = Path.Combine(tempRoot, "dropin-test", "custom-tanks-dangerous");
        CampaignCustomTankPolicy.EnsureDropInFolders(customDir, dangerousDir);
        var readme = Path.Combine(customDir, "README.txt");
        Check(Directory.Exists(customDir) && Directory.Exists(dangerousDir) && File.Exists(readme),
            "EnsureDropInFolders creates both custom-tanks directories and README.txt");
        File.WriteAllText(readme, "user-note");
        CampaignCustomTankPolicy.EnsureDropInFolders(customDir, dangerousDir);
        Check(File.ReadAllText(readme) == "user-note",
            "EnsureDropInFolders never overwrites an existing README.txt");

        Console.WriteLine("PASS custom tank placement policy: SourceFactions parsing, Autosave skip, name override, extra-faction timestamp rule and drop-in folders");
    }
}
