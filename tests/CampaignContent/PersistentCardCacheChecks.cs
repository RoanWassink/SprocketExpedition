using System.Diagnostics;
using System.Text.Json;
using SprocketExpedition.Game;

internal static class PersistentCardCacheChecks
{
    internal static void Run()
    {
        var checks = 0;
        void Check(bool ok, string label) { if (!ok) throw new Exception(label); checks++; Console.WriteLine("PASS " + label); }
        var root = Path.Combine(AppContext.BaseDirectory, "cache-evidence");
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "card-metadata.json");
        if (File.Exists(path)) File.Delete(path);
        var logs = new List<string>();
        var files = Enumerable.Range(0, 700).Select(i => Path.Combine(root, "tank-" + i + ".blueprint")).ToArray();
        var hash = new string('a', 64);
        var nativeChecks = 0;
        CampaignCardMetadataCache<CampaignCardMetadata> Start(string context = "era1|directed=true|game1|parts1")
        { var cache = new CampaignCardMetadataCache<CampaignCardMetadata>(path, logs.Add); cache.SetContext(context); return cache; }
        void Scan(CampaignCardMetadataCache<CampaignCardMetadata> cache)
        {
            foreach (var file in files)
                if (!cache.TryGet(file, 100, 10, hash, out _))
                {
                    nativeChecks++;
                    cache.Store(file, 100, 10, hash, new("Tank", "1950.01.01", "Coldwar", 123, 30000));
                }
            cache.Save();
        }
        var watch = Stopwatch.StartNew();
        Scan(Start()); var coldMs = watch.Elapsed.TotalMilliseconds;
        Check(nativeChecks == 700, "first process checks all 700 native headers");
        watch.Restart(); var second = Start(); Scan(second); var warmMs = watch.Elapsed.TotalMilliseconds;
        Check(nativeChecks == 700 && second.Reused == 700, "second process reuses all 700 persisted headers without native calls");
        var hint = new CampaignCardMetadataCache<CampaignCardMetadata>(path, logs.Add);
        hint.SetContext("era1|directed=false|game1|parts1", "era1|directed=true|game1|parts1");
        Check(hint.TryGet(files[0], 100, 10, hash, out _), "pre-selection menu hint preserves the previous directed mode's valid cache");
        hint.SetContext("era1|directed=true|game1|parts1");
        Check(hint.TryGet(files[0], 100, 10, hash, out _), "selecting the previous directed mode reuses the menu cache without revalidation");
        hint.SetContext("era1|directed=false|game1|parts1");
        Check(!hint.TryGet(files[0], 100, 10, hash, out _), "actual mode change still requires native revalidation after menu hint");
        foreach (var folder in new[] { "community", "dangerous", "reserve", "factions", "stock" })
        {
            var file = Path.Combine(root, folder, "tank.blueprint");
            var cache = Start(); cache.Store(file, 100, 10, hash, new("Tank", "1950.01.01", "Coldwar", 123, 30000)); cache.Save();
            var reload = Start(); Check(reload.TryGet(file, 100, 10, hash, out _), folder + " path persists and reloads");
        }
        var current = Start();
        foreach (var identity in new[] { (101L, 10L, hash), (100L, 11L, hash), (100L, 10L, new string('b', 64)) })
        {
            current.Store(files[0], 100, 10, hash, new("Tank", "1950.01.01", "Coldwar", 123, 30000));
            Check(!current.TryGet(files[0], identity.Item1, identity.Item2, identity.Item3, out _), "changed length/mtime/hash forces native recheck");
        }
        foreach (var context in new[] { "era2|directed=true|game1|parts1", "era1|directed=false|game1|parts1", "era1|directed=true|game2|parts1", "era1|directed=true|game1|parts2" })
        {
            Scan(Start()); var changed = Start(context);
            Check(!changed.TryGet(files[0], 100, 10, hash, out _), "era/directed/game/parts context change discards disk cache");
        }
        File.WriteAllText(path, "{broken");
        logs.Clear(); nativeChecks = 0; Scan(Start());
        Check(nativeChecks == 700 && logs.Count == 1 && logs[0].Contains("unreadable/corrupt"), "corrupt cache rebuilds with exactly one diagnostic");
        using (var json = JsonDocument.Parse(File.ReadAllBytes(path)))
        {
            var allowed = new[] { "Name", "Date", "Era", "Price", "MassKg" };
            Check(json.RootElement.GetProperty("Entries").EnumerateObject().All(e => e.Value.GetProperty("Value")
                .EnumerateObject().All(p => allowed.Contains(p.Name))), "persisted values contain only five approved scalar fields, no blueprint bytes");
        }
        var original = File.ReadAllBytes(path);
        using (var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        { var locked = Start(); Scan(locked); }
        Check(File.ReadAllBytes(path).SequenceEqual(original), "unreadable/locked cache never throws and failed replacement preserves previous file");
        Check(!Directory.GetFiles(root, "*.tmp").Any(), "atomic writes leave no temporary files after success or failure");
        var schema = File.ReadAllText(path).Replace("\"SchemaVersion\":2", "\"SchemaVersion\":99");
        File.WriteAllText(path, schema); var newer = Start();
        Check(!newer.TryGet(files[0], 100, 10, hash, out _), "different cache schema invalidates persisted metadata");
        File.WriteAllText(path, System.Text.Encoding.UTF8.GetString(original).Replace(
            "\"Context\":\"era1|directed=true|game1|parts1\"", "\"Context\":null"));
        var noContext = Start();
        Check(!noContext.TryGet(files[0], 100, 10, hash, out _), "missing/null cache context never matches an absent menu alternative");

        // 0.6.0 fast path: per-entry part GUIDs + negative skip cache + zero-hash reload.
        var fastPath = Path.Combine(root, "fast-card-metadata.json");
        if (File.Exists(fastPath)) File.Delete(fastPath);
        var partA = "11111111-1111-1111-1111-111111111111";
        var partB = "22222222-2222-2222-2222-222222222222";
        var partNew = "33333333-3333-3333-3333-333333333333";
        var knownInitial = new HashSet<string>(StringComparer.Ordinal) { partA, partB };
        var knownWithExtraMod = new HashSet<string>(StringComparer.Ordinal) { partA, partB, partNew };
        var knownAfterRemoval = new HashSet<string>(StringComparer.Ordinal) { partA };
        var fast1 = new CampaignCardMetadataCache<CampaignCardMetadata>(fastPath, logs.Add);
        fast1.SetContext("era1|game1");
        fast1.StoreFast(files[0], 100, 10, hash, new("TankA", "1950.01.01", "Coldwar", 123, 30000), new[] { partA }, blobLength: 500);
        fast1.StoreFast(files[1], 100, 10, hash, new("TankB", "1950.01.01", "Coldwar", 456, 40000), new[] { partA, partB }, blobLength: 600);
        fast1.StoreSkip(files[2], 100, 10, "SerializationException");
        fast1.StoreSkip(files[3], 100, 10, "unknown-parts", new[] { partNew });
        fast1.Save();

        var fast2 = new CampaignCardMetadataCache<CampaignCardMetadata>(fastPath, logs.Add);
        fast2.SetContext("era1|game1");
        Check(fast2.TryGetFast(files[0], 100, 10, knownWithExtraMod, 500, out var h0, out var c0, out var s0)
            && s0 == null && h0 == hash && c0?.Name == "TankA",
            "adding an unrelated mod part keeps cached tanks valid on fast path");
        Check(!fast2.TryGetFast(files[0], 100, 10, knownWithExtraMod, 501, out _, out _, out _),
            "changed blob length invalidates community fast-path entry");
        Check(!fast2.TryGetFast(files[1], 100, 10, knownAfterRemoval, 600, out _, out _, out _),
            "removing a required mod part invalidates only affected tanks");
        Check(fast2.TryGetFast(files[2], 100, 10, knownInitial, 0, out _, out var c2, out var s2)
            && c2 == null && s2 == "SerializationException",
            "broken blueprint stays negatively cached without re-parsing");
        Check(fast2.TryGetFast(files[3], 100, 10, knownInitial, 0, out _, out _, out var s3a)
            && s3a == "unknown-parts",
            "missing-part blueprint stays negatively cached while part is still missing");
        Check(!fast2.TryGetFast(files[3], 100, 10, knownWithExtraMod, 0, out _, out _, out _),
            "installing the previously missing mod part re-admits the skipped blueprint");
        File.WriteAllLines(Path.Combine(root, "cache.log"), logs);
        File.WriteAllText(Path.Combine(root, "managed-timing.json"), JsonSerializer.Serialize(new {
            cards = 700, coldManagedMs = coldMs, warmManagedMs = warmMs, avoidedNativeChecks = 700,
            nativeTimeSaving = "Unmeasured: native reads replaced by a scalar allocation, not a simulated delay." }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"PASS PersistentCardCache: {checks} checks (native IO substituted).");
    }
}
