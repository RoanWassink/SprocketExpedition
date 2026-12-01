using System.Text.Json;
using SprocketExpedition.Core.Run;

namespace SprocketExpedition.Core.Directing;

public sealed record DirectorFleet(decimal Ceiling, decimal? PlayerPrice, int MaximumIncludingPlayer,
    int AllowedAllies, IReadOnlyList<DirectedUnit> DefaultAllies, IReadOnlyList<DirectorTank> AvailableDesigns);

public static class DirectedFleetPolicy
{
    // Refers to the immutable player snapshot, never a pool design with a similar name.
    public const string PlayerBlueprintId = "$player";

    public static DirectorFleet Describe(DirectorContext context)
    {
        var run = context.Run;
        var rewards = run.Rewards ?? new RewardState { Version = 7 };
        decimal? price = run.ConfirmedDesign?.Cost.Value;
        if (price == null && context.PlayerDesign != null)
        {
            // Early preparation has a native starter quote before ConfirmDesign.
            try
            {
                using var document = JsonDocument.Parse(context.PlayerDesign);
                if (document.RootElement.TryGetProperty("Price", out var value) && value.TryGetDecimal(out var quoted)) price = quoted;
            }
            catch (JsonException) { }
        }
        var baseBudget = RunDirector.OfferBaseBudget(run);
        var fleet = RewardRules.Fleet(rewards, baseBudget, price is > 0 ? price.Value : decimal.MaxValue);
        var defaults = new List<DirectedUnit>();
        if (price is > 0 && fleet.Total > 0)
        {
            // Exactly v7's CreateEncounterRequest: one optional lend-lease tank;
            // all other paid/free slots use the player's own frozen blueprint.
            var reinforcement = rewards.Active.Where(item => item.Kind is RewardKind.LendLease or RewardKind.CapturedPrototype)
                .FirstOrDefault(item => item.BlueprintId != null && fleet.Total > 1);
            if (reinforcement != null && context.Pool.Any(t => t.Id == reinforcement.BlueprintId))
                defaults.Add(new() { BlueprintId = reinforcement.BlueprintId!, DistanceMetres = 100 });
            var copies = fleet.Total - 1 - defaults.Count;
            if (copies > 0) defaults.Insert(0, new() { BlueprintId = PlayerBlueprintId, Count = copies, DistanceMetres = 100 });
        }
        var designs = new List<DirectorTank>();
        if (price is > 0) designs.Add(new(PlayerBlueprintId, "Player design (frozen snapshot)", context.Request.Era.NativeId, price.Value, "PlayerCopy"));
        designs.AddRange(context.Pool.Where(t => rewards.Active.Any(item =>
            item.Kind is RewardKind.LendLease or RewardKind.CapturedPrototype && item.BlueprintId == t.Id)));
        return new(fleet.EffectiveBudget, price, Math.Min(fleet.MaximumAllies, BattleTeamLimits.FriendlyIncludingPlayer),
            Math.Max(0, fleet.Total - 1), defaults, designs);
    }
}
