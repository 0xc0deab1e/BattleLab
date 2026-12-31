namespace BattleLab.Outerplane;

public static class StatAssembly
{
    public static AssemblyResult Compose(StaticData tables, AccountState account, ulong characterId,
        AssemblyOptions? options = null) => Compose(tables, account, characterId, options, false);

    public static AssemblyResult Compose(StaticData tables, AccountState account, ulong characterId,
        AssemblyOptions? options, bool includeDisplayPower) =>
        Compose(tables, account, characterId, options, includeDisplayPower, false);

    public static AssemblyResult Compose(StaticData tables, AccountState account, ulong characterId,
        AssemblyOptions? options, bool includeDisplayPower, bool includeAffinityHypotheses)
    {
        options ??= new();
        var path = $"characters/{characterId}";
        var diagnostics = new List<Diagnostic>();
        var deferred = new List<DeferredEffect>();
        var assumptions = new List<string>();
        ArchiveBonus? archiveBonus = null;
        AffinityCombatEvidence? affinity = null;
        if (!account.Characters.TryGetValue(characterId, out var character))
        {
            Issue("missing-character-instance", path);
            return Result(null, null, 0);
        }
        var equipped = account.Items.Values.Where(x => x.EquippedTo == characterId).OrderBy(x => x.Id).ToArray();
        var itemPaths = equipped.Select(x => $"items/{x.Id}").ToHashSet(StringComparer.Ordinal);
        diagnostics.AddRange(account.Diagnostics.Where(x =>
            x.Location == path || x.Location.StartsWith(path + "/", StringComparison.Ordinal) ||
            itemPaths.Any(item => x.Location == item || x.Location.StartsWith(item + "/", StringComparison.Ordinal)) ||
            x.Location.StartsWith("gifts", StringComparison.Ordinal) ||
            (options.EffectiveLevel is null && x.Location.StartsWith("synchro", StringComparison.Ordinal))));
        if (!tables.Characters.TryGetValue(character.EffectiveDefinitionId, out var definition))
        {
            Issue("missing-effective-definition", path);
            return Result(null, null, character.EffectiveDefinitionId);
        }
        if (character.Experience is not { } xp || character.LimitBreak is not { } step ||
            character.Transcendence is not { } star)
            return Result(null, null, definition.Identity.Id);
        var cap = tables.CharacterLevelCap(definition.Identity, step);
        if (cap is null)
        {
            Issue("unknown-limit-break", path);
            return Result(null, null, definition.Identity.Id);
        }
        var earned = Math.Min(cap.Maximum, Math.Max(1, StatMath.LevelAt(xp, tables.Experience)));
        var level = earned;
        if (options.EffectiveLevel is { } supplied)
        {
            if (supplied.Level < 1 || supplied.Level > cap.Maximum || string.IsNullOrWhiteSpace(supplied.Source))
                Issue("invalid-effective-level-override", path);
            else
            {
                level = supplied.Level;
                assumptions.Add("effective-level: " + supplied.Source);
            }
        }
        else if (account.Synchro is null || account.Synchro.Values.Contains(characterId))
        {
            Issue("effective-level-unverified", path);
            assumptions.Add("effective-level: earned level without resolved synchro");
        }
        if (!definition.Transcendence.TryGetValue(star, out var transcend))
        {
            Issue("unknown-transcendence", path);
            return Result(null, null, definition.Identity.Id);
        }
        var progress = new Progress(earned, level, cap.Maximum, cap.Modifier, star, transcend.DisplayStars, transcend.PlusSteps);
        var baseline = new StatBlock();
        foreach (var (key, range) in definition.Base)
            baseline.Add(key, StatMath.Interpolate(range.Min, range.Max, level, cap.Modifier) * (StaticImport.IsPercent(key) ? 10m : 1m));
        var evolution = new StatBlock();
        foreach (var pair in definition.Evolution.OrderBy(x => x.Key))
        {
            if (pair.Key > star || (long)pair.Key > 6L + step) continue;
            if (!tables.EvolutionLevels.TryGetValue(pair.Key, out var unlock)) Issue("missing-evolution-unlock", path);
            else if (level >= unlock) evolution.Add(pair.Value);
        }
        var awakening = new StatBlock();
        var premium = new StatBlock();
        premium.Add(definition.ClassPassive);
        if (transcend.SkillLevel != 0)
            AddSparsePassive(definition.Skill8, transcend.SkillLevel, StaticImport.MaxTranscendenceSkillLevel, "skill8");
        var levels = new[] { character.Skills.First, character.Skills.Second, character.Skills.Ultimate };
        for (var i = 0; i < levels.Length; i++)
            AddSparsePassive(definition.Skills[i], levels[i], StaticImport.MaxSkillLevel, "skill" + (i + 1));
        if (character.FusionDefinitionId.HasValue)
            AddLevel(definition.Fusion, character.FusionLevel, premium, "fusion");
        if (account.GiftLevels is not null)
            foreach (var (id, geas) in definition.Geas.OrderBy(x => x.Key))
            {
                var geasLevel = account.GiftLevels.GetValueOrDefault(id);
                if (geasLevel == 0) continue;
                if (geas.Source is "stat" or "buff") AddLevel(geas.Levels, geasLevel,
                    geas.Source == "stat" ? awakening : premium, "geas/" + id);
                else Issue("unknown-geas-source", path + "/geas/" + id);
            }
        else if (definition.Geas.Count > 0)
        {
            Issue("geas-levels-unverified", path);
            assumptions.Add("geas: omitted because gift input is unavailable");
        }
        affinity = AffinityRules.Resolve(tables, definition, character);
        if (affinity is not null)
        {
            assumptions.Add(affinity.Description);
            if (affinity.IsRewardUnresolved || (affinity.Flat is > 0 && !AffinityRules.HasPinnedReference(tables.Version.Resource)))
                deferred.Add(new(path, "trust-combat-effects"));
            if (affinity.DailyGiftInfusionPermille is not null)
                deferred.Add(new(path, "daily-gift-activation-unverified"));
        }

        var gear = new GearAssembly(tables, diagnostics, deferred);
        gear.Read(character, equipped);
        premium.Add(gear.Premium);
        var archive = ReadArchive();
        decimal Premium(string key, bool display) => premium.Get(key) + (display ? gear.TeamDisplayPremium.Get(key) : 0);
        int Axis(string key, string rateKey, bool display, int affinityFlat = 0)
        {
            var reference = baseline.Get(key);
            return StatMath.Compose(new(reference, evolution.Get(key), awakening.Get(key),
                awakening.Get(rateKey), transcend.Stats.Get(rateKey), gear.Ordinary.Get(rateKey), gear.Ordinary.Get(key),
                Premium(key, display) + affinityFlat, Premium(rateKey, display), archive.Get(rateKey)));
        }
        int AffinityDelta(string key, string rateKey) =>
            AffinityRules.HasPinnedReference(tables.Version.Resource) && affinity is { Flat: > 0 and var flat } &&
            affinity.Stat == key ? Axis(key, rateKey, false, flat) - Axis(key, rateKey, false) : 0;

        decimal Percent(string key, bool display) => baseline.Get(key) + evolution.Get(key) + awakening.Get(key) +
            transcend.Stats.Get(key) + gear.Ordinary.Get(key) + Premium(key, display);
        try
        {
            var speed = StatMath.ComposeSpeed(baseline.Get("spd"), evolution.Get("spd"), awakening.Get("spd"),
                gear.Ordinary.Get("spdPct"), gear.Ordinary.Get("spd"), premium.Get("spd"), premium.Get("spdPct"));
            StatSheet Sheet(bool display)
            {
                var critical = Percent("chc", display);
                return new(Axis("atk", "atkPct", display), Axis("def", "defPct", display), Axis("hp", "hpPct", display), speed,
                    Axis("eff", "effRate", display), Axis("res", "resRate", display), Math.Clamp(critical, 0, 1000), critical,
                    Percent("chd", display), Percent("pen", display), Percent("dmgInc", display),
                    Percent("dmgRed", display), Percent("cdmgRed", display));
            }
            var sheet = Sheet(true);
            if (sheet.MaxHp <= 0 || sheet.Speed <= 0) Issue("invalid-battle-stat-range", path);
            var result = Result(progress, sheet, definition.Identity.Id) with
            {
                RevengeSetTier = gear.RevengeSetTier,
                PatienceSetTier = gear.PatienceSetTier,
                SwiftnessSetTier = gear.SwiftnessSetTier,
                FortificationCharges = gear.FortificationCharges,
                WeaknessDamageBonusPermille = gear.WeaknessDamageBonusPermille,
                AugmentationDamageBonusPermille = gear.AugmentationDamageBonusPermille,
                BreakDamageBonusPermille = gear.BreakDamageBonusPermille,
                ArmorEntryAp = gear.ArmorEntryAp,
                ExclusiveKillAp = gear.ExclusiveKillAp,
                ExclusiveHitAp = gear.ExclusiveHitAp,
                ArmorEntryImmunity = gear.ArmorEntryImmunity,
                LifestealPermille = gear.LifestealPermille,
                CounterRatePermille = gear.CounterRatePermille,
                ArmorDamageReductionPermille = gear.ArmorDamageReductionPermille,
                TeamTalismanOptions = gear.TeamTalismanOptions.ToArray(),
                PersonalBattleStats = gear.TeamTalismanOptions.Count == 0 ? null : Sheet(false),
                AffinityAttackDelta = AffinityDelta("atk", "atkPct"),
                AffinityDefenseDelta = AffinityDelta("def", "defPct"),
                AffinityHpDelta = AffinityDelta("hp", "hpPct")
            };
            return includeDisplayPower
                ? result with { DisplayPower = BattlePower.FromAssembly(tables, character, equipped, result, includeAffinityHypotheses) }
                : result;
        }
        catch (OverflowException)
        {
            Issue("stat-overflow", path);
            return Result(progress, null, definition.Identity.Id);
        }

        void AddLevel(Dictionary<int, StatBlock> available, int? chosen, StatBlock bucket, string field)
        {
            if (chosen is { } index && available.TryGetValue(index, out var stats)) bucket.Add(stats);
            else Issue("unverified-stat-passive-level", path + "/" + field);
        }
        void AddSparsePassive(Dictionary<int, StatBlock> available, int? chosen, int maxLevel, string field)
        {
            if (chosen is not (>= 1) || chosen > maxLevel)
                Issue("unverified-stat-passive-level", path + "/" + field);
            else if (available.TryGetValue(chosen.Value, out var stats)) premium.Add(stats);
        }
        StatBlock ReadArchive()
        {
            if (options.ArchiveLevel.HasValue && options.ArchiveCount.HasValue)
            {
                Issue("ambiguous-archive-input", "archive");
                return new();
            }
            var completionCount = options.ArchiveLevel.HasValue ? null :
                options.ArchiveCount ?? account.Archive?.CharacterCompletionCount;
            var selected = options.ArchiveLevel;
            if (completionCount is >= 0 and { } count)
                selected = tables.ArchiveThresholds.Where(row => row.Count <= count)
                    .Select(row => row.Level).DefaultIfEmpty(0).Max();
            if (selected is >= 0 and { } resolved && resolved < tables.ArchiveRates.Length)
            {
                var rates = tables.ArchiveRates[resolved];
                archiveBonus = new(completionCount, resolved, rates.Get("atkPct"), rates.Get("defPct"), rates.Get("hpPct"));
                assumptions.Add(options.ArchiveLevel.HasValue ? "archive: explicitly supplied level" :
                    options.ArchiveCount.HasValue ? "archive: explicitly supplied count" : "archive: character rewards");
                return rates;
            }
            Issue(options.ArchiveCount.HasValue || options.ArchiveLevel.HasValue ? "invalid-archive-input" : "archive-level-unverified", "archive");
            assumptions.Add("archive: unresolved bonus excluded");
            return new();
        }
        void Issue(string code, string location) => diagnostics.Add(new(code, location, Impact.Incomplete));
        AssemblyResult Result(Progress? resultProgress, StatSheet? stats, int definitionId) =>
            new(tables.Version, characterId, definitionId, resultProgress, stats, diagnostics.ToArray(), deferred.ToArray(), assumptions.ToArray())
            {
                Archive = archiveBonus,
                Affinity = affinity
            };
    }
}
