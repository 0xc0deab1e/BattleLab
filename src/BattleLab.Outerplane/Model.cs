namespace BattleLab.Outerplane;

public enum Impact { Invalid, Incomplete, Deferred }
public sealed record Diagnostic(string Code, string Location, Impact Impact);
public sealed record TableVersion(int Schema, string Resource, string Hash);
public sealed record Imported<T>(T? Value, IReadOnlyList<Diagnostic> Diagnostics) where T : class;

// Input DTOs are supplied by the caller. They never become part of the normalized result.
public sealed record AccountJson(string Characters, string Items, string? Gifts = null,
    string? Archive = null, string? Synchro = null);
public sealed record Skills(int? First, int? Second, int? Ultimate, int? ChainPassive);
public sealed record CharacterInstance(ulong Id, int DefinitionId, int? FusionDefinitionId, int? FusionLevel,
    int? Experience, int? Transcendence, int? LimitBreak, Skills Skills, int? TrustExperience, int? TrustResetLevel)
{
    public int EffectiveDefinitionId => FusionDefinitionId ?? DefinitionId;
}
public enum ItemKind { Equipment, Material, Unclassified }
public sealed record SubOption(int Id, int? Level, int? BaseLevel);
public sealed record ItemInstance(ulong Id, int DefinitionId, ItemKind Kind, ulong? EquippedTo, int? Experience,
    int? Breakthrough, int? Quantity, int? Smelting, int? Lock, int? SelectedSubOption,
    int? SingularityStep, int? SingularityLevel, int? SingularityOption, IReadOnlyList<int>? MainOptions,
    IReadOnlyList<SubOption>? SubOptions)
{
    public ItemInstance WithOwner(ulong? owner) => this with { EquippedTo = owner };
}
public sealed record ArchiveState(IReadOnlyList<int> ItemIds, IReadOnlyDictionary<int, IReadOnlyList<int>> CharacterRewards,
    IReadOnlyDictionary<int, int> ItemRewards, IReadOnlyList<int> Relations, IReadOnlyList<(int Area, int Dungeon)> Events)
{
    public int? CharacterCompletionCount { get; internal init; }
}
public sealed record AccountState(IReadOnlyDictionary<ulong, CharacterInstance> Characters,
    IReadOnlyDictionary<ulong, ItemInstance> Items, IReadOnlyDictionary<int, int>? GiftLevels,
    ArchiveState? Archive, IReadOnlyDictionary<int, ulong>? Synchro, IReadOnlyList<Diagnostic> Diagnostics,
    int CharacterRows, int ItemRows, int EquippedRows);
public sealed record CharacterIdentity(int Id, int BirthStars, string? Element, string? Class)
{
    public string? Name { get; init; }
    public string? Variant { get; init; }
}
public sealed record EquipmentIdentity(int Id, string Slot, string Grade, int Stars, string? ArmorSet)
{
    public string? Name { get; init; }
}

public sealed record LevelOverride(int Level, string Source);
public sealed record AssemblyOptions(int? ArchiveLevel = null, int? ArchiveCount = null, LevelOverride? EffectiveLevel = null);
public sealed record Progress(int EarnedLevel, int EffectiveLevel, int MaximumLevel, int ModifierPermille,
    int Transcendence, int DisplayStars, int PlusSteps);
public sealed record DeferredEffect(string Source, string Key, decimal? Amount = null);
public sealed record ArchiveBonus(int? CompletionCount, int Level, decimal AttackRatePermille,
    decimal DefenseRatePermille, decimal HpRatePermille);

// All rate fields in a stat sheet use permille. Flat values use the game's display units.
public sealed record StatSheet(int Attack, int Defense, int MaxHp, int Speed, int Effectiveness, int Resistance,
    decimal CriticalChancePermille, decimal UncappedCriticalChancePermille, decimal CriticalDamagePermille,
    decimal PenetrationPermille, decimal DamageIncreasePermille, decimal DamageReductionPermille,
    decimal CriticalDamageReductionPermille);
public sealed record TalismanTeamOption(int OptionId, string Stat, int Permille);

public sealed record AssemblyResult(TableVersion Version, ulong CharacterId, int DefinitionId, Progress? Progress,
    StatSheet? Stats, IReadOnlyList<Diagnostic> Diagnostics, IReadOnlyList<DeferredEffect> DeferredEffects,
    IReadOnlyList<string> Assumptions)
{
    public int BreakDamageBonusPermille { get; internal init; }
    public int RevengeSetTier { get; internal init; }
    public int PatienceSetTier { get; internal init; }
    public int SwiftnessSetTier { get; internal init; }
    public int FortificationCharges { get; internal init; }
    public int WeaknessDamageBonusPermille { get; internal init; }
    public int AugmentationDamageBonusPermille { get; internal init; }
    public int ArmorEntryAp { get; internal init; }
    public int ExclusiveKillAp { get; internal init; }
    public int ExclusiveHitAp { get; internal init; }
    public bool ArmorEntryImmunity { get; internal init; }
    public int LifestealPermille { get; internal init; }
    public int CounterRatePermille { get; internal init; }
    public int ArmorDamageReductionPermille { get; internal init; }
    public IReadOnlyList<TalismanTeamOption> TeamTalismanOptions { get; internal init; } = [];
    internal StatSheet? PersonalBattleStats { get; init; }
    public ArchiveBonus? Archive { get; internal init; }
    public AffinityCombatEvidence? Affinity { get; internal init; }
    internal int AffinityAttackDelta { get; init; }
    internal int AffinityDefenseDelta { get; init; }
    internal int AffinityHpDelta { get; init; }

    public IEnumerable<DeferredEffect> CombatDeferredEffects(bool isPvp, bool isMonadGate, bool dailyGiftSpecified) =>
        DeferredEffectsFor(isPvp).Where(effect =>
            !(isMonadGate && AffinityRules.HasPinnedReference(Version.Resource) && effect.Key == "trust-combat-effects") &&
            !(dailyGiftSpecified && effect.Key == "daily-gift-activation-unverified"));

    // Mode-independent import keeps real PvE omissions. Filter only where
    // the reference mode explicitly excludes Affinity / Gift Infusion.
    public IEnumerable<DeferredEffect> DeferredEffectsFor(bool isPvp) =>
        isPvp && AffinityRules.ExcludedInPvp(Version.Resource)
            ? DeferredEffects.Where(effect => effect.Key is not ("trust-combat-effects" or "daily-gift-activation-unverified"))
            : DeferredEffects;
    public BattlePowerEstimate? DisplayPower { get; internal init; }
    public string Evidence => "FormulaDerived";
    public bool IsComplete => Stats is not null && Diagnostics.All(x => x.Impact == Impact.Deferred);
}
