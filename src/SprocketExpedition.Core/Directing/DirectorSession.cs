using System.Diagnostics;
using SprocketExpedition.Core.Encounters;
using SprocketExpedition.Core.Run;

namespace SprocketExpedition.Core.Directing;

// All provider execution, including synchronous work before its first await, is
// off the caller's thread. Late/uncancellable providers cannot replace pinned cards.
public sealed class DirectorSession
{
    private readonly DirectorRegistration? registration;
    private readonly CatalogueDefinition definition;
    private readonly CatalogueOptions catalogueOptions;
    private readonly Action<string>? log;
    private sealed class Pending
    {
        internal readonly Stopwatch Watch = Stopwatch.StartNew();
        internal readonly CancellationTokenSource Cancel = new();
        internal Task<IReadOnlyList<EncounterPlan>> Work = null!;
        internal Task<IReadOnlyList<EncounterPlan>>? Previous;
        internal bool Refreshed;
        internal IReadOnlyList<EncounterPlan>? Pinned;
    }
    private readonly Dictionary<(string Run, int Round, int Roll), Pending> pending = new();
    private double TimeoutSeconds => Math.Clamp(double.IsFinite(registration?.Options.TimeoutSeconds ?? 90)
        ? registration?.Options.TimeoutSeconds ?? 90 : 90, .01, 300);
    public DirectorSession(CatalogueDefinition definition, CatalogueOptions catalogueOptions,
        DirectorRegistration? registration, Action<string>? log = null)
    { this.definition = definition; this.catalogueOptions = catalogueOptions; this.registration = registration; this.log = log; }

    private static (string, int, int) Key(DirectorContext c) => (c.Request.RunId, c.Request.Round, c.Request.OfferRoll);
    public Task<IReadOnlyList<EncounterPlan>> Prepare(DirectorContext context)
    {
        lock (pending)
        {
            if (!pending.TryGetValue(Key(context), out var item))
            {
                item = new();
                pending.Add(Key(context), item);
                item.Work = Task.Run(() => Generate(context, TimeSpan.FromSeconds(TimeoutSeconds), item.Cancel.Token));
            }
            return item.Work;
        }
    }
    // A result refresh shares the original deadline. The earlier completed answer
    // remains usable while the refreshed request runs; selection never awaits either.
    public void Refresh(DirectorContext context)
    {
        lock (pending)
        {
            if (!pending.TryGetValue(Key(context), out var item)) { _ = Prepare(context); return; }
            var remaining = TimeSpan.FromSeconds(TimeoutSeconds) - item.Watch.Elapsed;
            if (item.Pinned != null || item.Refreshed || remaining.TotalSeconds < 5) return;
            item.Refreshed = true;
            item.Previous = item.Work;
            // Do not cancel the earlier request: it may finish first and remain useful.
            item.Work = Task.Run(() => Generate(context, remaining, item.Cancel.Token));
            DirectedPlanPolicy.SafeLog(log, $"Expedition director: round {context.Request.Round} history refreshed within original deadline");
        }
    }
    public IReadOnlyList<EncounterPlan> TakeReady(DirectorContext context)
    {
        lock (pending)
        {
            pending.TryGetValue(Key(context), out var item);
            if (item?.Pinned != null) return item.Pinned;
            var completed = new[] { item?.Work, item?.Previous }.Where(t => t?.IsCompletedSuccessfully == true)
                .Select(t => t!.Result).FirstOrDefault(p => p.Any(x => x.Extras?.Directed?.Fallback == false || x.Extras?.Directed?.FallbackReason == "invalid card"));
            IReadOnlyList<EncounterPlan> plans;
            if (completed != null)
            {
                // Era/economy can change at the battle boundary. Pin to the actual
                // request rather than the estimate captured at combat start.
                plans = DirectedPlanPolicy.Create(new() { Cards = completed.Select(p => p.Extras!.Directed!.Card).ToArray() },
                    context.Request, definition, registration?.Options ?? new(), log, catalogueOptions, fleet: DirectedFleetPolicy.Describe(context));
                plans = plans.Select((p, i) => DirectedPlanPolicy.Identify(p with { Extras = p.Extras! with
                    { Directed = p.Extras!.Directed! with { Fallback = p.Extras.Directed.Fallback || completed[i].Extras!.Directed!.Fallback,
                        FallbackReason = p.Extras.Directed.FallbackReason ?? completed[i].Extras!.Directed!.FallbackReason } } }, context.Request, definition, i)).ToArray();
                if (!DirectedPlanPolicy.Validate(context.Request, plans, definition).IsValid)
                    plans = Fallback(context, "invalid plan");
            }
            else
            {
                var reason = item?.Work.IsCompletedSuccessfully == true
                    ? item.Work.Result.First().Extras!.Directed!.FallbackReason ?? "unavailable" : "not ready";
                plans = Fallback(context, reason);
                DirectedPlanPolicy.SafeLog(log, $"Expedition director: round {context.Request.Round} -> fallback: {reason} (selection never waits)");
            }
            if (item != null)
            {
                item.Pinned = plans;
                // Provider cancellation callbacks are third-party work too.
                _ = Task.Run(() => { try { item.Cancel.Cancel(); } catch { } });
            }
            else pending.Add(Key(context), new() { Pinned = plans, Work = Task.FromResult(plans) });
            DirectedPlanPolicy.SafeLog(log, $"Expedition director: round {context.Request.Round} picked "
                + (plans.All(p => p.Extras!.Directed!.Fallback == false) ? "ready answer" : "fallback")
                + $" ({plans.Count} cards; selection never waits)");
            return plans;
        }
    }
    private async Task<IReadOnlyList<EncounterPlan>> Generate(DirectorContext context, TimeSpan budget, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        var status = "ok";
        IReadOnlyList<EncounterPlan> plans;
        try
        {
            if (registration == null) throw new DirectorFailure("unavailable");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(budget);
            var work = Task.Run(() => registration.Director.DirectAsync(context, timeout.Token));
            // Observe a provider that faults after the timeout too.
            _ = work.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            var answer = await work.WaitAsync(timeout.Token).ConfigureAwait(false);
            if (answer == null) throw new DirectorFailure("no answer");
            plans = DirectedPlanPolicy.Create(answer, context.Request, definition, registration.Options, log, catalogueOptions, fleet: DirectedFleetPolicy.Describe(context));
            var valid = DirectedPlanPolicy.Validate(context.Request, plans, definition);
            if (!valid.IsValid) throw new DirectorFailure("invalid plan");
            try { (registration.Director as IDirectorCardLibrary)?.Accepted(context, plans, definition); }
            catch { DirectedPlanPolicy.SafeLog(log, "Expedition director: card library unavailable"); }
        }
        catch (Exception ex)
        {
            var reason = ex is OperationCanceledException or TimeoutException
                ? (cancellationToken.IsCancellationRequested ? "cancelled" : "timeout")
                : ex is DirectorFailure failure ? failure.Reason : "invalid response or provider exception";
            status = "fallback: " + reason;
            plans = Fallback(context, reason);
        }
        DirectedPlanPolicy.SafeLog(log, $"Expedition director: round {context.Request.Round} -> {status} "
            + $"({watch.ElapsedMilliseconds} ms, {plans.Count} cards, {plans.Sum(p => 1 + p.Enemies.Sum(e => e.Count) + p.Extras!.Directed!.Card.Allies.Sum(a => a.Count))} tanks)");
        return plans;
    }
    private IReadOnlyList<EncounterPlan> Fallback(DirectorContext context, string reason)
    {
        return DirectedPlanPolicy.CreateFallbacks(context.Request, definition, catalogueOptions,
            registration?.Options ?? new(), reason, log, DirectedFleetPolicy.Describe(context));
    }

    private sealed class DirectorFailure : Exception
    { internal string Reason { get; } internal DirectorFailure(string reason) => Reason = reason; }
}
