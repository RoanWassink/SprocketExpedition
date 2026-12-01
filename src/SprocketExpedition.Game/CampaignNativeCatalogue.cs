using System.Security.Cryptography;
using System.Text;
using BepInEx;
using Sprocket.TechTrees;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Serialization;
using SprocketExpedition.Core;
using SprocketExpedition.Core.Encounters;
using SprocketExpedition.Core.Persistence;
using SprocketExpedition.Core.Run;

namespace SprocketExpedition.Game;

// Local candidate content, built from native cards. Saved scalar design prices
// are not Custom Battle's resource vector. Nothing changes a source blueprint,
// native era definition or an enemy's original technology date.
internal sealed partial class CampaignNativeCatalogue
{
    internal const string CostUnit = "native.design.cost.v1";
    internal const string VersionPrefix = "native.cost.1.";
    // One era of the game's native list (VehicleClassifications.Eras).
    internal sealed record NativeEra(string Name, int StartKey, bool Playable);
    private static NativeEra[]? nativeEras;
    // Every native era in start-date order, read from the game (never a fixed
    // list). Includes non-playable eras: tanks are classified by this list and
    // EraSchedulePolicy later keeps only playable eras that have a usable tank.
    // Cached for the session; Reset() reads it again. A list read before the game
    // has loaded its eras (plugin start) is empty or lacks playable eras: it is
    // returned but never cached, so the next read sees the real list.
    internal static IReadOnlyList<NativeEra> NativeEraList
    {
        get
        {
            if (nativeEras != null) return nativeEras;
            var read = ReadNativeEras();
            if (read.Any(era => era.Playable)) nativeEras = read;
            return read;
        }
    }
    internal static IReadOnlyList<string> EraNames => NativeEraList.Select(era => era.Name).ToArray();
    internal static int StartKey(TechDate date) => date.Year * 10000 + date.Month * 100 + date.Day;
    // Position in the native era list; -1 for an unknown name.
    internal static int EraIndex(string? era)
    {
        var list = NativeEraList;
        for (var index = 0; index < list.Count; index++)
            if (string.Equals(list[index].Name, era, StringComparison.Ordinal)) return index;
        return -1;
    }
    private static NativeEra[] ReadNativeEras()
    {
        var result = new List<NativeEra>();
        // A lookup first lets the game initialise its classification data; the raw
        // field alone can still be empty at that point.
        try { _ = VehicleClassifications.GetEraByName("WWI"); } catch { }
        var native = VehicleClassifications.eras
            ?? throw new InvalidOperationException("The game has not loaded its era list yet.");
        for (var index = 0; index < native.Length; index++)
        {
            var era = native[index];
            if (era == null || string.IsNullOrWhiteSpace(era.Name)) continue;
            // Every name must resolve through the game's own lookup.
            var check = VehicleClassifications.GetEraByName(era.Name);
            if (check == null || check.Name != era.Name)
            {
                Plugin.Logger.LogWarning($"Expedition native era '{era.Name}' does not resolve by name; skipped.");
                continue;
            }
            if (result.Any(known => known.Name == era.Name)) continue;
            result.Add(new NativeEra(era.Name, StartKey(era.StartDate), era.Playable));
        }
        // Order on the start date; ties keep the native list order.
        return result.Select((era, position) => (era, position))
            .OrderBy(pair => pair.era.StartKey).ThenBy(pair => pair.position)
            .Select(pair => pair.era).ToArray();
    }
    internal static bool DirectedPoolEnabled;
    private static CampaignNativeCatalogue? cached;
    private static CampaignCardMetadataCache<CampaignCardMetadata>? cardCache;
    private static string? cardCachePath;
    private static CampaignCardMetadataCache<CampaignCardMetadata> CommunityCards
    {
        get
        {
            var path = Path.Combine(Paths.ConfigPath, "SprocketExpedition", "cache", "card-metadata.json");
            if (cardCache == null || cardCachePath != path)
            {
                cardCachePath = path;
                cardCache = new(path, message => Plugin.Logger.LogInfo(message));
            }
            return cardCache;
        }
    }
    internal sealed record Tank(string Id, string Name, string Hash, string Era, decimal Price, byte[] Content,
        string? SourcePath = null, int? MassKg = null, bool DangerousOnly = false)
    {
        internal bool Reserve { get; init; }
        internal byte[] Bytes => SourcePath == null ? Content : CampaignBlueprintBlob.Read(SourcePath, Hash);
    }
    internal static string LibraryRoot => Path.Combine(Paths.ConfigPath, "SprocketExpedition", "content-library");
    internal static string TestPoolDirectory => Path.Combine(Paths.ConfigPath, "SprocketExpedition", "test-pool");
    internal static string TestPoolReportPath => Path.Combine(Paths.ConfigPath, "SprocketExpedition", "stats", "test-pool-report.csv");
    internal static string TestPoolResultsPath => Path.Combine(Paths.ConfigPath, "SprocketExpedition", "stats", "test-pool-results.csv");
    internal static string CommunityDirectory => Path.Combine(Paths.ConfigPath, "SprocketExpedition", "community-blueprints");
    // Same content-addressed markers and blobs as CommunityDirectory, but every
    // accepted design gets MinimumRisk = Dangerous in the catalogue.
    internal static string DangerousCommunityDirectory => Path.Combine(Paths.ConfigPath, "SprocketExpedition", "community-blueprints-dangerous");
    // Plain drop-in folders: any normal Sprocket .blueprint file dropped here
    // loads directly (no hashes/blobs required) and overrides older community
    // copies with the same design name.
    internal static string CustomTanksDirectory => Path.Combine(Paths.ConfigPath, "SprocketExpedition", CampaignCustomTankPolicy.CustomFolderName);
    internal static string DangerousCustomTanksDirectory => Path.Combine(Paths.ConfigPath, "SprocketExpedition", CampaignCustomTankPolicy.DangerousCustomFolderName);
    internal static string FactionsRootDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Sprocket", "Factions");
    internal static string[] ConfiguredSourceFactionNames =>
        CampaignCustomTankPolicy.ParseSourceFactions(sourceFactions?.Value ?? CampaignCustomTankPolicy.DefaultSourceFactions);
    internal static string[] ConfiguredSourceFactionDirectories() =>
        ConfiguredSourceFactionNames
            .Select(name => Path.Combine(FactionsRootDirectory, name, "Blueprints", "Vehicles"))
            .ToArray();
    private static readonly HashSet<string> BundledStationaryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "NTL AT Gun.blueprint", "Silent Border AT Gun.blueprint", "TaigaATGun.blueprint",
        "SandboxTarget150m.blueprint", "SandboxTarget300m.blueprint"
    };
    internal static bool IsBundledStationary(string path) =>
        BundledStationaryNames.Contains(Path.GetFileName(path));
    internal static bool TryValidateCommunityBlueprint(string path, out string hash)
    {
        hash = Path.GetFileNameWithoutExtension(path) ?? string.Empty;
        return CampaignBlueprintBlob.TryCommunity(path, LibraryRoot, out _);
    }
    private readonly Dictionary<string, Tank> tanks;
    internal CatalogueDefinition Definition { get; }
    internal IReadOnlyList<EraReference> Eras { get; }
    internal decimal InitialBudget { get; private set; }
    private bool starterMeasured;
    internal byte[] Starter { get; private set; }
    private string starterId;
    internal string StarterIdentity => starterId;
    private readonly Dictionary<string, string> starterChoices = new(StringComparer.Ordinal);
    private int startingEraIndex;
    internal decimal StartingBudget => RunDirector.FiniteEraBudget(InitialBudget, startingEraIndex);
    internal static void Reset()
    {
        cached = null; DirectedPoolEnabled = false;
        testPoolPrepared = false; testPoolTanks.Clear();
        nativeEras = null;
        CampaignEraAvailability.Invalidate();
    }

    // Safely drops the cached catalogue after a Mod Settings change so the next
    // New Game rescans with the updated factions/caps/bosses without disturbing
    // an active Directed session or pinned save slot.
    internal static void InvalidateForNewRun()
    {
        cached = null;
        testPoolPrepared = false;
        testPoolTanks.Clear();
        CampaignEraAvailability.Invalidate();
    }

    private CampaignNativeCatalogue(Dictionary<string, Tank> designs, decimal initialBudget, Tank starter,
        Dictionary<string, string> choices, IReadOnlyList<string> activeEras, IReadOnlyList<TestPoolDesign>? testPool = null)
    {
        var caps = DesignCapPolicy.Parse(designCaps?.Value ?? DesignCapPolicy.DefaultConfig,
            message => Plugin.Logger.LogWarning("Expedition design caps: " + message));
        int? Cap(Tank tank) => testPool == null && caps.TryGetValue(tank.Name, out var n) ? n : null;
        var regular = designs.Values.Where(t => !(testPool?.Any(p => p.Design.Blueprint.LocalId == t.Id) ?? false)).ToArray();
        Plugin.Logger.LogInfo("Expedition design caps: " + (caps.Count == 0
            ? "none configured."
            : string.Join("; ", caps.Select(c =>
                $"'{c.Key}'={c.Value} ({regular.Count(t => t.Name == c.Key)})"))));
        tanks = designs;
        starterChoices = choices;
        InitialBudget = initialBudget;
        Starter = starter.Bytes.ToArray();
        starterId = starter.Id;
        var maps = CampaignMapPool.CandidateNames.Select(name => CampaignMapPool.Read(MapDirectory, name)).ToArray();
        Eras = activeEras.Select(name => new EraReference(name)).ToArray();
        var identity = (DirectedPoolEnabled ? "directed-pool/v1\n" : "") + "schedule=" + string.Join(",", activeEras) + "\n";
        identity += string.Join("\n", designs.Values.OrderBy(t => t.Id, StringComparer.Ordinal)
            .Select(t => $"{t.Id}|{t.Era}|{t.Hash}|{t.Price.ToString(System.Globalization.CultureInfo.InvariantCulture)}"
                + $"|{(int)CampaignFormationLabels.Role(t.Name, t.MassKg, t.Era)}|{CampaignFormationLabels.Family(t.Name, t.MassKg, t.Era)}"
                + $"|mass={t.MassKg?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"}"
                + (t.DangerousOnly ? "|minimumRisk=Dangerous" : "")
                + (Cap(t) is { } cap ? "|maxPerBattle=" + cap.ToString(System.Globalization.CultureInfo.InvariantCulture) : "")));
        foreach (var era in activeEras)
        {
            var native = VehicleClassifications.GetEraByName(era)
                ?? throw new InvalidDataException($"Native era '{era}' disappeared during catalogue preparation.");
            identity += $"\n{native.Name}|{native.StartDate}|{native.Playable}";
        }
        identity += "\n" + string.Join("\n", maps.Select(m => m.Id + "|" + m.Hash));
        identity += "\nformation-doctrine/v1";
        if (testPool != null) identity += "\ntest-pool/v1\n" + string.Join("\n", testPool.Select(t => t.Name + "|" + t.Design.Blueprint.LocalId));
        var bossBlueprints = CampaignBossRoster.Resolve(designs.Values.Where(t =>
                !t.DangerousOnly
                && !(testPool?.Any(p => p.Design.Blueprint.LocalId == t.Id) ?? false)), activeEras, out var bossCandidates,
            message => Plugin.Logger.LogWarning("Expedition boss config: " + message),
            message => Plugin.Logger.LogInfo(message));
        if (bossBlueprints != null) identity += "\n" + string.Join("\n", bossBlueprints.OrderBy(x => x.Key).Select(x => x.Key + "|" + x.Value));
        if (bossCandidates != null) identity += "\nboss-candidates/v1\n"
            + string.Join("\n", bossCandidates.OrderBy(x => x.Key).Select(x => x.Key + "|" + string.Join("|", x.Value)));
        var version = VersionPrefix + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))
            .ToLowerInvariant()[..16];
        Definition = new CatalogueDefinition(version, "Native era / saved-price candidate content", false, CostUnit,
            Eras.Select(era => new CatalogueEraContent(era,
                maps.Select(map => new MapEntry(era, map.Id, map.Hash,
                    new[] { "native.default" }, Array.Empty<ModRequirement>(), ContentQualification.Candidate)).ToArray(),
                designs.Values.Where(t => t.Era == era.NativeId && !(testPool?.Any(p => p.Design.Blueprint.LocalId == t.Id) ?? false)).OrderBy(t => t.Id, StringComparer.Ordinal)
                    .Select(t => new EnemyDesignEntry(new BlueprintReference(t.Id, t.Hash, era,
                        Array.Empty<ModRequirement>()), CampaignFormationLabels.Role(t.Name, t.MassKg, t.Era), t.Price,
                        new ScenarioValue(t.Price, CostUnit), ContentQualification.Candidate)
                        {
                            FormationFamily = CampaignFormationLabels.Family(t.Name, t.MassKg, t.Era),
                            MassKg = t.MassKg,
                            MinimumRisk = t.DangerousOnly ? EncounterRisk.Dangerous : null,
                            MaxPerBattle = Cap(t)
                        }).ToArray())).ToArray())
            { BossBlueprints = bossBlueprints, BossCandidates = bossCandidates, TestPool = testPool };
    }

    internal static string MapDirectory => Path.Combine(Paths.GameRootPath, "Sprocket_Data", "StreamingAssets", "Scenarios", "Configs");

    private CampaignNativeCatalogue(CampaignArchiveData archive)
    {
        Definition = archive.Definition;
        Eras = Definition.Eras.Select(e => e.Era).ToArray();
        InitialBudget = archive.InitialBudget;
        starterId = archive.StarterId;
        var dangerous = archive.Definition.Eras.SelectMany(era => era.Enemies)
            .Where(enemy => DangerousDesignPolicy.IsDangerousOnly(enemy))
            .Select(enemy => enemy.Blueprint.LocalId)
            .ToHashSet(StringComparer.Ordinal);
        tanks = archive.Tanks.ToDictionary(t => t.Id,
            t => new Tank(t.Id, t.Name, t.Hash, t.Era, t.Price, t.Bytes, t.SourcePath, t.MassKg,
                dangerous.Contains(t.Id)) { Reserve = t.Reserve }, StringComparer.Ordinal);
        Starter = tanks[starterId].Bytes.ToArray();
    }

    private CampaignArchiveData ArchiveData() => new(Definition, InitialBudget, starterId,
        tanks.Values.OrderBy(t => t.Id, StringComparer.Ordinal)
            .Select(t => new ArchivedCampaignTank(t.Id, t.Name, t.Hash, t.Era, t.Price, t.Content)
                { BlobHash = t.SourcePath == null ? null : t.Hash, SourcePath = t.SourcePath, MassKg = t.MassKg, Reserve = t.Reserve }).ToArray());

    // Slot selection can archive the same slot after initialisation. Re-pin
    // after that step, immediately before the first checkpoint is created.
    internal void PinTo(string root) => CampaignCatalogueArchive.Write(root, ArchiveData(), LibraryRoot);

    internal static CampaignNativeCatalogue ForSlot(RunStore store, RunLoadResult saved, bool newGame)
    {
        if (!newGame && saved.Snapshot is { } snapshot)
        {
            var prepared = CampaignResumePreparation.Read(store, ModAvailability.None);
            if (prepared.Error != null) throw new InvalidDataException(prepared.Error);
            var archive = CampaignCatalogueArchive.ReadMetadata(store.RootDirectory, snapshot.CatalogueVersion, LibraryRoot);
            if (archive == null)
            {
                archive = CampaignCatalogueArchive.RecoverMissing(store.RootDirectory, snapshot, LibraryRoot);
                if (archive != null) Plugin.Logger.LogInfo("Expedition restored the exact missing catalogue from an archived slot; checkpoint and offers unchanged.");
            }
            if (archive == null)
            {
                var current = Get().ArchiveData();
                archive = current.Definition.Version == snapshot.CatalogueVersion ? current
                    : CampaignCatalogueArchive.AdoptLegacyBoundary(current, snapshot);
                CampaignCatalogueArchive.Write(store.RootDirectory, archive, LibraryRoot);
                Plugin.Logger.LogInfo($"Expedition catalogue pinned; slotRoot={store.RootDirectory}; version={archive.Definition.Version}; adoptedFrom={archive.AdoptedFromVersion ?? "none"}; round={archive.AdoptedAtRound?.ToString() ?? "none"}. Checkpoint/tank/progress preserved.");
            }
            // Native definitions still govern loading. A plugin removing an era
            // or tank part may remain incompatible; an archive cannot invent it.
            // An existing five-era run stays five eras; it is never extended.
            if (!EraSchedulePolicy.IsValidEraCount(archive.Definition.Eras.Count))
                throw new InvalidDataException("The saved expedition has an unsupported era schedule.");
            foreach (var era in archive.Definition.Eras)
                if (VehicleClassifications.GetEraByName(era.Era.NativeId)?.Playable != true)
                    throw new InvalidDataException($"Saved native era '{era.Era.NativeId}' is currently unavailable.");
            return new CampaignNativeCatalogue(archive);
        }
        var fresh = Get();
        // New Game has not selected its writable slot yet. Its era-specific
        // starter/budget must never be pinned over an existing run's manifest.
        // Both creation paths call PinTo only after ChooseNewGameSlot.
        return fresh;
    }

    internal static CampaignNativeCatalogue Get()
    {
        if (cached != null) return cached;
        foreach (var _ in BuildSteps()) { }
        return cached ?? throw new InvalidOperationException("Native catalogue preparation did not complete.");
    }

    internal static IEnumerator<bool> PrepareInFrames() => BuildSteps().GetEnumerator();

    private static IEnumerable<bool> BuildSteps()
    {
        if (cached != null) yield break;
        var eraNames = EraNames;
        if (eraNames.Count == 0)
            throw new InvalidOperationException("The game lists no native eras. Native definitions were preserved.");
        var directed = DirectedPoolEnabled;
        CampaignCustomTankPolicy.EnsureDropInFolders(CustomTanksDirectory, DangerousCustomTanksDirectory);
        BeginCardMetadataScan();
        var found = new Dictionary<string, Tank>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.Ordinal);
        // Design names explicitly supplied by the player via custom-tanks* or
        // configured SourceFactions; these automatically replace older community
        // pool copies with the same design name.
        var userSuppliedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stock = Path.Combine(Paths.GameRootPath, "Sprocket_Data", "StreamingAssets", "Blueprints", "Vehicles");
        var sourceFactionDirs = ConfiguredSourceFactionDirectories();
        var primarySources = new List<(string Directory, bool Dangerous, bool UserSupplied, bool IsStock)>
        {
            (DangerousCustomTanksDirectory, true, true, false),
            (CustomTanksDirectory, false, true, false)
        };
        foreach (var dir in sourceFactionDirs)
            primarySources.Add((dir, false, true, false));
        primarySources.Add((stock, false, false, true));

        var customAccepted = 0;
        foreach (var source in primarySources)
        {
            if (!Directory.Exists(source.Directory)) continue;
            foreach (var path in Directory.GetFiles(source.Directory, "*.blueprint").OrderBy(p => p, StringComparer.Ordinal))
            {
                yield return true;
                if (!source.IsStock && (DesignCapPolicy.SkipFactionBlueprint(path) || CampaignCustomTankPolicy.ShouldSkipBlueprintFile(path)))
                {
                    Plugin.Logger.LogInfo($"Expedition faction Autosave skipped: '{Path.GetFileName(path)}'.");
                    continue;
                }
                // These bundled entries are stationary guns or firing-range
                // targets, not the tank opponents requested for this mode.
                if (!directed && source.IsStock && IsBundledStationary(path)) continue;
                try
                {
                    // Fast path: unchanged file identity + known part GUIDs avoid disk reads,
                    // SHA-256 hashing and native VehicleCard parsing on warm restarts.
                    if (TryReadCardFast(path, community: false, out var cachedHash, out var cachedCard, out var cachedSkip))
                    {
                        if (cachedSkip || cachedCard == null) continue;
                        var cachedId = "native." + cachedHash[..32];
                        if (found.ContainsKey(cachedId)) continue;
                        if (!directed && CampaignTankNamePolicy.IsStationaryGun(cachedCard.Name)) continue;
                        if (!eraNames.Contains(cachedCard.Era, StringComparer.Ordinal)) continue;
                        var normName = CampaignCustomTankPolicy.NormalizeDesignName(cachedCard.Name);
                        if (source.UserSupplied && CampaignCustomTankPolicy.IsSupersededByName(normName, userSuppliedNames)) continue;
                        if (!directed && !names.Add(cachedCard.Era + "\n" + cachedCard.Name)) continue;
                        if (source.UserSupplied && normName.Length > 0) userSuppliedNames.Add(normName);
                        if (source.UserSupplied) customAccepted++;
                        found.Add(cachedId, new Tank(cachedId, cachedCard.Name, cachedHash, cachedCard.Era, cachedCard.Price,
                            Array.Empty<byte>(), SourcePath: Path.GetFullPath(path), MassKg: cachedCard.MassKg, DangerousOnly: source.Dangerous));
                        continue;
                    }
                    // One immutable local copy backs both the card and later spawn.
                    var bytes = File.ReadAllBytes(path);
                    if (bytes.Length == 0 || bytes.Length > 32 * 1024 * 1024) continue;
                    var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                    var id = "native." + hash[..32];
                    if (found.ContainsKey(id)) continue;
                    var card = ReadCardMetadata(path, hash, out _);
                    if (!directed && CampaignTankNamePolicy.IsStationaryGun(card.Name)) continue;
                    if (!eraNames.Contains(card.Era, StringComparer.Ordinal)) continue;
                    var normalizedName = CampaignCustomTankPolicy.NormalizeDesignName(card.Name);
                    if (source.UserSupplied && CampaignCustomTankPolicy.IsSupersededByName(normalizedName, userSuppliedNames)) continue;
                    // Earlier priority source wins over the same named built-in
                    // model. Distinct model names keep their exact identities.
                    if (!directed && !names.Add(card.Era + "\n" + card.Name)) continue;
                    if (source.UserSupplied && normalizedName.Length > 0) userSuppliedNames.Add(normalizedName);
                    if (source.UserSupplied) customAccepted++;
                    found.Add(id, new Tank(id, card.Name, hash, card.Era, card.Price, bytes,
                        MassKg: card.MassKg, DangerousOnly: source.Dangerous));
                }
                catch (Exception ex)
                {
                    if (ex is UnknownCampaignPartsException) continue;
                    Plugin.Logger.LogWarning($"Expedition candidate skipped '{Path.GetFileName(path)}': {ex.Message}");
                }
            }
        }
        if (customAccepted > 0)
            Plugin.Logger.LogInfo($"Expedition custom/faction pool: accepted={customAccepted}; factions=[{string.Join("; ", ConfiguredSourceFactionNames)}].");
        // The first playable native era that has a tank defines the economy
        // baseline (WWI in the standard game).
        var firstEra = NativeEraList.FirstOrDefault(era => era.Playable
            && found.Values.Any(t => t.Era == era.Name))?.Name
            ?? throw new InvalidOperationException(
                "No native designs were found in any playable era. Add blueprints to the Expedition Spawns faction.");
        var wwi = found.Values.Where(t => t.Era == firstEra && !t.DangerousOnly).OrderBy(t => t.Price)
            .ThenBy(t => t.Id, StringComparer.Ordinal).ToArray();
        // The three cheapest native vehicle cards of that era define the recorded
        // starter baseline. With fewer candidates the smaller measured sample is explicit.
        var baseline = wwi.Take(3).Select(t => t.Price).OrderBy(p => p).ToArray();
        var median = baseline.Length % 2 == 0
            ? (baseline[baseline.Length / 2 - 1] + baseline[baseline.Length / 2]) / 2m
            : baseline[baseline.Length / 2];
        // Curated built-in starter; never use the last-loaded modern personal tank.
        var starter = wwi.FirstOrDefault(t => t.Name == "NTL Light")
            ?? wwi.FirstOrDefault(t => !t.Name.Contains("Gun", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"No {firstEra} tank starter is available.");
        var choices = found.Values.Where(t => !t.DangerousOnly).GroupBy(t => t.Era).ToDictionary(g => g.Key,
            g => PickEraStarter(g).Id, StringComparer.Ordinal);
        choices[firstEra] = starter.Id;
        // Calculate B0/starter from the normal pool first. Personal era winners
        // add opponents without changing the next run's starting economy.
        foreach (var veteran in CampaignVeteranStore.ReadAll(CampaignVeteranUnlocks.DirectoryPath,
            reason => Plugin.Logger.LogWarning("Expedition veteran skipped: " + reason)))
        {
            yield return true;
            try
            {
                var id = "native." + veteran.Hash[..32];
                if (CampaignTankNamePolicy.IsStationaryGun(veteran.Name)) continue;
                if (!eraNames.Contains(veteran.Era, StringComparer.Ordinal)) continue;
                var unit = CustomBattleBlueprintResolver.CreateLockedUnit(veteran.Bytes, out var error)
                    ?? throw new InvalidDataException(error);
                if (!DateBelongsToEra(unit.CreationDate, veteran.Era))
                    throw new InvalidDataException("Veteran native era differs from its recorded victory era.");
                found[id] = new Tank(id, veteran.Name + " (Veteran)", veteran.Hash,
                    veteran.Era, veteran.Price, veteran.Bytes.ToArray());
            }
            catch (Exception ex) { Plugin.Logger.LogWarning("Expedition veteran native validation failed: " + ex.Message); }
        }
        // Imported community bytes are already immutable, content-addressed files.
        // Add them after starter pricing, retaining distinct community designs,
        // while letting explicit custom-tanks / SourceFactions supersede older
        // community copies with the same design name.
        var communityScan = DangerousBlueprintFolders.Resolve(
            MarkerNames(CommunityDirectory), MarkerNames(DangerousCommunityDirectory));
        var communityStats = new ImportStats();
        var communityNewestByName = new Dictionary<string, (string Id, long ModifiedTicks)>(StringComparer.OrdinalIgnoreCase);
        foreach (var step in ImportMarkers(communityScan.CommunityOnly, CommunityDirectory,
            found, eraNames, dangerous: false, communityStats, userSuppliedNames, communityNewestByName))
            yield return step;
        Plugin.Logger.LogInfo($"Expedition community pool: accepted={communityStats.Accepted}; skipped={communityStats.Skipped}; superseded={communityStats.Superseded}; reused native card metadata={communityStats.Reused}; native eras/costs retained; startup card validation only.");
        if (communityScan.Dangerous.Count > 0)
        {
            var dangerousStats = new ImportStats();
            foreach (var step in ImportMarkers(communityScan.Dangerous, DangerousCommunityDirectory,
                found, eraNames, dangerous: true, dangerousStats, userSuppliedNames, communityNewestByName))
                yield return step;
            foreach (var duplicate in communityScan.Duplicates)
                Plugin.Logger.LogWarning($"Expedition dangerous-only blueprint '{duplicate}' also exists in community-blueprints; Dangerous wins and the normal copy was not imported.");
            Plugin.Logger.LogInfo($"Expedition dangerous-only pool: accepted={dangerousStats.Accepted}; skipped={dangerousStats.Skipped}; superseded={dangerousStats.Superseded}; duplicates={communityScan.Duplicates.Count}; native eras/costs retained; startup card validation only.");
        }
        if (directed)
        {
            // Scan remaining Sprocket factions newest-first, skipping Autosave.blueprint
            // everywhere and deduplicating by design name so stale copies in Default or
            // Tank Presets never duplicate or replace newer user designs.
            var configuredDirSet = new HashSet<string>(sourceFactionDirs, StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(FactionsRootDirectory))
            {
                var extraFiles = Directory.GetDirectories(FactionsRootDirectory)
                    .Select(f => Path.Combine(f, "Blueprints", "Vehicles"))
                    .Where(d => !configuredDirSet.Contains(d) && Directory.Exists(d))
                    .SelectMany(d => Directory.GetFiles(d, "*.blueprint"))
                    .Where(p => !CampaignCustomTankPolicy.ShouldSkipBlueprintFile(p))
                    .Select(p => { try { return (Path: p, ModifiedTicks: new FileInfo(p).LastWriteTimeUtc.Ticks); } catch { return (Path: p, ModifiedTicks: 0L); } })
                    .OrderByDescending(x => x.ModifiedTicks)
                    .ThenBy(x => x.Path, StringComparer.Ordinal)
                    .ToArray();
                var extraSeenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in extraFiles)
                {
                    yield return true;
                    try
                    {
                        string hash;
                        CampaignCardMetadata card;
                        byte[] bytes = Array.Empty<byte>();
                        string? sourcePath = Path.GetFullPath(entry.Path);
                        if (TryReadCardFast(entry.Path, community: false, out var cachedHash, out var cachedCard, out var cachedSkip))
                        {
                            if (cachedSkip || cachedCard == null) continue;
                            hash = cachedHash;
                            card = cachedCard;
                        }
                        else
                        {
                            bytes = File.ReadAllBytes(entry.Path);
                            if (bytes.Length == 0 || bytes.Length > 32 * 1024 * 1024) continue;
                            hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                            card = ReadCardMetadata(entry.Path, hash, out _);
                            sourcePath = null;
                        }
                        var id = "native." + hash[..32];
                        if (found.ContainsKey(id)) continue;
                        if (!eraNames.Contains(card.Era, StringComparer.Ordinal)) continue;
                        var normName = CampaignCustomTankPolicy.NormalizeDesignName(card.Name);
                        if (CampaignCustomTankPolicy.IsSupersededByName(normName, userSuppliedNames)) continue;
                        if (normName.Length > 0 && !extraSeenNames.Add(normName)) continue;
                        if (normName.Length > 0 && communityNewestByName.TryGetValue(normName, out var existingCommunity))
                        {
                            if (!CampaignCustomTankPolicy.ShouldExtraFactionSupersedeCommunity(entry.ModifiedTicks, existingCommunity.ModifiedTicks))
                                continue;
                            found.Remove(existingCommunity.Id);
                        }
                        found.Add(id, new Tank(id, card.Name, hash, card.Era, card.Price, bytes,
                            SourcePath: sourcePath, MassKg: card.MassKg));
                    }
                    catch (Exception ex)
                    {
                        if (ex is UnknownCampaignPartsException) continue;
                        Plugin.Logger.LogWarning($"Expedition directed faction candidate skipped '{Path.GetFileName(entry.Path)}': {ex.Message}");
                    }
                }
            }
            var reserve = Path.Combine(Paths.ConfigPath, "SprocketExpedition", "community-blueprints-reserve");
            var reserveStats = new ImportStats();
            var primaryIds = found.Keys.ToHashSet(StringComparer.Ordinal);
            foreach (var step in ImportMarkers(MarkerNames(reserve), reserve, found, eraNames, false, reserveStats, userSuppliedNames, null)) yield return step;
            foreach (var id in found.Keys.Where(id => !primaryIds.Contains(id)).ToArray()) found[id] = found[id] with { Reserve = true };
        }
        if (!directed && SpreadIntoLaterEras)
            foreach (var era in SpreadIntoEmptyLaterEras(found))
            {
                var pool = found.Values.Where(t => t.Era == era && !t.DangerousOnly).ToArray();
                if (pool.Length > 0) choices[era] = PickEraStarter(pool).Id;
            }
        // Schedule: every playable native era with a usable tank, by start date.
        var schedule = EraSchedulePolicy.Resolve(NativeEraList
            .Select(era => new NativeEraInfo(era.Name, era.StartKey, era.Playable,
                found.Values.Any(tank => tank.Era == era.Name))).ToArray());
        Plugin.Logger.LogInfo("Expedition " + schedule.Reason);
        if (!schedule.IsUsable) throw new InvalidOperationException(schedule.Reason);
        // An era outside the schedule (not playable, or without a usable tank)
        // never contributes content to the new catalogue, even if a loose card was
        // readable during the scan.
        foreach (var id in found.Where(pair => !schedule.EraNames.Contains(pair.Value.Era, StringComparer.Ordinal))
            .Select(pair => pair.Key).ToArray())
            found.Remove(id);
        foreach (var era in choices.Keys.Where(era => !schedule.EraNames.Contains(era, StringComparer.Ordinal)).ToArray())
            choices.Remove(era);
        if (!schedule.EraNames.Contains(starter.Era, StringComparer.Ordinal))
            throw new InvalidOperationException($"The starter era '{starter.Era}' is not part of the era schedule.");
        IReadOnlyList<TestPoolDesign>? testPool = null;
        if (TestPoolEnabled && !directed)
        {
            foreach (var step in PrepareTestPool()) yield return step;
            testPool = testPoolTanks.Select(t => new TestPoolDesign(t.Name,
                new EnemyDesignEntry(new BlueprintReference(t.Id, t.Hash, new EraReference(t.Era), Array.Empty<ModRequirement>()),
                    CampaignFormationLabels.Role(t.Name, t.MassKg, t.Era), t.Price, new ScenarioValue(t.Price, CostUnit), ContentQualification.Candidate)
                    { MassKg = t.MassKg })).ToArray();
            if (testPool.Count < 3) throw new InvalidOperationException("Test pool needs at least three accepted distinct tanks. See stats/test-pool-report.csv.");
            foreach (var tank in testPoolTanks) found.Add(tank.Id, tank);
        }
        Plugin.Logger.LogInfo("Expedition dangerous-only designs: "
            + string.Join("; ", schedule.EraNames.Select(e =>
                $"{e}={found.Values.Count(t => t.Era == e && t.DangerousOnly)}")) + ".");
        CampaignEraAvailability.Publish(schedule);
        CommunityCards.Save();
        Plugin.Logger.LogInfo($"Expedition catalogue: reused native card metadata={CommunityCards.Reused} (all scanned folders).");
        cached = new CampaignNativeCatalogue(found, median * 2m, starter, choices,
            schedule.EraNames, testPool);
        Plugin.Logger.LogInfo($"Expedition native candidate catalogue {cached.Definition.Version}; "
            + $"B0={cached.InitialBudget}; saved native scalar prices; starter sample={baseline.Length}; "
            + $"schedule={string.Join(",", schedule.EraNames)}; {schedule.Reason} "
            + string.Join("; ", schedule.EraNames.Select(e => $"{e}={found.Values.Count(t => t.Era == e)}"))
            + "; maps=" + string.Join(",", cached.Definition.Eras[0].Maps.Select(m => m.MapId)));
    }

    // Test aid (2026-10-31, user request): eras added later (e.g. Coldwar2/Coldwar3
    // from Expanded Ballistics) have no tanks yet. When on, each run of empty playable
    // eras after a populated era shares that era's tanks: sorted by price, cheapest
    // slice stays, pricier slices move to the later eras. Only the in-memory era label
    // changes; blueprint files and their dates stay untouched.
    private static BepInEx.Configuration.ConfigEntry<bool>? spreadIntoLaterEras;
    internal static bool SpreadIntoLaterEras => spreadIntoLaterEras?.Value ?? false;
    internal static BepInEx.Configuration.ConfigEntry<bool>? SpreadIntoLaterErasEntry => spreadIntoLaterEras;
    private static BepInEx.Configuration.ConfigEntry<string>? designCaps;
    internal static BepInEx.Configuration.ConfigEntry<string>? DesignCapsEntry => designCaps;
    private static BepInEx.Configuration.ConfigEntry<string>? sourceFactions;
    internal static BepInEx.Configuration.ConfigEntry<string>? SourceFactionsEntry => sourceFactions;
    private static BepInEx.Configuration.ConfigEntry<bool>? testPoolMode;
    internal static bool TestPoolEnabled => testPoolMode?.Value ?? false;
    internal static BepInEx.Configuration.ConfigEntry<bool>? TestPoolEntry => testPoolMode;
    private static readonly List<Tank> testPoolTanks = new();
    private static bool testPoolPrepared;
    internal static int TestPoolCount => testPoolTanks.Count;
    internal static IEnumerable<bool> PrepareTestPool()
    {
        if (!TestPoolEnabled || testPoolPrepared) yield break;
        Directory.CreateDirectory(TestPoolDirectory);
        var report = new List<CampaignTestPool.Entry>();
        testPoolTanks.Clear();
        foreach (var entry in CampaignTestPool.Scan(TestPoolDirectory, path =>
        {
            var card = VehicleCard.LoadVehicleCard(path)
                ?? throw new InvalidDataException("Native vehicle card could not be loaded.");
            CampaignPartCheck.ThrowIfUnknownParts(path);
            var era = VehicleClassifications.GetEra(card.CreationDate);
            return new CampaignTestPool.Card(card.Name, card.CreationDate.ToString(),
                era != null && EraNames.Contains(era.Name, StringComparer.Ordinal) ? era.Name : "",
                card.Cost, MeasuredMass(card.Mass));
        }))
        {
            report.Add(entry);
            if (entry.Accepted)
            {
                var card = entry.Card!;
                testPoolTanks.Add(new Tank("test." + entry.Hash![..32], card.Name, entry.Hash!, card.Era,
                    card.Price, entry.Bytes!, MassKg: card.MassKg));
            }
            else if (entry.Reason?.Contains("unknown part GUID(s):", StringComparison.Ordinal) != true)
                Plugin.Logger.LogWarning($"Expedition test pool: rejected {entry.File}: {entry.Reason}");
            yield return true;
        }
        try { CampaignTestPool.Report(TestPoolReportPath, report); }
        catch (Exception ex) { Plugin.Logger.LogWarning("Expedition test pool report: " + ex.Message); }
        testPoolPrepared = true;
        Plugin.Logger.LogInfo($"Expedition test pool: accepted={testPoolTanks.Count}; rejected={report.Count - testPoolTanks.Count}; native card + part GUID validation.");
    }
    internal static void Configure(BepInEx.Configuration.ConfigFile config)
    {
        sourceFactions = config.Bind("Campaign", "SourceFactions", CampaignCustomTankPolicy.DefaultSourceFactions,
            "Semicolon-separated Sprocket faction names to load custom tanks from (for example Expedition Spawns;MyFaction). "
            + "Tanks here and in custom-tanks\\ automatically replace older community-blueprints copies with the same design name. New runs only.");
        designCaps = config.Bind("Campaign", "DesignCaps", DesignCapPolicy.DefaultConfig,
            "Exact native design name=maximum per battle; separate entries with semicolons (for example King Tiger=2). New catalogues only; test pool unchanged.");
        testPoolMode = config.Bind("Campaign", "TestPool", false,
            "New runs take enemies only from the test pool folder (for testing new designs). Records and veterans are not updated.");
        spreadIntoLaterEras = config.Bind("Campaign", "SpreadTanksIntoEmptyLaterEras", true,
            "Test aid: eras without tanks (e.g. Coldwar2/Coldwar3 from Expanded Ballistics) borrow the "
            + "pricier tanks of the nearest earlier era. Blueprint files are not changed. New runs only.");
    }

    private sealed class ImportStats
    {
        internal int Accepted;
        internal int Skipped;
        internal int Reused;
        internal int Superseded;
    }

    private static string[] MarkerNames(string directory) =>
        Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "*.blueprint")
                .Select(Path.GetFileNameWithoutExtension)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name!)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray()
            : Array.Empty<string>();

    // One community marker. Dangerous markers may replace an already indexed
    // design with the same content id; normal markers keep the earlier source.
    // Explicit user tanks (custom-tanks* or SourceFactions) supersede matching names.
    private static IEnumerable<bool> ImportMarkers(IReadOnlyList<string> markers, string directory,
        Dictionary<string, Tank> found, IReadOnlyList<string> eraNames, bool dangerous, ImportStats stats,
        IReadOnlySet<string>? userSuppliedNames = null,
        Dictionary<string, (string Id, long ModifiedTicks)>? communityNewestByName = null)
    {
        foreach (var marker in markers)
        {
            yield return true;
            var path = Path.Combine(directory, marker + ".blueprint");
            try
            {
                var hash = marker;
                var id = "native." + hash[..32];
                if (found.ContainsKey(id) && !dangerous) continue;
                if (found.Count >= 4096) throw new InvalidDataException("Community library exceeds 4096 designs.");
                if (TryReadCardFast(path, community: true, out var cachedHash, out var fastCard, out var cachedSkip)
                    && (cachedSkip || string.Equals(cachedHash, hash, StringComparison.Ordinal)))
                {
                    if (cachedSkip || fastCard == null) { stats.Skipped++; continue; }
                    if (userSuppliedNames != null && CampaignCustomTankPolicy.IsSupersededByName(fastCard.Name, userSuppliedNames))
                    { stats.Superseded++; continue; }
                    if (!DirectedPoolEnabled && CampaignTankNamePolicy.IsStationaryGun(fastCard.Name)) { stats.Skipped++; continue; }
                    if (!NativeEraList.Any(e => e.Name == fastCard.Era && e.Playable) || !eraNames.Contains(fastCard.Era, StringComparer.Ordinal))
                    { stats.Skipped++; continue; }
                    var fastBlob = CampaignBlueprintBlob.PathFor(LibraryRoot, hash);
                    found[id] = new Tank(id, fastCard.Name, hash, fastCard.Era, fastCard.Price, Array.Empty<byte>(), fastBlob,
                        fastCard.MassKg, dangerous);
                    if (communityNewestByName != null)
                    {
                        var norm = CampaignCustomTankPolicy.NormalizeDesignName(fastCard.Name);
                        var mtime = new FileInfo(path).LastWriteTimeUtc.Ticks;
                        if (norm.Length > 0 && (!communityNewestByName.TryGetValue(norm, out var cur) || mtime >= cur.ModifiedTicks))
                            communityNewestByName[norm] = (id, mtime);
                    }
                    stats.Accepted++; stats.Reused++;
                    continue;
                }
                if (!CampaignBlueprintBlob.TryCommunity(path, LibraryRoot, out var blobPath))
                { stats.Skipped++; continue; }
                var blobLength = new FileInfo(blobPath!).Length;
                var card = ReadCardMetadata(path, hash, out var reused, blobLength);
                if (userSuppliedNames != null && CampaignCustomTankPolicy.IsSupersededByName(card.Name, userSuppliedNames))
                { stats.Superseded++; continue; }
                if (!DirectedPoolEnabled && CampaignTankNamePolicy.IsStationaryGun(card.Name)) { stats.Skipped++; continue; }
                if (!NativeEraList.Any(e => e.Name == card.Era && e.Playable) || !eraNames.Contains(card.Era, StringComparer.Ordinal))
                    throw new InvalidDataException("Native creation date has no playable campaign era.");
                var tank = new Tank(id, card.Name, hash, card.Era, card.Price, Array.Empty<byte>(), blobPath,
                    card.MassKg, dangerous);
                found[id] = tank;
                if (communityNewestByName != null)
                {
                    var norm = CampaignCustomTankPolicy.NormalizeDesignName(card.Name);
                    var mtime = new FileInfo(path).LastWriteTimeUtc.Ticks;
                    if (norm.Length > 0 && (!communityNewestByName.TryGetValue(norm, out var cur) || mtime >= cur.ModifiedTicks))
                        communityNewestByName[norm] = (id, mtime);
                }
                stats.Accepted++; if (reused) stats.Reused++;
            }
            catch (Exception ex)
            {
                stats.Skipped++;
                if (ex is not UnknownCampaignPartsException) CampaignReadSafety.Skipped("community-marker", path, ex.Message);
            }
        }
    }

    private static List<string> SpreadIntoEmptyLaterEras(Dictionary<string, Tank> found)
    {
        var filled = new List<string>();
        var playable = NativeEraList.Where(era => era.Playable).Select(era => era.Name).ToArray();
        for (var index = 0; index < playable.Length; index++)
        {
            var source = playable[index];
            var empty = playable.Skip(index + 1).TakeWhile(era => !found.Values.Any(t => t.Era == era)).ToArray();
            if (empty.Length == 0) continue;
            var pool = found.Values.Where(t => t.Era == source).OrderBy(t => t.Price)
                .ThenBy(t => t.Id, StringComparer.Ordinal).ToArray();
            if (pool.Length == 0) continue;
            var slots = Math.Min(empty.Length + 1, pool.Length);
            for (var slot = 1; slot < slots; slot++)
            {
                var from = pool.Length * slot / slots;
                var to = pool.Length * (slot + 1) / slots;
                for (var position = from; position < to; position++)
                    found[pool[position].Id] = pool[position] with { Era = empty[slot - 1] };
                filled.Add(empty[slot - 1]);
            }
            Plugin.Logger.LogInfo($"Expedition test aid: {pool.Length} {source} tank(s) spread over "
                + string.Join(", ", new[] { source }.Concat(empty.Take(slots - 1))
                    .Select(era => $"{era}={found.Values.Count(t => t.Era == era)}"))
                + (slots - 1 < empty.Length ? $"; too few tanks for {string.Join(", ", empty.Skip(slots - 1))}" : "") + ".");
            index += slots - 1;
        }
        return filled;
    }

    internal Tank Find(string id, string era)
    {
        if (!tanks.TryGetValue(id, out var tank) || tank.Era != era)
            throw new InvalidOperationException($"The selected enemy '{id}' is unavailable in {era}. No other era was substituted.");
        return tank;
    }
    internal Tank FindAny(string id) => tanks.TryGetValue(id, out var tank) ? tank
        : throw new InvalidOperationException($"Pinned design '{id}' is missing.");
    internal string DescribeAny(string id)
    {
        var tank = FindAny(id);
        return $"{tank.Name} ({tank.Era}, {tank.Price:N0} each)";
    }

    // Pick a solid lower-mid tank (~33rd percentile) for non-WWI era starts instead of
    // the absolute cheapest outlier prototype, while ignoring veteran clones when possible.
    private static Tank PickEraStarter(IEnumerable<Tank> candidates)
    {
        var list = candidates.Where(t => !t.Name.EndsWith(" (Veteran)", StringComparison.Ordinal))
            .OrderBy(t => t.Price).ThenBy(t => t.Id, StringComparer.Ordinal).ToArray();
        if (list.Length == 0)
            list = candidates.OrderBy(t => t.Price).ThenBy(t => t.Id, StringComparer.Ordinal).ToArray();
        var pickIndex = list.Length <= 2 ? 0 : Math.Min(list.Length - 1, list.Length / 3);
        return list[pickIndex];
    }

    internal void ConfigureStartingEra(int index)
    {
        if (index < 0 || index >= Eras.Count) throw new ArgumentOutOfRangeException(nameof(index));
        var era = Eras[index].NativeId;
        var eraCandidates = tanks.Values.Where(t => t.Era == era && !t.DangerousOnly).ToArray();
        var selected = index == 0 && starterChoices.TryGetValue(era, out var firstId) ? Find(firstId, era)
            : eraCandidates.Length > 0 ? PickEraStarter(eraCandidates)
            : starterChoices.TryGetValue(era, out var id) ? Find(id, era)
            : throw new InvalidOperationException($"No starter tank without a minimum risk is available in {era}.");
        startingEraIndex = index;
        starterId = selected.Id;
        Starter = selected.Bytes.ToArray();
        starterMeasured = false;
        EnsureStarterBudget(selected.Price);
    }

    private void EnsureStarterBudget(decimal price)
    {
        var multiplier = RunDirector.FiniteEraBudget(1m, startingEraIndex);
        // Round upward here so six-decimal block flooring cannot remove the
        // second starter. This is a base-budget quote, not invented tank cost.
        InitialBudget = Math.Max(InitialBudget, decimal.Ceiling(checked(price * 2m / multiplier) * 1_000_000m) / 1_000_000m);
    }

    internal void MeasureStarterPrice(decimal price)
    {
        if (starterMeasured || price <= 0m) return;
        starterMeasured = true;
        // Header prices are integer native snapshots; preserve the exact live
        // quote when rounding would otherwise remove the starting friendly copy.
        EnsureStarterBudget(price);
        Plugin.Logger.LogInfo($"Expedition {Eras[startingEraIndex].NativeId} starter live price={price}; initial fleet ceiling={StartingBudget}.");
    }

    internal string Describe(string id, string era)
    {
        var tank = Find(id, era);
        var prices = tanks.Values.Where(t => t.Era == era).Select(t => t.Price).Distinct().OrderBy(p => p).ToArray();
        var position = Array.IndexOf(prices, tank.Price);
        var rank = prices.Length == 1 ? 0.5m : (decimal)position / (prices.Length - 1);
        var tier = rank < 1m / 3m ? "low cost" : rank < 2m / 3m ? "mid cost" : "high cost";
        return $"{tank.Name} ({tier}, {tank.Price:N0} each)";
    }

    private static int? MeasuredMass(int mass) => mass > 0 ? mass : null;

    private static string GameBuildHash()
    {
        try
        {
            using var input = File.OpenRead(Path.Combine(Paths.GameRootPath, "GameAssembly.dll"));
            using var sha = SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(input));
        }
        catch { return "unavailable-" + Guid.NewGuid().ToString("N"); }
    }

    internal static void BeginCardMetadataScan(bool availabilityHint = false)
    {
        var eras = string.Join("|", EraNames.Select(EraSignaturePart));
        // Mode (directed) never changes a blueprint's metadata, and part availability
        // is verified per cached entry via its stored PartGuids. Keeping context scoped
        // to eras + game build prevents full-pool re-scans when toggling Director or
        // installing unrelated part mods.
        var context = eras + "|game=" + GameBuildHash();
        CommunityCards.SetContext(context);
    }

    internal static bool TryReadCardFast(string path, bool community,
        out string hash, out CampaignCardMetadata? card, out bool skipped)
    {
        hash = string.Empty;
        card = null;
        skipped = false;
        var knownParts = CampaignPartCheck.CurrentKnownGuids();
        if (knownParts == null) return false;
        path = Path.GetFullPath(path);
        var file = new FileInfo(path);
        if (!file.Exists || file.Length is < 1 or > CampaignBlueprintBlob.MaximumBytes) return false;
        long blobLength = 0;
        if (community)
        {
            var markerHash = Path.GetFileNameWithoutExtension(path);
            if (string.IsNullOrEmpty(markerHash) || markerHash.Length != 64) return false;
            try
            {
                var blobPath = CampaignBlueprintBlob.PathFor(LibraryRoot, markerHash);
                var blobInfo = new FileInfo(blobPath);
                if (!blobInfo.Exists || blobInfo.Length is < 1 or > CampaignBlueprintBlob.MaximumBytes) return false;
                blobLength = blobInfo.Length;
            }
            catch { return false; }
        }
        if (!CommunityCards.TryGetFast(path, file.Length, file.LastWriteTimeUtc.Ticks,
                knownParts, blobLength, out hash, out card, out var skipReason))
            return false;
        skipped = skipReason != null;
        return true;
    }

    internal static CampaignCardMetadata ReadCardMetadata(string path, string hash, out bool reused, long blobLength = 0)
    {
        path = Path.GetFullPath(path);
        var file = new FileInfo(path);
        var length = file.Length;
        var modified = file.LastWriteTimeUtc.Ticks;
        if (length is < 1 or > CampaignBlueprintBlob.MaximumBytes) throw new InvalidDataException("Invalid blueprint size.");
        if (CommunityCards.TryGetFast(path, length, modified, CampaignPartCheck.CurrentKnownGuids(), blobLength,
                out var fastHash, out var fastCard, out var skipReason))
        {
            if (skipReason != null)
            {
                reused = true;
                if (skipReason == "unknown-parts")
                    throw new UnknownCampaignPartsException("Cached skip: design uses unknown part GUID(s).");
                throw new InvalidDataException("Cached skip: " + skipReason);
            }
            if (fastCard != null && fastHash == hash)
            { reused = true; return fastCard; }
        }
        if (CommunityCards.TryGet(path, length, modified, hash, out var cachedCard))
        { reused = true; return cachedCard; }
        reused = false;
        try
        {
            var card = VehicleCard.LoadVehicleCard(path);
            if (card == null || card.Cost <= 0 || string.IsNullOrWhiteSpace(card.Name))
                throw new InvalidDataException("Native vehicle card has no valid name/cost.");
            var usedGuids = CampaignPartCheck.ValidateAndReadGuids(path);
            var era = VehicleClassifications.GetEra(card.CreationDate)
                ?? throw new InvalidDataException("Native creation date has no campaign era.");
            var metadata = new CampaignCardMetadata(card.Name, card.CreationDate.ToString(), era.Name, card.Cost, MeasuredMass(card.Mass));
            file.Refresh();
            if (CampaignPartCheck.Ready && file.Length == length && file.LastWriteTimeUtc.Ticks == modified)
                CommunityCards.StoreFast(path, length, modified, hash, metadata, usedGuids, blobLength);
            return metadata;
        }
        catch (UnknownCampaignPartsException ex)
        {
            file.Refresh();
            if (CampaignPartCheck.Ready && file.Length == length && file.LastWriteTimeUtc.Ticks == modified)
                CommunityCards.StoreSkip(path, length, modified, "unknown-parts", ex.MissingGuids, blobLength);
            throw;
        }
        catch (Exception ex)
        {
            file.Refresh();
            if (CampaignPartCheck.Ready && file.Length == length && file.LastWriteTimeUtc.Ticks == modified)
                CommunityCards.StoreSkip(path, length, modified, ex.GetType().Name, null, blobLength);
            throw;
        }
    }

    private static string EraSignaturePart(string name)
    {
        try
        {
            var era = VehicleClassifications.GetEraByName(name);
            return era == null
                ? name + ":missing"
                : name + ":" + era.StartDate + ":" + EndDate(name) + ":" + era.Playable;
        }
        catch
        {
            return name + ":missing";
        }
    }

    // Last day of an era, always inside that era: the day before the next era
    // starts. Only the last native era keeps the game's open-ended sentinel
    // (TechDate.MaxValue); it cannot reach into a later era because none exists.
    internal static TechDate EndDate(string era)
    {
        var index = VehicleClassifications.GetEraIndexByName(era);
        if (index < 0) throw new InvalidOperationException($"Unknown native era '{era}'.");
        var end = VehicleClassifications.GetEraEndDate(index);
        var list = VehicleClassifications.eras
            ?? throw new InvalidOperationException("The game has not loaded its era list yet.");
        if (index >= list.Length - 1) return end;
        if (VehicleClassifications.GetEraIndex(end) == index) return end;
        // The game's own end date is outside the era: use the day before the next era.
        var corrected = list[index + 1].StartDate.AddDays(-1);
        if (VehicleClassifications.GetEraIndex(corrected) != index)
            throw new InvalidOperationException($"Native era '{era}' has no valid end date before the next era starts.");
        return corrected;
    }

    internal static string? EraOf(TechDate date) => VehicleClassifications.GetEra(date)?.Name;

    // The open-ended sentinel Expedition wrote while an era was the last one.
    internal static bool IsOpenEndedDate(TechDate date) => date == TechDate.MaxValue;

    // True for a date Expedition itself writes into a run-owned design: the open
    // sentinel or the end date of any native era.
    internal static bool IsExpeditionDate(TechDate date)
    {
        if (IsOpenEndedDate(date)) return true;
        foreach (var era in NativeEraList)
            if (date == EndDate(era.Name)) return true;
        return false;
    }

    // A date belongs to an era when the game classifies it there. The open
    // sentinel saved while that era was the last one still belongs to it for
    // Expedition's own run-owned designs and veterans: the game now classifies
    // the sentinel in whatever era is last.
    internal static bool DateBelongsToEra(TechDate date, string era) =>
        EraOf(date) == era || IsOpenEndedDate(date);

    // Enemy designs may be older than the era they fight in (SpreadTanksIntoEmptyLaterEras
    // moves earlier tanks into later eras), never newer.
    internal static bool DateFitsEra(TechDate date, string era)
    {
        if (DateBelongsToEra(date, era)) return true;
        var dateIndex = EraIndex(EraOf(date));
        return dateIndex >= 0 && dateIndex <= EraIndex(era);
    }
}
