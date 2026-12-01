namespace SprocketExpedition.Game;

// Shared by the native Play path and the offline call-order regression.
internal static class CampaignPlaySafety
{
    internal const int FriendlyLimit = Core.BattleTeamLimits.FriendlyIncludingPlayer;
    internal const int EnemyLimit = Core.BattleTeamLimits.Enemies;

    internal static (int Friendly, int Enemy) LimitCapacity(int friendly, int enemy, int friendlyMarkers = FriendlyLimit,
        int enemyMarkers = EnemyLimit, Action<string>? warn = null)
    {
        var kept = (Friendly: Math.Clamp(friendly, 0, Math.Max(0, Math.Min(FriendlyLimit, friendlyMarkers))),
            Enemy: Math.Clamp(enemy, 0, Math.Max(0, Math.Min(EnemyLimit, enemyMarkers))));
        if (kept.Friendly != friendly || kept.Enemy != enemy)
        {
            try { warn?.Invoke($"Expedition spawn: capacity exceeded; first N retained: friendly {friendly}->{kept.Friendly}, enemy {enemy}->{kept.Enemy}."); }
            catch { /* A logging failure must not stop Play. */ }
        }
        return kept;
    }

    internal static int[] LimitLineup(IReadOnlyList<int> counts, int capacity, int playerIndex = -1)
    {
        var kept = new int[counts.Count];
        var remaining = Math.Max(0, capacity);
        if (remaining > 0 && playerIndex >= 0 && playerIndex < counts.Count && counts[playerIndex] > 0)
        { kept[playerIndex] = 1; remaining--; }
        for (var i = 0; i < counts.Count; i++)
        {
            var n = Math.Min(Math.Max(0, counts[i] - kept[i]), remaining);
            kept[i] += n; remaining -= n;
        }
        return kept;
    }

    internal static async Task NotifyCombatStartedAsync(Func<Task> started, Action? after, Action<Exception> failed)
    {
        try { await started(); after?.Invoke(); }
        catch (Exception ex) { failed(ex); }
    }
}
