using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace SprocketExpedition.Game;

internal sealed record FriendlySectorPlan(
    Vector2[] LocalPositions,
    Vector2 ForwardLocal,
    float CorridorLength,
    float SectorDegrees);

// Pure geometry planner for varied full-map friendly deployment sectors.
// Operates in the native WorldBounds local XZ plane so rotated/scaled maps
// stay exact, and validates every hull through the caller's terrain/water/collider
// callback before moving any native marker.
internal static class CampaignMapSpawnPlanner
{
    private const float EdgeMargin = 68f;
    private const float FriendlySpacing = 24f;
    private const int SectorCount = 16;

    internal static float RayDistanceToBoundary(CampaignAreaFootprint area, Vector2 origin, Vector2 dir, float margin)
    {
        if (!area.Valid || dir.LengthSquared() < 1e-6f) return 0f;
        dir = Vector2.Normalize(dir);
        var halfX = MathF.Max(1f, area.Size.X * 0.5f - margin);
        var halfY = MathF.Max(1f, area.Size.Y * 0.5f - margin);
        var minX = area.Center.X - halfX;
        var maxX = area.Center.X + halfX;
        var minY = area.Center.Y - halfY;
        var maxY = area.Center.Y + halfY;

        var tMax = float.PositiveInfinity;
        if (MathF.Abs(dir.X) > 1e-5f)
        {
            var tx = dir.X > 0f ? (maxX - origin.X) / dir.X : (minX - origin.X) / dir.X;
            if (tx < tMax) tMax = tx;
        }
        if (MathF.Abs(dir.Y) > 1e-5f)
        {
            var ty = dir.Y > 0f ? (maxY - origin.Y) / dir.Y : (minY - origin.Y) / dir.Y;
            if (ty < tMax) tMax = ty;
        }
        return float.IsFinite(tMax) && tMax > 0f ? tMax : 0f;
    }

    internal static bool TryPlanFriendlySector(
        CampaignAreaFootprint area,
        int friendlyCount,
        string identity,
        float preferredRange,
        Func<int, Vector2, bool> groundLocal,
        out FriendlySectorPlan? plan)
    {
        plan = null;
        if (!area.Valid || friendlyCount is < 1 or > Core.BattleTeamLimits.FriendlyIncludingPlayer)
            return false;
        if (area.Size.X < EdgeMargin * 2f + 120f || area.Size.Y < EdgeMargin * 2f + 120f)
            return false;

        var random = new SectorRandom(identity + "|friendly-sector.v1");

        // Build 16 compass sectors with slight per-battle angular jitter so spawns
        // never repeat the exact same spot, then deterministically shuffle while
        // preferring sectors whose full-map corridor supports the era's desired range.
        var candidates = new List<(float Angle, float TotalCorridor, float Tie)>(SectorCount);
        for (var i = 0; i < SectorCount; i++)
        {
            var jitter = (random.Next() - 0.5f) * (2f * MathF.PI / SectorCount * 0.65f);
            var angle = i * (2f * MathF.PI / SectorCount) + jitter;
            var forward = new Vector2(MathF.Sin(angle), MathF.Cos(angle));
            var back = RayDistanceToBoundary(area, area.Center, -forward, EdgeMargin);
            var fwd = RayDistanceToBoundary(area, area.Center, forward, 40f);
            candidates.Add((angle, back + fwd, random.Next()));
        }

        // Prefer sectors that can hold at least 85% of the desired range (or the
        // longest 60% of corridors on compact/rectangular maps) while preserving
        // full 360-degree variety across battles.
        var bestCorridor = candidates.Max(c => c.TotalCorridor);
        var longThreshold = MathF.Min(preferredRange * 0.95f, bestCorridor * 0.80f);
        var ordered = candidates
            .OrderByDescending(c => c.TotalCorridor >= longThreshold ? 1 : 0)
            .ThenBy(c => c.Tie)
            .ToArray();

        foreach (var candidate in ordered)
        {
            var forward = new Vector2(MathF.Sin(candidate.Angle), MathF.Cos(candidate.Angle));
            var right = new Vector2(forward.Y, -forward.X);
            var backReach = RayDistanceToBoundary(area, area.Center, -forward, EdgeMargin);
            if (backReach < 60f) continue;

            // Try 4 perimeter depths + slight lateral shifts along this sector edge.
            for (var attempt = 0; attempt < 6; attempt++)
            {
                var depthFrac = attempt switch
                {
                    0 => 0.78f + random.Next() * 0.14f,
                    1 => 0.66f + random.Next() * 0.16f,
                    2 => 0.56f + random.Next() * 0.14f,
                    _ => 0.45f + random.Next() * 0.42f
                };
                var anchor = area.Center - forward * (backReach * depthFrac);
                if (attempt >= 2)
                {
                    var lateralMax = MathF.Min(180f, MathF.Min(area.Size.X, area.Size.Y) * 0.18f);
                    anchor += right * ((random.Next() - 0.5f) * 2f * lateralMax);
                }

                var shape = (int)(random.Next() * 3f); // 0=Line, 1=Wedge, 2=Staggered
                var positions = BuildFriendlyFormation(anchor, forward, right, friendlyCount, shape);
                if (positions.Any(p => !area.Contains(p, 40f))) continue;

                var ok = true;
                for (var i = 0; i < positions.Length; i++)
                {
                    if (!groundLocal(i, positions[i])) { ok = false; break; }
                }
                if (!ok) continue;

                var centroid = positions.Aggregate(Vector2.Zero, (s, p) => s + p) / positions.Length;
                var corridor = RayDistanceToBoundary(area, centroid, forward, 36f);
                var deg = ((candidate.Angle * 180f / MathF.PI) % 360f + 360f) % 360f;
                plan = new FriendlySectorPlan(positions, forward, corridor, deg);
                return true;
            }
        }
        return false;
    }

    private static Vector2[] BuildFriendlyFormation(
        Vector2 anchor, Vector2 forward, Vector2 right, int count, int shape)
    {
        var points = new Vector2[count];
        for (var i = 0; i < count; i++)
        {
            Vector2 local;
            if (shape == 1) // Wedge: player at tip, allies echeloned back left/right
            {
                if (i == 0) local = Vector2.Zero;
                else
                {
                    var pair = (i + 1) / 2;
                    var side = i % 2 == 1 ? -1f : 1f;
                    local = new Vector2(side * pair * FriendlySpacing, -pair * (FriendlySpacing * 0.75f));
                }
            }
            else if (shape == 2) // Two-row staggered column/line
            {
                var col = i % 4;
                var row = i / 4;
                var colsInRow = Math.Min(4, count - row * 4);
                var x = (col - (colsInRow - 1) * 0.5f) * FriendlySpacing;
                local = new Vector2(x + (row % 2) * 8f, -row * FriendlySpacing);
            }
            else // Broad line (max 4 per row so 8 tanks never stretch off the map edge)
            {
                var cols = Math.Min(4, count);
                var col = i % cols;
                var row = i / cols;
                var colsInRow = Math.Min(cols, count - row * cols);
                var x = (col - (colsInRow - 1) * 0.5f) * (FriendlySpacing + 2f);
                local = new Vector2(x, -row * (FriendlySpacing + 2f));
            }
            points[i] = anchor + right * local.X + forward * local.Y;
        }
        return points;
    }

    private sealed class SectorRandom
    {
        private uint state;
        internal SectorRandom(string identity)
        {
            state = BinaryPrimitives.ReadUInt32LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
            if (state == 0) state = 0x6d2b79f5;
        }
        internal float Next()
        {
            state ^= state << 13; state ^= state >> 17; state ^= state << 5;
            return (float)(state / 4294967296d);
        }
    }
}
