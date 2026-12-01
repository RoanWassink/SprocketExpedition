namespace SprocketExpedition.Game;

internal static class CampaignSpawnBuildPolicy
{
    // Only terminal initial construction is evidence of failure. Crew whose
    // health cannot be read, and vehicles previously built with crew, stay unknown.
    internal static bool FailedEnemy(bool setupComplete, bool spawned, bool enemy,
        bool crewPreviouslyPresent, bool hasWorkspace, int crewSlots) =>
        setupComplete && spawned && enemy && !crewPreviouslyPresent && (!hasWorkspace || crewSlots == 0);
}
