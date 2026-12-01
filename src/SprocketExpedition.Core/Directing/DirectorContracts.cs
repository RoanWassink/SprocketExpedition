using SprocketExpedition.Core.Run;
using SprocketExpedition.Core.Encounters;

namespace SprocketExpedition.Core.Directing;

// Managed data only. Providers never receive Unity objects or an adapter.
public interface IRoundDirector
{
    Task<DirectedRound?> DirectAsync(DirectorContext context, CancellationToken cancellationToken);
}

// Optional managed observer. Implementations must enqueue selection work and contain failures.
public interface IDirectorCardLibrary
{
    void Accepted(DirectorContext context, IReadOnlyList<EncounterPlan> plans, CatalogueDefinition definition);
    void Picked(DirectorContext context, EncounterPlan plan, CatalogueDefinition definition);
}

public sealed record DirectorOptions(int MaxTanksPerBattle = BattleTeamLimits.Total, bool EnforceDesignCaps = false,
    bool EnforceThreatCeiling = false, double TimeoutSeconds = 90);

public sealed record DirectorRegistration(IRoundDirector Director, DirectorOptions Options);
public static class RoundDirectorRegistry
{
    private static DirectorRegistration? current;
    public static DirectorRegistration? Current => Volatile.Read(ref current);
    public static void Register(IRoundDirector director, DirectorOptions? options = null) =>
        Interlocked.Exchange(ref current, new(director ?? throw new ArgumentNullException(nameof(director)), options ?? new()));
    public static void Unregister(IRoundDirector director)
    {
        var registration = Current;
        if (ReferenceEquals(registration?.Director, director)) Interlocked.CompareExchange(ref current, null, registration);
    }
}

public sealed record DirectorTank(string Id, string Name, string Era, decimal Price, string Role,
    int? MassKg = null, string? Date = null, double? CalibreMm = null, string? Ammunition = null)
{
    public bool Reserve { get; init; }
}
public sealed record DirectorContext(RunSnapshot Run, OfferRequest Request, IReadOnlyList<DirectorTank> Pool,
    IReadOnlyList<string> Maps, IReadOnlyList<DirectedHistory> History, string? PlayerDesign, string Notes);
public sealed record DirectedHistory(AttemptIdentity Attempt, EncounterPlan Plan, EncounterOutcome Outcome,
    RunDesignState? Design, double DurationSeconds, int? EnemiesDestroyed, int? FriendliesLost,
    string? BattleStatistics, string? PlayerDesign, string Notes)
{
    public IReadOnlyList<EncounterPlan> Cards { get; init; } = Array.Empty<EncounterPlan>();
}

public sealed record DirectedRound
{
    public IReadOnlyList<DirectedCard> Cards { get; init; } = new[] { new DirectedCard() };
}
public sealed record DirectedCard
{
    public string Title { get; init; } = "Directed encounter";
    public string Briefing { get; init; } = "";
    public string RuleText { get; init; } = "";
    public string? MapId { get; init; }
    public EncounterRisk Risk { get; init; } = EncounterRisk.Standard;
    public string Formation { get; init; } = "Line";
    public IReadOnlyList<DirectedUnit> Enemies { get; init; } = Array.Empty<DirectedUnit>();
    public IReadOnlyList<DirectedUnit> Allies { get; init; } = Array.Empty<DirectedUnit>();
    public string? AlliesMode { get; init; }
    public int SupplyReward { get; init; } = 1;
    public IReadOnlyList<RewardItem> Rewards { get; init; } = Array.Empty<RewardItem>();
    public string? BossBlueprintId { get; init; }
    public string? BossCharacter { get; init; }
    public string? Rival { get; init; }
}
public sealed record DirectedUnit
{
    public string BlueprintId { get; init; } = "";
    public int Count { get; init; } = 1;
    // Clockwise relative to the native player-to-enemy axis; 180 is behind.
    public double BearingDegrees { get; init; }
    public double DistanceMetres { get; init; } = 800;
}
public sealed record DirectedPlanData(DirectedCard Card, int MaxTanksPerBattle, bool Fallback, string? FallbackReason);
