namespace BattleLab.Outerplane;

public sealed record SpecBaseStat(string Stat, int LevelOne, int LevelHundred, bool IsRate);
public sealed record SpecLevelCap(int LimitBreak, int MaximumLevel, int ModifierPermille, bool AssemblyFallback);
public sealed record SpecTranscendence(int InternalRank, int DisplayStars, int PlusSteps, int PassiveSkillRank);
public sealed record SpecEvolution(int Stage, int? MinimumEffectiveLevel);
public sealed record SpecGeasRows(int NodeId, string Source, IReadOnlyList<int> AccountLevels);
public sealed record SpecCharacterProfile(TableVersion Version, CharacterIdentity Identity,
    IReadOnlyList<SpecBaseStat> BaseStats, IReadOnlyList<SpecLevelCap> LevelCaps,
    IReadOnlyList<SpecTranscendence> Ranks, IReadOnlyList<SpecEvolution> Evolutions)
{
    /// <summary>Stat contribution rows only; not an unlock or growth graph.</summary>
    public IReadOnlyList<int> FusionStatRows { get; init; } = [];
    public IReadOnlyList<SpecGeasRows> GeasStatRows { get; init; } = [];
}

/// <summary>Table-backed assembly bounds, not proof of reachable progression.</summary>
public static class SpecCharacterSpace
{
    public static SpecCharacterProfile? Describe(StaticData tables, int effectiveDefinitionId)
    {
        if (!tables.Characters.TryGetValue(effectiveDefinitionId, out var definition)) return null;
        var prefix = $"{definition.Identity.BirthStars}|";
        var zero = tables.CharacterLevelCap(definition.Identity, 0)!;
        var levels = new List<SpecLevelCap> { new(0, zero.Maximum, zero.Modifier, true) };
        foreach (var (key, cap) in tables.LevelCaps)
            if (key.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(key.AsSpan(prefix.Length), out var stage) && stage > 0)
                levels.Add(new(stage, cap.Maximum, cap.Modifier, false));
        return new(tables.Version, definition.Identity,
            Array.AsReadOnly(definition.Base.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x =>
                new SpecBaseStat(x.Key, x.Value.Min, x.Value.Max, StaticImport.IsPercent(x.Key))).ToArray()),
            Array.AsReadOnly(levels.OrderBy(x => x.LimitBreak).ToArray()),
            Array.AsReadOnly(definition.Transcendence.OrderBy(x => x.Key).Select(x =>
                new SpecTranscendence(x.Key, x.Value.DisplayStars, x.Value.PlusSteps, x.Value.SkillLevel)).ToArray()),
            Array.AsReadOnly(definition.Evolution.Keys.Order().Select(stage => new SpecEvolution(stage,
                tables.EvolutionLevels.TryGetValue(stage, out var minimum) ? minimum : null)).ToArray()))
        {
            FusionStatRows = Array.AsReadOnly(definition.Fusion.Keys.Order().ToArray()),
            GeasStatRows = Array.AsReadOnly(definition.Geas.OrderBy(pair => pair.Key)
                .Select(pair => new SpecGeasRows(pair.Key, pair.Value.Source,
                    Array.AsReadOnly(pair.Value.Levels.Keys.Order().ToArray()))).ToArray())
        };
    }

    /// <summary>Pre-gear static assembly with the same account-level bonuses and uncertainties.
    /// Do not add this sheet to separate final stats: assembly has non-additive coefficients.</summary>
    public static AssemblyResult ComposeUnequipped(StaticData tables, AccountState account, ulong characterId,
        AssemblyOptions? options = null) => StatAssembly.Compose(tables,
            account with { Items = new Dictionary<ulong, ItemInstance>() }, characterId, options);
}
