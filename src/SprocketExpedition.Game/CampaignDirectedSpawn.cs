#if CAMPAIGN
using Sprocket;
using Sprocket.CustomBattles;
using Sprocket.Spawning;
using SprocketExpedition.Core.Directing;
using UnityEngine;

namespace SprocketExpedition.Game;

internal static partial class CampaignSpawnTrial
{
    private static DirectedPlanData? directedPlan;
    private static Func<string, string>? directedDesignName;
    internal static string? DirectedFailure { get; private set; }
    private static IReadOnlyDictionary<IntPtr, string>? directedUnitIds;

    private static void ApplyDirected(DeathmatchGameMode mode, int playerTeam, TeamDefinition friendlies,
        TeamDefinition opponents, int friendlyCount, int enemyCount)
    {
        var data = directedPlan!;
        var nativeFriendly = Markers(mode.teams[playerTeam].spawnPoints);
        var nativeEnemy = Markers(mode.teams[1 - playerTeam].spawnPoints);
        var friendly = nativeFriendly.Take(friendlyCount).ToArray();
        var enemy = nativeEnemy.Take(enemyCount).ToArray();
        if (!CampaignBattleArea.Capture(mode, friendly.Select(t => t.position).ToArray()))
            throw new InvalidOperationException("Directed map bounds unavailable.");
        CaptureWater();
        var probes = 0;
        bool Spend() => ++probes <= 48000;
        var playerSlot = 0;
        foreach (var entry in friendlies.Units)
        {
            if (directedUnitIds == null || !directedUnitIds.ContainsKey(entry.Key.Pointer)) break;
            playerSlot += entry.Value.Count;
        }
        if (playerSlot >= friendly.Length) throw new InvalidOperationException("Directed player marker identity unavailable.");
        var origin = friendly[playerSlot].position;
        var axis = Horizontal(Center(nativeEnemy) - origin);
        if (axis.LengthSquared() < .01f) axis = Horizontal(friendly[0].forward);
        var targets = new List<DirectedSpawnTarget>();
        var markers = new List<Transform>();
        var names = new List<string>();
        // Match native dictionary entries by exact UnitDefinition identity.
        void Expand(TeamDefinition team, IReadOnlyList<DirectedUnit> units, Transform[] slots, bool own)
        {
            var slot = 0;
            var consumed = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var entry in team.Units)
            {
                if (entry.Value.Count == 0) continue;
                var id = directedUnitIds != null && directedUnitIds.TryGetValue(entry.Key.Pointer, out var exact) ? exact : null;
                if (id == null && own) { slot += entry.Value.Count; continue; } // actual player
                var requested = units.Where(u => u.BlueprintId == id).SelectMany(group => Enumerable.Range(0, group.Count)
                    .Select(n => new DirectedSpawnTarget(group.BearingDegrees, group.DistanceMetres, data.Card.Formation, n))).ToArray();
                var offset = consumed.GetValueOrDefault(id ?? "");
                if (offset + entry.Value.Count > requested.Length) throw new InvalidOperationException("Directed native slot identity mismatch.");
                for (var n = 0; n < entry.Value.Count; n++)
                {
                    markers.Add(slots[slot++]); names.Add(entry.Key.Name); targets.Add(requested[offset + n]);
                }
                consumed[id!] = offset + entry.Value.Count;
            }
            if (slot != slots.Length) throw new InvalidOperationException("Directed native slot count mismatch.");
        }
        Expand(friendlies, data.Card.Allies, friendly, true);
        var allyCount = targets.Count;
        Expand(opponents, data.Card.Enemies, enemy, false);
        var clearance = markers.Select(m => NativeClearance(m, Spend)).ToArray();
        var grounded = new Dictionary<(int, System.Numerics.Vector2), Vector3>();
        bool GroundClear(int i, System.Numerics.Vector2 point)
        {
            if (!Ground(new Vector3(point.X, origin.y, point.Y), clearance[i], Spend, out var position, out _)) return false;
            grounded[(i, point)] = position;
            return true;
        }
        var positions = CampaignDirectedSpawnPlanner.Plan(Horizontal(origin), axis, targets,
            new[] { Horizontal(origin) }, GroundClear);
        ActivateMarkers(mode.teams[playerTeam].spawnPoints, nativeFriendly, Enumerable.Range(0, friendlyCount).ToArray());
        ActivateMarkers(mode.teams[1 - playerTeam].spawnPoints, nativeEnemy, Enumerable.Range(0, enemyCount).ToArray());
        expectedSpawnSlots.Clear();
        for (var i = 0; i < markers.Count; i++)
        {
            var marker = markers[i];
            moved.Add((marker, marker.position, marker.rotation));
            marker.position = grounded[(i, positions[i])];
            var forward = i < allyCount ? Center(enemy) - marker.position : origin - marker.position;
            forward.y = 0;
            if (forward.sqrMagnitude > .01f) marker.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
            if (i >= allyCount) expectedSpawnSlots.Add((marker.position, names[i], "Center"));
        }
        Physics.SyncTransforms();
        SpawnOrderVerified = false;
        Status = mapName + ": directed safe placement";
        Plugin.Logger.LogInfo($"Expedition spawn: pattern=Directed stage=1 placed={targets.Count}/{targets.Count}; terrainProbes={probes}; minimumSpacing=50");
    }

    // Called before native SetupGame enumerates the lineup. Trimming the actual
    // dictionary (not only marker selection) prevents native overflow/wraparound.
    internal static void LimitNativeTeam(TeamDefinition team, int capacity, bool own)
    {
        var entries = new List<(UnitDefinition Unit, UnitInstanceInfo Info)>();
        foreach (var entry in team.Units) entries.Add((entry.Key, entry.Value));
        var playerIndex = own ? entries.FindIndex(e => directedUnitIds == null || !directedUnitIds.ContainsKey(e.Unit.Pointer)) : -1;
        var counts = CampaignPlaySafety.LimitLineup(entries.Select(e => e.Info.Count).ToArray(), capacity, playerIndex);
        if (entries.Select((e, i) => e.Info.Count == counts[i]).All(same => same)) return;
        var kept = new Il2CppSystem.Collections.Generic.Dictionary<UnitDefinition, UnitInstanceInfo>();
        for (var i = 0; i < entries.Count; i++)
        {
            if (counts[i] == 0) continue;
            var info = entries[i].Info;
            info.Count = counts[i];
            kept.Add(entries[i].Unit, info);
        }
        team.Units = kept;
    }
}
#endif
