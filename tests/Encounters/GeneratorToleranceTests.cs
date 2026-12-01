using SprocketExpedition.Core;
using SprocketExpedition.Core.Encounters;

namespace EncountersTests;

public static class GeneratorToleranceTests
{
    private static EnemyDesignEntry Design(EnemyRole role) => new(
        new BlueprintReference("one-real-design", new string('a', 64), new EraReference("test"),
            Array.Empty<ModRequirement>()), role, 100m, new ScenarioValue(100m, "test"),
        ContentQualification.Fixture);

    public static void V043EqualityIsExplicitAndRetainsTheRealRoster()
    {
        foreach (var role in new[] { EnemyRole.Line, EnemyRole.Recon })
        {
            var pool = new[] { Design(role) };
            var original = new[] { new EnemyUnit("one-real-design", 2) };
            TestAssert.Throws<ThematicAvailabilityException>(() => ThematicFormationPlannerV5.Create(
                pool, original, 200m, 200m, 42, 1, 0, 0, 1, 7));
            var equal = ThematicFormationPlannerV5.Create(pool, original, 200m, 200m,
                42, 1, 0, 0, 1, 7, allowEqualCost: true);
            TestAssert.Equal(2, equal.Enemies.Sum(e => e.Count));
            TestAssert.Equal("one-real-design", equal.Enemies.Single().BlueprintId);
            if (role == EnemyRole.Recon) TestAssert.Equal("Flank", equal.Enemies.Single().DeploymentRole);
        }
    }

    public static void V043EqualityStillRejectsDecreasingCost()
    {
        TestAssert.Throws<ThematicAvailabilityException>(() => ThematicFormationPlannerV5.Create(
            new[] { Design(EnemyRole.Recon) }, new[] { new EnemyUnit("one-real-design", 2) },
            200m, 300m, 42, 1, 0, 0, 1, 7, allowEqualCost: true));
    }

    public static void V043EqualityKeepsAffordabilityAndInvalidContentGuards()
    {
        var pool = new[] { Design(EnemyRole.Recon) };
        TestAssert.Throws<ThematicAvailabilityException>(() => ThematicFormationPlannerV5.Create(
            pool, new[] { new EnemyUnit("one-real-design", 2) },
            150m, 100m, 42, 1, 0, 0, 1, 7, allowEqualCost: true));
        var malformed = TestAssert.Throws<InvalidOperationException>(() => ThematicFormationPlannerV5.Create(
            pool, new[] { new EnemyUnit("missing", 2) },
            200m, 200m, 42, 1, 0, 0, 1, 7, allowEqualCost: true));
        TestAssert.False(malformed is ThematicAvailabilityException,
            "malformed content must not be treated as progression/affordability exhaustion");
    }
}
