using SprocketExpedition.Core;
using SprocketExpedition.Core.Encounters;
using SprocketExpedition.Core.Run;

namespace EncountersTests;

public static class VanillaStockPoolTests
{
    // Mirrors Sprocket 0.2.56.3 vanilla StreamingAssets/Blueprints/Vehicles (excluding stationary AT guns/targets).
    // Tests both the full 2-tank WWI pool and a degraded 1-tank WWI pool so a fresh vanilla install is verified.
    public static void VanillaStockPoolGeneratesAllErasAndRoundsWithoutFailure()
    {
        foreach (var singleWwi in new[] { false, true })
        {
            var definition = VanillaDefinition(singleWwi);
            var catalogue = new SeededEncounterCatalogue(definition,
                new CatalogueOptions(ContentQualification.Candidate, false, CostBasedDifficulty: true));
            var initialBudget = singleWwi ? 18502m : 21391m;
            var totalRequests = 0;

            for (var seed = 1; seed <= 20; seed++)
            for (var era = 0; era < definition.Eras.Count; era++)
            {
                var budget = RunDirector.FiniteEraBudget(initialBudget, era);
                for (var step = 1; step <= 4; step++)
                {
                    var request = new OfferRequest(
                        "vanilla-run", seed * 10007L + era * 31 + step, era * 4 + step, era,
                        definition.Eras[era].Era, new ScenarioValue(budget, definition.PriceUnitId),
                        0, definition.Version)
                    {
                        RulesVersion = 7,
                        EraProgressionEnabled = true
                    };
                    var result = catalogue.TryGenerateOffers(request);
                    TestAssert.True(result.IsSuccess,
                        $"singleWwi={singleWwi} seed={seed} era={definition.Eras[era].Era.NativeId} step={step}: "
                        + string.Join("; ", result.Diagnostics));
                    TestAssert.True(result.Offers.Count == (step == 4 ? 1 : 3),
                        $"unexpected offer count {result.Offers.Count} at step {step}");
                    foreach (var offer in result.Offers)
                    {
                        var count = offer.Enemies.Sum(e => e.Count);
                        TestAssert.True(count >= 1 && count <= BattleTeamLimits.Enemies,
                            $"invalid enemy count {count}");
                    }
                    totalRequests++;
                }
            }
            TestAssert.Equal(400, totalRequests);
        }
    }

    private static CatalogueDefinition VanillaDefinition(bool singleWwi)
    {
        var specs = new (string Era, (string Name, decimal Price, EnemyRole Role)[] Tanks)[]
        {
            ("WWI", singleWwi
                ? new[] { ("NTL Light", 9251m, EnemyRole.Recon) }
                : new[] { ("NTL Light", 9251m, EnemyRole.Recon), ("B4 Bratten", 12140m, EnemyRole.Line) }),
            ("Interwar", new[]
            {
                ("DunesLight", 9530m, EnemyRole.Recon),
                ("Renault RZ-32", 10018m, EnemyRole.Recon),
                ("AmbushLight", 12389m, EnemyRole.Recon),
                ("DunesMedium", 13213m, EnemyRole.Line),
                ("DunesHeavy", 38624m, EnemyRole.Heavy)
            }),
            ("Earlywar", new[]
            {
                ("A24 Pamafor", 14375m, EnemyRole.Line),
                ("M24 Heliot", 15304m, EnemyRole.Line),
                ("RailwayMedium", 16851m, EnemyRole.Line),
                ("RailwayHeavy", 23507m, EnemyRole.Heavy)
            }),
            ("Midwar", new[]
            {
                ("FieldsLight", 12875m, EnemyRole.Recon),
                ("FieldsLightAT", 13549m, EnemyRole.AntiTank),
                ("Panther", 32334m, EnemyRole.Line),
                ("FieldsHeavy", 35928m, EnemyRole.Heavy)
            }),
            ("Latewar", new[]
            {
                ("DefenceMedium", 17438m, EnemyRole.Line),
                ("Puma II", 22440m, EnemyRole.Recon),
                ("AMX 158 C", 30481m, EnemyRole.Line),
                ("DefenceHeavy", 32618m, EnemyRole.Heavy),
                ("King Tiger", 59205m, EnemyRole.Heavy)
            })
        };

        var idSeed = 5000;
        var eras = specs.Select((spec, eIdx) =>
        {
            var era = new EraReference(spec.Era);
            var maps = new[] { "Defence", "Fields", "Dunes" }.Select((map, mIdx) =>
                new MapEntry(era, map, TestCatalogueFactory.Hash(6000 + eIdx * 10 + mIdx),
                    new[] { "native.default" }, Array.Empty<ModRequirement>(), ContentQualification.Candidate)).ToArray();
            var enemies = spec.Tanks.Select(t => new EnemyDesignEntry(
                new BlueprintReference("native." + t.Name.Replace(" ", "").ToLowerInvariant(),
                    TestCatalogueFactory.Hash(idSeed++), era, Array.Empty<ModRequirement>()),
                t.Role, t.Price, new ScenarioValue(t.Price, "native.design.cost.v1"),
                ContentQualification.Candidate)).ToArray();
            return new CatalogueEraContent(era, maps, enemies);
        }).ToArray();

        return new CatalogueDefinition("native.cost.1.vanillastocktest", "Vanilla stock pool test",
            false, "native.design.cost.v1", eras);
    }
}
