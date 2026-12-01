using BepInEx;
using BepInEx.Unity.IL2CPP;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace SprocketExpedition.Game;

[BepInPlugin("sprocket.expedition", "Sprocket Expedition", "0.6.7")]
#if CAMPAIGN
[BepInDependency(SprocketUiKit.UiKit.PluginGuid, ">=0.1.3 <0.2.0")]
#endif
#if CAMPAIGN
[BepInDependency("sprocket.keybinds", BepInDependency.DependencyFlags.SoftDependency)]
#endif
public sealed class Plugin : BasePlugin
{
    internal static BepInEx.Logging.ManualLogSource Logger = null!;
    internal static ConfigEntry<bool> EnemyHunt = null!;
#if CAMPAIGN
    internal static ConfigEntry<string>? AmbusherDesigns;
    internal static ConfigEntry<string>? NotAmbusherDesigns;
    internal static ConfigEntry<bool>? BattleStatsHooks;
    internal static ConfigEntry<bool>? AllowFixtureCatalogue;
    internal static ConfigEntry<int>? SaveSlots;
    internal static ConfigEntry<bool>? WeatherAndTime;
    internal static ConfigEntry<bool>? NightBattles;
    internal static ConfigEntry<int>? MaxFriendlyTanks;
    internal static ConfigEntry<int>? MaxEnemyTanks;
    internal static int EffectiveMaxFriendlyTanks =>
        Math.Clamp(MaxFriendlyTanks?.Value ?? SprocketExpedition.Core.BattleTeamLimits.FriendlyIncludingPlayer,
            1, SprocketExpedition.Core.BattleTeamLimits.FriendlyIncludingPlayer);
    internal static int EffectiveMaxEnemyTanks =>
        Math.Clamp(MaxEnemyTanks?.Value ?? SprocketExpedition.Core.BattleTeamLimits.Enemies,
            3, SprocketExpedition.Core.BattleTeamLimits.Enemies);
#endif
    internal static ConfigEntry<bool>? DetailedLogging;
    internal static bool Detailed => DetailedLogging?.Value ?? false;
    // Verbose trace line; callers check Detailed first so a disabled switch builds no strings.
    internal static void Trace(string message)
    {
        if (Detailed) Logger.LogInfo(message);
    }
    private Harmony? harmony;
    public override void Load()
    {
        Logger = Log;
        CampaignReadSafety.Log = message => Logger.LogWarning(message);
        var assemblyPath = Path.Combine(Paths.GameRootPath, "GameAssembly.dll");
        using var nativeStream = File.OpenRead(assemblyPath);
        using var sha = System.Security.Cryptography.SHA256.Create();
        var hash = Convert.ToHexString(sha.ComputeHash(nativeStream));
        if (!GameAssemblyQualification.Accepts(hash))
        { Log.LogError("Expedition disabled: unqualified GameAssembly " + hash); return; }
        DetailedLogging = Config.Bind("Diagnostics", "DetailedLogging", false,
            "Verbose trace lines for testing. Warnings and errors are always logged.");
#if CAMPAIGN
        SaveSlots = Config.Bind("Campaign", "SaveSlots", 8,
            new ConfigDescription("Number of local campaign save slots (restart to apply).",
                new AcceptableValueRange<int>(4, 12)));
        CampaignSlotManager.Configure(SaveSlots.Value);
        AllowFixtureCatalogue = Config.Bind("Diagnostics", "AllowFixtureCatalogue", false,
            "Developer only: allow new fixture runs outside the native New Game flow.");
        BattleStatsHooks = Config.Bind("Diagnostics", "BattleStatsHooks", true,
            "Observe shots, hits and kills for the defeat screen. Turn off if the designer or game crashes.");
        EnemyHunt = Config.Bind("Campaign", "EnemyHunt", true,
            "Both AI teams rally toward the opposing starting spawn and attack visible targets. "
            + "Native player commands take priority for the rest of the battle. "
            + "Set false to keep the native map AI for comparison or diagnosis.");
        WeatherAndTime = Config.Bind("Campaign", "WeatherAndTime", true,
            "Vary time of day, fog and cloud cover across Expedition battles (Dawn, Day, Overcast, Foggy, Dusk, Night).");
        NightBattles = Config.Bind("Campaign", "NightBattles", true,
            "Allow dark night battles (especially in Cold War eras) where thermal/NVG sights and headlights shine.");
        MaxFriendlyTanks = Config.Bind("Performance", "MaxFriendlyTanks",
            SprocketExpedition.Core.BattleTeamLimits.FriendlyIncludingPlayer,
            new ConfigDescription(
                "Maximum friendly tanks in battle including your own (1-8). Lowering this reduces total tanks for higher FPS.",
                new AcceptableValueRange<int>(1, SprocketExpedition.Core.BattleTeamLimits.FriendlyIncludingPlayer)));
        MaxEnemyTanks = Config.Bind("Performance", "MaxEnemyTanks",
            SprocketExpedition.Core.BattleTeamLimits.Enemies,
            new ConfigDescription(
                "Maximum enemy tanks per newly generated battle (3-12). Lowering this keeps the enemy budget but spawns fewer, heavier tanks for higher FPS.",
                new AcceptableValueRange<int>(3, SprocketExpedition.Core.BattleTeamLimits.Enemies)));
        AmbusherDesigns = Config.Bind("Combat", "AmbusherDesigns", string.Empty,
            "Semicolon-separated native design names that must use the Ambusher role. "
            + "Empty uses blueprint-based casemate detection.");
        NotAmbusherDesigns = Config.Bind("Combat", "NotAmbusherDesigns", string.Empty,
            "Semicolon-separated native design names that must never use the Ambusher role. "
            + "Takes priority over AmbusherDesigns and detection.");
        CampaignMusic.Configure(Config);
        CampaignBossRoster.Configure(Config);
        CampaignDifficulty.Configure(Config);
        CampaignNativeCatalogue.Configure(Config);
        AddComponent<CustomBattleHostSpike>();
#endif
        harmony = new Harmony("sprocket.expedition");
        harmony.PatchAll(typeof(Plugin).Assembly);
#if CAMPAIGN
        // Failed or unsafe observers disable only that measurement, never the mod.
        BattleStatsPatches.Install(harmony, BattleStatsHooks.Value);
        CampaignElevatedVision.Initialize(Config);
        CampaignModSettings.TryRegister(Config);
#endif
        AddComponent<ProbeUI>();
        Log.LogInfo("Expedition prepared. No scenario assets or era definitions changed.");
    }
    public override bool Unload()
    {
#if CAMPAIGN
        CampaignModSettings.TryUnregister();
        CampaignPauseMenu.Release();
        CampaignElevatedVision.Unload();
        CampaignMusic.Release();
#endif
        harmony?.UnpatchSelf();
        return true;
    }
}

public sealed class ProbeUI : MonoBehaviour
{
    public ProbeUI(IntPtr pointer) : base(pointer) { }
    private bool updateFailed;
    public void Update()
    {
        try
        {
#if CAMPAIGN
            CampaignControllerHost.Tick();
            CampaignNativeFlow.Tick();
            CampaignNativeMenu.Tick();
            CampaignEditorBudget.Tick();
            CampaignBattleHud.Tick();
            CampaignMusic.Tick();
            CampaignPauseMenu.Tick();
#endif
        }
        catch (Exception ex)
        {
            if (!updateFailed)
            {
                updateFailed = true;
                Plugin.Logger.LogError("Expedition update failed: " + ex);
            }
        }
    }
}
