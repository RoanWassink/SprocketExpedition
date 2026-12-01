using System.Numerics;

namespace SprocketExpedition.Game;

// Conservative world-space bounds of authored water renderers. Includes water
// meshes without colliders; terrain beneath a water plane is not dry ground.
internal readonly record struct SpawnWaterVolume(Vector3 Minimum, Vector3 Maximum);

internal static class CampaignSpawnWater
{
    internal static bool Dry(Vector3 ground, IReadOnlyList<SpawnWaterVolume> volumes) =>
        float.IsFinite(ground.X) && float.IsFinite(ground.Y) && float.IsFinite(ground.Z)
        && !volumes.Any(w => ground.X >= w.Minimum.X - .5f && ground.X <= w.Maximum.X + .5f
            && ground.Z >= w.Minimum.Z - .5f && ground.Z <= w.Maximum.Z + .5f
            && ground.Y <= w.Maximum.Y + .5f);
}
