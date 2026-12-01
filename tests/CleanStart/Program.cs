using System.Text;
using System.Text.Json;
using BepInEx;
using Sprocket.Vehicles;
using SprocketExpedition.Core;
using SprocketExpedition.Core.Encounters;
using SprocketExpedition.Core.Persistence;
using SprocketExpedition.Core.Run;
using SprocketExpedition.Game;

var source = new DirectoryInfo(AppContext.BaseDirectory);
while (source != null && !File.Exists(Path.Combine(source.FullName,"src","SprocketExpedition.Game","Plugin.cs"))) source=source.Parent;
var copy=Environment.GetEnvironmentVariable("EXPEDITION_CLEAN_COPY") ?? Path.Combine(source!.Parent!.FullName,"clean-copy");
if (!Directory.Exists(Path.Combine(copy, "game", "Sprocket_Data", "StreamingAssets", "Eras")))
{
    Console.WriteLine("SKIP clean-start fixture: set EXPEDITION_CLEAN_COPY to a prepared clean-copy folder");
    return 0;
}
var scratch=Path.Combine(copy,"evidence","test-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(scratch);
var logs=new List<string>();
CampaignReadSafety.Log=message=>{logs.Add(message);Console.WriteLine(message);};
int checks=0;
void Check(bool value,string message) { if(!value)throw new Exception(message);checks++;Console.WriteLine("PASS "+message); }
try
{
    Paths.ConfigPath=copy; Paths.GameRootPath=Path.Combine(copy,"game");
    VehicleClassifications.Read(Path.Combine(Paths.GameRootPath,"Sprocket_Data","StreamingAssets","Eras"));
    var playable=VehicleClassifications.eras.Where(e=>e.Playable).Select(e=>e.Name).ToArray();
    Check(!playable.Contains("Coldwar")&&playable.Contains("Coldwar1")&&playable.Contains("Coldwar2")&&playable.Contains("Coldwar3"),"post-switch era inputs");
    CampaignNativeCatalogue.Configure(new BepInEx.Configuration.ConfigFile());
    // Only an offline build identity in the disposable fixture tree; no game binary is copied.
    File.WriteAllText(Path.Combine(Paths.GameRootPath, "GameAssembly.dll"), "managed-test-game-build-1");
    if (args.Length == 2 && args[0] == "--cache-startup-probe")
    {
        var cacheFile = Path.Combine(copy, "SprocketExpedition", "cache", "card-metadata.json");
        if (args[1].EndsWith("cold", StringComparison.Ordinal) && File.Exists(cacheFile)) File.Delete(cacheFile);
        if (args[1].StartsWith("directed-", StringComparison.Ordinal))
        {
            foreach (var category in new[] { "reserve", "faction" })
            {
                var fixtureBytes = Encoding.UTF8.GetBytes("{\"header\":{\"name\":\"Offline " + category
                    + "\",\"cost\":12345,\"mass\":30000,\"creationDate\":\"1950.01.01\"},\"blueprints\":[]}");
                var hash = CampaignBlueprintBlob.Hash(fixtureBytes);
                var file = category == "reserve" ? Path.Combine(copy, "SprocketExpedition", "community-blueprints-reserve", hash + ".blueprint")
                    : Path.Combine(copy, "factions", "fixture", "Blueprints", "Vehicles", "offline.blueprint");
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                if (!File.Exists(file)) File.WriteAllBytes(file, fixtureBytes);
                if (category == "reserve") CampaignBlueprintBlob.Write(CampaignNativeCatalogue.LibraryRoot, hash, fixtureBytes);
            }
        }
        if (args[1] is "mtime" or "hash")
        {
            using var cache = JsonDocument.Parse(File.ReadAllBytes(cacheFile));
            var stockFile = cache.RootElement.GetProperty("Entries").EnumerateObject().Select(p => p.Name)
                .First(p => p.StartsWith(Path.Combine(Paths.GameRootPath, "Sprocket_Data"), StringComparison.OrdinalIgnoreCase));
            Check(Path.GetFullPath(stockFile).StartsWith(Path.GetFullPath(copy) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
                "mutation target stays inside disposable fixture");
            var stamp = File.GetLastWriteTimeUtc(stockFile);
            if (args[1] == "mtime") File.SetLastWriteTimeUtc(stockFile, stamp.AddSeconds(2));
            else
            {
                var text = File.ReadAllText(stockFile);
                var match = System.Text.RegularExpressions.Regex.Match(text, "\"name\"\\s*:\\s*\"([^\"\\\\]+)\"");
                var offset = match.Groups[1].Index;
                var changed = text[..offset] + (text[offset] == 'Z' ? 'Y' : 'Z') + text[(offset + 1)..];
                var length = new FileInfo(stockFile).Length;
                File.WriteAllText(stockFile, changed, new UTF8Encoding(false));
                File.SetLastWriteTimeUtc(stockFile, stamp);
                Check(new FileInfo(stockFile).Length == length, "hash mutation preserves file length and mtime");
            }
        }
        if (args[1] == "corrupt") File.WriteAllText(cacheFile, "{broken");
        CampaignEraAvailability.EnsureStarted();
        for (var step = 0; step < 10000 && !CampaignEraAvailability.Ready; step++) CampaignEraAvailability.Pump(1);
        Check(CampaignEraAvailability.Ready, "production New Game availability completes within bounded pump calls");
        if (args[1].StartsWith("directed-", StringComparison.Ordinal)) CampaignNativeCatalogue.DirectedPoolEnabled = true;
    }
    var content=CampaignNativeCatalogue.Get();
    if (args.Length == 2 && args[0] == "--cache-startup-probe")
    {
        var loads = Sprocket.Vehicles.Serialization.VehicleCard.NativeLoads;
        var partChecks = CampaignPartCheck.NativeChecks;
        Check(content.Definition.Eras.SelectMany(e => e.Enemies).Count() > 50, "startup probe scans production catalogue");
        Check(args[1].EndsWith("warm", StringComparison.Ordinal) ? loads == 0 && partChecks == 0
            : args[1] is "mtime" or "hash" ? loads == 1 && partChecks == 1 : loads > 0 && partChecks == loads,
            "separate process " + args[1] + " nativeLoads=" + loads + " nativePartChecks=" + partChecks);
        File.WriteAllText(Path.Combine(copy, "evidence", "startup-" + args[1] + ".json"),
            JsonSerializer.Serialize(new { process = Environment.ProcessId, phase = args[1], nativeLoads = loads, nativePartChecks = partChecks,
                catalogue = content.Definition.Version, tanks = content.Definition.Eras.Sum(e => e.Enemies.Count) }));
        return 0;
    }
    Check(content.Definition.Eras.SelectMany(e=>e.Enemies).Count()>50,"real community markers accepted by production builder");
    if (args.Length == 1 && args[0] == "--generator-inputs")
    {
        for (var index = 0; index < content.Eras.Count; index++)
        {
            content.ConfigureStartingEra(index);
            var engine = new RunDirector();
            Check(engine.NewRun(new RunConfiguration("cleanstart-0.4.3", 42,
                new ScenarioValue(content.InitialBudget, content.Definition.PriceUnitId), content.Eras, content.Definition.Version)
                { AdventureRules = true, AdventureVersion = 7, StartingEraIndex = index }).IsAccepted,
                "export actual starting economy " + content.Eras[index].NativeId);
            using var starter = JsonDocument.Parse(content.Starter);
            var price = starter.RootElement.GetProperty("header").GetProperty("cost").GetDecimal();
            Check(engine.ConfirmDesign(new DesignQuote(new BlueprintReference("starter", CampaignBlueprintBlob.Hash(content.Starter),
                content.Eras[index], Array.Empty<ModRequirement>()), new ScenarioValue(price, content.Definition.PriceUnitId),
                true, true, null)).IsAccepted, "export actual confirmed starter " + content.Eras[index].NativeId);
            var request = engine.CreateOfferRequest();
            File.WriteAllText(Path.Combine(copy, "evidence", $"generator-input-{index}.json"),
                JsonSerializer.Serialize(new { index, budget = request.AvailableBudget.Value, definition = content.Definition, request }));
        }
        Console.WriteLine("PASS exported current production generator inputs for every starting era.");
        return 0;
    }
    var table=new List<object>();
    for(int index=0;index<content.Eras.Count;index++)
    {
        content.ConfigureStartingEra(index);
        var root=Path.Combine(scratch,"start-"+index);
        if (index == 0) content.PinTo(root);
        var director=new RunDirector();
        Check(director.NewRun(new RunConfiguration(Guid.NewGuid().ToString("N"),42,
            new ScenarioValue(content.InitialBudget,content.Definition.PriceUnitId),content.Eras,content.Definition.Version)
            {AdventureRules=true,AdventureVersion=7,StartingEraIndex=index}).IsAccepted,"new run "+content.Eras[index].NativeId);
        var hash=CampaignBlueprintBlob.Hash(content.Starter);
        using var starter=JsonDocument.Parse(content.Starter);
        var price=starter.RootElement.GetProperty("header").GetProperty("cost").GetDecimal();
        Check(director.ConfirmDesign(new DesignQuote(new BlueprintReference("starter",hash,content.Eras[index],Array.Empty<ModRequirement>()),
            new ScenarioValue(price,content.Definition.PriceUnitId),true,true,null)).IsAccepted,"confirm starter "+content.Eras[index].NativeId);
        var catalogue=new SeededEncounterCatalogue(content.Definition,new CatalogueOptions(ContentQualification.Candidate,false,true) { GenerationLog = Console.WriteLine });
        var offers=catalogue.TryGenerateOffers(director.CreateOfferRequest());
        Check(offers.IsSuccess&&offers.Offers.Count>0,"offers generated "+content.Eras[index].NativeId+": "+string.Join(";",offers.Diagnostics));
        Check(director.SetOffers(offers.Offers).IsAccepted,"offers accepted "+content.Eras[index].NativeId);
        var store=new RunStore(root);
        Check(store.SaveCheckpoint(director.Snapshot!,new[]{new BlueprintSnapshot(hash,content.Starter)}).IsCommitted,"checkpoint saved "+index);
        var load=store.LoadActiveRun(ModAvailability.None);
        Check(load.CanResume,"production run reload "+index);
        if (index == 0)
            Check(CampaignNativeCatalogue.ForSlot(store,load,false).Definition.Version==content.Definition.Version,"production catalogue reload");
        table.Add(new {Era=content.Eras[index].NativeId,Tanks=content.Definition.Eras[index].Enemies.Count,Offers=offers.Offers.Count});
    }
    File.WriteAllText(Path.Combine(copy,"evidence","tanks-per-era.json"),JsonSerializer.Serialize(table,new JsonSerializerOptions{WriteIndented=true}));
    Check(!Directory.EnumerateFileSystemEntries(Path.Combine(copy,"SprocketExpedition","slots")).Any(),"clean input slots remain empty");

    // A real persisted slot whose era no longer exists, never a throw-based fake.
    Paths.ConfigPath=scratch;
    var unknown=new RunDirector();
    Check(unknown.NewRun(new RunConfiguration(Guid.NewGuid().ToString("N"),7,new ScenarioValue(100,"test"),
        new[]{new EraReference("WWI"),new EraReference("Coldwar")},"native.cost.1.old")).IsAccepted,"unknown-era fixture created");
    var oldStore=CampaignSlotManager.Store(1);
    Check(oldStore.SaveCheckpoint(unknown.Snapshot!).IsCommitted,"unknown-era checkpoint persisted");
    var before=Directory.GetFiles(oldStore.RootDirectory,"*",SearchOption.AllDirectories).ToDictionary(p=>p,p=>CampaignBlueprintBlob.Hash(File.ReadAllBytes(p)));
    var old=CampaignSlotManager.Read(1,playable,Path.Combine(scratch,"library"));
    Check(old?.Phase=="unreadable (old version)"&&old.Describe().Contains("unreadable (old version)"),"unknown Coldwar slot shows unreadable label");
    _=CampaignSlotManager.Read(1,playable,Path.Combine(scratch,"library"));
    Check(logs.Count(l=>l.StartsWith("Expedition skipped slot ")&&l.Contains(oldStore.RootDirectory))==1,"one log for repeated unreadable slot");
    Check(before.All(p=>CampaignBlueprintBlob.Hash(File.ReadAllBytes(p.Key))==p.Value),"rejected slot bytes unchanged");
    Check(CampaignSlotManager.ArchiveSlot(1)&&CampaignSlotManager.IsEmpty(1),"unreadable slot archives and frees slot");
    var checkpointRoot=CampaignSlotManager.Root(2);
    Directory.CreateDirectory(checkpointRoot);File.WriteAllText(Path.Combine(checkpointRoot,"active-run.json"),"{broken");
    Check(CampaignSlotManager.Read(2,playable,"unused")?.Phase=="unreadable (old version)","unparseable checkpoint/index skipped");
    var summaryRoot=CampaignSlotManager.Root(3);
    Directory.CreateDirectory(summaryRoot);File.WriteAllText(Path.Combine(summaryRoot,"slot-summary.json"),"{broken");
    Check(CampaignSlotManager.Read(3,playable,"unused")?.Phase=="unreadable (old version)","unparseable slot summary skipped");

    var broken=Path.Combine(scratch,"broken-archive");
    Directory.CreateDirectory(Path.Combine(broken,"catalogues"));
    File.WriteAllText(Path.Combine(broken,"catalogues",CampaignBlueprintBlob.Hash(Encoding.UTF8.GetBytes("broken"))+".json"),"{bad-json");
    Check(CampaignCatalogueArchive.Read(broken,"broken")==null,"unparseable archive skipped without exception");
    _=CampaignCatalogueArchive.Read(broken,"broken");
    Check(logs.Count(l=>l.StartsWith("Expedition skipped catalogue-archive ")&&l.Contains(broken))==1,"one log for repeated bad archive");

    var failureConfig=Path.Combine(scratch,"bad-community");
    Paths.ConfigPath=failureConfig;
    var markers=CampaignNativeCatalogue.CommunityDirectory;
    Directory.CreateDirectory(markers);
    var library=CampaignNativeCatalogue.LibraryRoot;
    var bytes=Encoding.UTF8.GetBytes("{\"header\":{\"name\":\"Bad hash\",\"cost\":10,\"mass\":1000,\"creationDate\":\"1918.11.11\"}}");
    var digest=CampaignBlueprintBlob.Hash(bytes);
    var marker=Path.Combine(markers,digest+".blueprint");File.WriteAllBytes(marker,bytes);
    Check(!CampaignBlueprintBlob.TryCommunity(marker,library,out _),"missing blob skipped without exception");
    var blob=CampaignBlueprintBlob.Write(library,digest,bytes);
    File.WriteAllText(blob,"corrupted");
    Check(!CampaignBlueprintBlob.TryCommunity(marker,library,out _),"corrupt blob hash skipped without exception");
    // A separate marker proves the builder continues beyond a missing blob too.
    var missingBytes=Encoding.UTF8.GetBytes("{\"header\":{\"name\":\"Missing\",\"cost\":10,\"mass\":1000,\"creationDate\":\"1918.11.11\"}}");
    var missingHash=CampaignBlueprintBlob.Hash(missingBytes);
    File.WriteAllBytes(Path.Combine(markers,missingHash+".blueprint"),missingBytes);
    var oldBytes=Encoding.UTF8.GetBytes("{\"header\":{\"ro"+"anShellProfile\":\"old\"}}");
    var oldHash=CampaignBlueprintBlob.Hash(oldBytes);
    var oldMarker=Path.Combine(markers,oldHash+".blueprint");File.WriteAllBytes(oldMarker,oldBytes);
    Check(!CampaignBlueprintBlob.TryCommunity(oldMarker,library,out _),"old key marker skipped without exception");
    var bomBytes=new byte[]{0xef,0xbb,0xbf}.Concat(oldBytes).ToArray();
    var bomHash=CampaignBlueprintBlob.Hash(bomBytes);
    var bomMarker=Path.Combine(markers,bomHash+".blueprint");File.WriteAllBytes(bomMarker,bomBytes);
    Check(!CampaignBlueprintBlob.TryCommunity(bomMarker,library,out _),"old key in BOM blueprint skipped without exception");
    var oldPlayer=new RunDirector();
    Check(oldPlayer.NewRun(new RunConfiguration(Guid.NewGuid().ToString("N"),7,new ScenarioValue(100,"test"),
        new[]{new EraReference("WWI"),new EraReference("Interwar")},"fixture.old-player")).IsAccepted,"old player fixture run created");
    Check(oldPlayer.ConfirmDesign(new DesignQuote(new BlueprintReference("old-player",oldHash,new EraReference("WWI"),Array.Empty<ModRequirement>()),
        new ScenarioValue(10,"test"),true,true,null)).IsAccepted,"old player fixture design confirmed");
    var oldPlayerStore=CampaignSlotManager.Store(4);
    Check(oldPlayerStore.SaveCheckpoint(oldPlayer.Snapshot!,new[]{new BlueprintSnapshot(oldHash,oldBytes)}).IsCommitted,"old player blueprint persisted");
    Check(CampaignSlotManager.Read(4,playable,library)?.Phase=="unreadable (old version)","old key in saved player blueprint makes slot unreadable");
    CampaignNativeCatalogue.Reset();
    var fallback=CampaignNativeCatalogue.Get();
    Check(fallback.Definition.Eras.SelectMany(e=>e.Enemies).All(e=>e.Blueprint.SnapshotHash!=digest&&e.Blueprint.SnapshotHash!=missingHash),"production build continues past corrupt and missing blobs");
    Paths.ConfigPath=Path.Combine(scratch,"empty-library");
    CampaignNativeCatalogue.Reset();
    var empty=CampaignNativeCatalogue.Get();
    var emptyDirector=new RunDirector();
    Check(emptyDirector.NewRun(new RunConfiguration(Guid.NewGuid().ToString("N"),42,new ScenarioValue(empty.InitialBudget,empty.Definition.PriceUnitId),empty.Eras,empty.Definition.Version)
        {AdventureRules=true,AdventureVersion=7}).IsAccepted,"empty community library starts a stock-backed run");
    File.WriteAllLines(Path.Combine(copy,"evidence","skip-lines.log"),logs);
    Console.WriteLine($"PASS CleanStart: {checks} checks; production builder/storage/offers; native IO substituted; no game launched.");
    return 0;
}
catch(Exception ex){Console.Error.WriteLine("FAIL "+ex);return 1;}
