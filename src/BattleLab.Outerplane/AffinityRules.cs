using System.Globalization;

namespace BattleLab.Outerplane;

internal sealed record AffinityDefinition(string Stat, (int Level, int Amount)[] Steps);

// A resolved amount is input evidence, NOT an already-applied battle stat.
// The existing mode-independent assembly must remain reusable in PvP/PvE.
public sealed record AffinityCombatEvidence(int? Level, string? Stat, int? Flat,
    int? DailyGiftInfusionPermille, string Status)
{
    public bool RequiresCombatImplementation => Status == "unresolved" || Flat is > 0;
    public string Description => FormattableString.Invariant(
        $"affinity: {Status}; level={Level?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}; {Stat ?? "axis-unknown"} flat={Flat?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}; daily-gift-eligibility={DailyGiftInfusionPermille?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}; not applied to mode-independent sheet");
}

internal static class AffinityRules
{
    // GV802/903 agree on the source reward definitions. Client-derived evidence
    // (see OUTERPLANE_BATTLE_POWER.md) excludes both effects in PvP, and
    // Affinity from the display sheet. Do not infer rules for unknown versions.
    internal static bool HasPinnedReference(string resource) => resource is "1.11.802" or "1.11.903";
    internal static bool ExcludedInPvp(string resource) => HasPinnedReference(resource);

    internal static int[] ValidCurve(int[] curve) =>
        curve.Length == 101 && curve[0] == 0 && curve[1] == 0 &&
        curve.Skip(2).Zip(curve.Skip(1), (a,b) => a > b).All(x => x)
            ? curve : [];

    internal static AffinityCombatEvidence? Resolve(StaticData tables, CharacterDefinition definition,
        CharacterInstance character)
    {
        var reward = definition.Affinity;
        var gift = definition.DailyGiftInfusionPermille;
        var hasInput = character.TrustExperience is > 0 || character.TrustResetLevel is > 0;
        if (reward is null && gift is null && !hasInput) return null;

        // Gear Solver's public curve maps cumulative TrustExp directly. A
        // nonzero ResetTrustLevel has no verified conversion in this model.
        int? level = character.TrustExperience is >= 0 and var xp &&
            character.TrustResetLevel is not > 0 && tables.AffinityExperience.Length > 0
                ? Math.Max(1, StatMath.LevelAt(xp, tables.AffinityExperience)) : null;

        if (reward is not null && level is { } known)
        {
            var amount = reward.Steps.Where(step => step.Level <= known).Sum(step => step.Amount);
            return new(level, reward.Stat, amount, gift, "source-mapped");
        }
        // The compact GV903 source explicitly defines absent trust as no reward.
        // GV802 has no compact trust mapping, so it must remain unknown at 20+.
        if (reward is null && tables.Version.Resource == "1.11.903" &&
            tables.Characters.Values.Any(candidate => candidate.Affinity is not null))
            return new(level, null, 0, gift, "no-reward-in-source");
        if (level is < 20 && HasPinnedReference(tables.Version.Resource))
            return new(level, reward?.Stat, 0, gift, "below-first-reward");
        return new(level, reward?.Stat, null, gift, "unresolved");
    }
}
