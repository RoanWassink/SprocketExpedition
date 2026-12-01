#if CAMPAIGN
using System.Text.Json;
using SprocketExpedition.Core.Directing;

namespace SprocketExpedition.Game;

internal static class CampaignDirectorNotes
{
    internal static string Text = "";
}
internal sealed partial class CampaignNativeCatalogue
{
    private DirectorTank[]? directorMetadata;
    internal IReadOnlyList<DirectorTank> DirectorPool => directorMetadata ??= tanks.Values
        .OrderBy(t => t.Id, StringComparer.Ordinal).Select(DescribeDirectorTank).ToArray();
    private DirectorTank DescribeDirectorTank(Tank tank)
    {
        string? date = null;
        double? calibre = null;
        string? ammunition = null;
        try
        {
            using var document = JsonDocument.Parse(tank.Bytes);
            if (document.RootElement.TryGetProperty("header", out var header)
                && header.TryGetProperty("creationDate", out var nativeDate)) date = nativeDate.GetString();
            if (document.RootElement.TryGetProperty("blueprints", out var blueprints))
            {
                ammunition = JsonSerializer.Serialize(blueprints.EnumerateArray().Where(b => b.TryGetProperty("type", out var type)
                    && type.GetString() is "cannon" or "shell" or "ammunition" or "ammoRack").ToArray());
                foreach (var b in blueprints.EnumerateArray())
                    if (b.TryGetProperty("type", out var type) && type.GetString() == "cannon"
                        && b.TryGetProperty("blueprint", out var detail) && detail.TryGetProperty("caliber", out var value)
                        && value.TryGetDouble(out var mm)) calibre = Math.Max(calibre ?? 0, mm);
            }
        }
        catch { }
        return new(tank.Id, tank.Name, tank.Era, tank.Price,
            CampaignFormationLabels.Role(tank.Name, tank.MassKg, tank.Era).ToString(), tank.MassKg, date, calibre, ammunition) { Reserve = tank.Reserve };
    }
}
#endif
