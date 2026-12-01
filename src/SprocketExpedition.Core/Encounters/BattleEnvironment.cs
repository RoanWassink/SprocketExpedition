namespace SprocketExpedition.Core.Encounters;

public enum BattleEnvironmentPreset
{
    Day,
    Dawn,
    Overcast,
    Foggy,
    Dusk,
    Night
}

public sealed record EnvironmentProfile(
    BattleEnvironmentPreset Preset,
    string Label,
    string ShortTag,
    float TimeCycleFraction,
    float FogDistance,
    float CloudR,
    float CloudG,
    float CloudB,
    float CloudA,
    string Note);

// Deterministic battlefield lighting, fog and cloud cover presets.
// Pure Core logic: no Unity dependency. Applied at the native BattleConfig.Environment boundary.
public static class BattleEnvironment
{
    private const ulong FnvOffset = 14695981039346656037UL;
    private const ulong FnvPrime = 1099511628211UL;

    // Sprocket EnvironmentController.SetTimeCycleFraction maps:
    //   0.00 = Sunrise (06:00), 0.25 = Noon (12:00), 0.50 = Sunset (18:00), 0.75 = Midnight (00:00).
    // Sun is enabled for t < 0.50; moon is enabled for t >= 0.50; sunset tint = |t - 0.25| * 4.
    private static readonly IReadOnlyDictionary<BattleEnvironmentPreset, EnvironmentProfile> Profiles =
        new Dictionary<BattleEnvironmentPreset, EnvironmentProfile>
        {
            [BattleEnvironmentPreset.Day] = new(
                BattleEnvironmentPreset.Day, "Clear Day", "DAY",
                0.28f, 3000f, 0.30f, 0.20f, 0.10f, 0.00f,
                "Clear midday visibility."),
            [BattleEnvironmentPreset.Dawn] = new(
                BattleEnvironmentPreset.Dawn, "Dawn", "DAWN",
                0.045f, 1600f, 0.45f, 0.35f, 0.20f, 0.05f,
                "Low morning sun and light haze."),
            [BattleEnvironmentPreset.Overcast] = new(
                BattleEnvironmentPreset.Overcast, "Overcast", "OVERCAST",
                0.34f, 1400f, 0.85f, 0.80f, 0.70f, 0.45f,
                "Heavy cloud cover and flat lighting."),
            [BattleEnvironmentPreset.Foggy] = new(
                BattleEnvironmentPreset.Foggy, "Heavy Fog", "FOGGY",
                0.14f, 420f, 0.75f, 0.70f, 0.65f, 0.40f,
                "Dense fog — short visual engagement range."),
            [BattleEnvironmentPreset.Dusk] = new(
                BattleEnvironmentPreset.Dusk, "Dusk", "DUSK",
                0.49f, 1400f, 0.55f, 0.40f, 0.25f, 0.10f,
                "Fading sunset twilight — optics or lamps help."),
            [BattleEnvironmentPreset.Night] = new(
                BattleEnvironmentPreset.Night, "Night", "NIGHT",
                0.75f, 950f, 0.35f, 0.30f, 0.25f, 0.15f,
                "Pitch-dark midnight battle — thermal/NVG sights or headlights recommended.")
        };

    public static EnvironmentProfile Profile(BattleEnvironmentPreset preset) =>
        Profiles.TryGetValue(preset, out var profile) ? profile : Profiles[BattleEnvironmentPreset.Day];

    public static bool TryParse(string? value, out BattleEnvironmentPreset preset)
    {
        if (!string.IsNullOrWhiteSpace(value)
            && Enum.TryParse<BattleEnvironmentPreset>(value.Trim(), ignoreCase: false, out preset)
            && Enum.IsDefined(typeof(BattleEnvironmentPreset), preset))
        {
            return true;
        }
        preset = BattleEnvironmentPreset.Day;
        return false;
    }

    public static bool IsValidName(string? value) => TryParse(value, out _);

    // Deterministic per-offer selection. Cold War+ eras (eraIndex >= 5) regularly
    // feature Night and Dusk battles so thermal/NVG sights shine, while Cautious
    // cards never roll Night so players without lights/optics always have a bright option.
    public static BattleEnvironmentPreset Select(
        long seed,
        int round,
        int offerRoll,
        int eraIndex,
        EncounterRisk risk,
        bool isBoss,
        bool allowNight = true)
    {
        var hash = Hash(seed, round, offerRoll, eraIndex, (int)risk, isBoss ? 1 : 0);
        var roll = (int)(hash % 100UL);
        var modern = eraIndex >= 5;

        if (isBoss)
        {
            if (modern && allowNight)
            {
                return roll switch
                {
                    < 22 => BattleEnvironmentPreset.Night,
                    < 40 => BattleEnvironmentPreset.Dusk,
                    < 56 => BattleEnvironmentPreset.Foggy,
                    < 72 => BattleEnvironmentPreset.Dawn,
                    < 86 => BattleEnvironmentPreset.Overcast,
                    _ => BattleEnvironmentPreset.Day
                };
            }
            return roll switch
            {
                < 28 => BattleEnvironmentPreset.Day,
                < 48 => BattleEnvironmentPreset.Dawn,
                < 66 => BattleEnvironmentPreset.Overcast,
                < 84 => BattleEnvironmentPreset.Dusk,
                _ => BattleEnvironmentPreset.Foggy
            };
        }

        // Cautious cards stay clear/bright (no Night) so players are never forced
        // into darkness if they have not fitted headlights, NVG or thermals.
        if (risk == EncounterRisk.Cautious)
        {
            return roll switch
            {
                < 45 => BattleEnvironmentPreset.Day,
                < 68 => BattleEnvironmentPreset.Dawn,
                < 86 => BattleEnvironmentPreset.Overcast,
                _ => BattleEnvironmentPreset.Foggy
            };
        }

        if (modern && allowNight)
        {
            var nightChance = risk == EncounterRisk.Dangerous ? 30 : 22;
            if (roll < nightChance) return BattleEnvironmentPreset.Night;
            if (roll < nightChance + 18) return BattleEnvironmentPreset.Dusk;
            if (roll < nightChance + 32) return BattleEnvironmentPreset.Foggy;
            if (roll < nightChance + 44) return BattleEnvironmentPreset.Dawn;
            if (roll < nightChance + 54) return BattleEnvironmentPreset.Overcast;
            return BattleEnvironmentPreset.Day;
        }

        // Earlier eras (or Night disabled): mostly daylight with atmospheric variety,
        // plus a small Night chance on Dangerous cards when Night is enabled.
        if (allowNight && risk == EncounterRisk.Dangerous && roll < 8)
            return BattleEnvironmentPreset.Night;

        return roll switch
        {
            < 40 => BattleEnvironmentPreset.Day,
            < 58 => BattleEnvironmentPreset.Dawn,
            < 73 => BattleEnvironmentPreset.Overcast,
            < 86 => BattleEnvironmentPreset.Foggy,
            _ => BattleEnvironmentPreset.Dusk
        };
    }

    private static ulong Hash(long seed, int round, int offerRoll, int eraIndex, int risk, int boss)
    {
        unchecked
        {
            ulong h = FnvOffset;
            h = Mix(h ^ (ulong)seed);
            h = Mix(h ^ (uint)round);
            h = Mix(h ^ (uint)offerRoll);
            h = Mix(h ^ (uint)eraIndex);
            h = Mix(h ^ (uint)risk);
            h = Mix(h ^ (uint)boss);
            h = Mix(h ^ 0xE117AUL);
            return h;
        }
    }

    private static ulong Mix(ulong value)
    {
        unchecked
        {
            value ^= value >> 30;
            value *= FnvPrime;
            value ^= value >> 27;
            value *= 0x94D049BB133111EBUL;
            value ^= value >> 31;
            return value;
        }
    }
}
