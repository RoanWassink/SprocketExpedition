using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace SprocketExpedition.Game;

internal sealed record StagedSpawnPlan(Vector2[] Positions, bool[] Placed, int[] Groups,
    int Stage, Vector2 Axis, int GroundChecks)
{
    internal int PlacedCount => Placed.Count(value => value);
}

// Pure Game-side placement only: no changes to pinned plans, saves or Core.
internal static partial class CampaignSpecialSpawnPlanner
{
    private static readonly string[] OrdinaryPatterns =
        { "Wedge", "Line", "EchelonLeft", "EchelonRight", "Column", "Scattered", "Pincer" };
    internal const float PlayerExclusion = 300f;
    private const int WholeStageChecks = 768;
    private const int GroupStageChecks = 2304;

    internal static string SelectPattern(long seed, int round, string? special) =>
        SelectPattern(seed.ToString(CultureInfo.InvariantCulture), round, special);

    // A string identity also supports the adapter's diagnostic path without a
    // current run. Attempt/generation is deliberately excluded from the choice.
    internal static string SelectPattern(string seedIdentity, int round, string? special) =>
        special is "Swarm" or "Line" or "Split" or "Ambush" or "Defensive" ? special
        : OrdinaryPatterns[Hash(seedIdentity + "|formation.v1|" + round) % (uint)OrdinaryPatterns.Length];

    // Group IDs are stable in native dictionary order: centre, left, right,
    // support. Alternation uses flanker ordinal, never absolute hull-slot parity.
    internal static int[] PlacementGroups(IReadOnlyList<string> roles, string pattern)
    {
        var groups = new int[roles.Count];
        var flank = 0;
        for (var i = 0; i < roles.Count; i++)
            groups[i] = CampaignGroupDoctrine.Normalize(roles[i]) switch
            {
                CampaignGroupDoctrine.Flank => 1 + flank++ % 2,
                CampaignGroupDoctrine.Support => 3,
                _ => 0
            };
        if (pattern == "Pincer" || (flank == 0 && pattern is "Ambush" or "Split"))
        {
            var centers = Enumerable.Range(0, roles.Count).Where(i => groups[i] == 0).ToArray();
            var sideCount = pattern == "Ambush" ? centers.Length / 2
                : pattern == "Pincer" ? Math.Max(0, centers.Length - 1) : centers.Length;
            for (var i = 0; i < sideCount; i++) groups[centers[i]] = 1 + flank++ % 2;
        }
        return groups;
    }

    internal static StagedSpawnPlan PlanStaged(IReadOnlyList<SpawnArcAnchor> anchors,
        IReadOnlyList<Vector2> native, IReadOnlyList<string> roles, Vector2 axis,
        string identity, string pattern, CampaignSpawnRange range,
        Func<int, Vector2, bool> ground, Func<int, Vector2, bool> covered)
    {
        if (anchors.Count == 0 || native.Count is < 1 or > Core.BattleTeamLimits.Enemies || native.Count != roles.Count
            || !range.Valid || !Finite(axis) || axis.LengthSquared() < .01f
            || anchors.Any(a => !Finite(a.Position)) || native.Any(p => !Finite(p)))
            throw new ArgumentException("Invalid staged spawn inputs.");
        axis = Vector2.Normalize(axis);
        var origin = anchors[0].Position;
        var groups = PlacementGroups(roles, pattern);
        var placed = new bool[native.Count];
        var positions = native.ToArray();
        var checks = 0;
        var wide = new CampaignSpawnRange(Math.Max(PlayerExclusion, range.Minimum * .6f),
            Math.Min(5000f, Math.Max(PlayerExclusion + 100f, range.Maximum * 1.4f)));
        var normal = new CampaignSpawnRange(Math.Max(PlayerExclusion, range.Minimum),
            Math.Max(PlayerExclusion + 1f, range.Maximum));
        // Each stage has a separate budget. A failed cover search cannot spend
        // the ground probes reserved for open terrain and independent groups.
        for (var stage = 1; stage <= 3; stage++)
        {
            var random = new SpawnRandom(identity + "|" + pattern + "|stage=" + stage);
            var start = checks;
            for (var attempt = 0; attempt < 192 && checks - start < WholeStageChecks; attempt++)
            {
                // Wider lateral bearing variety (+/-31 deg in Stage 1-2, +/-60 deg in Stage 3)
                // so center enemies vary across hills and approaches instead of one narrow rail.
                var yaw = (random.Next() - .5f) * (stage == 3 ? 2.1f : 1.1f);
                var forward = Rotate(axis, yaw);
                var band = stage == 3 ? wide : normal;
                // Bias early Stage 1-2 attempts toward the middle-to-upper end of the era range
                // for longer engagement distances, then open to the full band if terrain is tight.
                var t = stage <= 2 && attempt < 48 ? .30f + .70f * random.Next() : random.Next();
                var radius = band.Minimum + (band.Maximum - band.Minimum) * t;
                var points = Formation(origin, forward, radius, groups, pattern, random);
                if (!SafeSet(points, anchors) || points.Where((point, i) => anchors.Any(a =>
                    Vector2.Distance(point, a.Position) > band.Maximum
                    || Vector2.Distance(point, a.Position) < (groups[i] is 1 or 2
                        ? Math.Max(PlayerExclusion, band.Minimum * .6f) : band.Minimum))).Any()) continue;
                var valid = true;
                for (var i = 0; i < points.Length; i++)
                {
                    if (checks - start >= WholeStageChecks) { valid = false; break; }
                    checks++;
                    if (!ground(i, points[i]) || (stage == 1 && !covered(i, points[i])))
                    { valid = false; break; }
                }
                if (valid)
                    return new StagedSpawnPlan(points, Enumerable.Repeat(true, points.Length).ToArray(),
                        groups, stage, forward, checks);
            }
        }

        var groupStart = checks;
        var groupRandom = new SpawnRandom(identity + "|" + pattern + "|groups");
        // Independent anchors may use any safe radius down to the hard player
        // exclusion. Late-era distance bands must not hide nearby usable ground.
        var groupMinimum = PlayerExclusion;
        var centerRadius = (groupMinimum + wide.Maximum) * .5f;
        // Retain every successful group. Still-native slots reserve their own
        // marker, so partial relocation cannot collide with a stage-5 hull.
        foreach (var group in new[] { 0, 1, 2, 3 })
        {
            var members = Enumerable.Range(0, native.Count).Where(i => groups[i] == group).ToArray();
            if (members.Length == 0) continue;
            for (var attempt = 0; attempt < 96 && checks - groupStart < GroupStageChecks; attempt++)
            {
                var radius = group is 1 or 2 ? centerRadius
                    : groupMinimum + (wide.Maximum - groupMinimum) * groupRandom.Next();
                var points = Formation(origin, axis, radius, groups, pattern, groupRandom);
                if (members.Any(i => !SafePoint(points[i], anchors)
                    || Enumerable.Range(0, native.Count).Any(j => !members.Contains(j)
                        && TooClose(points[i], positions[j])))
                    || members.Any(i => members.Any(j => j < i && TooClose(points[i], points[j])))) continue;
                var valid = true;
                foreach (var i in members)
                {
                    if (checks - groupStart >= GroupStageChecks) { valid = false; break; }
                    checks++;
                    if (!ground(i, points[i])) { valid = false; break; }
                }
                if (!valid) continue;
                foreach (var i in members) { positions[i] = points[i]; placed[i] = true; }
                if (group == 0) centerRadius = radius;
                break;
            }
            // A perforated group footprint may still have room for individual
            // hulls around this group's own anchor. Keep prior groups and reserve
            // every still-native marker during these local recoveries as well.
            foreach (var i in members)
            {
                if (placed[i]) continue;
                for (var attempt = 0; attempt < 96 && checks - groupStart < GroupStageChecks; attempt++)
                {
                    var radius = groups[i] is 1 or 2 ? centerRadius
                        : groupMinimum + (wide.Maximum - groupMinimum) * groupRandom.Next();
                    var point = Formation(origin, axis, radius, groups, pattern, groupRandom)[i];
                    if (!SafePoint(point, anchors) || Enumerable.Range(0, native.Count)
                        .Any(j => j != i && TooClose(point, positions[j]))) continue;
                    checks++;
                    if (!ground(i, point)) continue;
                    positions[i] = point;
                    placed[i] = true;
                    break;
                }
            }
            if (group == 0 && members.Any(i => placed[i]))
            {
                var centers = members.Where(i => placed[i]).ToArray();
                var delta = centers.Aggregate(Vector2.Zero, (sum, i) => sum + positions[i]) / centers.Length - origin;
                centerRadius = delta.Length();
                axis = Vector2.Normalize(delta);
            }
        }
        return new StagedSpawnPlan(positions, placed, groups, placed.All(p => p) ? 4 : 5, axis, checks);
    }

    private static Vector2[] Formation(Vector2 origin, Vector2 axis, float radius,
        IReadOnlyList<int> groups, string pattern, SpawnRandom random)
    {
        var right = new Vector2(axis.Y, -axis.X);
        var points = new Vector2[groups.Count];
        var counts = Enumerable.Range(0, 4).Select(g => groups.Count(x => x == g)).ToArray();
        var ordinals = new int[4];
        var reach = Math.Clamp(.8f + random.Next() * .2f, .6f, 1f);
        var bearing = 60f + random.Next() * 30f;
        for (var i = 0; i < points.Length; i++)
        {
            var group = groups[i];
            var ordinal = ordinals[group]++;
            var count = counts[group];
            Vector2 local;
            if (group is 1 or 2)
            {
                var angle = count == 1 ? bearing : 60f + 30f * ordinal / (count - 1);
                local = CampaignGroupDoctrine.FlankAnchor(radius, group == 1 ? -1 : 1,
                    angle, Math.Max(reach, PlayerExclusion / radius));
            }
            else if (group == 3)
                local = new Vector2((ordinal - (count - 1) * .5f) * 36f,
                    radius + Math.Max(40f, radius * .1f));
            else
            {
                var x = (ordinal - (count - 1) * .5f);
                var pair = (ordinal + 1) / 2;
                var side = ordinal % 2 == 0 ? 1f : -1f;
                var columns = pattern == "Swarm" ? 4 : 3;
                var spacing = pattern == "Swarm" ? CampaignGroupDoctrine.MinimumSpacing : 26f;
                local = pattern switch
                {
                    "Wedge" => new Vector2(ordinal == 0 ? 0f : side * pair * 32f, radius - pair * 32f),
                    "EchelonLeft" => new Vector2(-x * 30f, radius + x * 26f),
                    "EchelonRight" => new Vector2(x * 30f, radius + x * 26f),
                    "Column" => new Vector2(0f, radius + x * 36f),
                    "Scattered" => new Vector2((ordinal % 4 - 1.5f) * 48f + (random.Next() - .5f) * 16f,
                        radius + (ordinal / 4 - 1f) * 48f + (random.Next() - .5f) * 16f),
                    "Swarm" or "Defensive" => new Vector2((ordinal % columns - (Math.Min(columns, count) - 1) * .5f) * spacing,
                        radius + (ordinal / columns - ((count + columns - 1) / columns - 1) * .5f) * spacing),
                    "Line" => new Vector2(x * 60f, radius),
                    _ => new Vector2(x * 36f, radius)
                };
            }
            points[i] = origin + right * local.X + axis * local.Y;
        }
        // Centre the pattern itself around the selected centre anchor. Its
        // shape must not quietly alter the flank distance ratio or axis.
        var centers = Enumerable.Range(0, points.Length).Where(i => groups[i] == 0).ToArray();
        if (centers.Length > 0)
        {
            var centroid = centers.Aggregate(Vector2.Zero, (sum, i) => sum + points[i]) / centers.Length;
            var correction = origin + axis * radius - centroid;
            foreach (var i in centers) points[i] += correction;
            // Echelons and columns have hulls deeper than their centre anchor.
            // Support must clear that last row, not merely the anchor itself.
            var supportDepth = Math.Max(radius + Math.Max(40f, radius * .1f),
                centers.Max(i => Vector2.Dot(points[i] - origin, axis)) + 36f);
            for (var i = 0; i < points.Length; i++)
                if (groups[i] == 3)
                    points[i] += axis * (supportDepth - Vector2.Dot(points[i] - origin, axis));
        }
        return points;
    }

    internal static (int Left, int Right, float BearingLeft, float BearingRight) FlankSummary(StagedSpawnPlan plan,
        Vector2 origin)
    {
        var right = new Vector2(plan.Axis.Y, -plan.Axis.X);
        var leftAngles = new List<float>();
        var rightAngles = new List<float>();
        for (var i = 0; i < plan.Positions.Length; i++)
        {
            if (!plan.Placed[i] || plan.Groups[i] is not (1 or 2)) continue;
            var delta = plan.Positions[i] - origin;
            var angle = MathF.Atan2(Vector2.Dot(delta, right), Vector2.Dot(delta, plan.Axis)) * 180f / MathF.PI;
            (plan.Groups[i] == 1 ? leftAngles : rightAngles).Add(angle);
        }
        return (leftAngles.Count, rightAngles.Count,
            leftAngles.Count == 0 ? 0f : leftAngles.Average(), rightAngles.Count == 0 ? 0f : rightAngles.Average());
    }

    private static bool SafeSet(IReadOnlyList<Vector2> points, IReadOnlyList<SpawnArcAnchor> anchors) =>
        points.All(p => SafePoint(p, anchors))
        && !points.Where((p, i) => points.Take(i).Any(q => TooClose(p, q))).Any();
    private static bool SafePoint(Vector2 point, IReadOnlyList<SpawnArcAnchor> anchors) =>
        Finite(point) && anchors.All(a => Vector2.DistanceSquared(point, a.Position) >= PlayerExclusion * PlayerExclusion);
    private static bool TooClose(Vector2 a, Vector2 b) =>
        Vector2.DistanceSquared(a, b) < CampaignGroupDoctrine.MinimumSpacing * CampaignGroupDoctrine.MinimumSpacing - .01f;
    private static Vector2 Rotate(Vector2 axis, float yaw) =>
        axis * MathF.Cos(yaw) + new Vector2(axis.Y, -axis.X) * MathF.Sin(yaw);
    private static uint Hash(string value) =>
        BinaryPrimitives.ReadUInt32LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private sealed class SpawnRandom
    {
        private uint state;
        internal SpawnRandom(string identity) { state = Hash(identity); if (state == 0) state = 0x6d2b79f5; }
        internal float Next()
        {
            state ^= state << 13; state ^= state >> 17; state ^= state << 5;
            return (float)(state / 4294967296d);
        }
    }
}
