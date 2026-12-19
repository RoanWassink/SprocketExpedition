using System.Text.Json;
using SprocketExpedition.Core.Encounters;
using SprocketExpedition.Core.Run;

namespace SprocketExpedition.Core.Directing;

public static class DirectedPlanPolicy
{
    public static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;

    public static IReadOnlyList<EncounterPlan> Create(DirectedRound round, OfferRequest request,
        CatalogueDefinition definition, DirectorOptions options, Action<string>? warn = null, CatalogueOptions? catalogueOptions = null, bool recoverCards = true, DirectorFleet? fleet = null)
    {
        if (round.Cards == null || round.Cards.Count is < 1 or > 5) throw new ArgumentException("card count");
        var maxEnemies = request.MaxEnemies is >= 3 and <= BattleTeamLimits.Enemies
            ? request.MaxEnemies.Value : BattleTeamLimits.Enemies;
        var maxFriendlies = request.MaxFriendlies is >= 1 and <= BattleTeamLimits.FriendlyIncludingPlayer
            ? request.MaxFriendlies.Value : BattleTeamLimits.FriendlyIncludingPlayer;
        var max = Math.Min(Math.Clamp(options.MaxTanksPerBattle, 1, BattleTeamLimits.Total), maxFriendlies + maxEnemies);
        var pool = definition.Eras.SelectMany(e => e.Enemies).GroupBy(e => e.Blueprint.LocalId)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var maps = definition.Eras.Single(e => e.Era == request.Era).Maps;
        var result = new List<EncounterPlan>();
        foreach (var original in round.Cards)
        {
            var input = original;
            var index = result.Count;
            var path = $"$.Cards[{index}]";
            try
            {
                if (input == null) throw new ArgumentException("null card");
                var auto = input.AlliesMode == "v7" || (input.AlliesMode != "none" && (input.Allies == null || input.Allies.Count == 0));
                if (input.AlliesMode == "none")
                {
                    input = input with { Allies = Array.Empty<DirectedUnit>() };
                    SafeLog(warn, $"Expedition director: {path}.AlliesMode=none; explicit solo encounter");
                }
                else if (auto && fleet != null)
                {
                    input = input with { Allies = fleet.DefaultAllies, AlliesMode = "v7" };
                    SafeLog(warn, $"Expedition director: {path}.Allies -> v7 fleet: {fleet.AllowedAllies} allies; ceiling={fleet.Ceiling}; playerPrice={fleet.PlayerPrice}");
                }
                var raw = TrimTeams(input, path, warn, maxEnemies, maxFriendlies);
                var remaining = max - 1; // The player's tank counts toward the technical limit.
                decimal spent = 0;
                var counts = new Dictionary<string, int>(StringComparer.Ordinal);
                IReadOnlyList<DirectedUnit> Units(IReadOnlyList<DirectedUnit>? units, string field)
                {
                    var accepted = new List<DirectedUnit>();
                    foreach (var (unit, unitIndex) in (units ?? Array.Empty<DirectedUnit>()).Select((u, i) => (u, i))
                        .OrderByDescending(pair => pair.u?.BlueprintId == raw.BossBlueprintId))
                    {
                        if (unit == null || unit.Count <= 0) continue;
                        if (field == "Allies" && unit.BlueprintId == DirectedFleetPolicy.PlayerBlueprintId)
                        {
                            var copies = Math.Min(unit.Count, remaining);
                            if (copies != unit.Count) SafeLog(warn, $"Expedition director: adjusted {path}.{field}[{unitIndex}].Count {unit.Count}->{copies} (configured limits)");
                            if (copies > 0)
                            {
                                accepted.Add(unit with { Count = copies,
                                    BearingDegrees = double.IsFinite(unit.BearingDegrees) ? ((unit.BearingDegrees % 360) + 360) % 360 : 0,
                                    DistanceMetres = double.IsFinite(unit.DistanceMetres) ? Math.Clamp(unit.DistanceMetres, 0, 100000) : 100 });
                                remaining -= copies;
                            }
                            continue;
                        }
                        if (!pool.TryGetValue(unit.BlueprintId ?? "", out var tank))
                        { SafeLog(warn, $"Expedition director: {path}.{field}[{unitIndex}].BlueprintId unknown pool ID dropped"); continue; }
                        var n = Math.Min(unit.Count, remaining);
                        if ((field == "Enemies" || raw.AlliesMode != "v7") && options.EnforceDesignCaps && tank.MaxPerBattle is { } cap)
                            n = Math.Min(n, Math.Max(0, cap - counts.GetValueOrDefault(unit.BlueprintId!)));
                        if ((field == "Enemies" || raw.AlliesMode != "v7") && options.EnforceThreatCeiling)
                            n = Math.Min(n, (int)Math.Min(128m, Math.Max(0m, decimal.Floor(
                                (request.AvailableBudget.Value - spent) / tank.CheckedPrice.Value))));
                        if (n != unit.Count) SafeLog(warn, $"Expedition director: adjusted {path}.{field}[{unitIndex}].Count {unit.Count}->{n} (configured limits)");
                        if (n < 1) continue;
                        remaining -= n;
                        spent = checked(spent + tank.CheckedPrice.Value * n);
                        counts[unit.BlueprintId!] = counts.GetValueOrDefault(unit.BlueprintId!) + n;
                        var bearing = double.IsFinite(unit.BearingDegrees) ? ((unit.BearingDegrees % 360) + 360) % 360 : 0;
                        var distance = double.IsFinite(unit.DistanceMetres) ? Math.Clamp(unit.DistanceMetres, 0, 100000) : 800;
                        accepted.Add(unit with { Count = n, BearingDegrees = bearing, DistanceMetres = distance });
                    }
                    return accepted.ToArray();
                }
                var enemies = Units(raw.Enemies, "Enemies");
                var allies = Units(raw.Allies, "Allies");
                var map = maps.FirstOrDefault(m => m.MapId == raw.MapId) ?? maps.First();
                var rewards = (raw.Rewards ?? Array.Empty<RewardItem>()).Where(r => r != null &&
                    (r.BlueprintId == null || pool.ContainsKey(r.BlueprintId))).Select((r, i) => r with
                    { Id = $"directed.{request.Round}.{request.OfferRoll}.{index}.{i}" }).ToArray();
                RewardRules.Validate(new RewardState { Version = 8, Choices = rewards });
                var boss = enemies.Any(e => e.BlueprintId == raw.BossBlueprintId) ? raw.BossBlueprintId : null;
                var card = raw with { Title = raw.Title ?? "Directed encounter", Briefing = raw.Briefing ?? "",
                    RuleText = raw.RuleText ?? "", Enemies = enemies, Allies = allies, Rewards = rewards,
                    MapId = map.MapId, Risk = Enum.IsDefined(typeof(EncounterRisk), raw.Risk) ? raw.Risk : EncounterRisk.Standard,
                    SupplyReward = Math.Max(0, raw.SupplyReward), BossBlueprintId = boss,
                    BossCharacter = boss == null ? null : NormalizeCharacter(raw.BossCharacter) };
                var mods = enemies.Concat(allies).Where(u => u.BlueprintId != DirectedFleetPolicy.PlayerBlueprintId).SelectMany(u => pool[u.BlueprintId].Blueprint.RequiredMods)
                    .Concat(map.RequiredMods).Distinct().ToArray();
                var placeholder = new RewardItem($"directed.none.{index}", RewardKind.MassProduction, RewardRarity.Common, .25m, 1, 1);
                var plan = new EncounterPlan("", "", request.Round, map.MapId, map.SpawnLayoutIds.First(), request.Era,
                    card.Risk, Aggregate(enemies), card.SupplyReward, mods, request.CatalogueVersion)
                { Extras = new EncounterExtras(8, request.OfferRoll, rewards.FirstOrDefault() ?? placeholder,
                    boss, boss == null ? null : pool[boss].Blueprint.Era.NativeId, card.BossCharacter)
                    { Directed = new(card, max, false, null) } };
                // Index is part of the identity: identical cards and repeated risks are legal.
                var identified = Identify(plan, request, definition, index);
                if (!Validate(request, new[] { identified }, definition).IsValid) throw new ArgumentException("invalid card");
                result.Add(identified);
            }
            catch (Exception ex) when (recoverCards && ex is (ArgumentException or InvalidOperationException or OverflowException))
            {
                SafeLog(warn, $"Expedition director: {path} -> generator fallback (invalid card)");
                result.Add(CreateFallback(request, definition, catalogueOptions ?? new(definition.IsFixture ? ContentQualification.Fixture : ContentQualification.Qualified, false, true),
                    options, index, "invalid card", warn, fleet));
            }
        }
        return result;
    }

    // Director 0.1.6 was compiled against the original three-argument signature.
    public static DirectedCard TrimTeams(DirectedCard card, string path, Action<string>? warn)
        => TrimTeams(card, path, warn, BattleTeamLimits.Enemies, BattleTeamLimits.FriendlyIncludingPlayer);

    // Retain input order, trimming from the tail. Reserve exactly one boss hull
    // before keeping escorts/extras, even when the boss group is last.
    public static DirectedCard TrimTeams(DirectedCard card, string path = "$.Card", Action<string>? warn = null,
        int maxEnemies = BattleTeamLimits.Enemies, int maxFriendlies = BattleTeamLimits.FriendlyIncludingPlayer)
    {
        var enemyCapacity = Math.Clamp(maxEnemies, 1, BattleTeamLimits.Enemies);
        var allyCapacity = Math.Max(0, Math.Clamp(maxFriendlies, 1, BattleTeamLimits.FriendlyIncludingPlayer) - 1);
        IReadOnlyList<DirectedUnit> Trim(IReadOnlyList<DirectedUnit>? units, int capacity, string field, string? boss)
        {
            var source = units ?? Array.Empty<DirectedUnit>();
            var bossIndex = boss == null ? -1 : Enumerable.Range(0, source.Count)
                .FirstOrDefault(i => source[i]?.BlueprintId == boss && source[i].Count > 0, -1);
            var remaining = capacity - (bossIndex >= 0 ? 1 : 0);
            var kept = new List<DirectedUnit>();
            for (var i = 0; i < source.Count; i++)
            {
                var unit = source[i];
                if (unit == null) continue;
                var reserved = i == bossIndex ? 1 : 0;
                var count = Math.Min(Math.Max(0, unit.Count - reserved), remaining) + reserved;
                remaining -= count - reserved;
                if (count != unit.Count) SafeLog(warn, $"Expedition director: adjusted {path}.{field}[{i}].Count {unit.Count}->{count} (team capacity)");
                if (count > 0) kept.Add(unit with { Count = count });
            }
            return kept.ToArray();
        }
        return card with { Enemies = Trim(card.Enemies, enemyCapacity, "Enemies", card.BossBlueprintId),
            Allies = Trim(card.Allies, allyCapacity, "Allies", null) };
    }

    public static EncounterPlan CreateFallback(OfferRequest request, CatalogueDefinition definition,
        CatalogueOptions catalogueOptions, DirectorOptions options, int index, string reason, Action<string>? warn = null, DirectorFleet? fleet = null)
    {
        var legacy = AdventurePlanner.Generate(request with { RulesVersion = 7 }, definition, catalogueOptions);
        return ConvertFallback(legacy[index % legacy.Count], request, definition, catalogueOptions, options, index, reason, warn, fleet);
    }

    public static IReadOnlyList<EncounterPlan> CreateFallbacks(OfferRequest request, CatalogueDefinition definition,
        CatalogueOptions catalogueOptions, DirectorOptions options, string reason, Action<string>? warn = null, DirectorFleet? fleet = null)
    {
        var legacy = AdventurePlanner.Generate(request with { RulesVersion = 7 }, definition, catalogueOptions);
        return legacy.Select((p, i) => ConvertFallback(p, request, definition, catalogueOptions, options, i, reason, warn, fleet)).ToArray();
    }

    private static EncounterPlan ConvertFallback(EncounterPlan p, OfferRequest request, CatalogueDefinition definition,
        CatalogueOptions catalogueOptions, DirectorOptions options, int index, string reason, Action<string>? warn, DirectorFleet? fleet)
    {
        var card = new DirectedCard { Title = p.Extras?.Special?.Title ?? "Expedition encounter",
            Briefing = "Expedition generator", MapId = p.MapId, Risk = p.Risk, SupplyReward = p.SupplyReward,
            Formation = p.Extras?.Special?.Pattern.ToString() ?? "Line",
            Enemies = p.Enemies.Select(e => new DirectedUnit { BlueprintId = e.BlueprintId, Count = e.Count }).ToArray(),
            Rewards = new[] { p.Extras!.Reward }, BossBlueprintId = p.Extras.BossBlueprintId, BossCharacter = p.Extras.BossCharacter };
        var maxEnemies = request.MaxEnemies is >= 3 and <= BattleTeamLimits.Enemies
            ? request.MaxEnemies.Value : BattleTeamLimits.Enemies;
        var maxFriendlies = request.MaxFriendlies is >= 1 and <= BattleTeamLimits.FriendlyIncludingPlayer
            ? request.MaxFriendlies.Value : BattleTeamLimits.FriendlyIncludingPlayer;
        // Generated cards pass through exactly the same trimming and hashing path.
        var generated = Create(new() { Cards = new[] { TrimTeams(card, $"$.Cards[{index}]", warn, maxEnemies, maxFriendlies) } },
            request, definition, options, warn, catalogueOptions, recoverCards: false, fleet: fleet)[0];
        return Identify(generated with { Extras = generated.Extras! with { Directed = generated.Extras!.Directed! with
            { Fallback = true, FallbackReason = reason } } }, request, definition, index);
    }

    public static IReadOnlyList<EnemyUnit> Aggregate(IEnumerable<DirectedUnit> units) => units
        .GroupBy(u => u.BlueprintId, StringComparer.Ordinal).Select(g => new EnemyUnit(g.Key, g.Sum(u => u.Count))).ToArray();
    public static string NormalizeCharacter(string? value) => value?.Replace("The ", "", StringComparison.Ordinal) switch
    { "Fortress" => "The Fortress", "Hunter" => "The Hunter", "Battery" => "The Battery", _ => "The Veteran" };

    public static EncounterPlan Identify(EncounterPlan plan, OfferRequest request, CatalogueDefinition definition, int index)
    {
        var hash = CatalogueHasher.Compute(definition);
        var id = PlanHasher.CreateOfferId(request.RunId, hash, plan) + ".d" + index;
        var identified = plan with { OfferId = id };
        return identified with { PlanHash = PlanHasher.ComputePlanHash(hash, identified) };
    }

    public static bool ValidateStructure(IReadOnlyList<EncounterPlan>? plans, int round, string catalogue, string era, out string reason)
    {
        reason = "Invalid directed plan structure.";
        if (plans == null || plans.Count is < 1 or > 5) return false;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in plans)
        {
            if (p?.Extras is not { RulesVersion: 8, Directed: { } data } || data.Card is not { } c
                || p.Round != round || p.CatalogueVersion != catalogue || p.Era?.NativeId != era
                || string.IsNullOrWhiteSpace(p.OfferId) || !ids.Add(p.OfferId) || string.IsNullOrWhiteSpace(p.PlanHash)
                || string.IsNullOrWhiteSpace(p.MapId) || string.IsNullOrWhiteSpace(p.SpawnLayoutId)
                || p.RequiredMods == null || p.RequiredMods.Any(m => m == null || string.IsNullOrWhiteSpace(m.Id))
                || !Enum.IsDefined(typeof(EncounterRisk), p.Risk) || c.Risk != p.Risk
                || c.MapId != p.MapId || c.SupplyReward != p.SupplyReward || p.SupplyReward < 0
                || c.Title == null || c.Briefing == null || c.RuleText == null
                || c.AlliesMode == "none" && c.Allies?.Count != 0
                || c.Enemies == null || c.Allies == null || c.Rewards == null
                || data.MaxTanksPerBattle is < 1 or > BattleTeamLimits.Total) return false;
            long count = 1;
            foreach (var u in c.Enemies.Concat(c.Allies))
            {
                if (u == null || string.IsNullOrWhiteSpace(u.BlueprintId) || u.Count < 1
                    || !double.IsFinite(u.BearingDegrees) || u.BearingDegrees is < 0 or >= 360
                    || !double.IsFinite(u.DistanceMetres) || u.DistanceMetres is < 0 or > 100000) return false;
                count += u.Count;
            }
            if (count > data.MaxTanksPerBattle
                || 1L + c.Allies.Sum(u => (long)u.Count) > BattleTeamLimits.FriendlyIncludingPlayer
                || c.Enemies.Sum(u => (long)u.Count) > BattleTeamLimits.Enemies || p.Enemies == null
                || JsonSerializer.Serialize(Aggregate(c.Enemies)) != JsonSerializer.Serialize(p.Enemies)
                || c.BossBlueprintId != p.Extras.BossBlueprintId || c.BossCharacter != p.Extras.BossCharacter
                || c.BossBlueprintId != null && !c.Enemies.Any(u => u.BlueprintId == c.BossBlueprintId)) return false;
            try { RewardRules.Validate(new RewardState { Version = 8, Choices = c.Rewards }); }
            catch { return false; }
        }
        reason = "";
        return true;
    }

    public static CatalogueValidationResult Validate(OfferRequest request, IReadOnlyList<EncounterPlan>? plans,
        CatalogueDefinition definition)
    {
        var errors = new List<string>();
        if (!ValidateStructure(plans, request.Round, request.CatalogueVersion, request.Era.NativeId, out var reason))
            return new(new[] { reason });
        var pool = definition.Eras.SelectMany(e => e.Enemies).Select(e => e.Blueprint.LocalId).ToHashSet(StringComparer.Ordinal);
        foreach (var p in plans!)
        {
            var map = definition.Eras.SelectMany(e => e.Maps).FirstOrDefault(m => m.MapId == p.MapId && m.SpawnLayoutIds.Contains(p.SpawnLayoutId));
            if (map == null || p.Extras!.Directed!.Card.Enemies.Any(u => !pool.Contains(u.BlueprintId))
                || p.Extras.Directed.Card.Allies.Any(u => u.BlueprintId != DirectedFleetPolicy.PlayerBlueprintId && !pool.Contains(u.BlueprintId))
                || p.Extras.Directed.Card.Rewards.Any(r => r.BlueprintId != null && !pool.Contains(r.BlueprintId)))
                errors.Add("Directed plan references unavailable pinned content.");
            if (p.Extras!.OfferRoll != request.OfferRoll || PlanHasher.ComputePlanHash(CatalogueHasher.Compute(definition), p) != p.PlanHash)
                errors.Add("Directed plan integrity mismatch.");
        }
        return new(errors);
    }
    internal static void SafeLog(Action<string>? log, string text) { try { log?.Invoke(text); } catch { } }
}
