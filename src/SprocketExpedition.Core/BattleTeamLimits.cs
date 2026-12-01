namespace SprocketExpedition.Core;

// Authored native marker capacities. Planning and the last-resort spawn guard
// must use the same limits; the friendly capacity includes the player.
public static class BattleTeamLimits
{
    public const int FriendlyIncludingPlayer = 8;
    public const int Enemies = 12;
    public const int Total = FriendlyIncludingPlayer + Enemies;
}
