namespace SprocketExpedition.Game;

// Exact builds qualified by signature, RVA/ICF, layout and native-code audit.
// Unknown builds must fail closed before any hook or native component is loaded.
internal static class GameAssemblyQualification
{
    internal static bool Accepts(string? sha256) => sha256 is
        "3E58082804D97CF32FFD400E7427E767EF9576D23DB71B2BE96FBB7F825FC17B" or
        "77FC601748991DC2101435C6B72C7A5A4B3DC3C68429B349C2EFEE711F6D5388";
}
