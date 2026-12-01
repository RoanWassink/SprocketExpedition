#if CAMPAIGN
using System.Text.Json;
using SprocketExpedition.Core;
using SprocketExpedition.Core.Directing;
using SprocketExpedition.Core.Encounters;
using SprocketExpedition.Core.Run;

namespace SprocketExpedition.Game;

internal static class CampaignDirectorPreparation
{
    internal static DirectorSession? Session { get; private set; }
    internal static string? RunId { get; private set; }
    internal static long Seed { get; private set; }
    internal static bool Active => CampaignNativeFlow.NewGameSession && CampaignNativeFlow.NewGameDirected && RunId != null;
    internal static void Clear() { Session = null; RunId = null; Seed = 0; }
    internal static void Start(CampaignNativeCatalogue content)
    {
        Clear();
        if (!CampaignNativeFlow.NewGameDirected) return;
        try
        {
            RunId = Guid.NewGuid().ToString("N"); Seed = DateTime.UtcNow.Ticks;
            var era = CampaignNativeFlow.NewGameStartingEraIndex;
            var engine = new RunDirector();
            var start = engine.NewRun(new(RunId, Seed, new(content.InitialBudget, content.Definition.PriceUnitId), content.Eras, content.Definition.Version)
                { AdventureRules = true, AdventureVersion = 8, StartingEraIndex = era, Ironman = CampaignNativeFlow.NewGameIronman });
            if (!start.IsAccepted) throw new InvalidOperationException();
            var settings = CampaignDifficulty.Current;
            var request = new OfferRequest(RunId, Seed, engine.Snapshot!.Round, era, content.Eras[era],
                new(content.StartingBudget, content.Definition.PriceUnitId), 0, content.Definition.Version)
                { RulesVersion = 8, EnemyBudgetMultiplier = settings.EnemyBudgetMultiplier, EraProgressionEnabled = settings.EraProgressionEnabled };
            Session = new(content.Definition, new(ContentQualification.Candidate, false, true)
                { GenerationLog = message => Plugin.Logger.LogWarning(message) }, RoundDirectorRegistry.Current,
                message => Plugin.Logger.LogInfo(message));
            var starter = content.DirectorPool.FirstOrDefault(t => t.Id == content.StarterIdentity);
            _ = Session.Prepare(new(engine.Snapshot, request, content.DirectorPool,
                content.Definition.Eras.SelectMany(e => e.Maps).Select(m => m.MapId).Distinct().ToArray(),
                Array.Empty<DirectedHistory>(), starter == null ? null : JsonSerializer.Serialize(starter), CampaignDirectorNotes.Text));
        }
        catch { Clear(); Plugin.Logger.LogWarning("Expedition director: early preparation unavailable; retry at run creation"); }
    }
}
#endif
