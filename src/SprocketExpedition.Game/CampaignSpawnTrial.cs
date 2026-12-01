#if CAMPAIGN
using HarmonyLib;
using Sprocket;
using Sprocket.CustomBattles;
using Sprocket.Spawning;
using UnityEngine;

namespace SprocketExpedition.Game;

// Campaign-map spawn placement. Move scene-owned enemy markers before native SetupGame
// starts spawning. Never teleport assembled vehicles or edit terrain/scene assets.
internal static partial class CampaignSpawnTrial
{
    private static IntPtr configPointer;
    private static string layoutIdentity = string.Empty;
    private static string mapName = string.Empty;
    private static string? specialPattern;
    private static IReadOnlyDictionary<string, string>? roleNames;
    private static IReadOnlyDictionary<string, CampaignCasemateDetection.Decision>? ambusherDesigns;
    private static CampaignSpawnRange spawnRange = CampaignSpawnRange.Default;
    private static int spawnEraIndex = -1;
    private static readonly List<SpawnWaterVolume> waterVolumes = new();
    private static readonly List<(Transform Transform, Vector3 Position, Quaternion Rotation)> moved = new();
    private static readonly List<(Transform Transform, Transform Parent, int Index)> parked = new();
    private static readonly List<(Vector3 Position, string Name, string Role)> expectedSpawnSlots = new();
    private static GameObject? unusedMarkers;
    private static readonly List<(SpawnPoints Points, bool Random, int LastSpawnIndex)> originalSelections = new();
    internal static bool SpawnOrderVerified { get; private set; }
    internal static string Status { get; private set; } = "Native spawn layout";
    internal static void Prepare(BattleConfig config, string era, string planHash, string? pattern = null,
        IReadOnlyDictionary<string, string>? tacticalRoles = null,
        IReadOnlyDictionary<string, CampaignCasemateDetection.Decision>? ambushers = null, int round = 0,
        long? seed = null, SprocketExpedition.Core.Directing.DirectedPlanData? directed = null, Func<string, string>? designName = null, IReadOnlyDictionary<IntPtr, string>? unitIds = null)
    {
        Release();
        directedPlan = directed; directedDesignName = designName; directedUnitIds = unitIds;
        if (!CampaignMapPool.CandidateNames.Contains(config.MapName, StringComparer.Ordinal)) return;
        mapName = config.MapName;
        specialPattern = seed.HasValue ? CampaignSpecialSpawnPlanner.SelectPattern(seed.Value, round, pattern)
            : CampaignSpecialSpawnPlanner.SelectPattern(planHash, round, pattern);
        if (!seed.HasValue)
            Plugin.Logger.LogWarning("Expedition spawn: run seed unavailable; using stable plan identity for formation choice.");
        roleNames = tacticalRoles;
        ambusherDesigns = ambushers;
        var eraIndex = CampaignNativeCatalogue.EraIndex(era);
        spawnEraIndex = eraIndex;
        spawnRange = eraIndex >= 0
            ? CampaignSpawnRange.ForEra(eraIndex)
            : CampaignSpawnRange.Default;
        if (eraIndex < 0)
            Plugin.Logger.LogWarning(
                $"Expedition spawn range: native era '{era}' is outside the native era list; "
                + "using the default range and retaining the explicit placement checks.");
        layoutIdentity = mapName + ".deployment-staged.v1|" + era + "|" + planHash + "|round=" + round;
        configPointer = config.Pointer;
        Status = mapName + ": planning front arc " + spawnRange.Label;
    }

    internal static void Apply(DeathmatchGameMode mode)
    {
        if (!CampaignNativeFlow.OwnsSession || configPointer == IntPtr.Zero
            || mode.gameObject.scene.name != mapName) return;
        var config = mode.context?.SetupContext?.SetupConfig?.TryCast<BattleConfig>();
        if (config?.Pointer != configPointer) return;
        try
        {
            Plugin.Logger.LogInfo($"Expedition {mapName} covered front-arc reached before SetupGame; range={spawnRange.Label}; nativePlayerTeamID={(byte)mode.playerTeamID}.");
            RestoreMarkers();
            if (mode.teams == null || mode.teams.Length != 2)
                throw new InvalidOperationException("two native teams are required");
            // The authored TeamDefinition player flag is authoritative. The
            // native mission role flags only identify which scene team carries
            // that definition; bit 1 is not assumed to mean player by itself.
            var playerDefinition = config.Teams.FirstOrDefault(t => (t.Flags & TeamDefinitionFlags.Player) != 0);
            var player = -1;
            if (playerDefinition != null)
            {
                var role = (playerDefinition.Flags & TeamDefinitionFlags.Attacker) != 0 ? 2
                    : (playerDefinition.Flags & TeamDefinitionFlags.Defender) != 0 ? 4 : 0;
                var matches = Enumerable.Range(0, mode.teams.Length).Where(i => mode.teams[i].mission != null
                    && role != 0 && (((int)mode.teams[i].mission.Flags) & role) != 0).ToArray();
                if (matches.Length == 1) player = matches[0];
            }
            if (player < 0)
                for (var i = 0; i < mode.teams.Length; i++)
                    if (mode.teams[i].mission != null && (((int)mode.teams[i].mission.Flags) & 1) != 0) player = i;
            if (player < 0 && (byte)mode.playerTeamID != 0)
                for (var i = 0; i < mode.teams.Length; i++)
                    if (mode.teams[i].spawner.TeamID.Equals(mode.playerTeamID)) player = i;
            if (player < 0)
                throw new InvalidOperationException("native player spawn team is unavailable before vehicle build; "
                    + string.Join("; ", Enumerable.Range(0, mode.teams.Length).Select(i =>
                        $"team{i}: nativeID={(byte)mode.teams[i].spawner.TeamID}, missionFlags="
                        + (mode.teams[i].mission == null ? "null" : ((int)mode.teams[i].mission.Flags).ToString()))));
            var nativeFriendly = Markers(mode.teams[player].spawnPoints);
            var enemy = Markers(mode.teams[1 - player].spawnPoints);
            var playerDefinitions = config.Teams.Where(t => (t.Flags & TeamDefinitionFlags.Player) != 0).ToArray();
            var enemyDefinitions = config.Teams.Where(t => (t.Flags & TeamDefinitionFlags.Player) == 0).ToArray();
            if (enemyDefinitions.Length != 1 || playerDefinitions.Length != 1)
                throw new InvalidOperationException("one player and one enemy definition are required");
            var friendlyCount = Count(playerDefinitions[0]);
            var enemyCount = Count(enemyDefinitions[0]);
            var capacity = CampaignPlaySafety.LimitCapacity(friendlyCount, enemyCount,
                nativeFriendly.Length, enemy.Length, text => Plugin.Logger.LogWarning(text));
            LimitNativeTeam(playerDefinitions[0], capacity.Friendly, true);
            LimitNativeTeam(enemyDefinitions[0], capacity.Enemy, false);
            friendlyCount = capacity.Friendly;
            enemyCount = capacity.Enemy;
            CustomBattleHostSpike.CampaignFriendlyCount = friendlyCount;
            CustomBattleHostSpike.CampaignEnemyCount = enemyCount;
            if (directedPlan != null)
            {
                ApplyDirected(mode, player, playerDefinitions[0], enemyDefinitions[0], friendlyCount, enemyCount);
                return;
            }
            if (friendlyCount < 1 || friendlyCount > nativeFriendly.Length)
                throw new InvalidOperationException("friendly count exceeds supported native marker capacity");
            if (enemyCount < 1 || enemyCount > enemy.Length)
                throw new InvalidOperationException("enemy count exceeds supported native marker capacity");
            var friendlyIndices = CampaignSpawnCover.FriendlyIndices(nativeFriendly.Select(t => Horizontal(t.position)).ToArray(), friendlyCount);
            var friendly = friendlyIndices.Select(i => nativeFriendly[i]).ToArray();
            if (!CampaignBattleArea.Capture(mode, friendly.Select(marker => marker.position).ToArray()))
                throw new InvalidOperationException("native playable map bounds are unavailable");
            CaptureWater();
            var requestedRange = spawnRange;
            spawnRange = CampaignBattleArea.FitSpawnRange(spawnRange);
            Plugin.Logger.LogInfo($"Expedition {mapName} formation range: requested={requestedRange.Label}; map-fitted={spawnRange.Label}; native bounds preserved.");
            if (!spawnRange.Valid)
                throw new InvalidOperationException(
                    $"authored map bounds cannot contain the requested {requestedRange.Label} formation; native layout retained");
            // Read the same native unit dictionary that the spawner enumerates.
            // Roles are matched by the actual UnitDefinition.Name, never by the
            // managed offer list index. A name absent from the pinned role map
            // stays neutral Center and is reported rather than guessed.
            var nativeUnits = new List<(string Name, int Count)>();
            foreach (var entry in enemyDefinitions[0].Units)
                nativeUnits.Add((entry.Key?.Name ?? string.Empty, entry.Value.Count));
            var deploymentRoles = CampaignGroupDoctrine.ExpandDeploymentRoles(
                nativeUnits, roleNames, out var matchedRoleNames, out var unmatchedNativeRoleNames,
                out var unusedRoleMappings, out var invalidRoleValues)
                .ToList();
            if (roleNames == null && (specialPattern ?? "CombinedArms") == "CombinedArms")
                Plugin.Logger.LogWarning(
                    $"Expedition {mapName} formation: no authored deployment roles; all hulls use Center lanes.");
            else if (unmatchedNativeRoleNames > 0)
                Plugin.Logger.LogWarning(
                    $"Expedition {mapName} formation: {unmatchedNativeRoleNames} native design name(s) have no configured role; "
                    + "those hulls keep neutral Center lanes and are reported instead of being inferred.");
            if (unusedRoleMappings > 0)
                Plugin.Logger.LogWarning(
                    $"Expedition {mapName} formation: {unusedRoleMappings} configured role name(s) do not occur in the native lineup; no slot was inferred for them.");
            if (invalidRoleValues > 0)
                Plugin.Logger.LogWarning(
                    $"Expedition {mapName} formation: {invalidRoleValues} configured role value(s) are invalid; those native hulls keep neutral Center lanes.");
            if (deploymentRoles.Count != enemyCount)
                throw new InvalidOperationException(
                    "native deployment roles do not match the enumerated UnitDefinition counts");
            Plugin.Logger.LogInfo($"Expedition {mapName} formation roles: matched={matchedRoleNames}; "
                + $"unmatchedNative={unmatchedNativeRoleNames}; unusedConfigured={unusedRoleMappings}; "
                + $"invalidValues={invalidRoleValues}; "
                + $"center={deploymentRoles.Count(role => role == CampaignGroupDoctrine.Center)}; "
                + $"flank={deploymentRoles.Count(role => role == CampaignGroupDoctrine.Flank)}; "
                + $"support={deploymentRoles.Count(role => role == CampaignGroupDoctrine.Support)}; native dictionary order retained.");
            var sightRays = 0;
            var terrainProbes = 0;
            var groundFailure = string.Empty;
            var coverFailure = string.Empty;
            bool SpendTerrainProbe() => ++terrainProbes <= 48000;
            var friendlyClearances = friendly.Select(marker =>
                NativeClearance(marker, SpendTerrainProbe)).ToArray();
            var friendlyCenter = Center(friendly);
            var enemyCenter = Center(enemy);
            var clearances = enemy.Take(enemyCount).Select(marker =>
                NativeClearance(marker, SpendTerrainProbe)).ToArray();
            Plugin.Logger.LogInfo($"Expedition {mapName} native marker clearance retained: {clearances.Min():N2}..{clearances.Max():N2} m; minimum 1 m; upright rotations on relocated markers.");
            var direction = enemyCenter - friendly[0].position;
            direction.y = 0f;
            var originalGap = direction.magnitude;
            if (originalGap < 1f) throw new InvalidOperationException("native group centers overlap");
            var axis = System.Numerics.Vector2.Normalize(Horizontal(direction));

            // Relocate friendly markers to a seeded 360-degree perimeter sector across
            // the full playable map so both teams spawn in varied terrain at longer ranges.
            var friendlyRelocated = false;
            if (CampaignBattleArea.TryGetFootprint(out var mapArea, out var areaScale))
            {
                var desiredRange = spawnEraIndex >= 0 ? CampaignSpawnRange.ForCorridor(spawnEraIndex, 2400f).Maximum : requestedRange.Maximum;
                var friendlyGrounded = new Dictionary<(int, System.Numerics.Vector2), Vector3>();
                bool GroundFriendly(int idx, System.Numerics.Vector2 localPt)
                {
                    if (terrainProbes >= 40000) return false;
                    var worldPt = CampaignBattleArea.LocalToWorld(localPt, friendlyCenter.y);
                    var ok = Ground(worldPt, friendlyClearances[idx], SpendTerrainProbe, out var placedPos, out _);
                    if (ok) friendlyGrounded[(idx, localPt)] = placedPos;
                    return ok;
                }
                if (CampaignMapSpawnPlanner.TryPlanFriendlySector(mapArea, friendly.Length, layoutIdentity,
                    desiredRange / areaScale, GroundFriendly, out var sectorPlan) && sectorPlan != null)
                {
                    var worldAxis = CampaignBattleArea.LocalDirectionToWorld(sectorPlan.ForwardLocal);
                    var facingRot = Quaternion.LookRotation(new Vector3(worldAxis.X, 0f, worldAxis.Y), Vector3.up);
                    for (var i = 0; i < friendly.Length; i++)
                    {
                        moved.Add((friendly[i], friendly[i].position, friendly[i].rotation));
                        friendly[i].position = friendlyGrounded[(i, sectorPlan.LocalPositions[i])];
                        friendly[i].rotation = facingRot;
                    }
                    friendlyCenter = Center(friendly);
                    axis = worldAxis;
                    friendlyRelocated = true;
                    var corridor = CampaignBattleArea.CorridorLength(friendlyCenter, axis);
                    var corridorRange = CampaignSpawnRange.ForCorridor(spawnEraIndex >= 0 ? spawnEraIndex : 0, corridor);
                    if (corridorRange.Valid) spawnRange = corridorRange;
                    Plugin.Logger.LogInfo($"Expedition {mapName} varied friendly deployment: sector={sectorPlan.SectorDegrees:N0} deg; "
                        + $"corridor={corridor:N0} m; range={spawnRange.Label}; {friendly.Length} friendly markers relocated safely.");
                }
            }
            if (!friendlyRelocated)
            {
                var nativeCorridor = CampaignBattleArea.CorridorLength(friendlyCenter, axis);
                var nativeCorridorRange = CampaignSpawnRange.ForCorridor(spawnEraIndex >= 0 ? spawnEraIndex : 0, nativeCorridor);
                if (nativeCorridorRange.Valid && nativeCorridorRange.Maximum > spawnRange.Maximum)
                    spawnRange = nativeCorridorRange;
            }

            var friendlyGround = friendly.Select(marker =>
            {
                if (!SpendTerrainProbe())
                    throw new InvalidOperationException("spawn terrain-probe limit reached");
                return Numeric(Surface(marker.position).point);
            }).ToArray();
            Plugin.Logger.LogInfo($"Expedition {mapName} layout request: {enemyCount}/{enemy.Length} enemy slots; {friendly.Length}/{nativeFriendly.Length} selected friendly anchors (relocated={friendlyRelocated}) spanning x={friendly.Max(x => x.position.x) - friendly.Min(x => x.position.x):N1} m, z={friendly.Max(x => x.position.z) - friendly.Min(x => x.position.z):N1} m.");
            var anchors = friendly.Select(marker => new SpawnArcAnchor(Horizontal(marker.position), axis)).ToArray();
            var proposed = new Vector3[enemyCount];
            var groundedCandidates = new Dictionary<(int, System.Numerics.Vector2), Vector3>();
            bool GroundClear(int index, System.Numerics.Vector2 point)
            {
                if (terrainProbes >= 48000)
                {
                    groundFailure = "spawn terrain-probe budget exhausted";
                    return false;
                }
                var ok = Ground(new Vector3(point.X, friendlyCenter.y, point.Y), clearances[index],
                    SpendTerrainProbe, out proposed[index], out var groundReason);
                if (!ok) groundFailure = groundReason;
                else groundedCandidates[(index, point)] = proposed[index];
                return ok;
            }
            bool Covered(int index, System.Numerics.Vector2 point)
            {
                if (sightRays >= 16384)
                {
                    coverFailure = "spawn cover sight-ray budget exhausted";
                    return false;
                }
                var ground = proposed[index] - Vector3.up * clearances[index];
                return CampaignSpawnCover.Occluded(friendlyGround, Numeric(ground), (from, to) =>
                {
                    if (++sightRays > 16384)
                    {
                        coverFailure = "spawn cover sight-ray budget exhausted";
                        return false;
                    }
                    var start = Native(from);
                    var delta = Native(to) - start;
                    var distance = delta.magnitude;
                    // Ignore the last/first four metres so local spawn clearance
                    // or a nearby shrub cannot be mistaken for useful separation.
                    return distance > 8f && Physics.Raycast(start + delta.normalized * 4f, delta.normalized,
                        out _, distance - 8f, ~0, QueryTriggerInteraction.Ignore);
                });
            }
            var fittedRange = spawnRange;
            var selectedPattern = specialPattern ?? "Wedge";
            var plan = CampaignSpecialSpawnPlanner.PlanStaged(anchors,
                enemy.Take(enemyCount).Select(marker => Horizontal(marker.position)).ToArray(),
                deploymentRoles, axis, layoutIdentity, selectedPattern, spawnRange, GroundClear, Covered);
            var arc = plan.Positions;
            var withCover = plan.Stage == 1;
            // A later failed probe must not overwrite an earlier accepted group.
            // Restore the exact grounded candidate captured by the ground callback.
            for (var i = 0; i < enemyCount; i++)
                proposed[i] = plan.Placed[i] ? groundedCandidates[(i, arc[i])] : enemy[i].position;
            var diagnostics = $"stage={plan.Stage}; placed={plan.PlacedCount}/{enemyCount}; groundChecks={plan.GroundChecks}";
            var expectedNames = new List<string>(enemyCount);
            foreach (var (name, count) in nativeUnits)
                for (var i = 0; i < count; i++) expectedNames.Add(name);
            if (expectedNames.Count != enemyCount)
                throw new InvalidOperationException(
                    "native lineup names do not match the enumerated enemy count");
            var ambusherFlags = new bool[enemyCount];
            var ambusherSources = new string[enemyCount];
            for (var i = 0; i < enemyCount; i++)
            {
                ambusherSources[i] = "none";
                if (ambusherDesigns == null || !ambusherDesigns.TryGetValue(expectedNames[i], out var decision)) continue;
                ambusherFlags[i] = decision.IsAmbusher;
                ambusherSources[i] = decision.SourceName;
            }
            var ambusherCount = ambusherFlags.Count(flag => flag);
            if (ambusherCount > 0)
            {
                // Prefer height only within the same tactical group. Never move
                // a flanker across the deployment axis or reassign a native fallback.
                var heights = Enumerable.Range(0, enemyCount).Select(i => proposed[i].y - clearances[i]).ToArray();
                var order = CampaignAmbusherPlacement.OrderWithinGroups(heights, ambusherFlags, plan.Groups, plan.Placed);
                var originalProposed = (Vector3[])proposed.Clone();
                var originalArc = (System.Numerics.Vector2[])arc.Clone();
                for (var i = 0; i < enemyCount; i++)
                {
                    if (!plan.Placed[i]) continue;
                    proposed[i] = originalProposed[order[i]] + Vector3.up * (clearances[i] - clearances[order[i]]);
                    arc[i] = originalArc[order[i]];
                }
                Plugin.Logger.LogInfo($"Expedition ambusher placement: {ambusherCount}/{enemyCount} design slots "
                    + "assigned height within their tactical group; flank sides and native fallback slots retained.");
            }
            expectedSpawnSlots.Clear();
            for (var i = 0; i < enemyCount; i++)
                expectedSpawnSlots.Add((proposed[i], expectedNames[i], deploymentRoles[i]));
            SpawnOrderVerified = false;
            ActivateMarkers(mode.teams[player].spawnPoints, nativeFriendly, friendlyIndices);
            ActivateMarkers(mode.teams[1 - player].spawnPoints, enemy, Enumerable.Range(0, enemyCount).ToArray());
            for (var i = 0; i < enemyCount; i++)
            {
                if (!plan.Placed[i]) continue;
                moved.Add((enemy[i], enemy[i].position, enemy[i].rotation));
                enemy[i].position = proposed[i];
                // Every enemy marker faces the friendly deployment centre; an
                // ambusher therefore starts the battle already on its bearing.
                var forward = friendlyCenter - proposed[i];
                forward.y = 0f;
                enemy[i].rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
                if (ambusherFlags[i])
                {
                    var toPlayer = friendlyCenter - proposed[i];
                    toPlayer.y = 0f;
                    var facing = toPlayer.sqrMagnitude > .01f
                        ? Vector3.Angle(enemy[i].forward, toPlayer) : 0f;
                    Plugin.Logger.LogInfo($"Expedition ambusher: enemy slot {i + 1}; "
                        + $"design='{expectedNames[i]}'; source={ambusherSources[i]}; "
                        + $"height={(proposed[i].y - friendlyCenter.y):N1} m above player spawn; "
                        + $"facing={facing:N0} deg to player.");
                }
            }
            if (friendlyRelocated)
            {
                // Orient relocated friendly hulls directly toward the actual placed enemy centroid.
                var placedEnemyCenter = Vector3.zero;
                for (var i = 0; i < enemyCount; i++) placedEnemyCenter += proposed[i];
                placedEnemyCenter /= enemyCount;
                for (var i = 0; i < friendly.Length; i++)
                {
                    var look = placedEnemyCenter - friendly[i].position;
                    look.y = 0f;
                    if (look.sqrMagnitude > 1f)
                        friendly[i].rotation = Quaternion.LookRotation(look.normalized, Vector3.up);
                }
            }
            Physics.SyncTransforms();
            var distances = arc.SelectMany(point => anchors.Select(anchor => System.Numerics.Vector2.Distance(point, anchor.Position))).ToArray();
            var actualRange = distances.Min().ToString("N0") + "-"
                + distances.Max().ToString("N0") + " m";
            Status = mapName + ": " + selectedPattern + " stage " + plan.Stage
                + " placed " + plan.PlacedCount + "/" + enemyCount + " - " + actualRange;
            var flanks = CampaignSpecialSpawnPlanner.FlankSummary(plan, anchors[0].Position);
            Plugin.Logger.LogInfo(FormattableString.Invariant(
                $"Expedition spawn: pattern={selectedPattern} stage={plan.Stage} placed={plan.PlacedCount}/{enemyCount} flankLeft={flanks.Left} flankRight={flanks.Right} bearingL={flanks.BearingLeft:0.0} bearingR={flanks.BearingRight:0.0}"));
            Plugin.Logger.LogInfo($"Expedition {mapName} formation APPLIED: requested={requestedRange.Label}; "
                + $"mapFitted={fittedRange.Label}; actualPlaced={actualRange}; original centers={originalGap:N1} m; "
                + $"cover={withCover}; terrainProbes={terrainProbes}; sightRays={sightRays}; {diagnostics}.");
            if (plan.Stage == 5)
                Plugin.Logger.LogWarning($"Expedition spawn native slots: "
                    + string.Join(",", Enumerable.Range(0, enemyCount).Where(i => !plan.Placed[i]).Select(i => i + 1))
                    + $"; safe relocated groups retained; lastGround={groundFailure}; lastCover={coverFailure}; "
                    + "native fallback terrain/range remain unverified.");
        }
        catch (Exception ex)
        {
            RestoreMarkers();
            if (directedPlan != null) DirectedFailure = "Directed placement unavailable; no unsafe spawn allowed.";
            Status = mapName + ": spawn adapter unavailable (native layout)";
            Plugin.Logger.LogWarning($"Expedition {mapName} spawn adapter unavailable before placement (native layout): " + ex.Message);
        }
    }

    private static Transform[] Markers(SpawnLocator locator)
    {
        var points = locator?.TryCast<SpawnPoints>();
        if (points == null || points.randomOnConnectingLines || points.transform.childCount == 0
            || points.transform.childCount > 128 || points.MaxSpawn != points.transform.childCount)
            throw new InvalidOperationException("the native spawn locator is not a supported discrete marker layout");
        return Enumerable.Range(0, points.transform.childCount).Select(points.transform.GetChild).ToArray();
    }

    // Actual spawned position/design/role comparison against the planned marker
    // slot. This reads only the real spawned hulls; it never reads a hidden target
    // transform and never teleports a vehicle.
    internal static bool VerifySpawnedEnemies(IReadOnlyList<(Vector3 Position, string Name)> spawned)
    {
        var expected = expectedSpawnSlots.Select(slot => new SpawnPlanSlot(
            new System.Numerics.Vector2(slot.Position.x, slot.Position.z),
            slot.Name,
            slot.Role)).ToArray();
        var observed = spawned.Select(item => new SpawnObservation(
            new System.Numerics.Vector2(item.Position.x, item.Position.z),
            item.Name)).ToArray();
        if (!CampaignSpawnVerification.Verify(expected, observed, roleNames, out var error))
        {
            Plugin.Logger.LogWarning(
                $"Expedition spawn verification failed: {error}; role lanes will be neutral.");
            SpawnOrderVerified = false;
            return false;
        }
        SpawnOrderVerified = true;
        Plugin.Logger.LogInfo($"Expedition spawn verification: {expected.Length} actual hulls matched planned marker position/design/role order; roles remain active.");
        return true;
    }
    private static Vector3 Center(Transform[] markers)
    {
        var center = Vector3.zero;
        foreach (var marker in markers) center += marker.position;
        return center / markers.Length;
    }
    private static float NativeClearance(Transform marker, Func<bool> spendProbe)
    {
        if (!spendProbe()) throw new InvalidOperationException("spawn terrain-probe limit reached");
        var hit = Surface(marker.position);
        var clearance = marker.position.y - hit.point.y;
        if (!float.IsFinite(clearance) || clearance > 12f)
            throw new InvalidOperationException("original marker clearance is outside the supported trial range");
        return Math.Max(1f, clearance);
    }
    private static RaycastHit Surface(Vector3 position)
    {
        if (!Physics.Raycast(position + Vector3.up * 500f, Vector3.down, out var hit, 1000f, ~0, QueryTriggerInteraction.Ignore)
            || hit.collider?.TryCast<TerrainCollider>() == null)
            throw new InvalidOperationException("original spawn-marker terrain could not be measured");
        return hit;
    }
    private static System.Numerics.Vector2 Horizontal(Vector3 p) => new(p.x, p.z);
    private static string FormatPosition(Vector3 p) => $"({p.x:N0}, {p.z:N0})";
    private static System.Numerics.Vector3 Numeric(Vector3 p) => new(p.x, p.y, p.z);
    private static Vector3 Native(System.Numerics.Vector3 p) => new(p.X, p.Y, p.Z);
    private static int Count(TeamDefinition team)
    {
        var total = 0;
        foreach (var entry in team.Units ?? throw new InvalidOperationException("native lineup is unavailable"))
        {
            if (entry.Key == null || entry.Value == null || entry.Value.Count < 1)
                throw new InvalidOperationException("native lineup contains an invalid quantity");
            total = (int)Math.Min(int.MaxValue, (long)total + entry.Value.Count);
        }
        return total;
    }
    private static void ActivateMarkers(SpawnLocator locator, Transform[] markers, int[] selected)
    {
        var points = locator.TryCast<SpawnPoints>()!;
        originalSelections.Add((points, points.random, points.lastSpawnIndex));
        points.random = false;
        if (selected.Length < markers.Length)
        {
            if (unusedMarkers == null)
            {
                unusedMarkers = new GameObject("Expedition unused spawn markers");
                unusedMarkers.SetActive(false);
            }
            var newlyParked = markers.Where((_, index) => !selected.Contains(index))
                .Select(marker => (Transform: marker, Parent: marker.parent, Index: marker.GetSiblingIndex())).ToArray();
            parked.AddRange(newlyParked);
            foreach (var saved in newlyParked) saved.Transform.SetParent(unusedMarkers.transform, true);
        }
        if (locator.MaxSpawn != selected.Length)
            throw new InvalidOperationException("native locator did not accept the encounter marker count");
        // NextSpawnIndex is (lastSpawnIndex + 1) % childCount and the getter does
        // not consume it. Point the field one before marker 0 so the native
        // sequential spawn pass begins at the first active marker.
        var activeCount = points.transform.childCount;
        if (activeCount != selected.Length || activeCount < 1)
            throw new InvalidOperationException("native locator active marker count is inconsistent");
        points.lastSpawnIndex = activeCount - 1;
        if (points.NextSpawnIndex != 0)
            throw new InvalidOperationException(
                $"native next spawn index is {points.NextSpawnIndex}; expected sequential marker 0");
    }
    private static bool Ground(Vector3 point, float clearance, Func<bool> spendProbe, out Vector3 grounded,
        out string failure)
    {
        grounded = default;
        failure = string.Empty;
        var samples = new SpawnGroundSample[CampaignSpawnSupport.Footprint.Length];
        for (var i = 0; i < samples.Length; i++)
        {
            if (!spendProbe()) { failure = "spawn terrain-probe limit reached"; return false; }
            var offset = CampaignSpawnSupport.Footprint[i];
            var probe = point + new Vector3(offset.X, 0f, offset.Y);
            if (!Physics.Raycast(probe + Vector3.up * 500f, Vector3.down, out var hit, 1000f, ~0,
                    QueryTriggerInteraction.Ignore)
                || hit.collider?.TryCast<TerrainCollider>() == null)
            {
                samples[i] = new SpawnGroundSample(default, default, false);
                continue;
            }
            samples[i] = new SpawnGroundSample(Numeric(hit.point), Numeric(hit.normal), true);
        }

        if (!CampaignSpawnSupport.TryEvaluate(samples, out var center, out var reason))
        {
            failure = reason;
            return false;
        }
        if (samples.Any(sample => !CampaignSpawnWater.Dry(sample.Point, waterVolumes)))
        {
            failure = "spawn footprint intersects authored water";
            return false;
        }
        var centerWorld = Native(center);
        if (!CampaignBattleArea.Contains(centerWorld, 32f))
        {
            failure = "spawn candidate is outside the playable bounds";
            return false;
        }
        var blockers = Physics.OverlapBox(centerWorld + Vector3.up * 2.5f, new Vector3(7f, 2f, 7f),
            Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
        foreach (var collider in blockers)
            if (collider != null && collider.TryCast<TerrainCollider>() == null)
            {
                failure = "spawn candidate collides with a non-terrain collider";
                return false;
            }
        grounded = centerWorld + Vector3.up * clearance;
        return true;
    }
    private static void RestoreMarkers()
    {
        foreach (var saved in moved)
            if (saved.Transform != null)
            {
                saved.Transform.position = saved.Position;
                saved.Transform.rotation = saved.Rotation;
            }
        moved.Clear();
        foreach (var selection in originalSelections)
            if (selection.Points != null)
            {
                selection.Points.random = selection.Random;
                selection.Points.lastSpawnIndex = selection.LastSpawnIndex;
            }
        originalSelections.Clear();
        foreach (var saved in parked.OrderBy(x => x.Index))
            if (saved.Transform != null && saved.Parent != null)
            {
                saved.Transform.SetParent(saved.Parent, true);
                saved.Transform.SetSiblingIndex(saved.Index);
            }
        parked.Clear();
        if (unusedMarkers != null) UnityEngine.Object.Destroy(unusedMarkers);
        unusedMarkers = null;
        expectedSpawnSlots.Clear();
        SpawnOrderVerified = false;
    }
    private static void CaptureWater()
    {
        waterVolumes.Clear();
        // Unity's built-in Water layer plus the scene's own configured mask.
        // Only reads fields and renderer bounds; no water simulation or hooks.
        var waterMask = 1 << 4;
        foreach (var manager in UnityEngine.Object.FindObjectsOfType<NatureManufacture.Underwater.UnderwaterManager>())
            if (manager != null && manager.gameObject.activeInHierarchy) waterMask |= manager.waterLayer.value;
        foreach (var renderer in UnityEngine.Object.FindObjectsOfType<Renderer>())
        {
            if (renderer == null || !renderer.gameObject.activeInHierarchy
                || renderer.gameObject.scene.name != mapName || (waterMask & (1 << renderer.gameObject.layer)) == 0) continue;
            var bounds = renderer.bounds;
            waterVolumes.Add(new SpawnWaterVolume(Numeric(bounds.min), Numeric(bounds.max)));
        }
        Plugin.Logger.LogInfo($"Expedition spawn water: {waterVolumes.Count} authored water bounds; all nine footprint samples checked.");
    }
    internal static void Release()
    {
        RestoreMarkers();
        directedPlan = null; directedDesignName = null; directedUnitIds = null; DirectedFailure = null;
        CampaignBattleArea.Release();
        configPointer = IntPtr.Zero;
        layoutIdentity = string.Empty;
        mapName = string.Empty;
        specialPattern = null;
        roleNames = null;
        ambusherDesigns = null;
        spawnRange = CampaignSpawnRange.Default;
        spawnEraIndex = -1;
        waterVolumes.Clear();
        Status = "Native spawn layout";
    }
}

[HarmonyPatch(typeof(DeathmatchGameMode), nameof(DeathmatchGameMode.SetupGame))]
internal static class CampaignSpawnTrialPatch
{
    static bool Prefix(DeathmatchGameMode __instance, ref Il2CppSystem.Threading.Tasks.Task __result)
    {
        CampaignSpawnTrial.Apply(__instance);
        if (CampaignSpawnTrial.DirectedFailure == null) return true;
        __result = Il2CppSystem.Threading.Tasks.Task.CompletedTask;
        try { CustomBattleHostSpike.CampaignStartFailed?.Invoke(CampaignSpawnTrial.DirectedFailure); } catch { }
        return false;
    }
}
#endif
