namespace BattleLab.Outerplane;

public sealed record StatAxis(decimal Base, decimal Evolution, decimal AwakeningFlat, decimal AwakeningRate,
    decimal TranscendenceRate, decimal GearRate, decimal GearFlat, decimal PremiumFlat, decimal PremiumRate, decimal ArchiveRate);

public static class StatMath
{
    public static int Interpolate(int min, int max, int level, int modifierPermille)
    {
        var span = (decimal)max - min;
        var regular = decimal.Floor(span * (level - 1) / 99m);
        var breakthrough = level > 100 ? decimal.Floor(span * (level - 100) * modifierPermille / 99000m) : 0m;
        return checked((int)(min + regular + breakthrough));
    }

    public static int Compose(StatAxis axis)
    {
        var grown = axis.Base + axis.Evolution + axis.AwakeningFlat;
        var ordinary = decimal.Truncate(grown * (1000 + axis.AwakeningRate + axis.TranscendenceRate + axis.GearRate) / 1000);
        var buffed = decimal.Truncate((ordinary + axis.GearFlat + axis.PremiumFlat) * (1000 + axis.PremiumRate) / 1000);
        return checked((int)Math.Max(0, buffed + decimal.Truncate(axis.Base * axis.ArchiveRate / 1000)));
    }

    public static int ComposeSpeed(decimal baseSpeed, decimal evolution, decimal awakening, decimal gearRate,
        decimal gearFlat, decimal premiumFlat, decimal premiumRate)
    {
        var basis = baseSpeed + evolution + awakening;
        var total = basis + decimal.Floor(basis * gearRate / 1000) + gearFlat + premiumFlat;
        return checked((int)decimal.Truncate(total * (1000 + premiumRate) / 1000));
    }

    public static int LevelAt(int experience, IReadOnlyList<int> thresholds, float enchantCostPermille = 0)
    {
        var level = 0;
        var rate = enchantCostPermille > 0 ? enchantCostPermille / 1000f : 1f;
        for (var index = 0; index < thresholds.Count; index++)
        {
            // With no cost modifier, integer thresholds retain their full precision.
            var required = enchantCostPermille > 0 ? (long)MathF.Truncate(thresholds[index] * rate) : thresholds[index];
            if (required > experience) break;
            level = index;
        }
        return level;
    }

    public static decimal MainOption(decimal raw, int enhanceLevel, float enhanceFactor, int breakthrough,
        float breakthroughFactor, float singularityActivation, IEnumerable<float> singularitySteps)
    {
        var enhance = Accumulate(enhanceLevel, enhanceFactor);
        var tier = Accumulate(breakthrough, breakthroughFactor);
        var singularity = singularityActivation;
        foreach (var step in singularitySteps) singularity += step;
        var modifier = (1f + enhance) + singularity;
        var scaled = modifier * (float)raw;
        return (decimal)MathF.Truncate(scaled * (1f + tier));

        static float Accumulate(int count, float factor)
        {
            var result = 0f;
            for (var i = 0; i < count; i++) result += factor;
            return result;
        }
    }

    public static (decimal Value, int ReforgeTicks)? SubOption(decimal unit, int level, int baseLevel)
    {
        if (baseLevel < 0 || level < baseLevel) return null;
        var reforge = level - baseLevel;
        return (unit * (baseLevel + 1m + reforge), reforge);
    }
}
