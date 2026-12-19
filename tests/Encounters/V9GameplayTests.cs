using System.Text.Json;
using SprocketExpedition.Core;
using SprocketExpedition.Core.Directing;
using SprocketExpedition.Core.Encounters;
using SprocketExpedition.Core.Persistence;
using SprocketExpedition.Core.Run;

namespace EncountersTests;

public static class V9GameplayTests
{
    public static void DirectorThreeArgumentTrimKeepsDefaultTeamLimits()
    {
        Func<DirectedCard, string, Action<string>?, DirectedCard> trim = DirectedPlanPolicy.TrimTeams;
        var card = new DirectedCard
        {
            Enemies = new[] { new DirectedUnit { BlueprintId = "enemy", Count = 20 } },
            Allies = new[] { new DirectedUnit { BlueprintId = "ally", Count = 20 } }
        };
        var warnings = new List<string>();
        var result = trim(card, "$.Card", warnings.Add);
        TestAssert.Equal(BattleTeamLimits.Enemies, result.Enemies.Single().Count);
        TestAssert.Equal(BattleTeamLimits.FriendlyIncludingPlayer - 1, result.Allies.Single().Count);
        TestAssert.Equal(2, warnings.Count);
        TestAssert.Equal(5, DirectedPlanPolicy.TrimTeams(card, maxEnemies: 5).Enemies.Single().Count);
    }

    public static void DefaultDifficultyIsRegular125()
    {
        TestAssert.Equal(1.25m, DifficultySettings.Default.EnemyBudgetMultiplier);
        TestAssert.True(DifficultySettings.Default.EraProgressionEnabled);
    }

    public static void SixMapsIncludingNoTanksLandValidateCleanly()
    {
        TestAssert.True(ContentSafety.IsSafeMapReference("No Tank's Land"), "No Tank's Land accepted");
        TestAssert.True(ContentSafety.IsSafeMapReference("Taiga"), "Taiga accepted");
        TestAssert.True(ContentSafety.IsSafeMapReference("Railway"), "Railway accepted");
        TestAssert.False(ContentSafety.IsSafeMapReference("../Taiga"), "traversal rejected");
        TestAssert.False(ContentSafety.IsSafeMapReference("Taiga/Bad"), "slash rejected");
        TestAssert.False(ContentSafety.IsSafeMapReference(" Taiga"), "leading space rejected");
    }

    public static void V9RiskScaledFundsAndRarityScaledMagnitudes()
    {
        TestAssert.Equal(0.04m, RewardRules.VictoryFundsFactor(EncounterRisk.Cautious, false, 9));
        TestAssert.Equal(0.06m, RewardRules.VictoryFundsFactor(EncounterRisk.Standard, false, 9));
        TestAssert.Equal(0.10m, RewardRules.VictoryFundsFactor(EncounterRisk.Dangerous, false, 9));
        TestAssert.Equal(0.12m, RewardRules.VictoryFundsFactor(EncounterRisk.Standard, true, 9));
        // Legacy versions stay flat 5%.
        TestAssert.Equal(0.05m, RewardRules.VictoryFundsFactor(EncounterRisk.Dangerous, false, 7));

        var common = new RewardItem("rw.1", RewardKind.EliteWorkshop, RewardRarity.Common, 0.15m, 1, 1);
        var ultra = new RewardItem("rw.2", RewardKind.EliteWorkshop, RewardRarity.UltraRare, 0.35m, 5, 5);
        var stateCommon = new RewardState { Version = 9, Active = new[] { common } };
        var stateUltra = new RewardState { Version = 9, Active = new[] { ultra } };
        TestAssert.Equal(115m, RewardRules.Fleet(stateCommon, 100m, 50m).EffectiveBudget);
        TestAssert.Equal(135m, RewardRules.Fleet(stateUltra, 100m, 50m).EffectiveBudget);

        var lastStandUltra = new RewardItem("rw.3", RewardKind.LastStand, RewardRarity.UltraRare, 0.45m, 5, 5);
        TestAssert.Equal(145m, RewardRules.Fleet(new RewardState { Version = 9, Active = new[] { lastStandUltra } }, 100m, 50m).EffectiveBudget);
    }

    public static void V9WeatherAndNightPresetsAreDeterministicAndCautiousIsNeverNight()
    {
        var seenPresets = new HashSet<BattleEnvironmentPreset>();
        var sawColdwarNight = false;
        for (long seed = 1; seed <= 80; seed++)
        {
            for (int round = 1; round <= 12; round++)
            {
                var cautious = BattleEnvironment.Select(seed, round, 0, eraIndex: 6, EncounterRisk.Cautious, isBoss: false);
                TestAssert.True(cautious != BattleEnvironmentPreset.Night, "Cautious never rolls Night");
                var std = BattleEnvironment.Select(seed, round, 0, eraIndex: 6, EncounterRisk.Standard, isBoss: false);
                var dang = BattleEnvironment.Select(seed, round, 0, eraIndex: 6, EncounterRisk.Dangerous, isBoss: false);
                seenPresets.Add(cautious);
                seenPresets.Add(std);
                seenPresets.Add(dang);
                if (std == BattleEnvironmentPreset.Night || dang == BattleEnvironmentPreset.Night)
                    sawColdwarNight = true;
            }
        }
        TestAssert.Equal(6, seenPresets.Count);
        TestAssert.True(sawColdwarNight, "Cold War eras roll Night battles");
        var nightProfile = BattleEnvironment.Profile(BattleEnvironmentPreset.Night);
        var dayProfile = BattleEnvironment.Profile(BattleEnvironmentPreset.Day);
        TestAssert.True(nightProfile.TimeCycleFraction is >= 0.65f and <= 0.85f, "Night time is true Sprocket midnight (0.75)");
        TestAssert.True(dayProfile.TimeCycleFraction is >= 0.15f and <= 0.38f, "Day time is bright Sprocket midday");
    }

    private static CatalogueDefinition CreateV9Catalogue()
    {
        var eras = Enumerable.Range(0, 3).Select(index =>
        {
            var era = new EraReference("v9.era." + index);
            var maps = new[] { "Defence", "Taiga", "No Tank's Land" }.Select((name, m) => new MapEntry(
                era, name, TestCatalogueFactory.Hash(3000 + index * 10 + m), new[] { "native.default" },
                Array.Empty<ModRequirement>(), ContentQualification.Fixture)).ToArray();
            var enemies = Enumerable.Range(0, 8).Select(i => new EnemyDesignEntry(
                new BlueprintReference($"v9.design.{index}.{i}", TestCatalogueFactory.Hash(4000 + index * 10 + i), era, Array.Empty<ModRequirement>()),
                (EnemyRole)(i % 5), 25m + i * 20m, new ScenarioValue(25m + i * 20m, "v9.unit"), ContentQualification.Fixture)).ToArray();
            return new CatalogueEraContent(era, maps, enemies);
        }).ToArray();
        return new("v9.fixture.1", CatalogueDefinition.FixtureLabel, true, "v9.unit", eras);
    }

    public static void V9BattlesPerEraAceDuelAndEraShopRoundTrip()
    {
        var definition = CreateV9Catalogue();
        var eras = definition.Eras.Select(e => e.Era).ToArray();
        var director = new RunDirector();
        var config = new RunConfiguration(Guid.NewGuid().ToString("N"), 4242L, new ScenarioValue(300m, definition.PriceUnitId), eras, definition.Version)
        {
            AdventureRules = true,
            AdventureVersion = 9,
            BattlesPerEra = 2
        };
        TestAssert.True(director.NewRun(config).IsAccepted, "v9 2-battle run starts");
        var bpBytes = new byte[] { 1, 2, 3, 4 };
        var bpHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bpBytes)).ToLowerInvariant();
        var quote = new DesignQuote(
            new BlueprintReference("player.v9", bpHash, eras[0], Array.Empty<ModRequirement>()),
            new ScenarioValue(100m, definition.PriceUnitId), true, true, null);
        TestAssert.True(director.ConfirmDesign(quote).IsAccepted, "design confirmed");

        var catalogue = new SeededEncounterCatalogue(definition, CatalogueOptions.Fixture);
        // Round 1 (normal 3 cards)
        var r1 = catalogue.TryGenerateOffers(director.CreateOfferRequest());
        TestAssert.True(r1.IsSuccess && r1.Offers.Count == 3, "round 1 generates 3 cards");
        TestAssert.True(r1.Offers.All(o => BattleEnvironment.IsValidName(o.Extras?.Environment)), "all v9 cards carry environment");
        TestAssert.True(director.SetOffers(r1.Offers).IsAccepted, "round 1 offers set");
        var dang = r1.Offers.Single(o => o.Risk == EncounterRisk.Dangerous);
        TestAssert.True(director.SelectEncounter(dang.OfferId).IsAccepted, "dangerous selected");
        TestAssert.True(director.BeginEncounter().IsAccepted, "round 1 begun");
        TestAssert.True(director.ReportCombatStarted(director.Snapshot!.CurrentAttempt!).IsAccepted, "round 1 started");
        TestAssert.True(director.AcceptResult(new EncounterResult(director.Snapshot.CurrentAttempt!, dang, EncounterOutcome.Victory, "win")).IsAccepted, "round 1 won");
        // Dangerous win grants +10% of 300 = +30 earned funds.
        TestAssert.Equal(30m, director.Snapshot.Rewards!.EarnedFunds);

        // Round 2 (boss because BattlesPerEra == 2!)
        var r2 = catalogue.TryGenerateOffers(director.CreateOfferRequest());
        TestAssert.True(r2.IsSuccess && r2.Offers.Count == 1 && r2.Offers[0].Extras?.CuratedBoss == true, "round 2 is boss in 2/era mode");
        TestAssert.True(director.SetOffers(r2.Offers).IsAccepted, "boss offer set");
        TestAssert.True(director.BeginEncounter().IsAccepted, "boss begun");
        TestAssert.True(director.ReportCombatStarted(director.Snapshot.CurrentAttempt!).IsAccepted, "boss started");
        TestAssert.True(director.AcceptResult(new EncounterResult(director.Snapshot.CurrentAttempt!, r2.Offers[0], EncounterOutcome.Victory, "boss win")).IsAccepted, "boss won");
        // Era advanced to era 1; supply points (3 from Dangerous + 2 from Standard boss = 5) became 5 REQ!
        TestAssert.Equal(1, director.Snapshot.EraIndex);
        TestAssert.Equal(5, director.Snapshot.Rewards!.RequisitionPoints);
        // Boss choices must be resolved before shop purchase.
        TestAssert.True(director.SkipRewardChoice().IsAccepted, "skip boss choice");
        var beforeFunds = director.Snapshot.Rewards!.EarnedFunds;
        TestAssert.True(director.PurchaseRequisition("budget").IsAccepted, "buy +8% budget for 4 REQ");
        TestAssert.Equal(1, director.Snapshot.Rewards!.RequisitionPoints);
        TestAssert.True(director.Snapshot.Rewards!.EarnedFunds > beforeFunds, "earned funds increased");

        // Snapshot round-trips through RunStore persistence cleanly.
        var temp = Path.Combine(Path.GetTempPath(), "exp-v9-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new RunStore(temp);
            var snap = director.Snapshot!;
            var bp = new BlueprintSnapshot(bpHash, bpBytes);
            var saved = store.SaveCheckpoint(snap, new[] { bp });
            TestAssert.True(saved.IsCommitted, "v9 checkpoint saved: " + string.Join("; ", saved.Issues.Select(i => i.Message)));
            var loaded = store.LoadActiveRun(ModAvailability.None);
            TestAssert.True(loaded.CanResume && loaded.Snapshot != null, "v9 checkpoint loaded");
            TestAssert.Equal(2, loaded.Snapshot!.BattlesPerEra);
            TestAssert.Equal(1, loaded.Snapshot.Rewards!.RequisitionPoints);
            TestAssert.Equal(1, loaded.Snapshot.Rewards.ShopPurchases);
            _ = RunDirector.Restore(loaded.Snapshot);
        }
        finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }

        // Ace Duel appears in v9 across seeds.
        var sawDuel = false;
        for (long seed = 1; seed <= 200 && !sawDuel; seed++)
        {
            var req = new OfferRequest("duel-run", seed, 1, 0, eras[0], new ScenarioValue(300m, definition.PriceUnitId), 0, definition.Version)
            { RulesVersion = 9, BattlesPerEra = 3 };
            var res = new SeededEncounterCatalogue(definition, CatalogueOptions.Fixture).TryGenerateOffers(req);
            if (res.IsSuccess && res.Offers.Any(o => o.Extras?.Special?.Preset == SpecialPreset.Duel))
                sawDuel = true;
        }
        TestAssert.True(sawDuel, "v9 generates Ace Duel special battles");
    }

    public static void PerformanceMaxEnemyCapLimitsNormalSpecialBossAndRoundTrips()
    {
        var definition = CreateV9Catalogue();
        var eras = definition.Eras.Select(e => e.Era).ToArray();

        // Default null and explicit 12 must produce identical offer IDs and plan hashes.
        var baseReq = new OfferRequest("cap-default", 777L, 1, 0, eras[0], new ScenarioValue(900m, definition.PriceUnitId), 0, definition.Version)
        { RulesVersion = 9, BattlesPerEra = 3 };
        var defNull = new SeededEncounterCatalogue(definition, CatalogueOptions.Fixture).GenerateOffers(baseReq);
        var defTwelve = new SeededEncounterCatalogue(definition, CatalogueOptions.Fixture).GenerateOffers(baseReq with { MaxEnemies = 12 });
        TestAssert.Equal(defNull.Count, defTwelve.Count);
        for (var i = 0; i < defNull.Count; i++)
        {
            TestAssert.Equal(defNull[i].OfferId, defTwelve[i].OfferId);
            TestAssert.Equal(defNull[i].PlanHash, defTwelve[i].PlanHash);
        }

        // Capped at 5 enemies across normal, special, and boss rounds.
        for (long seed = 1; seed <= 40; seed++)
        {
            var normalReq = new OfferRequest($"cap-n-{seed}", seed, 1, 0, eras[0], new ScenarioValue(900m, definition.PriceUnitId), 0, definition.Version)
            { RulesVersion = 9, BattlesPerEra = 3, MaxEnemies = 5 };
            var normalCat = new SeededEncounterCatalogue(definition, CatalogueOptions.Fixture);
            var normalOffers = normalCat.GenerateOffers(normalReq);
            TestAssert.Equal(3, normalOffers.Count);
            foreach (var offer in normalOffers)
            {
                var count = offer.Enemies.Sum(e => e.Count);
                TestAssert.True(count is >= 1 and <= 5, $"seed {seed} {offer.Risk}: enemy count {count} must be <= 5");
            }
            // Persisted restore must validate with pinned MaxEnemies=5.
            var restored = new SeededEncounterCatalogue(definition, CatalogueOptions.Fixture).RestoreOffers(normalReq, normalOffers);
            TestAssert.True(restored.IsSuccess, "capped normal offers restore cleanly: " + string.Join("; ", restored.Diagnostics));

            var bossReq = new OfferRequest($"cap-b-{seed}", seed, 3, 0, eras[0], new ScenarioValue(900m, definition.PriceUnitId), 0, definition.Version)
            { RulesVersion = 9, BattlesPerEra = 3, MaxEnemies = 5 };
            var bossOffers = new SeededEncounterCatalogue(definition, CatalogueOptions.Fixture).GenerateOffers(bossReq);
            TestAssert.Equal(1, bossOffers.Count);
            var bossCount = bossOffers[0].Enemies.Sum(e => e.Count);
            TestAssert.True(bossCount is >= 1 and <= 5, $"seed {seed} boss: enemy count {bossCount} must be <= 5");
        }

        // OfferEconomy.MaxEnemies round-trips through RunStore checkpoints.
        var director = new RunDirector();
        var runConfig = new RunConfiguration(Guid.NewGuid().ToString("N"), 909L, new ScenarioValue(900m, definition.PriceUnitId), eras, definition.Version)
        { AdventureRules = true, AdventureVersion = 9, BattlesPerEra = 3 };
        TestAssert.True(director.NewRun(runConfig).IsAccepted, "capped run starts");
        var bpBytes = new byte[] { 9, 8, 7, 6 };
        var bpHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bpBytes)).ToLowerInvariant();
        TestAssert.True(director.ConfirmDesign(new DesignQuote(
            new BlueprintReference("player.cap", bpHash, eras[0], Array.Empty<ModRequirement>()),
            new ScenarioValue(150m, definition.PriceUnitId), true, true, null)).IsAccepted, "design confirmed");
        var offerReq = director.CreateOfferRequest() with { MaxEnemies = 6 };
        var cappedOffers = new SeededEncounterCatalogue(definition, CatalogueOptions.Fixture).GenerateOffers(offerReq);
        var economy = new OfferEconomy(offerReq.AvailableBudget, offerReq.EnemyBudgetMultiplier)
        { EraProgression = offerReq.EraProgressionEnabled, BaseDifficulty = 1m, MaxEnemies = 6 };
        TestAssert.True(director.SetOffers(cappedOffers, economy).IsAccepted, "capped offers pinned");
        var temp = Path.Combine(Path.GetTempPath(), "exp-cap-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new RunStore(temp);
            var saved = store.SaveCheckpoint(director.Snapshot!, new[] { new BlueprintSnapshot(bpHash, bpBytes) });
            TestAssert.True(saved.IsCommitted, "capped checkpoint saved");
            var loaded = store.LoadActiveRun(ModAvailability.None);
            TestAssert.True(loaded.CanResume && loaded.Snapshot?.OfferEconomy?.MaxEnemies == 6, "OfferEconomy.MaxEnemies preserved");
            _ = RunDirector.Restore(loaded.Snapshot!);
        }
        finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
    }

    public static void DirectedPlanPolicyRespectsPerformanceTeamCaps()
    {
        var definition = CreateV9Catalogue();
        var era = definition.Eras[0];
        var req = new OfferRequest("dir-cap", 123L, 1, 0, era.Era, new ScenarioValue(900m, definition.PriceUnitId), 0, definition.Version)
        { RulesVersion = 8, MaxEnemies = 5, MaxFriendlies = 4 };
        var card = new SprocketExpedition.Core.Directing.DirectedCard
        {
            Title = "Performance cap test",
            MapId = era.Maps[0].MapId,
            Risk = EncounterRisk.Standard,
            SupplyReward = 2,
            Enemies = new[]
            {
                new SprocketExpedition.Core.Directing.DirectedUnit { BlueprintId = era.Enemies[0].Blueprint.LocalId, Count = 6 },
                new SprocketExpedition.Core.Directing.DirectedUnit { BlueprintId = era.Enemies[1].Blueprint.LocalId, Count = 4 }
            },
            Allies = new[]
            {
                new SprocketExpedition.Core.Directing.DirectedUnit { BlueprintId = SprocketExpedition.Core.Directing.DirectedFleetPolicy.PlayerBlueprintId, Count = 6 }
            }
        };
        var plans = SprocketExpedition.Core.Directing.DirectedPlanPolicy.Create(
            new SprocketExpedition.Core.Directing.DirectedRound { Cards = new[] { card } },
            req, definition, new SprocketExpedition.Core.Directing.DirectorOptions { MaxTanksPerBattle = 20 });
        TestAssert.Equal(1, plans.Count);
        var built = plans[0].Extras!.Directed!.Card;
        TestAssert.Equal(5, built.Enemies.Sum(e => e.Count));
        TestAssert.Equal(3, built.Allies.Sum(a => a.Count)); // 1 player + 3 allies = 4 friendlies
        TestAssert.True(SprocketExpedition.Core.Directing.DirectedPlanPolicy.Validate(req, plans, definition).IsValid, "directed capped plan validates");
    }
}
