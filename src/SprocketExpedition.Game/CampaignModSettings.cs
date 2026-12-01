#if CAMPAIGN
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using SprocketKeybinds;

namespace SprocketExpedition.Game;

// Optional Sprocket Mod Framework (SprocketKeybinds >=0.1.10 + SprocketUiKit >=0.1.13)
// integration. All SprocketKeybinds types stay behind a guarded NoInlining boundary so
// Expedition continues working normally with its .cfg file when Keybinds 0.1.10+ is absent.
internal static class CampaignModSettings
{
    internal const string OwnerId = "sprocket.expedition";
    private const string KeybindsGuid = "sprocket.keybinds";
    private static bool available;
    private static readonly List<ConfigDefinition> registered = new();

    internal static void TryRegister(ConfigFile config)
    {
        try
        {
            if (!HasSupportedKeybinds()) return;
            available = true;
            RegisterCore(config);
        }
        catch (Exception ex)
        {
            available = false;
            Plugin.Logger.LogWarning("Expedition mod settings menu integration skipped; .cfg still works normally: " + ex.Message);
        }
    }

    internal static void TryRegisterBossEra(string era, ConfigEntry<string> entry)
    {
        if (!available) return;
        try { RegisterBossEraCore(era, entry); }
        catch { /* Non-fatal: .cfg remains authoritative. */ }
    }

    internal static void TryUnregister()
    {
        CampaignBossRoster.OnSlotBound = null;
        if (!available) return;
        try { UnregisterCore(); }
        catch { }
        finally { available = false; registered.Clear(); }
    }

    private static bool HasSupportedKeybinds()
    {
        var plugins = IL2CPPChainloader.Instance?.Plugins;
        if (plugins == null || !plugins.TryGetValue(KeybindsGuid, out var info) || info?.Metadata?.Version == null)
            return false;
        var v = info.Metadata.Version;
        return v.Major > 0 || v.Minor > 1 || (v.Minor == 1 && v.Patch >= 10);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RegisterCore(ConfigFile config)
    {
        try { Keybinds.RegisterModMetadata(OwnerId, "Nero", "Expedition"); }
        catch { /* Ignore if pack metadata already registered this owner. */ }

        void Add(ConfigEntryBase? entry, SettingOptions options)
        {
            if (entry == null) return;
            if (ModSettings.Register(OwnerId, entry, options) != null)
                registered.Add(entry.Definition);
        }

        // --- Campaign ---
        Add(CampaignNativeCatalogue.SourceFactionsEntry, new SettingOptions
        {
            Group = "Campaign",
            Label = "Custom tank factions",
            Description = "Semicolon-separated Sprocket faction names to load custom tanks from (e.g. Expedition Spawns;MyFaction). "
                + "Tanks here and in custom-tanks\\ automatically replace older community copies with the same name. Applies to new runs."
        });
        Add(CampaignDifficulty.MultiplierEntry, new SettingOptions
        {
            Group = "Campaign",
            Label = "Enemy budget multiplier",
            Description = "Enemy fleet budget scale for newly generated offers (1.0 Recruit, 1.25 Regular, 1.5 Veteran, 2.0 Ace)."
        });
        Add(CampaignDifficulty.EraProgressionEntry, new SettingOptions
        {
            Group = "Campaign",
            Label = "Era difficulty scaling (+5%/era)",
            Description = "Raise the enemy budget target by 5% per later native era for newly generated offers."
        });
        Add(Plugin.WeatherAndTime, new SettingOptions
        {
            Group = "Campaign",
            Label = "Dynamic weather & time of day",
            Description = "Vary lighting, fog and cloud cover across battles (Dawn, Day, Overcast, Foggy, Dusk, Night)."
        });
        Add(Plugin.NightBattles, new SettingOptions
        {
            Group = "Campaign",
            Label = "Allow night battles",
            Description = "Allow dark night battles (especially in Cold War eras) where thermal/NVG sights and headlights shine.",
            VisibleWhen = () => Plugin.WeatherAndTime?.Value ?? true
        });
        Add(CampaignNativeCatalogue.DesignCapsEntry, new SettingOptions
        {
            Group = "Campaign",
            Label = "Per-battle tank caps",
            Description = "Exact design name=max per battle, separated by semicolons (e.g. King Tiger=2). Applies to new runs."
        });
        Add(CampaignNativeCatalogue.SpreadIntoLaterErasEntry, new SettingOptions
        {
            Group = "Campaign",
            Label = "Fill empty modded eras",
            Description = "Borrow pricier tanks from the nearest earlier era when a modded era (e.g. Coldwar2/Coldwar3) has no tanks yet. Applies to new runs."
        });
        Add(Plugin.SaveSlots, new SettingOptions
        {
            Group = "Campaign",
            Label = "Save slots",
            Description = "Number of local campaign save slots (4 to 12).",
            Step = 1f,
            RequiresRestart = true
        });
        Add(CampaignNativeCatalogue.TestPoolEntry, new SettingOptions
        {
            Group = "Campaign",
            Label = "Test pool mode only",
            Description = "New runs take enemies only from BepInEx\\config\\SprocketExpedition\\test-pool\\ (for testing new designs).",
            Advanced = true
        });

        // --- Performance ---
        Add(Plugin.MaxFriendlyTanks, new SettingOptions
        {
            Group = "Performance",
            Label = "Max friendly tanks (incl. player)",
            Description = "Cap how many friendly tanks spawn in battle (1 to 8, default 8). Lower values greatly improve FPS in late-era battles.",
            Step = 1f
        });
        Add(Plugin.MaxEnemyTanks, new SettingOptions
        {
            Group = "Performance",
            Label = "Max enemy tanks per battle",
            Description = "Cap how many enemy tanks spawn on newly generated offers (3 to 12, default 12). Spends the same enemy budget on fewer, heavier tanks for better FPS.",
            Step = 1f
        });

        // --- Combat AI ---
        Add(Plugin.EnemyHunt, new SettingOptions
        {
            Group = "Combat AI",
            Label = "Expedition team AI",
            Description = "Both AI teams rally, seek clear gun lines of sight, flank around cover and attack visible targets. Player orders always take priority."
        });
        Add(CampaignElevatedVision.EnabledEntry, new SettingOptions
        {
            Group = "Combat AI",
            Label = "Third-person AI spotting height",
            Description = "Let AI spot at third-person camera height above hull while firing still requires real gun-level line of sight.",
            VisibleWhen = () => Plugin.EnemyHunt?.Value ?? true
        });
        Add(Plugin.AmbusherDesigns, new SettingOptions
        {
            Group = "Combat AI",
            Label = "Force Ambusher role",
            Description = "Semicolon-separated exact design names that always use the dug-in Ambusher role.",
            Advanced = true
        });
        Add(Plugin.NotAmbusherDesigns, new SettingOptions
        {
            Group = "Combat AI",
            Label = "Never Ambusher role",
            Description = "Semicolon-separated exact design names that must never use the Ambusher role.",
            Advanced = true
        });

        // --- Music ---
        Add(CampaignMusic.EnabledEntry, new SettingOptions
        {
            Group = "Music",
            Label = "Expedition soundtrack",
            Description = "Play the Expedition soundtrack during menus, building and battles."
        });
        Add(CampaignMusic.VolumeEntry, new SettingOptions
        {
            Group = "Music",
            Label = "Soundtrack volume",
            Description = "Soundtrack gain on top of vanilla Master/Music volume (0 mutes).",
            Step = 0.05f,
            VisibleWhen = () => CampaignMusic.EnabledEntry?.Value ?? true
        });
        Add(CampaignMusic.PlaylistEntry, new SettingOptions
        {
            Group = "Music",
            Label = "Advance playlist tracks",
            Description = "Move to the next configured WAV track when one finishes instead of repeating.",
            VisibleWhen = () => CampaignMusic.EnabledEntry?.Value ?? true
        });
        foreach (var pair in CampaignMusic.TrackEntries)
        {
            Add(pair.Value, new SettingOptions
            {
                Group = "Music",
                Label = pair.Value.Definition.Key + " tracks",
                Advanced = true,
                VisibleWhen = () => CampaignMusic.EnabledEntry?.Value ?? true
            });
        }

        // --- Bosses ---
        foreach (var pair in CampaignBossRoster.Entries)
            RegisterBossEraCore(pair.Key, pair.Value);
        CampaignBossRoster.OnSlotBound = TryRegisterBossEra;

        // --- Diagnostics ---
        Add(Plugin.BattleStatsHooks, new SettingOptions
        {
            Group = "Diagnostics",
            Label = "Battle statistics hooks",
            Description = "Observe shots, hits and kills for the defeat screen.",
            RequiresRestart = true,
            Advanced = true
        });
        Add(Plugin.DetailedLogging, new SettingOptions
        {
            Group = "Diagnostics",
            Label = "Detailed logging",
            Description = "Verbose trace lines in BepInEx\\LogOutput.log for testing."
        });
        Add(Plugin.AllowFixtureCatalogue, new SettingOptions
        {
            Group = "Diagnostics",
            Label = "Allow fixture catalogue (dev)",
            Description = "Developer only: allow synthetic fixture runs outside the native New Game flow.",
            Advanced = true
        });

        // Changing pool-related entries in Mod Settings refreshes the cached catalogue
        // for the next New Game without needing a restart (active runs stay pinned).
        config.SettingChanged += (_, args) =>
        {
            var def = args.ChangedSetting?.Definition;
            if (def == null) return;
            if (def.Section == "BossBlueprints"
                || (def.Section == "Campaign" && def.Key is "SourceFactions" or "DesignCaps" or "TestPool" or "SpreadTanksIntoEmptyLaterEras"))
            {
                CampaignNativeCatalogue.InvalidateForNewRun();
            }
        };

        Plugin.Logger.LogInfo($"Expedition mod settings: registered {registered.Count} option(s) in Sprocket Mod Settings.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RegisterBossEraCore(string era, ConfigEntry<string> entry)
    {
        if (ModSettings.Register(OwnerId, entry, new SettingOptions
        {
            Group = "Bosses",
            Label = era + " boss",
            Description = $"Optional boss override(s) for {era}, separated by | (exact design name from the next era). Empty = automatic. Applies to new runs."
        }) != null)
        {
            if (!registered.Contains(entry.Definition))
                registered.Add(entry.Definition);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void UnregisterCore()
    {
        foreach (var def in registered)
            ModSettings.Unregister(OwnerId, def);
    }
}
#endif
