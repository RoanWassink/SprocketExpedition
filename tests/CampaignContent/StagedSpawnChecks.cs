using System.Numerics;
using SprocketExpedition.Game;

internal static class StagedSpawnChecks
{
    internal static void Run()
    {
        var assertions = 0;
        void Check(bool ok, string reason) { assertions++; if (!ok) throw new Exception(reason); }
        var anchors = new[] { new SpawnArcAnchor(Vector2.Zero, Vector2.UnitY) };
        var range = new CampaignSpawnRange(350f, 500f);
        Vector2[] Native(int count) => Enumerable.Range(0, count).Select(i => new Vector2(1000f + i * 40f, 1000f)).ToArray();
        StagedSpawnPlan Plan(string identity, string[] roles, Func<int, Vector2, bool> ground,
            Func<int, Vector2, bool>? covered = null, string pattern = "Wedge") =>
            CampaignSpecialSpawnPlanner.PlanStaged(anchors, Native(roles.Length), roles, Vector2.UnitY,
                identity, pattern, range, ground, covered ?? ((_, _) => true));
        var roles = new[] { "Center", "Center", "Center", "Flank", "Flank", "Support", "Support" };
        var hidden = Plan("hidden", roles, (_, _) => true);
        Check(hidden.Stage == 1 && hidden.PlacedCount == roles.Length, "stage 1 stops at complete covered layout");
        var exposed = Plan("exposed", roles, (_, _) => true, (_, _) => false, "Ambush");
        Check(exposed.Stage == 2 && exposed.PlacedCount == roles.Length, "exposed ground uses stage 2, never all native");
        Check(exposed.Positions.SequenceEqual(Plan("exposed", roles, (_, _) => true, (_, _) => false, "Ambush").Positions),
            "retry identity reproduces the same complete formation");
        var wide = Plan("wide", new[] { "Center", "Center", "Center" }, (_, p) => p.Length() > 600f, (_, _) => false, "Line");
        Check(wide.Stage == 3 && wide.PlacedCount == 3, "stage 3 recovers ground outside the original distance band");

        // No single complete formation can combine these ranges. The four
        // independently grounded groups can, including real left/right flanks.
        var groupRoles = new[] { "Center", "Flank", "Flank", "Support" };
        bool Islands(int i, Vector2 p) => i switch
        {
            0 => p.Length() is >= 450f and <= 475f,
            1 or 2 => p.Length() is >= 390f and <= 440f,
            _ => p.Length() is >= 620f and <= 660f
        };
        var grouped = Plan("islands", groupRoles, Islands, (_, _) => false);
        Check(grouped.Stage == 4 && grouped.PlacedCount == 4, "stage 4 places each group on its own safe island");
        Check(Enumerable.Range(0, 4).All(i => Islands(i, grouped.Positions[i])), "stage 4 preserves the exact accepted group points");
        var partial = Plan("one-blocked-slot", groupRoles, (i, _) => i != 1, (_, _) => false);
        Check(partial.Stage == 5 && partial.PlacedCount == 3 && !partial.Placed[1], "stage 5 retains three placed groups when one tank has no ground");
        Check(partial.Positions[1] == Native(4)[1], "only the unresolved tank retains its original native point");
        var blocked = Plan("no-ground", roles, (_, _) => false);
        Check(blocked.Stage == 5 && blocked.PlacedCount == 0 && blocked.Positions.SequenceEqual(Native(7)), "no unsafe relocation when there is no ground");
        Check(blocked.GroundChecks <= 3 * 768 + 2304, "stage budgets leave the native adapter below 48000 footprint probes");
        var nearGround = CampaignSpecialSpawnPlanner.PlanStaged(anchors, Native(3),
            new[] { "Center", "Flank", "Flank" }, Vector2.UnitY, "late-era-near-ground", "Wedge",
            new CampaignSpawnRange(1200, 1500), (_, p) => p.Length() is >= 320f and <= 450f, (_, _) => false);
        Check(nearGround.Stage == 4 && nearGround.PlacedCount == 3, "late-era groups recover nearby safe ground outside even the widened era band");
        Safety(nearGround, anchors, Check);

        // A successful partial placement may not occupy an unresolved tank's
        // native marker, even though that marker is absent from proposed points.
        var reserveNative = new[] { new Vector2(1000, 1000), new Vector2(0, 400) };
        var reserved = CampaignSpecialSpawnPlanner.PlanStaged(anchors, reserveNative, new[] { "Center", "Support" },
            Vector2.UnitY, "native-reservation", "Column", range,
            (i, p) => i == 0 && Vector2.Distance(p, reserveNative[1]) < 10f, (_, _) => false);
        Check(reserved.Stage == 5 && reserved.PlacedCount == 0, "native fallback markers reserve hull spacing");

        // Flanker ordinal alternates even when native slot indices have the
        // same parity; unknown role strings stay neutral.
        var ordinalGroups = CampaignSpecialSpawnPlanner.PlacementGroups(new[] { "Flank", "Center", "Flank", "Support", "Flank", "?", "Flank" }, "Wedge");
        Check(new[] { 0, 2, 4, 6 }.Select(i => ordinalGroups[i]).SequenceEqual(new[] { 1, 2, 1, 2 }), "flanker ordinal fills both sides");
        for (var count = 2; count <= 12; count++)
        {
            var groups = CampaignSpecialSpawnPlanner.PlacementGroups(Enumerable.Repeat("Flank", count).ToArray(), "Line");
            Check(groups.Count(g => g == 1) == (count + 1) / 2 && groups.Count(g => g == 2) == count / 2, "balanced flank counts " + count);
        }
        foreach (var distance in new[] { 300f, 400f, 1200f })
        foreach (var bearing in new[] { 60f, 75f, 90f })
        foreach (var ratio in new[] { .6f, .8f, 1f })
        foreach (var side in new[] { -1, 1 })
        {
            var anchor = CampaignGroupDoctrine.FlankAnchor(distance, side, bearing, ratio);
            var angle = MathF.Atan2(MathF.Abs(anchor.X), anchor.Y) * 180f / MathF.PI;
            Check(MathF.Abs(angle - bearing) < .001f && Math.Sign(anchor.X) == side, "flank bearing and side");
            Check(MathF.Abs(anchor.Length() / distance - ratio) < .0001f, "flank anchor distance ratio");
        }

        var histogram = new Dictionary<string, int>(StringComparer.Ordinal);
        var allPatterns = new[] { "Wedge", "Line", "EchelonLeft", "EchelonRight", "Column", "Scattered", "Pincer" };
        for (var seed = 0; seed < 200; seed++)
        {
            var identity = "seed-" + seed;
            var pattern = CampaignSpecialSpawnPlanner.SelectPattern((long)seed, 1, null);
            histogram[pattern] = histogram.GetValueOrDefault(pattern) + 1;
            Check(pattern == CampaignSpecialSpawnPlanner.SelectPattern((long)seed, 1, null), "stable choice at seed " + seed);
            Check(Enumerable.Range(1, 16).Select(round => CampaignSpecialSpawnPlanner.SelectPattern((long)seed, round, null)).Distinct().Count() >= 4,
                "rounds vary formations at seed " + seed);
            foreach (var candidate in allPatterns.Concat(new[] { "Swarm", "Split", "Ambush", "Defensive" }))
            {
                var layout = Plan(identity, roles, (_, _) => true, pattern: candidate);
                Check(layout.Stage == 1 && layout.PlacedCount == roles.Length, "complete dry-ground pattern " + candidate + " seed " + seed);
                Safety(layout, anchors, Check);
            }
        }
        Check(histogram.Count == 7 && histogram.Values.All(n => n is >= 10 and <= 50), "all seven formations are distributed over 200 seeds");
        foreach (var entry in histogram.OrderBy(e => e.Key)) Console.WriteLine($"FORMATION {entry.Key} {entry.Value}/200");
        foreach (var special in new[] { "Swarm", "Line", "Split", "Ambush", "Defensive" })
            Check(CampaignSpecialSpawnPlanner.SelectPattern("seed", 99, special) == special, "special pattern precedence: " + special);

        // Actual centre centroid establishes the axis/range for flankers, across
        // rotated scenes and offset friendly anchors, with every hull >=300 m.
        foreach (var yaw in new[] { 0f, .7f, 2.4f })
        foreach (var count in new[] { 2, 6, 12 })
        {
            var axis = new Vector2(MathF.Sin(yaw), MathF.Cos(yaw));
            var rotated = new[] { new SpawnArcAnchor(new Vector2(100, -200), axis), new SpawnArcAnchor(new Vector2(120, -180), -axis) };
            var manyRoles = Enumerable.Range(0, count).Select(i => i < 2 ? "Center" : "Flank").ToArray();
            var layout = CampaignSpecialSpawnPlanner.PlanStaged(rotated, Native(count), manyRoles, axis,
                "rotated-" + yaw + "-" + count, "Wedge", new CampaignSpawnRange(350, 800), (_, _) => true, (_, _) => true);
            Check(layout.Stage == 1 && layout.PlacedCount == count, "rotated repeated flanker formation");
            Safety(layout, rotated, Check);
        }
        Safety(grouped, anchors, Check);
        Safety(partial, anchors, Check);
        var order = CampaignAmbusherPlacement.OrderWithinGroups(new[] { 1f, 99f, 200f, 10f, 300f },
            new[] { true, false, false, true, false }, new[] { 0, 0, 1, 1, 0 }, new[] { true, true, true, true, false });
        Check(order.SequenceEqual(new[] { 1, 0, 3, 2, 4 }), "height preference stays inside role/side and leaves native slots fixed");
        var water = new[] { new SpawnWaterVolume(new Vector3(-100, -10, -100), new Vector3(100, 5, 100)) };
        Check(!CampaignSpawnWater.Dry(new Vector3(0, 4, 0), water), "terrain beneath collider-free water is rejected");
        Check(!CampaignSpawnWater.Dry(new Vector3(0, 5.4f, 0), water), "water clearance margin rejects shoreline edge");
        Check(CampaignSpawnWater.Dry(new Vector3(0, 6, 0), water) && CampaignSpawnWater.Dry(new Vector3(110, 0, 0), water), "dry ground above/beside water remains usable");
        Check(!CampaignSpawnWater.Dry(new Vector3(float.NaN, 0, 0), water), "nonfinite water probe fails closed");

        // Full-map varied friendly deployment sectors & longer corridors.
        var bigSquare = new CampaignAreaFootprint(Vector2.Zero, new Vector2(2200f, 2200f));
        var quadrants = new HashSet<int>();
        for (var s = 0; s < 64; s++)
        {
            Check(CampaignMapSpawnPlanner.TryPlanFriendlySector(bigSquare, 4, $"sector-{s}", 1700f, (_, _) => true, out var sec) && sec != null,
                "friendly sector succeeds on open 2200x2200 map");
            Check(sec!.LocalPositions.Length == 4, "all 4 friendly markers placed");
            Check(sec.CorridorLength >= 1500f, "perimeter sector unlocks >=1500m forward corridor");
            var c = sec.LocalPositions.Aggregate(Vector2.Zero, (a, b) => a + b) / sec.LocalPositions.Length;
            quadrants.Add((c.X >= 0 ? 1 : 0) + (c.Y >= 0 ? 2 : 0));
            for (var i = 0; i < sec.LocalPositions.Length; i++)
            {
                Check(bigSquare.Contains(sec.LocalPositions[i], 39.9f), "friendly marker stays inside map margin");
                for (var j = 0; j < i; j++)
                    Check(Vector2.Distance(sec.LocalPositions[i], sec.LocalPositions[j]) >= 22f, "friendly markers retain spacing");
            }
        }
        Check(quadrants.Count == 4, "64 seeds spread friendly spawns across all 4 quadrants of the map");
        var rectMap = new CampaignAreaFootprint(Vector2.Zero, new Vector2(2200f, 900f));
        Check(CampaignMapSpawnPlanner.TryPlanFriendlySector(rectMap, 4, "rect-corridor", 1800f, (_, _) => true, out var rectSec) && rectSec != null,
            "rectangular map picks long-corridor sector");
        Check(rectSec!.CorridorLength >= 1500f, "rectangular map unlocks long axis instead of narrow width");
        var coldCorridor = CampaignSpawnRange.ForCorridor(5, rectSec.CorridorLength);
        Check(coldCorridor.Valid && coldCorridor.Maximum >= 1450f, "Coldwar corridor range uses full map length");

        Console.WriteLine($"PASS staged spawn: {assertions} assertions; stages 1-5, independent groups, native reservations, flank anchors, 200 seeds, spacing, water, grouped ambushers and 360-deg map sectors");
    }

    private static void Safety(StagedSpawnPlan plan, IReadOnlyList<SpawnArcAnchor> anchors, Action<bool, string> check)
    {
        var origin = anchors[0].Position;
        var centers = Enumerable.Range(0, plan.Positions.Length).Where(i => plan.Placed[i] && plan.Groups[i] == 0).ToArray();
        var centerDistance = centers.Length == 0 ? 0f
            : (centers.Aggregate(Vector2.Zero, (sum, i) => sum + plan.Positions[i]) / centers.Length - origin).Length();
        for (var i = 0; i < plan.Positions.Length; i++)
        {
            for (var j = 0; j < i; j++)
                check(Vector2.Distance(plan.Positions[i], plan.Positions[j]) >= CampaignGroupDoctrine.MinimumSpacing - .001f, "all final tank positions retain spacing");
            if (!plan.Placed[i]) continue;
            foreach (var anchor in anchors)
                check(Vector2.Distance(plan.Positions[i], anchor.Position) >= 299.99f, "every relocated tank is at least 300 m from every friendly");
            if (plan.Groups[i] is not (1 or 2)) continue;
            var delta = plan.Positions[i] - origin;
            var lateral = Vector2.Dot(delta, new Vector2(plan.Axis.Y, -plan.Axis.X));
            var bearing = MathF.Atan2(MathF.Abs(lateral), Vector2.Dot(delta, plan.Axis)) * 180f / MathF.PI;
            check(bearing >= 59.99f && bearing <= 90.01f, "actual flank bearing is 60-90 degrees");
            check((plan.Groups[i] == 1) == (lateral < 0), "actual flank is on its assigned side");
            if (centerDistance > 0)
                check(delta.Length() / centerDistance is >= .5999f and <= 1.0001f, "actual flank range is .6-1.0 of the centre anchor");
        }
    }
}
