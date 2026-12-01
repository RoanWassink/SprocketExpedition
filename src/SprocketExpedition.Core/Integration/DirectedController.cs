using System.Text;
using System.Text.Json;
using SprocketExpedition.Core.Directing;
using SprocketExpedition.Core.Run;

namespace SprocketExpedition.Core.Integration;

public sealed partial class ExpeditionController
{
    private DirectorSession? directorSession;
    private readonly Func<IReadOnlyList<DirectorTank>>? directorPool;
    private readonly Func<string?>? directorStatistics;
    private readonly Func<string>? directorNotes;

    private DirectorContext DirectorContext(bool nextRound = false)
    {
        var snapshot = RequireEngine().Snapshot!;
        var request = new OfferRequest(snapshot.RunId, snapshot.Seed, snapshot.Round, snapshot.BlockIndex,
            snapshot.EraSchedule[snapshot.EraIndex], new(RunDirector.OfferBaseBudget(snapshot), snapshot.CostUnitId),
            snapshot.PendingSupplyPoints, snapshot.CatalogueVersion) { RulesVersion = 8, OfferRoll = snapshot.Rewards!.OfferRoll };
        var settings = _difficulty?.Invoke() ?? Encounters.DifficultySettings.Default;
        var limits = ResolveTeamLimits();
        if (settings.IsValid) request = request with { EnemyBudgetMultiplier = settings.EnemyBudgetMultiplier,
            EraProgressionEnabled = settings.EraProgressionEnabled };
        if (limits.MaxEnemies is not null || limits.MaxFriendlies is not null)
            request = request with { MaxEnemies = limits.MaxEnemies, MaxFriendlies = limits.MaxFriendlies };
        var pool = directorPool?.Invoke() ?? _catalogue.Definition.Eras.SelectMany(e => e.Enemies)
            .Select(e => new DirectorTank(e.Blueprint.LocalId, e.Blueprint.LocalId, e.Blueprint.Era.NativeId,
                e.CheckedPrice.Value, e.Role.ToString(), e.MassKg)).ToArray();
        if (nextRound)
        {
            var nextBlock = snapshot.WinsInBlock == 3 ? snapshot.BlockIndex + 1 : snapshot.BlockIndex;
            var nextEra = Math.Min(nextBlock, snapshot.EraSchedule.Count - 1);
            request = request with { Round = snapshot.Round + 1, Block = nextBlock, Era = snapshot.EraSchedule[nextEra] };
        }
        return new(snapshot, request, pool,
            _catalogue.Definition.Eras.SelectMany(e => e.Maps).Select(m => m.MapId).Distinct().ToArray(),
            snapshot.DirectorHistory ?? Array.Empty<DirectedHistory>(), PlayerDesignSummary(), SafeNotes()
                + (nextRound ? "\nBattle in progress: prepare the next round using the current state; outcome is not yet known." : ""));
    }
    private string SafeNotes() { try { return directorNotes?.Invoke() ?? ""; } catch { return ""; } }
    private string? PlayerDesignSummary()
    {
        try
        {
            if (_blueprint?.Bytes == null) return null;
            // Blueprint JSON is data (design/crew/ammunition); never execute it.
            using var document = JsonDocument.Parse(_blueprint.Bytes);
            var root = document.RootElement;
            var header = root.TryGetProperty("header", out var h) ? h : default(JsonElement?);
            var weapons = root.TryGetProperty("blueprints", out var b) ? b.EnumerateArray()
                .Where(x => x.TryGetProperty("type", out var type) && (type.GetString() is "cannon" or "shell" or "ammunition" or "ammoRack"))
                .ToArray() : Array.Empty<JsonElement>();
            return JsonSerializer.Serialize(new { snapshotHash = _blueprint.SnapshotHash, header, weapons });
        }
        catch { return null; }
    }
    private void PrefetchDirector(bool combatStarted = false, bool resultKnown = false)
    {
        try
        {
            if (Snapshot?.SchemaVersion != 8) return;
            if (!combatStarted && Snapshot is not { Offers.Count: 0, Phase: RunPhase.Building or RunPhase.ChoosingEncounter }) return;
            directorSession ??= new(_catalogue.Definition, _catalogue.Options, RoundDirectorRegistry.Current, _testPoolLog);
            var context = DirectorContext(combatStarted);
            if (resultKnown) directorSession.Refresh(context);
            else _ = directorSession.Prepare(context);
        }
        catch { DirectedPlanPolicy.SafeLog(_testPoolLog, "Expedition director: context unavailable; fallback at card selection"); }
    }
    private async Task<bool> PinDirectedOffersAsync(CancellationToken token)
    {
        var context = DirectorContext();
        directorSession ??= new(_catalogue.Definition, _catalogue.Options, RoundDirectorRegistry.Current, _testPoolLog);
        token.ThrowIfCancellationRequested();
        var plans = directorSession.TakeReady(context);
        var restored = _catalogue.RestoreOffers(context.Request, plans);
        if (!restored.IsSuccess) throw new InvalidOperationException("Directed plan could not be pinned.");
        var result = RequireEngine().SetOffers(plans, new(context.Request.AvailableBudget, context.Request.EnemyBudgetMultiplier)
            { BaseDifficulty = context.Request.EnemyBudgetMultiplier, EraProgression = context.Request.EraProgressionEnabled });
        if (!result.IsAccepted) throw new InvalidOperationException(result.Reason);
        var saved = await SaveAsync("directed offer generation", token);
        if (saved && Snapshot?.SelectedOfferId is { } selected)
        {
            try { (RoundDirectorRegistry.Current?.Director as IDirectorCardLibrary)?.Picked(context, plans.Single(p => p.OfferId == selected), _catalogue.Definition); }
            catch { DirectedPlanPolicy.SafeLog(_testPoolLog, "Expedition director: card library pick unavailable"); }
        }
        return saved;
    }
    private void RecordDirectedResult(RunSnapshot before, EncounterResult result, double seconds)
    {
        if (before.SchemaVersion != 8) return;
        string? stats = null;
        try { stats = directorStatistics?.Invoke(); } catch { }
        RequireEngine().RecordDirectorHistory(new(result.Attempt, result.Plan, result.Outcome, before.ConfirmedDesign,
            seconds, result.EnemiesDestroyed, result.FriendliesLost, stats, PlayerDesignSummary(), SafeNotes())
            { Cards = before.Offers });
    }
}
