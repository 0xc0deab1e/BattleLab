namespace BattleLab.Outerplane;

public enum NormalEquipmentEffect { Reliability, Assurance, Momentum }

public sealed record NormalEquipmentPassive(NormalEquipmentEffect Effect, string Slot,
    IReadOnlyList<int> DefinitionIds, IReadOnlyList<int> TierPermille);

public static class NormalEquipmentPassives
{
    // GV 1.11.802 equipment.json and equipment-passives.json. See the normal equipment guide.
    public static IReadOnlyList<NormalEquipmentPassive> Definitions { get; } = Array.AsReadOnly<NormalEquipmentPassive>(
    [
        new(NormalEquipmentEffect.Reliability, "weapon",
            Array.AsReadOnly<int>([22, 172, 322, 472, 622, 772, 92181, 92182, 92183, 93481, 93482, 93483]),
            Array.AsReadOnly<int>([200, 250, 300, 350, 400])),
        new(NormalEquipmentEffect.Assurance, "weapon",
            Array.AsReadOnly<int>([19, 169, 319, 469, 619, 769, 92151, 92152, 92153, 93381, 93382, 93383]),
            Array.AsReadOnly<int>([200, 250, 300, 350, 400])),
        new(NormalEquipmentEffect.Momentum, "weapon",
            Array.AsReadOnly<int>([5, 155, 305, 455, 605, 755, 92011, 92012, 92013]),
            Array.AsReadOnly<int>([50, 60, 75, 85, 100]))
    ]);

    private static readonly IReadOnlyDictionary<int, NormalEquipmentPassive> ByDefinition =
        Definitions.SelectMany(effect => effect.DefinitionIds.Select(id => (id, effect)))
            .ToDictionary(row => row.id, row => row.effect);

    public static bool IsNormalSlot(string slot) => slot is "weapon" or "accessory";

    public static string EquipmentId(string slot, int definitionId) =>
        FormattableString.Invariant($"outerplane-{slot}-{definitionId}");

    public static bool Supports(string slot, int definitionId, int? breakthrough) =>
        breakthrough is >= 0 and <= 4 && ByDefinition.TryGetValue(definitionId, out var effect) && effect.Slot == slot;
}
