namespace BattleLab.Outerplane;

public enum SpecFeasibility { RejectedByCheckedRules, Undetermined }
// Choose this only for ordinary equipment covered by the official 2026 reforge guide.
public enum SpecGearRules { TableOnly, OrdinaryReforge2026 }

/// <summary>Evidence about a proposed state; not proof that the state is obtainable in game.</summary>
public sealed record SpecValidation(TableVersion Version, SpecFeasibility Feasibility,
    IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>Opt-in preflight for hypothetical builds. Observed account import and owned-item optimization
/// intentionally do not use this filter. This does not calculate stats or infer an acquisition path.</summary>
public static class SpecSpace
{
    public static SpecValidation Validate(StaticData tables, CharacterInstance character,
        IEnumerable<ItemInstance> gear, LevelOverride? effectiveLevel = null,
        IReadOnlyDictionary<ulong, SpecGearRules>? gearRules = null,
        IReadOnlyDictionary<ulong, SpecOrigin>? origins = null)
    {
        var checks = new List<Diagnostic>();
        void Reject(string code, string path) => checks.Add(new(code, path, Impact.Invalid));
        void Unknown(string code, string path) => checks.Add(new(code, path, Impact.Incomplete));
        void Nonnegative(int? value, string path)
        {
            if (value is null) Unknown("spec-missing-counter", path);
            else if (value < 0) Reject("spec-negative-counter", path);
        }

        const string actor = "character";
        Nonnegative(character.Experience, actor + "/experience");
        Nonnegative(character.LimitBreak, actor + "/limit-break");
        Nonnegative(character.Transcendence, actor + "/transcendence");
        if (character.FusionDefinitionId is not null || character.FusionLevel is not null)
            Nonnegative(character.FusionLevel, actor + "/fusion");
        if (character.TrustExperience is not null) Nonnegative(character.TrustExperience, actor + "/trust-experience");
        if (character.TrustResetLevel is not null) Nonnegative(character.TrustResetLevel, actor + "/trust-reset");
        if (tables.Characters.TryGetValue(character.EffectiveDefinitionId, out var definition))
        {
            if (character.FusionDefinitionId.HasValue && character.FusionLevel is >= 0 and var fusion &&
                !definition.Fusion.ContainsKey(fusion))
                Unknown("spec-unmapped-fusion-level", actor + "/fusion");
            if (character.Transcendence is >= 0 and var rank && !definition.Transcendence.ContainsKey(rank))
                Unknown("spec-unmapped-transcendence", actor);
            if (character.LimitBreak is >= 0 and var stage)
            {
                // Share the assembly cap, but do not treat the assembly fallback as live evidence.
                var cap = tables.CharacterLevelCap(definition.Identity, stage);
                if (cap is null) Unknown("spec-unmapped-limit-break", actor);
                if (effectiveLevel is not null)
                {
                    if (effectiveLevel.Level < 1 || (cap is not null && effectiveLevel.Level > cap.Maximum))
                        Reject("spec-effective-level-outside-assembly-cap", actor);
                    if (string.IsNullOrWhiteSpace(effectiveLevel.Source))
                        Unknown("spec-missing-level-evidence", actor);
                }
            }
        }
        else Unknown("spec-unmapped-character", actor);

        var skills = new[] { character.Skills.First, character.Skills.Second, character.Skills.Ultimate };
        for (var i = 0; i < skills.Length; i++)
        {
            if (skills[i] is null) Unknown("spec-missing-skill-rank", actor + "/skill/" + (i + 1));
            else if (skills[i] < 1 || skills[i] > StaticImport.MaxSkillLevel)
                Reject("spec-skill-outside-assembly-range", actor + "/skill/" + (i + 1));
        }

        var occupiedSlots = new HashSet<string>(StringComparer.Ordinal);
        var instances = new HashSet<ulong>();
        var position = 0;
        foreach (var item in gear)
        {
            var path = "gear/" + position++;
            if (!instances.Add(item.Id)) Reject("spec-repeated-item-instance", path);
            if (item.Kind == ItemKind.Material) Reject("spec-material-in-loadout", path);
            if (item.Kind != ItemKind.Equipment || !tables.Equipment.TryGetValue(item.DefinitionId, out var equipment))
            {
                Unknown("spec-unmapped-equipment", path);
                continue;
            }
            var identity = equipment.Identity;
            if (equipment.ClassLimit is { } requiredClass)
            {
                var characterClass = definition?.Identity.Class;
                bool KnownClass(string? code) => code is "CCT_MAGE" or "CCT_ATTACKER" or "CCT_DEFENDER" or "CCT_RANGER" or "CCT_PRIEST";
                if (!KnownClass(requiredClass) || !KnownClass(characterClass))
                    Unknown("spec-equipment-class-not-mapped", path);
                else if (requiredClass != characterClass) Reject("spec-equipment-class-mismatch", path);
            }
            if (!occupiedSlots.Add(SpecGearSpace.SlotKey(identity.Slot))) Reject("spec-repeated-equipment-slot", path);
            Nonnegative(item.Experience, path + "/experience");
            Nonnegative(item.Breakthrough, path + "/breakthrough");
            Nonnegative(item.SingularityStep, path + "/ascension");
            Nonnegative(item.SingularityLevel, path + "/singularity");
            if (item.SingularityStep == 0 && item.SingularityLevel > 0)
                Reject("spec-inactive-singularity-level", path);
            if (item.SingularityStep is >= 0 and <= 1 && item.SingularityLevel > tables.Enhance.SingularitySteps.Length)
                Unknown("spec-singularity-level-not-in-table", path);
            var enhancement = tables.EnhancementLevel(item);
            if (enhancement is null)
                Unknown("spec-enhancement-not-calculable", path);

            // For these two wire slots SubOptionList positions are sockets, including zero padding.
            // The derived gem table is optional; never turn missing data into zero slots.
            if (identity.Slot is "exclusive" or "ooparts" &&
                item.SubOptions is { } sockets && sockets.Any(s => s.Id > 0))
            {
                var capacity = enhancement.HasValue ? SpecGearSpace.GemSlotsAt(tables, item.DefinitionId, enhancement.Value) : null;
                if (capacity is null)
                    Unknown("spec-gem-socket-capacity-unknown", path);
                for (var index = 0; index < sockets.Count; index++)
                {
                    var socket = sockets[index];
                    if (socket.Id <= 0) continue;
                    if (!tables.Gems.ContainsKey(socket.Id)) Unknown("spec-socket-option-not-mapped-as-gem", path);
                    if (capacity.HasValue && index >= capacity.Value)
                        Reject("spec-gem-in-locked-socket", path + "/socket/" + (index + 1));
                }
            }

            if (item.MainOptions is null) Unknown("spec-missing-main-options", path);
            foreach (var id in item.MainOptions ?? [])
                if (id < 0) Reject("spec-negative-option-id", path + "/main");
                else if (id > 0 && !tables.Options.ContainsKey(id)) Unknown("spec-unmapped-main-option", path);
            var ordinary = gearRules?.GetValueOrDefault(item.Id) == SpecGearRules.OrdinaryReforge2026;
            var mainTypes = new HashSet<(string Stat, string Apply)>();
            if (ordinary)
                foreach (var id in item.MainOptions ?? [])
                    if (tables.Options.TryGetValue(id, out var main) && main.Value is not null)
                        mainTypes.Add((main.Stat, main.Apply));
            var subTypes = new HashSet<(string Stat, string Apply)>();
            var lines = 0;
            if (item.SubOptions is null) Unknown("spec-missing-sub-options", path);
            foreach (var sub in item.SubOptions ?? [])
            {
                if (sub.Id < 0) { Reject("spec-negative-option-id", path + "/sub"); continue; }
                if (sub.Id == 0 || tables.Gems.ContainsKey(sub.Id)) continue;
                lines++;
                if (ordinary && sub.Level > 5) // Raw level 0 denotes one visible segment.
                    Reject("spec-ordinary-sub-stat-exceeds-six-segments", path);
                if (!tables.Options.TryGetValue(sub.Id, out var option) || option.Value is null)
                    Unknown("spec-unmapped-sub-option", path);
                else
                {
                    if (ordinary && identity is { Grade: "unique", Stars: 6 } &&
                        SpecGearSpace.IsOrdinarySlot(identity.Slot) &&
                        origins?.GetValueOrDefault(item.Id) == SpecOrigin.LegendaryTransistoneAll)
                    {
                        var axis = SpecGearSpace.DescribeOption(tables, sub.Id);
                        if (axis is not { Deferred: false, AssemblyKey: { } key })
                            Unknown("spec-transistone-sub-stat-type-unknown", path);
                        else if (!SpecGearSpace.IsTransistoneAllAxis(key))
                            Reject("spec-transistone-all-sub-stat-outside-pool", path);
                    }
                    if (ordinary)
                    {
                        var type = (option.Stat, option.Apply);
                        if (!subTypes.Add(type)) Reject("spec-duplicate-ordinary-sub-stat", path);
                        if (mainTypes.Contains(type)) Reject("spec-ordinary-sub-stat-matches-main", path);
                    }
                    if (sub.Level is not { } level || sub.BaseLevel is not { } baseRank)
                        Unknown("spec-missing-option-level", path);
                    else if (StatMath.SubOption(1m, level, baseRank) is null)
                        Reject("spec-invalid-option-ticks", path);
                }
            }
            if (origins?.TryGetValue(item.Id, out var origin) == true)
            {
                var profile = SpecGearSpace.Describe(tables, item.DefinitionId)!;
                if (!ordinary || identity is not { Grade: "unique", Stars: 6 } ||
                    !SpecGearSpace.IsOrdinarySlot(identity.Slot))
                    Unknown("spec-origin-profile-outside-scope", path);
                else
                {
                    var rawLines = (item.SubOptions ?? []).Where(s => s.Id > 0 && !tables.Gems.ContainsKey(s.Id)).ToArray();
                    if (rawLines.Any(s => s.Level is not (>= 0 and <= 5) || s.BaseLevel is not (>= 0 and <= 5)))
                        Unknown("spec-origin-needs-resolved-ranks", path);
                    else
                    {
                        long? budget = item.SingularityStep switch
                        {
                            0 => profile.BaseReforgeBudget,
                            1 => (long?)profile.BaseReforgeBudget + profile.ActivationReforgeBonus,
                            _ => null
                        };
                        var check = SpecGearSpace.Check(origin, rawLines.Select(s =>
                            new SpecAffixLine(s.BaseLevel!.Value + 1, s.Level!.Value + 1)).ToArray(),
                            budget is >= 0 and <= int.MaxValue ? (int)budget : null);
                        foreach (var reason in check.Reasons)
                        {
                            if (check.Status == SpecConstraintStatus.ViolatesCheckedRules) Reject("spec-" + reason, path);
                            else Unknown("spec-" + reason, path);
                        }
                    }
                }
            }
            if (ordinary && item.SingularityStep == 1 && item.SingularityLevel > 5)
                Reject("spec-ordinary-singularity-exceeds-plus15", path);
            if (ordinary && lines > 4) Reject("spec-too-many-ordinary-sub-stats", path);
            if (ordinary && item.SingularityStep == 1 &&
                identity.Slot is "exclusive" or "talisman" or "ooparts")
                Reject("spec-ordinary-ascension-slot-ineligible", path);
        }
        Unknown("spec-acquisition-and-growth-not-proven", "build");
        return new(tables.Version, checks.Any(x => x.Impact == Impact.Invalid)
            ? SpecFeasibility.RejectedByCheckedRules : SpecFeasibility.Undetermined, checks.AsReadOnly());
    }
}
