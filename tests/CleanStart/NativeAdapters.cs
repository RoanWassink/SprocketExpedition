// Offline substitutes for native IO only. The catalogue builder, archive,
// blob, slot gate, offer generator and run persistence are production sources.
using System.Globalization;
using System.Text.Json;

namespace BepInEx
{
    internal static class Paths { internal static string ConfigPath = ""; internal static string GameRootPath = ""; }
}
namespace BepInEx.Configuration
{
    internal sealed class ConfigEntry<T> { internal T Value; internal ConfigEntry(T value) => Value = value; }
    internal sealed class ConfigFile
    {
        internal ConfigEntry<T> Bind<T>(string section, string key, T value, string description) => new(value);
    }
}
namespace Sprocket.TechTrees
{
    internal readonly record struct TechDate(int Year, int Month, int Day)
    {
        internal static TechDate MaxValue => new(9999,12,31);
        internal static TechDate Parse(string value)
        { var p=value.Split('.').Select(int.Parse).ToArray(); return new(p[0],p[1],p[2]); }
        internal TechDate AddDays(int days)
        { var d=new DateTime(Year,Month,Day).AddDays(days); return new(d.Year,d.Month,d.Day); }
        public override string ToString() => $"{Year:0000}.{Month:00}.{Day:00}";
    }
}
namespace Sprocket.Vehicles
{
    using Sprocket.TechTrees;
    internal sealed record EraDefinition(string Name, TechDate StartDate, bool Playable);
    internal static class VehicleClassifications
    {
        internal static EraDefinition[] eras = Array.Empty<EraDefinition>();
        internal static EraDefinition? GetEraByName(string name) => eras.FirstOrDefault(e=>e.Name==name);
        internal static EraDefinition? GetEra(TechDate date) => eras.LastOrDefault(e=> Key(e.StartDate)<=Key(date));
        internal static int GetEraIndexByName(string name) => Array.FindIndex(eras,e=>e.Name==name);
        internal static int GetEraIndex(TechDate date) => Array.FindIndex(eras,e=>e==GetEra(date));
        internal static TechDate GetEraEndDate(int index) => index==eras.Length-1 ? TechDate.MaxValue : eras[index+1].StartDate.AddDays(-1);
        static int Key(TechDate date)=>date.Year*10000+date.Month*100+date.Day;
        internal static void Read(string directory)
        {
            eras=Directory.GetFiles(directory,"*.json").Select(path=>
            {
                using var json=JsonDocument.Parse(File.ReadAllText(path),new JsonDocumentOptions{AllowTrailingCommas=true,CommentHandling=JsonCommentHandling.Skip});
                var r=json.RootElement;
                return new EraDefinition(r.GetProperty("name").GetString()!,TechDate.Parse(r.GetProperty("start").GetString()!),r.GetProperty("playable").GetBoolean());
            }).OrderBy(e=>Key(e.StartDate)).ToArray();
        }
    }
}
namespace Sprocket.Vehicles.Serialization
{
    using Sprocket.TechTrees;
    internal sealed record VehicleCard(string Name, decimal Cost, int Mass, TechDate CreationDate)
    {
        internal static int NativeLoads;
        internal static VehicleCard LoadVehicleCard(string path)
        {
            NativeLoads++;
            using var json=JsonDocument.Parse(File.ReadAllBytes(path)); var h=json.RootElement.GetProperty("header");
            return new(h.GetProperty("name").GetString()!,h.GetProperty("cost").GetDecimal(),h.GetProperty("mass").GetInt32(),TechDate.Parse(h.GetProperty("creationDate").GetString()!));
        }
    }
}
namespace SprocketExpedition.Game
{
    using SprocketExpedition.Core.Run;
    using Sprocket.TechTrees;
    internal static class Plugin { internal static TestLogger Logger = new(); }
    internal sealed class TestLogger
    {
        internal void LogInfo(string message)=>Console.WriteLine(message);
        internal void LogWarning(string message)=>Console.WriteLine(message);
        internal void LogError(string message)=>Console.WriteLine(message);
    }
    internal static class CampaignFactionDesigns
    { internal static string FactionName => Path.Combine(BepInEx.Paths.ConfigPath, "factions", "Expedition-offline"); }
    internal static class CampaignVeteranUnlocks
    { internal static string DirectoryPath=>Path.Combine(BepInEx.Paths.ConfigPath,"SprocketExpedition","veterans"); }
    internal static class CampaignPartCheck
    {
        private static readonly HashSet<string> offlineKnown = new(StringComparer.Ordinal);
        internal static bool Ready => true;
        internal static string CacheSignature => "offline-substituted-part-database";
        internal static int NativeChecks;
        internal static IReadOnlySet<string>? CurrentKnownGuids() => offlineKnown;
        internal static void ThrowIfUnknownParts(string path) { NativeChecks++; } // native database is substituted in this suite
        internal static string[] ValidateAndReadGuids(string path) { NativeChecks++; return Array.Empty<string>(); }
    }
    internal sealed class UnknownCampaignPartsException : IOException
    {
        internal string[] MissingGuids { get; }
        internal UnknownCampaignPartsException(string message, string[]? missingGuids = null) : base(message)
            => MissingGuids = missingGuids ?? Array.Empty<string>();
    }
    internal static class CustomBattleBlueprintResolver
    {
        internal sealed record Unit(TechDate CreationDate);
        internal static Unit? CreateLockedUnit(byte[] bytes,out string? error)
        { error="Native instantiation is unavailable offline; no veterans allowed."; return null; }
    }
}
