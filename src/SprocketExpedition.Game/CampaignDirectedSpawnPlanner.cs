using System.Numerics;

namespace SprocketExpedition.Game;

internal sealed record DirectedSpawnTarget(double BearingDegrees, double DistanceMetres, string Formation, int Ordinal);
internal static class CampaignDirectedSpawnPlanner
{
    // The nearest safe candidate on a 25m radial lattice. Bounded work; the native
    // adapter applies the same nine-point ground/water/bounds/collider checks.
    internal static Vector2[] Plan(Vector2 player, Vector2 axis, IReadOnlyList<DirectedSpawnTarget> targets,
        IReadOnlyList<Vector2> reserved, Func<int, Vector2, bool> ground, int maximumChecks = 4096)
    {
        if (!float.IsFinite(player.X) || !float.IsFinite(player.Y) || !float.IsFinite(axis.X) || !float.IsFinite(axis.Y)
            || !float.IsFinite(axis.LengthSquared()) || axis.LengthSquared() < .01f
            || targets.Count > 128 || reserved.Count > 128 || maximumChecks is < 1 or > 65536
            || targets.Any(t => !double.IsFinite(t.BearingDegrees) || !double.IsFinite(t.DistanceMetres)
                || t.DistanceMetres is < 0 or > 100000 || t.Ordinal is < 0 or > 127))
            throw new ArgumentException("Invalid directed placement inputs.");
        axis = Vector2.Normalize(axis);
        var right = new Vector2(axis.Y, -axis.X);
        var accepted = reserved.ToList();
        var positions = new Vector2[targets.Count];
        var checks = 0;
        for (var i = 0; i < targets.Count; i++)
        {
            var t = targets[i];
            var radians = (float)(t.BearingDegrees * Math.PI / 180);
            var forward = axis * MathF.Cos(radians) + right * MathF.Sin(radians);
            var side = new Vector2(forward.Y, -forward.X);
            var goal = player + forward * (float)t.DistanceMetres;
            var n = t.Ordinal;
            goal += t.Formation switch {
                "Free" => Vector2.Zero,
                "Column" => forward * (n * 55),
                "Wedge" => forward * (-n / 2 * 55) + side * ((n % 2 == 0 ? 1 : -1) * ((n + 1) / 2) * 55),
                "EchelonLeft" => (forward - side) * (n * 55),
                "EchelonRight" => (forward + side) * (n * 55),
                "Pincer" => side * ((n % 2 == 0 ? 1 : -1) * (n / 2 + 1) * 100),
                "Scattered" => side * (((n * 7) % 11 - 5) * 55) + forward * (((n * 3) % 7) * 55),
                _ => side * ((n % 2 == 0 ? 1 : -1) * ((n + 1) / 2) * 55)
            };
            var found = false;
            for (var ring = 0; ring <= 160 && !found; ring++)
            {
                var count = ring == 0 ? 1 : Math.Min(64, ring * 8);
                for (var sample = 0; sample < count; sample++)
                {
                    var angle = sample * 2 * MathF.PI / count;
                    var candidate = goal + new Vector2(MathF.Sin(angle), MathF.Cos(angle)) * (ring * 25);
                    if (++checks > maximumChecks) throw new InvalidOperationException("Directed placement probe limit.");
                    if (accepted.Any(p => Vector2.DistanceSquared(candidate, p) < 50 * 50)) continue;
                    if (!ground(i, candidate)) continue;
                    positions[i] = candidate; accepted.Add(candidate); found = true; break;
                }
            }
            if (!found) throw new InvalidOperationException("No safe directed spawn position.");
        }
        return positions;
    }
}
