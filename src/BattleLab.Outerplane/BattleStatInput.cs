using System.Globalization;

namespace BattleLab.Outerplane;

public sealed record BattleStatInput(int MaxHp, int Attack, int Defense, int Speed, int Effectiveness, int Resistance,
    decimal CriticalChance, decimal CriticalDamage, decimal Penetration, decimal DamageIncrease,
    decimal DamageReduction, decimal CriticalDamageReduction)
{
    // Deliberately emits only assembled scalars. Use with effect definitions that do not reapply the same static bonuses.
    public static BattleStatInput? FromAssembly(AssemblyResult result, bool allowPartial = false)
    {
        if (result.Stats is not { MaxHp: > 0, Speed: > 0 } s || (!allowPartial && !result.IsComplete)) return null;
        return new(s.MaxHp, s.Attack, s.Defense, s.Speed, s.Effectiveness, s.Resistance,
            s.CriticalChancePermille / 1000, s.CriticalDamagePermille / 1000, s.PenetrationPermille / 1000,
            s.DamageIncreasePermille / 1000, s.DamageReductionPermille / 1000, s.CriticalDamageReductionPermille / 1000);
    }

    public string ToDslStats()
    {
        (string Key, decimal Value)[] fields = [
            ("max_hp", MaxHp), ("attack", Attack), ("defense", Defense), ("speed", Speed), ("effectiveness", Effectiveness),
            ("resilience", Resistance), ("critical_rate", CriticalChance), ("critical_damage", CriticalDamage),
            ("penetration", Penetration), ("damage_increase", DamageIncrease), ("damage_reduction", DamageReduction),
            ("critical_damage_reduction", CriticalDamageReduction)
        ];
        return string.Join(" ", fields.Select(x => $"({x.Key} {x.Value.ToString(CultureInfo.InvariantCulture)})"));
    }
}
