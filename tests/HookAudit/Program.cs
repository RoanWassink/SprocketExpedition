using SprocketExpedition.Game;

const string oldHash = "3E58082804D97CF32FFD400E7427E767EF9576D23DB71B2BE96FBB7F825FC17B";
const string newHash = "77FC601748991DC2101435C6B72C7A5A4B3DC3C68429B349C2EFEE711F6D5388";
const string build02572 = "3715839904BBC520C11F1BEB9DCFEDF06CC50ADAA7F5D1D005C21855F462D0F3";
static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
Check(GameAssemblyQualification.Accepts(oldHash), "old qualified build rejected");
Check(GameAssemblyQualification.Accepts(newHash), "new audited build rejected");
Check(GameAssemblyQualification.Accepts(build02572), "0.2.57.2 (27481855) rejected");
foreach (var invalid in new string?[] { null, "", " ", newHash[..8], newHash + "0", newHash.ToLowerInvariant(), " " + newHash, new string('0', 64) })
    Check(!GameAssemblyQualification.Accepts(invalid), "malformed/unknown hash accepted");
foreach (var hash in new[] { oldHash, newHash, build02572 })
for (var i = 0; i < hash.Length; i++)
{
    var mutated = hash.ToCharArray();
    mutated[i] = mutated[i] == '0' ? '1' : '0';
    Check(!GameAssemblyQualification.Accepts(new string(mutated)), "one-character unknown hash accepted");
}
Console.WriteLine("PASS exact build gate: 3 accepted, 200 malformed/unknown hashes rejected");
BattleStatsHookChecks.Run();
