import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { loadLibrary, packRoot, readInside, withManifest } from './library-assets.mjs';
import { nativeRuntime } from './native-runtime.mjs';

function data(response, context) {
    assert(response.ok, context + ': ' + JSON.stringify(response.error));
    return response.data;
}

export async function verifyLibrary(request, compare) {
    return withManifest(async schema => {
        const { packs, resolver, files } = await loadLibrary(schema);
        const documents = roots => resolver.resolve(roots).map(({ pack, entry }) => ({
            file: schema.documentName(pack, entry.file), source: files.get(schema.assetPath(pack, entry.file)).toString('utf8')
        }));
        async function run(payload, context) {
            const result = data(await request(payload), context);
            if (compare) assert.deepEqual(data(await compare(payload), context), result);
            return result;
        }
        const kinds = { unit: 'units', status: 'statuses', equipment: 'equipment', rules: 'rules', chain_opener: 'chainOpeners' };
        for (const ref of resolver.registered.keys()) {
            const catalog = await run({ op: 'catalog', documents: documents([ref]) }, ref);
            for (const dependency of resolver.resolve([ref])) {
                const { pack, entry } = dependency;
                const file = schema.documentName(pack, entry.file);
                const definitions = Object.entries(kinds).flatMap(([kind, collection]) =>
                    catalog[collection].filter(row => row.location.file === file).map(row => ({ kind, id: row.id })));
                assert(schema.definitionMatches(entry.kind, entry.id, definitions), file);
            }
        }

        let scenarios = 0;
        const results = new Map();
        for (const pack of packs) for (const scenario of pack.scenarios) {
            const file = schema.documentName(pack, scenario.file);
            const source = files.get(schema.assetPath(pack, scenario.file)).toString('utf8');
            const base = documents(scenario.definitions);
            const permuted = documents([...scenario.definitions].reverse());
            assert.deepEqual(base, permuted, 'Deterministic closure');
            assert.equal(new Set(base.map(row => row.file)).size, base.length);
            const payload = { op: 'batch', documents: [...base, { file, source }] };
            const result = await run(payload, file);
            const expectedFile = scenario.file.replace(/\.battle$/, '.expected.json');
            const { checks, ...expected } = JSON.parse(await readInside(packRoot, pack.id + '/' + expectedFile));
            const actual = { seed: result.state.seed, turns: result.state.turnsConsumed, outcome: result.outcome,
                hp: Object.fromEntries(result.state.units.map(unit => [unit.id, unit.hp])),
                skills: result.events.filter(event => event.kind === 'skill_used').map(event => event.data.action.skillId)
            };
            if (expected.bursts) actual.bursts = result.events.filter(event => event.kind === 'skill_used')
                .filter(event => event.data.action.burstLevel > 0)
                .map(event => ({ skillId: event.data.action.skillId, burstLevel: event.data.action.burstLevel }));
            assert.deepEqual(actual, expected, file);
            for (const [id, expectedUnit] of Object.entries(checks ?? {})) {
                const unit = result.state.units.find(unit => unit.id === id);
                assert(unit, id);
                const gauge = unit.gauge.denominator === '1' ? unit.gauge.numerator : unit.gauge.numerator + '/' + unit.gauge.denominator;
                const observed = { actionPoints: unit.actionPoints, gauge, cooldowns: unit.cooldowns };
                if (expectedUnit.statuses) observed.statuses = unit.statuses.map(status => status.id).sort();
                assert.deepEqual(observed, expectedUnit, file + '/' + id);
            }
            results.set(pack.id + '/' + scenario.id, result);
            scenarios++;
        }

        // The Glicys guide defines a one-turn Fire/Water filter, independent of contact targets.
        const glicys = results.get('outerplane/glicys-13-turn-start-elements');
        for (const id of ['aer', 'snow', 'rhona']) {
            const unit = glicys.state.units.find(unit => unit.id === id);
            const applied = unit.statuses.filter(status => status.sourceId === 'glicys')
                .map(status => [status.id, status.remainingTurns]).sort();
            assert.deepEqual(applied, id === 'rhona' ? [] : [['outerplane-freeze', 1], ['outerplane-speed-down', 1]], id);
        }
        assert(glicys.events.some(event => event.kind === 'attack_hit' &&
            event.data.context.actorId === 'glicys' && event.data.context.targetId === 'rhona'));
        assert(!glicys.events.some(event => event.kind === 'unquantified_attack_hit'
            && event.data.sourceId === 'glicys'));
        const frozenFollowup = results.get('outerplane/glicys-13-frozen-follow-up');
        const glicysUses = frozenFollowup.events.filter(event => event.kind === 'skill_used'
            && event.data.action.actorId === 'glicys');
        assert.deepEqual(glicysUses.map(({ data }) => data.action.skillId), ['receive-your-blessings', 'break-apart']);
        assert.equal(glicysUses[1].data.action.actionKind, 'Reaction');
        assert.deepEqual(glicysUses[1].data.parentAction, glicysUses[0].data.actionId);
        const glicysHits = frozenFollowup.events.filter(event => event.kind === 'attack_hit'
            && event.data.context.actorId === 'glicys');
        assert.equal(glicysHits.length, 6);
        for (const [id, gauge] of [['aer', '60'], ['snow', '50'], ['rhona', '40']]) {
            const unit = frozenFollowup.state.units.find(row => row.id === id);
            assert.deepEqual(unit.gauge, { numerator: gauge, denominator: '1' });
            assert.equal(unit.statuses.find(status => status.id === 'outerplane-speed-down').remainingTurns, 2);
        }

        const pveWg = (id, bossId) => results.get('outerplane/' + id).state.units
            .find(unit => unit.id === bossId).weaknessGauge.current;
        for (const [suffix, wg, targets, changes] of [
            ['boss-first', 54, ['glicys', 'revenant'], [[55, 51], [51, 54]]],
            ['underling-first', 51, ['revenant', 'glicys'], [[55, 51]]]
        ]) {
            const id = 'glicys-13-' + suffix;
            const { events } = results.get('outerplane/' + id);
            assert.equal(pveWg(id, 'glicys'), wg, id);
            assert.deepEqual(events.filter(event => event.kind === 'unquantified_attack_hit')
                .map(event => event.data.targetId), targets, id);
            assert.deepEqual(events.filter(event => event.kind === 'weakness_gauge_changed' &&
                event.data.unitId === 'glicys').map(event => [event.data.before, event.data.after]), changes, id);
        }
        assert.equal(pveWg('chimera-13-break-opening', 'chimera'), 0);
        assert(results.get('outerplane/chimera-13-break-opening').events.some(event =>
            event.kind === 'break_entered' && event.data.unitId === 'chimera'));
        const immunity = results.get('outerplane/chimera-13-immunity-probe');
        const defenseDown = 'outerplane-defense-down';
        const statuses = id => immunity.state.units.find(unit => unit.id === id).statuses.map(status => status.id);
        assert.deepEqual(statuses('chimera'), [defenseDown]);
        assert.equal(statuses('control').length, 24);
        assert(statuses('control').includes(defenseDown));
        const attempts = id => immunity.events.filter(event => event.kind === 'effect_application_checked' &&
            event.data.targetId === id).map(event => event.data);
        const bossChecks = attempts('chimera');
        const controlChecks = attempts('control');
        assert.equal(bossChecks.length, 24);
        assert.equal(controlChecks.length, 24);
        assert(controlChecks.every(check => check.outcome === 'PassedApplication' &&
            !check.checksResistance && !check.ignoresImmunity));
        assert(bossChecks.slice(0, -1).every(check => check.outcome === 'ImmuneApplication' &&
            !check.checksResistance && !check.ignoresImmunity));
        assert.equal(bossChecks.at(-1).outcome, 'PassedApplication');
        assert.equal(pveWg('shichifuja-very-hard-wg', 'shichifuja'), 60);
        assert.equal(pveWg('shichifuja-very-hard-non-mage', 'shichifuja'), 60);
        for (const id of ['shichifuja-very-hard-wg', 'shichifuja-very-hard-non-mage'])
            assert(results.get('outerplane/' + id).events.some(event =>
                event.kind === 'attack_hit' && event.data.context.actorId === 'shichifuja'));

        for (const [suffix, wg, targets] of [
            ['mage', 60, ['z-mage', 'attacker']],
            ['non-mage', 60, ['attacker', 'z-mage']]
        ]) {
            const id = 'shichifuja-very-hard-left-' + suffix;
            assert.equal(pveWg(id, 'shichifuja'), wg, id);
            const events = results.get('outerplane/' + id).events;
            assert.deepEqual(events.filter(event => event.kind === 'attack_hit' &&
                event.data.context.actorId === 'shichifuja').map(event => event.data.context.targetId), targets, id);
            assert.deepEqual(events.filter(event => event.kind === 'weakness_gauge_changed' &&
                event.data.unitId === 'shichifuja').map(event => [event.data.before, event.data.after]),
                [[55, 60]], id);
        }

        const newBossModel = await run({ op: 'batch', documents: [...documents(['outerplane/shichifuja-very-hard']),
            { file: 'shichifuja-turn-start-and-poison.battle', source: `
              (unit probe (battle_type mage) (stats (speed 1) (max_hp 100000) (resilience 1000))
                (innate_immunity shichifuja-poison outerplane-defense-down outerplane-speed-down)
                (skill ordinary (input_targets none)))
              (scenario (seed 12) (max_turns 4)
                (fighter first probe blue (gauge 160)) (fighter second probe blue (gauge 150))
                (fighter boss shichifuja-very-hard red (gauge 70) (weakness_gauge 60 50))
                (act first ordinary) (act second ordinary) (act boss creeping-toxin) (act boss higashiyama-master))` }
        ] }, 'Shichifuja ordinary priority, turn-start WG and S1→S2');
        assert.deepEqual(newBossModel.events.filter(event => event.kind === 'weakness_gauge_changed'
            && event.data.unitId === 'boss').map(event => [event.data.before, event.data.after]), [[50, 56], [56, 60]]);
        for (const id of ['first', 'second']) {
            const target = newBossModel.state.units.find(row => row.id === id);
            assert.deepEqual(target.statuses.filter(row => row.id === 'shichifuja-poison'
                || ['outerplane-defense-down', 'outerplane-speed-down'].includes(row.id)).map(row => [row.id, row.remainingTurns]).sort(),
                [['outerplane-defense-down', 5], ['outerplane-speed-down', 5], ['shichifuja-poison', 3]]);
            assert(target.hp < 100000 && target.hp > 0);
        }
        assert(newBossModel.events.filter(event => event.kind === 'effect_activated'
            && event.data.triggerId === 'ordinary-priority').length === 2);

        // Send the D16 order and state checks through the same Runtime in both hosts.
        const analysisPack = packs.find(pack => pack.id === 'outerplane');
        const skillEvent = (actorId, skillId, actionKind = 'selected') => ({ kind: 'skill_used', actorId, skillId, actionKind });
        const first = event => ({ event, number: 1 });
        const compareState = (field, fields, value) =>
            ({ kind: 'compare', metric: { kind: 'state', field, ...fields }, operator: 'eq', value });
        const countEvents = (event, range, value) =>
            ({ kind: 'compare', metric: { kind: 'count', event, range }, operator: 'eq', value });
        const named = (name, condition, checkpointAfter) =>
            ({ name, condition, ...(checkpointAfter ? { checkpointAfter } : {}) });
        async function analyzeLineup(id, horizon, goals, extra = {}) {
            const entry = analysisPack.scenarios.find(scenario => scenario.id === id);
            const requestBody = { op: 'analyze_conditions', mode: 'seed', horizon: { maxDepth: horizon }, goals,
                documents: [...documents(entry.definitions), {
                    file: schema.documentName(analysisPack, entry.file),
                    source: files.get(schema.assetPath(analysisPack, entry.file)).toString('utf8')
                }], ...extra };
            const { engine, ...host } = data(await request(requestBody), id);
            assert(engine);
            assert.deepEqual(host.input, JSON.parse(JSON.stringify(requestBody)));
            if (compare) {
                const { engine: browserEngine, ...browser } = data(await compare(requestBody), id);
                assert(browserEngine);
                assert.deepEqual(browser, host);
            }
            return host;
        }
        // Deterministic frozen-recipient fixture has no unknown contact or RNG;
        // both Seed and Exact use the same catalog and scenario in every host.
        const glicysFollowupGoals = [
            named('one automatic break-apart', countEvents(skillEvent('glicys', 'break-apart', 'reaction'),
                { kind: 'after', anchor: first(skillEvent('glicys', 'receive-your-blessings')) }, 1)),
            named('unfrozen earth recipient HP', compareState('hp', { actorId: 'rhona' }, 97600)),
            named('frozen fire recipient HP', compareState('hp', { actorId: 'aer' }, 94600))
        ];
        const glicysSeed = await analyzeLineup('glicys-13-frozen-follow-up', 1, glicysFollowupGoals);
        assert.equal(glicysSeed.statistics.successPaths, 1);
        const glicysExact = await analyzeLineup('glicys-13-frozen-follow-up', 1, glicysFollowupGoals, { mode: 'exact' });
        assert.deepEqual(glicysExact.statistics.success, { numerator: '1', denominator: '1' });

        const foeTurn = first(skillEvent('foe', 'wait'));
        const swift = skillEvent('notia', 'swift-support', 'follow_up');
        const beforeFoe = countEvents(swift, { kind: 'before', anchor: foeTurn }, 1);
        const notiaGoal = named('finish before foe', { kind: 'and', items: [
            beforeFoe, { kind: 'precedes', first: first(swift), last: foeTurn }
        ] });
        const notiaPassed = await analyzeLineup('d16-notia-mandala', 3, [notiaGoal]);
        assert.equal(notiaPassed.statistics.successPaths, 1);
        const notiaFailed = await analyzeLineup('d16-notia-enemy-first', 3, [notiaGoal]);
        assert.equal(notiaFailed.statistics.failurePaths, 1);
        const notiaUnknown = await analyzeLineup('d16-notia-mandala', 2, [named('strict cutoff', beforeFoe)]);
        assert.equal(notiaUnknown.statistics.indeterminatePaths, 1);
        assert.equal(notiaUnknown.counterexamples[0].conditions[0].verdict, 'Unknown');
        const lS3 = skillEvent('luna', 'moonlight-heralding-dawn');
        const polar = await analyzeLineup('d16-ame-delta-polar-loop', 7, [
            named('another ultimate', countEvents(lS3, { kind: 'after', anchor: first(lS3) }, 1)),
            named('ultimate between setup and reuse', countEvents(lS3, { kind: 'between',
                first: first(skillEvent('luna', 'abraxas')), last: { event: lS3, number: 2 } }, 1)),
            named('state after first ultimate', { kind: 'and', items: [
                compareState('ap', { actorId: 'luna' }, 225),
                compareState('gauge', { actorId: 'luna' }, { numerator: '125', denominator: '1' }),
                { kind: 'or', items: [compareState('cooldown', { actorId: 'luna', skillId: 'moonlight-heralding-dawn' }, 0),
                    { kind: 'not', item: { kind: 'occurs', event: skillEvent('luna', 'abraxas') } }] }
            ] }, first(lS3))
        ]);
        assert.equal(polar.statistics.successPaths, 1);
        const capped = await analyzeLineup('d16-notia-mandala', 3, [notiaGoal], { budget: { maxNodes: 1 } });
        assert.equal(capped.statistics.complete, false);
        assert(capped.counterexamples.some(example => example.reason === 'limit_reached' && example.detail === 'nodes'));
        const excluded = await analyzeLineup('d16-notia-mandala', 3, [notiaGoal],
            { constraints: [named('exclude wrong AP', compareState('ap', { actorId: 'notia' }, 999))] });
        assert.equal(excluded.statistics.constraintExcludedPaths, 1);
        assert.equal(excluded.counterexamples[0].reason, 'constraint_excluded');

        const santaEntry = analysisPack.scenarios.find(scenario => scenario.id === 'd16-santa-ten-gifts');
        const santaSource = `
            (unit analysis-gift-target (stats (speed 1) (max_hp 20000)) (element earth) (skill wait))
            (scenario (seed 77) (max_turns 1)
              (fighter luna santa-sweetheart-luna blue (growth 5) (gauge 100) (ap 0) (speed 120)
                (max_hp 1000) (hp 400) (attack 100) (critical_rate 0%) (damage_increase 0%) (levels (santa-cannon 1)))
              (fighter foe analysis-gift-target red)
              (act luna santa-cannon foe))
        `;
        const giftStatus = { actorId: 'luna', statusId: 'santa-luna-gift-boxes', sourceId: 'luna' };
        const giftDocuments = [...documents(santaEntry.definitions), { file: 'santa-gift-analysis.battle', source: santaSource }];
        const oneGiftInstance = named('one instance', compareState('status_count', giftStatus, 1));
        const thirdGift = named('third gift', compareState('status_stacks', giftStatus, 3));
        const giftIncrement = named('increment', { kind: 'occurs',
            event: { ...giftStatus, kind: 'status_stacks_changed', before: 2, after: 3 } });
        const giftInitial = await analyzeLineup(santaEntry.id, 0, [
            oneGiftInstance, named('two starting boxes', compareState('status_stacks', giftStatus, 2))
        ], { documents: giftDocuments });
        assert.equal(giftInitial.statistics.successPaths, 1);
        const exactGift = { mode: 'exact', documents: giftDocuments };
        const giftGoals = [oneGiftInstance, thirdGift, giftIncrement];
        const giftExact = await analyzeLineup(santaEntry.id, 1, giftGoals, exactGift);
        const giftZero = { numerator: '0', denominator: '1' };
        const giftOne = { numerator: '1', denominator: '1' };
        const threeFifths = { numerator: '3', denominator: '5' };
        const twoFifths = { numerator: '2', denominator: '5' };
        assert.deepEqual(giftExact.statistics.success, threeFifths);
        assert.deepEqual(giftExact.statistics.failure, twoFifths);
        assert.deepEqual(giftExact.statistics.total, giftOne);
        assert.deepEqual(giftExact.statistics.successLowerBound, threeFifths);
        assert.deepEqual(giftExact.statistics.successUpperBound, threeFifths);
        const [giftFailure] = giftExact.counterexamples;
        assert.deepEqual(giftFailure.conditions.map(condition => condition.name), ['third gift', 'increment']);
        assert.equal(giftFailure.replay.kind, 'exact');
        assert.deepEqual(giftFailure.replay.weight, twoFifths);
        assert.deepEqual(giftFailure.replay.route.map(step => [step.kind, step.action?.skillId ?? step.outcome]),
            [['action', 'santa-cannon'], ['random', false]]);
        const giftRepeated = await analyzeLineup(santaEntry.id, 1, giftGoals, exactGift);
        assert.deepEqual(giftRepeated.counterexamples[0].replay, giftFailure.replay);
        const giftExcluded = await analyzeLineup(santaEntry.id, 1, [oneGiftInstance],
            { ...exactGift, constraints: [thirdGift] });
        assert.deepEqual(giftExcluded.statistics.failure, giftZero);
        assert.deepEqual(giftExcluded.statistics.constraintExcluded, twoFifths);
        assert.deepEqual(giftExcluded.statistics.total, giftOne);
        const giftUnexplored = await analyzeLineup(santaEntry.id, 1, giftGoals, { ...exactGift, budget: { maxSplits: 0 } });
        assert.deepEqual(giftUnexplored.statistics.unexplored, giftOne);
        assert.deepEqual(giftUnexplored.statistics.failure, giftZero);
        assert.deepEqual(giftUnexplored.statistics.successLowerBound, giftZero);
        assert.deepEqual(giftUnexplored.statistics.successUpperBound, giftOne);

        // D20: finishing in a finite trace is not proof of an unobserved strict event boundary.
        const d20FirstEnemy = first(skillEvent('foe', 'hold'));
        const d20Strict = named('two ultimates before first foe',
            countEvents(lS3, { kind: 'before', anchor: d20FirstEnemy }, 2));
        const d20Reached = named('two ultimates reached', countEvents(lS3, { kind: 'through_checkpoint' }, 2));
        const d20EarlyId = 'd18-ame-delta-polar-early';
        const d20LateId = 'd18-ame-delta-polar-late';
        const d20Early = await analyzeLineup(d20EarlyId, 5, [d20Strict, d20Reached]);
        assert.equal(d20Early.statistics.indeterminatePaths, 1);
        const d20ReachedEarly = await analyzeLineup(d20EarlyId, 5, [d20Reached]);
        assert.equal(d20ReachedEarly.statistics.successPaths, 1);
        const [d20Missing] = d20Early.counterexamples;
        assert.deepEqual(d20Missing.conditions.map(c => c.verdict), ['Unknown']);
        const d20Late = await analyzeLineup(d20LateId, 6, [d20Strict, d20Reached]);
        assert.equal(d20Late.statistics.failurePaths, 1);
        const d20ReachedLate = await analyzeLineup(d20LateId, 6, [d20Reached]);
        assert.equal(d20ReachedLate.statistics.successPaths, 1);
        const [d20Failure] = d20Late.counterexamples;
        assert.deepEqual(d20Failure.conditions.map(c => c.verdict), ['No']);
        assert.deepEqual(d20Failure.replay, { kind: 'seed', seed: '35' });
        const d20Replay = await run({ op: 'batch', documents: d20Late.input.documents }, 'D20 Seed 35 replay');
        assert.deepEqual(d20Replay.events, results.get('outerplane/' + d20LateId).events);
        const d20ReplaySkills = d20Replay.events.filter(event => event.kind === 'skill_used' &&
            (event.data.action.skillId === 'hold' || event.data.action.skillId === 'moonlight-heralding-dawn'));
        assert.deepEqual(d20ReplaySkills.map(event => event.data.action.skillId),
            ['hold', 'moonlight-heralding-dawn', 'moonlight-heralding-dawn']);

        const d20Selected = d20Replay.events.filter(event => event.kind === 'skill_used'
            && event.data.action.actionKind === 'Selected').map(event => event.data.action.skillId);
        assert.deepEqual(d20Failure.actions.map(action => action.skillId), d20Selected);

        // Checkpoint snapshots distinguish the two independent DoTs from their removal.
        const d20Poison = { actorId: 'foe', statusId: 'laine-poison' };
        const d20NotiaAttack = first(skillEvent('notia', 'nimble-dance'));
        const d20TwoPoison = named('two poison instances before foe', compareState('status_count', d20Poison, 2), d20NotiaAttack);
        const d20PoisonByNotia = { ...d20Poison, sourceId: 'notia' };
        const d20NotiaId = 'd16-notia-mandala';
        const d20Notia = await analyzeLineup(d20NotiaId, 3, [d20TwoPoison,
            named('two stacks from Notia', compareState('status_stacks', d20PoisonByNotia, 2), d20NotiaAttack),
            named('no stacks from Ame', compareState('status_stacks', { ...d20Poison, sourceId: 'ame' }, 0), d20NotiaAttack)
        ]);
        assert.equal(d20Notia.statistics.successPaths, 1);
        const d20PoisonInstances = results.get('outerplane/' + d20NotiaId).state.units.find(unit => unit.id === 'foe')
            .statuses.filter(status => status.id === d20Poison.statusId && status.sourceId === 'notia');
        // One instance expires during the original foe turn; take the surviving ID for the value control.
        assert.equal(d20PoisonInstances.length, 1);
        const d20PoisonInstance = { ...d20Poison, instanceId: d20PoisonInstances[0].instanceId };
        const d20KnownValue = named('single instance value', compareState('status_value', d20PoisonInstance, 0));
        const d20OneValue = await analyzeLineup(d20NotiaId, 3, [d20KnownValue]);
        assert.equal(d20OneValue.statistics.successPaths, 1);
        const d20Ambiguous = await analyzeLineup(d20NotiaId, 3, [
            named('ambiguous source value', compareState('status_value', d20PoisonByNotia, 0), d20NotiaAttack)
        ]);
        assert.equal(d20Ambiguous.statistics.indeterminatePaths, 1);
        assert.equal(d20Ambiguous.counterexamples[0].conditions[0].verdict, 'Unknown');
        const d20CleanseDocuments = d20Notia.input.documents.map(doc =>
            doc.file.endsWith('/d16-notia-mandala.battle') ? { ...doc,
                source: doc.source.replace('(skill wait (input_targets none))',
                    '(skill wait (input_targets none) (effect clean (targets self (clear_debuffs all))))')
            } : doc);
        const d20Cleanse = await analyzeLineup('d16-notia-mandala', 3, [d20TwoPoison,
            named('no poison after cleanse', compareState('status_count', d20Poison, 0), foeTurn),
            named('no stacks after cleanse', compareState('status_stacks', d20Poison, 0), foeTurn),
            named('two removals', countEvents({ kind: 'status_removed', ...d20Poison }, { kind: 'through_checkpoint' }, 2))
        ], { documents: d20CleanseDocuments });
        assert.equal(d20Cleanse.statistics.successPaths, 1);
        const d20Removed = await analyzeLineup(d20NotiaId, 3, [d20KnownValue], { documents: d20CleanseDocuments });
        assert.equal(d20Removed.statistics.indeterminatePaths, 1);
        assert.equal(d20Removed.counterexamples[0].conditions[0].verdict, 'Unknown');

        // D17: use existing Lisha content and an authored two-action plan, not the synthetic A2 fixture.
        const lishaPack = packs.find(pack => pack.id === 'outerplane');
        const lishaCycle = lishaPack.scenarios.find(scenario => scenario.id === 'lisha-attack-up-cycle');
        const lishaDocument = {
            file: schema.documentName(lishaPack, lishaCycle.file),
            source: files.get(schema.assetPath(lishaPack, lishaCycle.file)).toString('utf8')
        };
        const lishaDefinitions = documents(lishaCycle.definitions);
        async function diagnoseLisha(mode, depth, goals, scenario = lishaDocument) {
            const payload = { op: 'diagnose_analysis', mode, depth, goals, documents: [...lishaDefinitions, scenario] };
            const { engine, ...host } = data(await request(payload), scenario.file);
            assert(engine);
            assert.deepEqual(host.input, payload);
            if (compare) {
                const { engine: browserEngine, ...browser } = data(await compare(payload), scenario.file);
                assert(browserEngine);
                assert.deepEqual(browser, host);
            }
            return host;
        }
        const lightning = { name: 'Lisha S2', event: 'skill_used', actorId: 'l', skillId: 'lightning-bolt' };
        const lishaSeed = await diagnoseLisha('seed', 2, [{ ...lightning, minimum: 2 }]);
        assert(lishaSeed.statistics.complete);
        assert.equal(lishaSeed.statistics.pathsWithUnquantifiedDamage, 1);
        const lishaFailure = lishaSeed.counterexamples.find(example => example.reason === 'condition_failed');
        assert.deepEqual(lishaFailure.replay, { kind: 'seed', seed: '17' });
        assert.deepEqual(lishaFailure.actions.map(action => action.skillId), ['meowteor-shower', 'lightning-bolt']);
        assert.deepEqual(lishaFailure.conditions.map(condition => [condition.verdict,
            ...condition.events.map(({ event }) => event.data.action.skillId)]),
        [['No', 'meowteor-shower', 'lightning-bolt']]);

        const lishaExact = await diagnoseLisha('exact', 2, [{ ...lightning, requireQuantifiedDamage: true }]);
        const zeroMass = { numerator: '0', denominator: '1' };
        const oneMass = { numerator: '1', denominator: '1' };
        assert(lishaExact.statistics.complete);
        assert.equal(lishaExact.statistics.determinate, false);
        assert.deepEqual(lishaExact.statistics.failure, zeroMass);
        assert.deepEqual(lishaExact.statistics.unexplored, zeroMass);
        assert.deepEqual(lishaExact.statistics.constraintExcluded, zeroMass);
        assert.deepEqual(lishaExact.statistics.indeterminate, oneMass);
        assert.deepEqual(lishaExact.statistics.total, oneMass);
        assert.deepEqual(lishaExact.statistics.successLowerBound, zeroMass);
        assert.deepEqual(lishaExact.statistics.successUpperBound, oneMass);
        const lishaUnknown = lishaExact.counterexamples.find(example => example.reason === 'unquantified_damage');
        assert.equal(lishaUnknown.conditions[0].verdict, 'Unknown');
        assert.equal(lishaUnknown.conditions[0].events.filter(({ event }) => event.kind === 'unquantified_attack_hit').length, 3);

        // A widened, still fully quantified S3 -> S1 plan branches beyond the Exact split budget.
        const lishaWide = { ...lishaDocument, file: 'd17-lisha-wide.battle',
            source: lishaDocument.source
                .replace('(act l meowteor-shower)', [
                    ...Array.from({ length: 4 }, (_, i) => `(fighter extra${i} training-target red)`),
                    '(act l meowteor-shower)'
                ].join('\n '))
                .replace('(act l lightning-bolt)', '(act l meow-meow-zap a)') };
        const lishaLimited = await diagnoseLisha('exact', 2, [
            { ...lightning, name: 'Lisha S1', skillId: 'meow-meow-zap', requireQuantifiedDamage: true }
        ], lishaWide);
        assert.equal(lishaLimited.statistics.complete, false);
        assert(BigInt(lishaLimited.statistics.unexplored.numerator) > 0n);
        assert.deepEqual(lishaLimited.statistics.failure, zeroMass);
        assert.deepEqual(lishaLimited.statistics.error, zeroMass);
        assert.deepEqual(lishaLimited.statistics.constraintExcluded, zeroMass);
        assert.deepEqual(lishaLimited.statistics.indeterminate, zeroMass);
        assert.deepEqual(lishaLimited.statistics.total, oneMass);
        assert.deepEqual(lishaLimited.statistics.successLowerBound, lishaLimited.statistics.success);
        assert.deepEqual(lishaLimited.statistics.successUpperBound, oneMass);
        assert.equal(lishaLimited.counterexamples[0].reason, 'limit_reached');

        // An explicitly composed D2 example, not a default action on the character catalog.
        const demoPath = 'examples/recipes/outerplane-chain-d2.battle';
        const demoSource = await readFile(new URL('../../' + demoPath, import.meta.url), 'utf8');
        const template = (await readFile(new URL('../../scripts/outerplane-chain-opener.battle.in', import.meta.url), 'utf8')).replace(/\r\n/g, '\n');
        const [marker, fields] = template.split(';; @UNIT_FIELDS@\n');
        assert(marker && fields, 'D2 shared opener template');
        const overrides = documents(['maxwell', 'rey', 'demiurge-delta', 'noa'].map(id => 'outerplane/' + id))
            .map(doc => doc.file.endsWith('/units/maxwell.battle') ? {
                ...doc, source: doc.source.trimEnd().slice(0, -1) + '\n'
                    + fields.replaceAll('@MARKER@', 'outerplane-chain-open-normal').replaceAll('@COST@', '50') + ')'
            } : doc);
        const demo = await run({ op: 'batch', documents: [...overrides,
            { file: 'outerplane-chain-opener-marker.battle', source: marker },
            { file: demoPath, source: demoSource }] }, demoPath);
        const used = demo.events.filter(event => event.kind === 'skill_used').map(event => event.data);
        assert.deepEqual(used.map(row => [row.action.actorId, row.action.skillId, row.isArea, row.chainParticipation?.position ?? null]),
            [['m', 'chain-open', false, null], ['r', 'chain-strike', true, 1], ['m', 'chain-strike', true, 2],
                ['d', 'chain-strike', true, 3], ['n', 'chain-strike', true, 4]]);
        assert.equal(demo.state.turnsConsumed, '1', demoPath);
        assert.equal(demo.state.teamChainPoints.blue, 25, demoPath);
        const unit = id => demo.state.units.find(row => row.id === id);
        assert.deepEqual(['m', 'd'].map(id => unit(id).actionPoints), [25, 25], demoPath);
        assert.deepEqual(['x', 'y'].map(id => unit(id).weaknessGauge.current), [16, 16], demoPath);
        scenarios++;

        // D5 rules are loaded explicitly; the registered library never enables them by default.
        const d5Recipe = 'examples/recipes/d5-ame-class-ap.battle';
        const d5Rule = 'outerplane/class-ap-gv1.11.801';
        const d5Docs = documents(['outerplane/mystic-sage-ame', 'outerplane/talisman-mages-charm', 'synthetic/reserve', d5Rule]);
        const d5 = await run({ op: 'batch', documents: [...d5Docs,
            { file: d5Recipe, source: await readFile(new URL('../../' + d5Recipe, import.meta.url), 'utf8') }
        ] }, d5Recipe);
        assert.deepEqual(d5.events.filter(event => event.kind === 'skill_used')
            .map(({ data }) => [data.action.actorId, data.action.skillId, data.action.burstLevel]),
            [['a', 'sacred-paw', 0], ['a', 'time-of-enlightenment', 2]], d5Recipe);
        assert.deepEqual(d5.events.filter(event => event.kind === 'action_points_changed' && event.data.unitId === 'a')
            .map(({ data }) => [data.before, data.after]), [[70, 90], [90, 120], [120, 140], [140, 20]], d5Recipe);
        assert.equal(d5.state.units.find(unit => unit.id === 'a').actionPoints, 20, d5Recipe);
        assert.equal(d5.state.turnsConsumed, '2', d5Recipe);
        scenarios++;

        const d6Recipe = 'examples/recipes/outerplane-chain-d6.battle';
        const d6Opener = 'outerplane/outerplane-pve-chain-open';
        const d6Docs = [
            ...documents(['maxwell', 'mystic-sage-ame', 'beth', 'kanon', 'talisman-sages-charm'].map(id => 'outerplane/' + id)
                .concat(d5Rule, d6Opener)),
            { file: d6Recipe, source: await readFile(new URL('../../' + d6Recipe, import.meta.url), 'utf8') }
        ];
        const d6Catalog = await run({ op: 'catalog', documents: d6Docs }, d6Opener);
        const opener = d6Catalog.chainOpeners.find(row => row.id === 'outerplane-pve-chain-open');
        assert.equal(opener.cpCost, 50, d6Opener);
        assert.equal(opener.memberCount, 4, d6Opener);
        const d6 = await run({ op: 'batch', documents: d6Docs }, d6Recipe);
        const completed = d6.events.find(event => event.kind === 'chain_finished');
        assert.equal(completed.data.opener.isChainOpener, true, d6Recipe);
        assert.deepEqual(completed.data.participants.map(row => [row.reservedAction.actorId, row.executed]),
            [['r', true], ['a', true], ['m', true], ['k', true]], d6Recipe);
        const removed = d6.events.filter(event => event.kind === 'status_removed'
            && ['beth-chain-starter-penetration', 'outerplane-chain-defense-rate-50'].includes(event.data.statusId));
        assert.equal(removed.length, 5, d6Recipe);
        assert(removed.every(event => d6.events.indexOf(event) < d6.events.indexOf(completed)), d6Recipe);
        const echo = d6.events.find(event => event.kind === 'skill_used' && event.data.action.skillId === 'repent');
        assert(d6.events.indexOf(echo) > d6.events.indexOf(completed), d6Recipe);
        assert.deepEqual(d6.events.filter(event => event.kind === 'chain_points_changed')
            .map(({ data }) => [data.team, data.before, data.after]), [['blue', 50, 0]], d6Recipe);
        assert.deepEqual(['a', 'm', 'r', 'k'].map(id => d6.state.units.find(unit => unit.id === id).actionPoints), [20, 30, 0, 25], d6Recipe);
        assert.equal(d6.state.turnsConsumed, '2', d6Recipe);
        scenarios++;

        // D11.2: the same explicit composition through the catalog and the
        // earlier manual document-supply route must preserve the full trace.
        const scope = 'outerplane/d11-shared-supply';
        const fixture = results.get(scope);
        const pack = packs.find(row => row.id === 'outerplane');
        const supplyFiles = [
            'rules/class-ap-gv1.11.801.battle',
            'rules/pve-observed-cp-gv1.11.801.battle',
            'rules/outerplane-pve-chain-open.battle',
            'equipment/talisman-prophets-charm.battle',
            'scenarios/d11-shared-supply.battle'
        ];
        const manuallySupplied = await run({ op: 'batch', documents: [
            ...documents(['maxwell', 'mystic-sage-ame', 'beth', 'kanon'].map(id => 'outerplane/' + id)),
            ...await Promise.all(supplyFiles.map(async file => ({
                file: schema.documentName(pack, file), source: (await readInside(packRoot, 'outerplane/' + file)).toString('utf8')
            })))
        ] }, scope + ' manually supplied');
        assert.deepEqual(manuallySupplied, fixture, scope);
        assert.deepEqual(fixture.events.filter(event => event.kind === 'chain_points_changed')
            .map(({ data }) => [data.team, data.before, data.after]),
            [['blue', 30, 46], ['blue', 46, 50], ['blue', 50, 54], ['blue', 54, 4]], scope);
        const jointChain = fixture.events.find(event => event.kind === 'chain_finished');
        assert(jointChain?.data.opener.isChainOpener, scope);
        assert.deepEqual(jointChain.data.participants.map(row => [row.reservedAction.actorId, row.executed]),
            [['r', true], ['a', true], ['m', true], ['k', true]], scope);
        assert.deepEqual(fixture.events.filter(event => event.kind === 'action_points_changed')
            .slice(0, 2).map(({ data }) => [data.unitId, data.before, data.after]),
            [['a', 0, 20], ['m', 0, 5]], scope);
        assert.deepEqual(fixture.state.units.filter(unit => ['x', 'y'].includes(unit.id))
            .map(unit => unit.weaknessGauge.current), [21, 21], scope);

        const d7 = await run({ op: 'batch', documents: [
            ...documents(['outerplane/shu', 'outerplane/summer-knights-dream-ember']),
            { file: 'd7-content-regression.battle', source: `
                (unit audit-target (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
                (unit audit-boss (stats (speed 1) (max_hp 1000)) (combat_tags boss) (skill wait (input_targets none)))
                (scenario (seed 17) (max_turns 2)
                  (fighter s shu blue (growth 5) (gauge 101) (attack 100)
                    (levels (dropping-the-beat 2)) (equipment shu-ee-plus10))
                  (fighter e summer-knights-dream-ember blue (growth 3) (gauge 100)
                    (max_hp 1000) (critical_rate 0%) (damage_increase 0%) (levels (sudden-strike 4)))
                  (fighter x audit-boss red (hp 450) (weakness_gauge 12))
                  (fighter y audit-target red (weakness_gauge 12))
                  (act s dropping-the-beat y)
                  (act e sudden-strike))
            ` }
        ] }, 'D7 resource and boss defeat boundary');
        const d7Unit = id => d7.state.units.find(unit => unit.id === id);
        assert.equal(d7Unit('x').hp, 1);
        assert.equal(d7Unit('e').cooldowns['sudden-strike'], 3);
        assert.deepEqual(d7.events.filter(event => event.kind === 'weakness_gauge_changed' && event.data.unitId === 'y')
            .map(({ data }) => [data.before, data.after]), [[12, 9], [9, 6]]);
        scenarios++;

        const source = fileURLToPath(new URL('../../examples/', import.meta.url));
        const relay = await run({ op: 'batch', documents: await Promise.all(['scenarios/relay.battle', 'content/relay.battle']
            .map(async file => ({ file, source: (await readInside(source, file)).toString('utf8') }))) }, 'original relay');
        assert.deepEqual(results.get('synthetic/relay'), relay, 'Pack DSL must match original relay');
        const trained = results.get('synthetic/training').state.units.find(unit => unit.id === 'a');
        assert.deepEqual(trained.gauge, { numerator: '7', denominator: '1' }, 'Growth condition gauge gain');
        assert.equal(trained.cooldowns.cast, 1, 'Level 2 cooldown after turn consumption');
        return { definitions: resolver.registered.size, scenarios };
    });
}

async function verifyStructure() {
    await withManifest(async schema => {
        const { packs, resolver } = await loadLibrary(schema);
        const synthetic = packs.find(pack => pack.id === 'synthetic');
        assert(synthetic.entries.filter(row => row.kind === 'unit').length >= 4);
        const manifest = overrides => schema.manifestSchema.parse({ schemaVersion: 1, id: 'structure-test', name: 'Test', version: '1.2.3',
            entries: [], scenarios: [], ...overrides });
        const sample = synthetic.entries[0];
        const entry = (id, dependencies = []) => ({ ...sample, id, file: 'units/' + id + '.battle', kind: 'unit', dependencies });
        assert.throws(() => manifest({ schemaVersion: 2 }));
        assert.throws(() => manifest({ entries: [{ ...sample, verification: 'Observed', observations: [] }] }));
        assert.throws(() => manifest({ entries: [{ ...sample, implementation: 'Partial', omissions: [] }] }));
        for (const file of ['../escape.battle', 'units/../../escape.battle', '/root.battle', 'C:/root.battle',
            'https://example.test/file.battle', 'units/a%2fb.battle', 'units\\a.battle']) {
            assert.throws(() => manifest({ entries: [{ ...sample, file }] }), file);
        }
        assert.throws(() => schema.registry([synthetic, synthetic]), /중복 패키지/);
        assert.throws(() => schema.registry([synthetic, manifest({ entries: [entry('reserve')] })]), /중복 정의/);
        assert.throws(() => schema.registry([manifest({ entries: [entry('x'), entry('x')] })]), /중복 정의/);
        assert.throws(() => schema.registry([manifest({ entries: [entry('x', ['structure-test/y'])] })]), /누락된 의존성/);
        assert.throws(() => schema.registry([manifest({ entries: [entry('x', ['structure-test/y']), entry('y', ['structure-test/x'])] })]), /순환 의존성/);
        assert.throws(() => schema.registry([manifest({ entries: [entry('x'), { ...entry('y'), file: 'units/x.battle' }] })]), /중복 콘텐츠 문서/);
        assert.throws(() => schema.mergeDocuments([{ file: 'same', source: 'a' }], [{ file: 'same', source: 'b' }]), /문서 충돌/);
        assert.equal(schema.mergeDocuments([{ file: 'same', source: 'a' }], [{ file: 'same', source: 'a' }]).length, 1);
        const roots = ['synthetic/conductor', 'synthetic/striker'];
        const order = resolver.resolve(roots).map(row => row.ref);
        assert.deepEqual(order, resolver.resolve([...roots].reverse()).map(row => row.ref));
        assert.equal(order.filter(ref => ref === 'synthetic/tempo').length, 1);
        const crossPack = manifest({ entries: [entry('x', ['synthetic/tempo'])] });
        assert.deepEqual(schema.registry([...packs, crossPack]).resolve(['structure-test/x']).map(row => row.ref), ['synthetic/tempo', 'structure-test/x']);
        await assert.rejects(readInside(packRoot, 'synthetic/units/missing.battle'), error => error.code === 'ENOENT');
        await assert.rejects(readInside(packRoot, '../../README.md'), /escapes/);
    });
}
if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
    await verifyStructure();
    const native = nativeRuntime();
    try { console.log(JSON.stringify(await verifyLibrary(native.request))); }
    finally { native.close(); }
}
