using SprocketExpedition.Core.Persistence;

namespace SprocketExpedition.Game;

internal static class CampaignSlotReadGate
{
    internal static string? Reason(string root, IReadOnlyList<string> eras, string libraryRoot)
    {
        try
        {
            var store = new RunStore(root);
            var load = store.LoadActiveRun(ModAvailability.None);
            var records = store.ListRuns();
            if (load.Status == RunStoreLoadStatus.NoActiveRun && records.Runs.Count == 0
                && load.Issues.Count == 0 && records.Issues.Count == 0) return null;
            var snapshot = load.Snapshot;
            if (snapshot == null && load.Status == RunStoreLoadStatus.NoActiveRun
                && records.Issues.Count == 0 && records.Runs.LastOrDefault() is { } terminal)
                snapshot = store.LoadRun(terminal.RunId, ModAvailability.None).Snapshot;
            if (snapshot == null || load.Issues.Count > 0 || records.Issues.Count > 0)
                throw new InvalidDataException(string.Join("; ", load.Issues.Concat(records.Issues).Select(i => i.Message))
                    is { Length: > 0 } message ? message : "Run/checkpoint is unreadable.");
            foreach (var era in snapshot.EraSchedule)
                if (!eras.Contains(era.NativeId, StringComparer.Ordinal))
                    throw new InvalidDataException($"Unknown or unavailable era '{era.NativeId}'.");
            if (snapshot.ConfirmedDesign is { } design)
            {
                var blueprint = store.ReadBlueprint(snapshot.RunId, design.Blueprint.SnapshotHash);
                if (blueprint.Bytes is not { Length: > 0 } bytes)
                    throw new InvalidDataException("Saved player blueprint is missing or unreadable.");
                CampaignBlueprintBlob.CheckKeys(bytes);
            }
            if (snapshot.CatalogueVersion.StartsWith("native.cost.1.", StringComparison.Ordinal)
                && CampaignCatalogueArchive.ReadMetadata(root, snapshot.CatalogueVersion, libraryRoot) == null)
                throw new InvalidDataException("Catalogue archive is missing or unreadable.");
            return null;
        }
        catch (Exception ex)
        {
            CampaignReadSafety.Skipped("slot", root, ex.Message);
            return ex.Message;
        }
    }
}
