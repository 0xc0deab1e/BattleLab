import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { cpus, platform, release } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { brotliCompressSync, constants, gzipSync } from 'node:zlib';
import { chromium } from 'playwright';
import { createServer } from 'vite';
import { nativeRuntime } from './native-runtime.mjs';
import { verifyAnalysisUi, verifyFallbackUi } from './verify-analysis-ui.mjs';
import { verifyD27Gauge } from './verify-d27-gauge.mjs';
import { verifyInverse } from './verify-inverse.mjs';
import { verifyInverseUi } from './verify-inverse-ui.mjs';
import { verifyGearUi } from './verify-gear-ui.mjs';
import { verifyStatComparison } from './verify-stat-comparison.mjs';
import { verifyLibrary } from './verify-library.mjs';
import { tactical } from './kifu-fixture.mjs';
import { verifyWorkspace } from './verify-workspace.mjs';
import { verifyServerWorkspace } from './verify-server-workspace.mjs';
import { verifyRunComparison } from './verify-run-comparison.mjs';
import { verifyCombatContributions } from './verify-combat-contributions.mjs';
import { verifyDomineTransfer } from './verify-domine-transfer.mjs';
import { verifyAmeDarkGear } from './verify-ame-dark-gear.mjs';
import { verifyChimeraCritical } from './verify-chimera-critical.mjs';
import { verifyNormalEquipment, verifyNormalEquipmentPersistence } from './verify-normal-equipment.mjs';

const web = fileURLToPath(new URL('../', import.meta.url));
const { maxDocuments } = JSON.parse(await readFile(new URL('../../contracts/dsl-limits.json', import.meta.url), 'utf8'));
const publicDir = process.env.BATTLELAB_WEB_PUBLIC ?? path.join(web, 'public');
const fixtures = JSON.parse(await readFile(path.join(publicDir, 'fixtures.json'), 'utf8'));
const relay = fixtures['relay.battle'];
const runtime = nativeRuntime();
const native = runtime.request;
const data = response => {
    assert(response.ok, JSON.stringify(response.error));
    return response.data;
};
const comparable = frame => {
    const { simulationId, decisionId, ...details } = frame;
    return details;
};
const capture = reply => ({
    roundTripMs: reply.roundTripMs, interopMs: reply.interopMs, decodeMs: reply.decodeMs,
    bytes: reply.bytes, runtimeMs: reply.response.runtimeMs, ...reply.response.timings
});
function medianMetrics(samples) {
    return Object.fromEntries(Object.keys(samples[0]).map(key => {
        const values = samples.map(s => s[key]).sort((a, b) => a - b);
        const i = Math.floor(values.length / 2);
        return [key, values.length % 2 ? values[i] : (values[i - 1] + values[i]) / 2];
    }));
}

let server;
let browser;
try {
    server = await createServer({ root: web, publicDir, server: { host: '127.0.0.1', port: 0, hmr: false, watch: null } });
    await server.listen();
    const url = server.resolvedUrls.local[0];
    browser = await chromium.launch();
    const page = await browser.newPage();
    page.on('pageerror', error => console.error('Browser page error:', error));
    const resources = new Map();
    page.on('response', response => {
        const pathname = new URL(response.url()).pathname;
        if (pathname.includes('/wasm/_framework/')) resources.set(pathname, response);
    });
    await page.goto(url);
    await page.waitForFunction(count => document.querySelector('#fixture')?.options.length === count,
        Object.keys(fixtures).length + 1);
    assert.equal(resources.size, 0, 'WASM must not load before first request');
    const init = await page.evaluate(async () => {
        const { BattleLabClient } = await import('/src/wasm/client.ts');
        globalThis.testClient = new BattleLabClient();
        const first = testClient.initialize();
        if (first !== testClient.initialize()) throw new Error('Duplicate startup');
        return first;
    });
    assert(init.response.ok);
    const wasm = request => page.evaluate(request => testClient.request(request), request);
    await (await import('./verify-receiver-marking.mjs')).verifyReceiverMarking(native, async request => (await wasm(request)).response);
    console.log(await verifyDomineTransfer(native, async request => (await wasm(request)).response));
    console.log(await verifyAmeDarkGear(native, async request => (await wasm(request)).response));
    console.log(await verifyChimeraCritical(native, async request => (await wasm(request)).response));
    await (await import('./verify-opponents.mjs')).verifyOpponents(native, async request => (await wasm(request)).response);
    await (await import('./verify-opponent-specs.mjs')).verifyOpponentSpecs(native, async request => (await wasm(request)).response);
    const requestWasm = async request => (await wasm(request)).response;
    await (await import('./verify-status-form.mjs')).verifyStatusForm(native, [requestWasm]);
    for (const request of [native, requestWasm]) await (await import("./verify-stella.mjs")).verifyStella(request);
    const { account: normalEquipment } = await verifyNormalEquipment(native, [requestWasm]);
    const draftPage = await browser.newPage();
    try {
        await draftPage.goto(url);
        await verifyNormalEquipmentPersistence(draftPage, normalEquipment, requestWasm);
    } finally {
        await draftPage.close();
    }
    await (await import('./verify-pvp-seed-core.mjs')).verifyPvpSeedCore(native, async request => (await wasm(request)).response);
    await (await import('./verify-pvp-paired-speed.mjs')).verifyPvpPairedSpeed(native, async request => (await wasm(request)).response);
    await (await import('./verify-opponent-strata.mjs')).verifyOpponentStrata(native, async request => (await wasm(request)).response);
    await (await import('./verify-initial-gauge.mjs')).verifyInitialGauge(native, async request => (await wasm(request)).response);
    await verifyInverse(native, async request => (await wasm(request)).response);
    console.log('C25 policy search', await (await import('./verify-policy-search.mjs'))
        .verifyPolicySearch(native, async request => (await wasm(request)).response));
    await (await import('./verify-shichifuja-cap.mjs')).verifyShichifujaCap(native, async request => (await wasm(request)).response);
    const gearRequest = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8'));
    const { engine: nativeGearEngine, ...nativeGear } = data(await native(gearRequest));
    const { engine: wasmGearEngine, ...wasmGear } = data((await wasm(gearRequest)).response);
    const { engine: exampleGearEngine, ...exampleGear } = JSON.parse(await readFile(
        new URL('../../examples/analysis/gear-result.json', import.meta.url), 'utf8'));
    assert(nativeGearEngine && wasmGearEngine && exampleGearEngine);
    for (const { specEvidence } of [exampleGear.baseline, ...exampleGear.candidates])
        assert.deepStrictEqual(Object.keys(specEvidence ?? {}).sort(), ['delta', 'santa'],
            'Gear fixture must record evidence for both participants on every evaluated assignment');
    assert.deepStrictEqual(wasmGear, nativeGear, 'Native/WASM gear response (including specEvidence)');
    assert.deepStrictEqual(nativeGear, exampleGear, 'Gear response fixture (including specEvidence)');
    await (await import('./verify-min-gear-changes.mjs')).verifyMinGearChanges(native, async request => (await wasm(request)).response);
    const inventoryRequest = { ...gearRequest.inventory, op: 'import_outerplane', includeInventory: true };
    const importedGear = data(await native(inventoryRequest));
    assert.deepEqual(data((await wasm(inventoryRequest)).response), importedGear);
    assert.deepEqual(importedGear.inventory.items.map(item => item.itemId), ['301', '302', '303', '304', '305', '306']);
    await (await import('./verify-joint.mjs')).verifyJoint(native, async request => (await wasm(request)).response);
    console.log('Chromium WASM initialized');
    const coldAssets = [...resources.keys()];
    assert(coldAssets.some(name => name.endsWith('.wasm')), 'Browser did not load WASM');
    await (await import('./verify-boundaries.mjs')).verifyBoundaries(native, async request => (await wasm(request)).response);
    const first = await wasm({ op: 'batch', documents: relay });
    assert.deepEqual(data(first.response), data(await native({ op: 'batch', documents: relay })));
    const broken = { op: 'validate', documents: [{ file: '잘못된-예제.battle', source: '(scenario' }] };
    const parallel = await Promise.all([wasm({ op: 'validate', documents: relay }), wasm(broken)]);
    assert.equal(data(parallel[0].response).seed, '42');
    assert.equal(parallel[1].response.error.location.file, broken.documents[0].file);
    const normalizeError = error => ({ ...error, message: error.message.replaceAll('\r\n', '\n') });
    assert.deepEqual(normalizeError(parallel[1].response.error), normalizeError((await native(broken)).error));
    assert.notEqual(parallel[0].requestId, parallel[1].requestId);
    const outcomes = {};
    for (const [name, documents] of Object.entries(fixtures)) {
        const request = { op: 'batch', documents };
        const frame = data((await wasm(request)).response);
        assert.deepEqual(frame, data(await native(request)), name);
        assert.equal(typeof frame.state.time.numerator, 'string');
        assert.equal(typeof frame.state.time.denominator, 'string');
        assert.equal(typeof frame.state.nextStatusId, 'string');
        outcomes[name] = { outcome: frame.outcome.kind, events: frame.events.length };
    }
    console.log(`${Object.keys(fixtures).length} Native/WASM batch comparisons passed`);
    const threeTeams = [{ file: 'third-team.battle', source: tactical.replace('(fighter c dummy red', '(fighter c dummy green') }];
    for (const op of ['validate', 'prepare', 'batch', 'analyze_prefix']) {
        const request = { op, documents: threeTeams, prefix: 0, depth: 1 };
        const browserReply = (await wasm(request)).response;
        assert.equal(browserReply.error?.code, 'invalid_team_count');
        assert.deepEqual(browserReply.error, (await native(request)).error);
    }
    const grouping = { op: 'analyze_turn_order', actionCount: 3,
        participants: ['expedition', 'sentinels', 'reinforcements'].map((team, id) => ({ id: String(id), team, speed: '100', gauge: '0' })) };
    assert.deepEqual(data((await wasm(grouping)).response), data(await native(grouping)));
    console.log('D27 Native/WASM gauge witnesses', await verifyD27Gauge(native, async request => (await wasm(request)).response));
    console.log('Library Native/WASM comparisons', await verifyLibrary(native, async request => (await wasm(request)).response));
    const bothData = async request => {
        const browserData = data((await wasm(request)).response);
        assert.deepEqual(browserData, data(await native(request)));
        return browserData;
    };
    const diagnosticSource = `
        (status mark (category debuff))
        (unit actor (stats (speed 100) (max_hp 100))
          (skill hit (input_targets enemies 1)
            (effect contact (targets chosen (attack_contact)))
            (effect apply (each chosen (chance 50% (apply mark) (ap 0))))))
        (unit target (stats (speed 1) (max_hp 100)) (skill wait))
        (scenario (seed 12) (max_turns 1)
          (fighter a actor blue (gauge 100)) (fighter b target red) (act a hit b))
    `;
    const diagnosticRequest = { op: 'diagnose_analysis', mode: 'seed', depth: 1,
        documents: [{ file: 'diagnostic.battle', source: diagnosticSource }],
        goals: [{ name: 'second hit', event: 'skill_used', actorId: 'a', skillId: 'hit', minimum: 2 }] };
    const diagnostics = async request => {
        const { engine: browserEngine, ...browser } = data((await wasm(request)).response);
        const { engine: nativeEngine, ...host } = data(await native(request));
        assert(browserEngine && nativeEngine);
        assert.deepEqual(browser, host);
        assert.deepEqual(browser.input, request);
        return browser;
    };
    const failedGoal = (await diagnostics(diagnosticRequest)).counterexamples[0];
    assert.equal(failedGoal.reason, 'condition_failed');
    assert.deepEqual(failedGoal.replay, { kind: 'seed', seed: '12' });
    assert.deepEqual(failedGoal.actions, [{ actorId: 'a', skillId: 'hit', burstLevel: 0, targets: ['b'] }]);
    assert.deepEqual(failedGoal.conditions.map(condition => [condition.name, condition.verdict,
        ...condition.events.map(({ event }) => event.kind)]), [['second hit', 'No', 'skill_used']]);

    const unquantifiedGoal = await diagnostics({ ...diagnosticRequest, mode: 'exact',
        goals: [{ ...diagnosticRequest.goals[0], requireQuantifiedDamage: true }] });
    assert.equal(unquantifiedGoal.counterexamples[0].reason, 'unquantified_damage');
    assert.deepEqual(unquantifiedGoal.statistics.failure, { numerator: '0', denominator: '1' });
    assert.deepEqual(unquantifiedGoal.statistics.constraintExcluded, { numerator: '0', denominator: '1' });
    assert.deepEqual(unquantifiedGoal.statistics.indeterminate, { numerator: '1', denominator: '1' });
    assert.deepEqual(unquantifiedGoal.statistics.successLowerBound, { numerator: '0', denominator: '1' });
    assert.deepEqual(unquantifiedGoal.statistics.successUpperBound, { numerator: '1', denominator: '1' });
    assert.deepEqual(unquantifiedGoal.counterexamples[0].replay.weight, { numerator: '1', denominator: '2' });

    const failedExact = await diagnostics({ ...diagnosticRequest, mode: 'exact',
        goals: [{ name: 'apply mark', event: 'status_applied', actorId: 'b', statusId: 'mark' }] });
    assert.deepEqual(failedExact.statistics.failure, { numerator: '1', denominator: '2' });
    assert.deepEqual(failedExact.counterexamples[0].replay.weight, failedExact.statistics.failure);
    const roll = failedExact.counterexamples[0].replay.route.find(step => step.kind === 'random');
    assert.equal(roll.outcome, false);
    assert.deepEqual(roll.conditionalWeight, { numerator: '1', denominator: '2' });

    const weakness = await bothData({ op: 'batch', documents: [{
        file: 'weakness-gauge.battle', source: `
        (unit a (stats (speed 120) (max_hp 100))
          (skill hit (input_targets enemies 1)
            (effect contact (targets chosen (attack_contact)))
            (effect weaken (targets (contacts action) (wg_damage 4)))
            (effect duplicate (targets chosen (wg_damage 2)))
            (effect recover (targets chosen (restore_wg)))))
        (unit b (stats (speed 50) (max_hp 100)) (skill wait (input_targets none)))
        (scenario (seed 11) (max_turns 1) (fighter a a blue (gauge 100))
          (fighter b b red (weakness_gauge 5 3)) (act a hit b))`,
    }] });
    assert.deepEqual(weakness.events.filter(event => ['weakness_gauge_changed', 'break_entered', 'break_recovered'].includes(event.kind))
        .map(({ kind, data }) => [kind, data.unitId, data.after ?? null]),
        [['weakness_gauge_changed', 'b', 0], ['weakness_gauge_changed', 'b', 5]]);
    assert.deepEqual(weakness.state.units.find(unit => unit.id === 'b').weaknessGauge, { current: 5, maximum: 5 });

    const activeBreak = await bothData({ op: 'batch', documents: [{
        file: 'c7-break.battle',
        source: await readFile(new URL('../../tests/BattleLab.Dsl.Tests/fixtures/c7-break.battle', import.meta.url), 'utf8'),
    }] });
    assert.deepEqual(activeBreak.state.units.filter(unit => ['b', 'r'].includes(unit.id))
        .map(unit => [unit.id, unit.hp, unit.actionPoints]), [['b', 95, 3], ['r', 97, 0]]);

    const revivedBreak = await bothData({ op: 'batch', documents: [{
        file: 'c84-break-boundaries.battle',
        source: await readFile(new URL('../../tests/BattleLab.Dsl.Tests/fixtures/c84-break-boundaries.battle', import.meta.url), 'utf8'),
    }] });
    assert.deepEqual(revivedBreak.events.filter(event => event.kind === 'break_recovered').map(event => event.data.unitId), ['b']);
    const revivedUnit = revivedBreak.state.units.find(unit => unit.id === 'b');
    assert.deepEqual([revivedUnit.hp, revivedUnit.actionPoints, revivedUnit.weaknessGauge.current], [50, 1, 5]);

    const dedicatedAssist = await bothData({ op: 'batch', documents: [{
        file: 'dedicated-assist.battle', source: `
        (unit a (stats (speed 120) (max_hp 100))
          (skill hit (input_targets enemies 1)
            (effect call (targets other_allies (assist (damage_rate (if (element_is target dark) 500 0)))))))
        (unit h (element dark) (stats (speed 50) (max_hp 100) (attack 6)) (assist_skill clip)
          (skill basic (slot 1) (input_targets enemies 1))
          (skill clip (selectable false) (input_targets enemies 1)
            (effect hit (targets chosen (scaled_damage (stat actor attack) 1 (critical never))))))
        (unit b (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
        (scenario (seed 11) (max_turns 1) (fighter a a blue (gauge 100)) (fighter h h blue)
          (fighter b b red) (act a hit b))`,
    }] });
    assert.equal(dedicatedAssist.state.units.find(unit => unit.id === 'b').hp, 91);
    assert(dedicatedAssist.events.some(event => event.kind === 'skill_used' && event.data.action.actionKind === 'Assist'
        && event.data.action.skillId === 'clip'));

    const affinity = await bothData({ op: 'batch', documents: [{
        file: 'c7-affinity.battle',
        source: await readFile(new URL('../../tests/BattleLab.Dsl.Tests/fixtures/c7-affinity.battle', import.meta.url), 'utf8'),
    }] });
    const affinityDamage = affinity.events.filter(event => event.kind === 'damage_resolved')
        .map(event => event.data.context);
    assert.deepEqual(affinityDamage.filter(row => row.targetId === 'w').map(row => row.resolvedElementMultiplier),
        [{ numerator: '4', denominator: '5' }, { numerator: '6', denominator: '5' },
            { numerator: '4', denominator: '5' }, undefined]);
    assert.deepEqual(affinity.state.units.filter(unit => ['e', 'f', 'w'].includes(unit.id))
        .map(unit => [unit.id, unit.actionPoints]), [['e', 3], ['w', 1], ['f', 0]]);

    const prioritySource = await readFile(
        new URL('../../tests/BattleLab.Dsl.Tests/fixtures/c8-target-priority.battle', import.meta.url), 'utf8');
    for (const [mode, original, expected, damage] of [
        ['none', 'x', ['x'], 20], ['one', 'x', ['y'], 23], ['one', 'y', ['y'], 23],
        ['many', 'x', ['z'], 23], ['removed', 'x', ['x'], 20], ['dead', 'x', ['y'], 23],
        ['area', 'x', ['x', 'y', 'z'], 20],
    ]) {
        const setup = { removed: '(targets enemies (force_remove mark))',
            dead: '(targets (highest enemies hp) (defeat synthetic))' };
        const source = prioritySource.replace('PREPARATION', setup[mode] ?? '(targets self (ap 0))')
            .replace('FIRST', mode === 'none' ? 'dummy' : 'flagged')
            .replace('SECOND', ['none', 'one'].includes(mode) ? 'dummy' : 'flagged')
            .replace('ORIGINAL', original).replace('SKILL', mode === 'area' ? 'sweep' : 'direct');
        const frame = await bothData({ op: 'batch', documents: [{ file: 'c8-target-priority.battle', source }] });
        const hits = frame.events.filter(event => event.kind === 'attack_hit');
        assert.deepEqual(hits.map(event => [event.data.context.targetId, event.data.hpLost]),
            expected.map(id => [id, damage]), mode);
        assert.deepEqual(frame.events.filter(event => event.kind === 'weakness_gauge_changed')
            .map(event => event.data.unitId), expected, mode);
        assert.deepEqual(frame.state.units.filter(unit => unit.actionPoints === 1).map(unit => unit.id), expected, mode);
    }

    const conditionalRateSource = await readFile(
        new URL('../../tests/BattleLab.Dsl.Tests/fixtures/c83-damage-rate.battle', import.meta.url), 'utf8');
    const runRates = (upgrade, removeAura, migrated) => bothData({ op: 'batch', documents: [{
        file: 'c83-damage-rate.battle', source: conditionalRateSource.replace('UPGRADE', String(upgrade))
            .replace('AURA_LIFETIME', removeAura
                ? '(targets (where other_allies (battle_type target provider)) (defeat synthetic))'
                : '(targets self (ap 0))')
            .replace('STATUS_RATE', migrated ? '(damage_rate_modifier break (when (is_break_active target)) 500)' : '')
            .replaceAll('LEGACY_RATE', migrated ? ''
                : '(damage_rate (if (and (has_status actor focus) (is_break_active target)) 500 0))'),
    }] });
    for (const [upgrade, removeAura, boss, after, water] of [
        [10, false, 230, 180, 200], [9, false, 220, 170, 200], [10, true, 230, 180, 150],
    ]) {
        const frame = await runRates(upgrade, removeAura, true);
        const damage = (actor, target) => frame.events.filter(event => event.kind === 'damage_resolved'
            && event.data.context.actorId === actor && event.data.context.targetId === target)
            .map(event => event.data.context.requested);
        assert.deepEqual(damage('a', 'x'), [170, boss, 7, boss - 20, after, 170]);
        assert.deepEqual(damage('a', 'y'), [120, boss - 50, after - 50, 120]);
        assert.deepEqual(damage('a', 'z'), [170, 170, 170, 170]);
        assert.deepEqual(damage('p', 'x'), removeAura ? [] : [150]);
        assert.deepEqual(damage('h', 'x'), [150]);
        assert.deepEqual(damage('w', 'x'), [water]);
        if (upgrade === 10 && !removeAura) assert.deepEqual(frame, await runRates(10, false, false));
    }

    const targetedPierce = await bothData({ op: 'batch', documents: [{
        file: 'target-pierce.battle', source: `
        (unit a (stats (speed 120) (max_hp 100) (attack 100))
          (skill hit (input_targets none) (damage_policy area allow_revival)
            (effect strike (targets enemies (integer_damage 1000 normal
              (pierce_rate (if (element_is target fire) 1000 0)))))))
        (unit b (stats (speed 1) (max_hp 200) (defense 1000)) (skill wait (input_targets none)))
        (scenario (seed 11) (max_turns 1) (fighter a a blue (gauge 100))
          (fighter f b red (element fire)) (fighter w b red (element water)) (act a hit))`,
    }] });
    assert.deepEqual(targetedPierce.state.units.filter(unit => unit.team === 'red').map(unit => unit.hp), [100, 150]);
    const defendingGear = await bothData({ op: 'batch', documents: [{ file: 'defending-gear.battle', source: `
(status fire-form (category unique) (element fire))
(status ward (category unique)
  (interceptor incoming 0 (scale 70%) (source_element fire) (target_element light)))
(unit caster (element water) (stats (speed 100) (max_hp 1000))
  (skill area (input_targets none)
    (effect change (targets self (apply fire-form)))
    (effect attack (targets enemies (damage 100)))))
(unit dummy (stats (speed 10) (max_hp 1000))
  (passive (equipment ward-gear manual) (trigger gear entered_battle owner 1 (targets self (apply ward))))
  (skill wait (input_targets none)))
(scenario (seed 7) (max_turns 1) (fighter a caster blue (gauge 100))
  (fighter manual dummy red (element light) (equipment ward-gear))
  (fighter assembled dummy red (element light) (equipment ward-gear) (stat_source assembled)
    (speed 10) (max_hp 1000) (attack 0) (defense 0) (effectiveness 0) (resilience 0)
    (critical_rate 0%) (critical_damage 150%) (penetration 0%) (damage_increase 0%)
    (damage_reduction 0%) (critical_damage_reduction 0%))
  (fighter other dummy red (element dark) (equipment ward-gear))
  (fighter unequipped dummy red (element light)) (act a area))
    ` }] });
    assert.deepEqual(defendingGear.state.units.filter(unit => unit.team === 'red').map(unit => unit.hp), [930, 900, 900, 900]);

    const slotCooldowns = await bothData({ op: 'batch', documents: [{
        file: 'c7-slots.battle',
        source: await readFile(new URL('../../tests/BattleLab.Dsl.Tests/fixtures/c7-slots.battle', import.meta.url), 'utf8'),
    }] });
    const cooldowns = Object.fromEntries(slotCooldowns.state.units.map(unit => [unit.id, unit.cooldowns]));
    assert.deepEqual(cooldowns.a, { basic: 6, nova: 3 });
    assert.equal(slotCooldowns.state.units.find(unit => unit.id === 'a').actionPoints, 2);
    assert.deepEqual(cooldowns.p, { basic: 7, comet: 3 });
    assert.deepEqual(cooldowns.q, { basic: 7, aux: 2147483647, bolt: 3 });
    assert.deepEqual(cooldowns.u, { basic: 7 });

    const equipmentFamilies = await bothData({ op: 'batch', documents: [{
        file: 'c85-equipment-families.battle',
        source: await readFile(new URL('../../tests/BattleLab.Dsl.Tests/fixtures/c85-equipment-families.battle', import.meta.url), 'utf8'),
    }] });
    const equipmentStats = Object.fromEntries(equipmentFamilies.state.units
        .map(unit => [unit.id, [unit.maxHp, unit.hp, unit.baseStats.defense]]));
    assert.deepEqual(equipmentStats.ranked, [125, 62, { numerator: '140', denominator: '1' }]);
    assert.deepEqual(equipmentStats.alias, equipmentStats.ranked);
    assert.deepEqual(equipmentStats.both, equipmentStats.ranked);
    assert.deepEqual(equipmentStats.imported, [100, 50, { numerator: '100', denominator: '1' }]);

    const chain = await bothData({ op: 'batch', documents: [{
        file: 'chain-points.battle', source: `
        (unit a (stats (speed 120) (max_hp 100))
          (passive (trigger ready entered_battle owner 1 (targets self (cp 12))))
          (skill chain (chain_cost 10) (input_targets enemies 1)
            (effect join (targets (where other_allies (battle_type target companion)) (chain_member join)))
            (effect finish (targets (where other_allies (battle_type target finisher)) (chain_member finish)))))
        (unit h (battle_type companion) (stats (speed 50) (max_hp 100))
          (skill join (selectable false) (input_targets enemies 1)
            (effect hit (targets chosen (damage (+ 99 chain_position))))
            (effect pass (targets chain_next (ap chain_count)))))
        (unit f (battle_type finisher) (stats (speed 75) (max_hp 100))
          (skill finish (selectable false) (input_targets none) (damage_policy area allow_revival)
            (effect hit (targets enemies (damage (+ 5 chain_position))))))
        (unit b (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
        (scenario (seed 11) (max_turns 1) (fighter a a blue (gauge 100) (ap 7))
          (fighter h h blue (gauge 40)) (fighter f f blue (gauge 60)) (fighter b b red) (fighter c b red) (act a chain b))`,
    }] });
    assert.deepEqual(chain.state.teamChainPoints, { blue: 2 });
    assert.equal(chain.state.units.find(unit => unit.id === 'a').actionPoints, 7);
    assert.deepEqual(chain.state.units.filter(unit => unit.team === 'red').map(unit => unit.hp), [0, 93]);
    const chainActions = chain.events.filter(event => event.kind === 'skill_used').map(event => event.data);
    assert.deepEqual(chainActions.map(trace => [trace.action.actorId, trace.action.actionKind, trace.action.targets]),
        [['a', 'Selected', ['b']], ['h', 'ChainMember', ['b']], ['f', 'ChainMember', []]]);
    for (const member of chainActions.slice(1)) assert.deepEqual(member.parentAction, chainActions[0].actionId);
    assert.equal(chainActions[0].chainParticipation, undefined);
    assert.deepEqual(chainActions.slice(1).map(trace => trace.chainParticipation), [
        { chainId: chainActions[0].actionId, position: 1, count: 2, previousActorId: null, nextActorId: 'f',
            reservedActorIds: ['h', 'f'], executedCount: 0, previousExecutedActorId: null },
        { chainId: chainActions[0].actionId, position: 2, count: 2, previousActorId: 'h', nextActorId: null,
            reservedActorIds: ['h', 'f'], executedCount: 1, previousExecutedActorId: 'h' },
    ]);
    assert.equal(chain.state.units.find(unit => unit.id === 'f').actionPoints, 2);
    const defeated = chain.events.findIndex(event => event.kind === 'died');
    const finisher = chain.events.findIndex(event => event.kind === 'skill_used' && event.data.action.actorId === 'f');
    assert(defeated >= 0 && defeated < finisher);

    const commonDocuments = [
        { file: 'common-opener.battle', source: '(chain_opener chain (chain_cost 7) (member_count 2) (member_skill join))' },
        { file: 'common-chain.battle', source: `
          (status edge (duration until chain_finished))
          (status stop (blocks_action true))
          (unit lead (stats (speed 120) (max_hp 100))
            (skill wait (input_targets none))
            (passive (trigger count chain_finished owner 1 (targets self (ap chain_executed_count)))))
          (unit starter (stats (speed 60) (max_hp 100))
            (skill start (input_targets none) (selectable false)
              (effect first (sequence (targets self (apply edge)) (targets chain_next (apply stop))))))
          (unit companion (stats (speed 60) (max_hp 100)) (skill join (input_targets none) (selectable false)))
          (unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
          (scenario (seed 13) (max_turns 1) (team_cp blue 9)
            (fighter a lead blue (gauge 110)) (fighter p starter blue) (fighter q companion blue)
            (fighter x dummy red)
            (enable_chain chain (openers a) (members (p start) q))
            (act a chain p q))` },
    ];
    const commonCatalog = await bothData({ op: 'catalog', documents: commonDocuments });
    assert.equal(commonCatalog.chainOpeners[0].id, 'chain');
    assert.equal(commonCatalog.chainOpeners[0].cpCost, 7);
    const commonAnalysis = { op: 'analyze_prefix', documents: commonDocuments, prefix: 0, depth: 1 };
    await bothData(commonAnalysis);
    const commonChain = await bothData({ op: 'batch', documents: commonDocuments });
    assert.deepEqual(commonChain.state.teamChainPoints, { blue: 2 });
    assert.equal(commonChain.state.units.find(unit => unit.id === 'a').actionPoints, 1);
    const finished = commonChain.events.filter(event => event.kind === 'chain_finished');
    assert.equal(finished.length, 1);
    assert.deepEqual(finished[0].data.chainId, finished[0].data.opener.actionId);
    assert.equal(finished[0].data.opener.isChainOpener, true);
    assert.deepEqual(finished[0].data.participants.map(row => [row.reservedAction.actorId, row.actionId.ordinal, row.executed]),
        [['p', 2, true], ['q', 3, false]]);
    const kinds = commonChain.events.map(event => event.kind);
    assert(kinds.indexOf('action_cancelled') < kinds.indexOf('chain_finished'));
    assert(kinds.indexOf('status_removed') < kinds.indexOf('chain_finished'));
    assert(kinds.indexOf('chain_finished') < kinds.indexOf('effect_activated'));

    const resourceBattle = await bothData({ op: 'batch', documents: [{
        file: 'resource-rules.battle', source: `
        (unit a (element fire) (stats (speed 120) (max_hp 100) (attack 10))
          (passive (trigger open turn_acquired owner unlimited
            (when (event_turn_source normal)) (targets self (cp 2))))
          (passive (trigger connect attack_hit owner (per_action_target 1) (targets self (ap event_clip_hits))))
          (passive (trigger affinity skill_used owner (per_action 1)
            (targets self (cp (target_count (where other_allies (same_element actor target)))))))
          (skill strike (input_targets none) (chain_cost 4)
            (effect hit (targets enemies (integer_damage 1000 normal (hit 500 2 reuse))))))
        (unit h (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
        (scenario (seed 11) (max_turns 1) (team_cp blue 3 5) (team_cp red 2)
          (fighter a a blue (gauge 100) (ap 1) (max_ap 4)) (fighter h h blue (element fire))
          (fighter b h red) (fighter c h red) (act a strike))`,
    }] });
    const resourceActor = resourceBattle.state.units.find(unit => unit.id === 'a');
    assert.equal(resourceActor.actionPoints, 4);
    assert.equal(resourceActor.maxActionPoints, 4);
    assert.deepEqual(resourceBattle.state.teamChainPoints, { blue: 2, red: 2 });
    assert.deepEqual(resourceBattle.state.teamChainPointLimits, { blue: 5 });
    assert.deepEqual(resourceBattle.events.filter(event => event.kind === 'chain_points_changed')
        .map(({ data }) => [data.team, data.before, data.after]), [['blue', 3, 5], ['blue', 5, 1], ['blue', 1, 2]]);

    const protectedHit = await bothData({ op: 'batch', documents: [{
        file: 'protected-quantified.battle', source: `
        (unit a (stats (speed 120) (max_hp 100) (attack 10))
          (skill hit (input_targets enemies 1)
            (damage_policy single allow_revival (suppress_responses counter))
            (effect strike (targets chosen (integer_damage 1000 critical)))))
        (unit b (stats (speed 1) (max_hp 100)) (skill wait (input_targets none))
          (passive (trigger answer attack_hit enemy unlimited (target owner) (kind counter) (targets self (ap 3)))))
        (scenario (seed 11) (max_turns 1) (fighter a a blue (gauge 100)) (fighter b b red) (act a hit b))`,
    }] });
    const protectedTarget = protectedHit.state.units.find(unit => unit.id === 'b');
    assert.equal(protectedTarget.hp, 85);
    assert.equal(protectedTarget.actionPoints, 0);
    assert(protectedHit.events.some(event => event.kind === 'attack_hit' && event.data.context.critical));
    const dynamicPolicy = await bothData({ op: 'batch', documents: [{ file: 'damage-policy.battle', source: `
        (status polar (category unique))
        (equipment seal
          (damage_policy_patch restraint (equipment seal (enhancement 10)) (when (skill cast)) (suppress_responses counter))
          (passive (trigger gain attack_hit owner (per_action 1) (when (event_area)) (each self (ap 3) (cp 4))))
          (wg_bonus single (if (action_area) 0 1)))
        (unit caster (stats (speed 120) (max_hp 100))
          (passive (trigger shift entered_battle owner 1 (targets self (apply polar))))
          (skill cast (input_targets none)
            (damage_policy_patch (when (has_status actor polar)) (scope area))
            (effect strike (targets enemies (damage 20)))
            (effect contact (targets enemies (with_damage_policy (scope single) (attack_contact))))
            (effect wg (targets (contacts action) (wg_damage 2)))))
        (unit dummy (stats (speed 1) (max_hp 100))
          (passive (trigger answer attack_hit enemy unlimited (target owner) (kind counter) (targets self (ap 3))))
          (skill wait (input_targets none)))
        (scenario (seed 11) (max_turns 1) (fighter a caster blue (gauge 100) (equipment (seal (enhancement 10))))
          (fighter b dummy red (weakness_gauge 10)) (act a cast))
    ` }] });
    const { events: policyEvents, state: policyState } = dynamicPolicy;
    const resolvedPolicy = policyEvents.find(event => event.kind === 'damage_resolved').data.context.damagePolicy;
    const contactPolicy = policyEvents.find(event => event.kind === 'unquantified_attack_hit').data.damagePolicy;
    assert.equal(resolvedPolicy.isArea, true);
    assert.deepEqual(resolvedPolicy.suppressedResponses, ['counter']);
    assert.deepEqual(contactPolicy, { ...resolvedPolicy, isArea: false });
    assert.deepEqual(policyEvents.find(event => event.kind === 'skill_used').data.damagePolicy, resolvedPolicy);
    assert.deepEqual(policyState.units.map(unit => [unit.id, unit.hp, unit.actionPoints]), [['a', 100, 3], ['b', 80, 0]]);
    assert.equal(policyState.teamChainPoints.blue, 4);
    assert.equal(policyState.units.find(unit => unit.id === 'b').weaknessGauge.current, 8);
    assert.equal(policyState.drawCount, '0');
    assert.equal(dynamicPolicy.damageCoverage.unquantifiedContacts, 1);
    const sharedResources = await bothData({ op: 'batch', documents: [{ file: 'shared-resource-rule.battle', source: `
        (rule party (scope team)
          (passive (trigger entry entered_battle owner 1 (targets self (cp 7)))))
        (rule teamwork (scope unit)
          (passive (trigger aid skill_used owner (per_action 1)
            (when (event_action_kind assist)) (targets self (ap 4)))))
        (equipment banner (wg_modifier rate other_allies
          (rate floor (if (and (action_kind assist) (element_is actor water)) 70% 0))))
        (unit leader (stats (speed 120) (max_hp 100))
          (skill call (input_targets enemies 1)
            (effect aid (targets (where other_allies (element_is target water))
              (with_wg_modifier (flat burst_level) (assist))))
            (burst 1 1 0)))
        (unit helper (element water) (stats (speed 100) (max_hp 100))
          (skill basic (slot 1) (input_targets enemies 1)
            (effect wg (targets chosen (wg_damage 3)))
            (effect resource (when (and (parent_skill call) (= parent_burst_level 1))
              (targets self (cp 2))))))
        (unit witness (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
        (scenario (seed 11) (max_turns 1) (enable_rule party (team blue)) (enable_rule teamwork)
          (fighter a leader blue (gauge 100) (ap 1)) (fighter h helper blue) (fighter p witness blue (equipment banner))
          (fighter x witness red (weakness_gauge 20)) (act a call (burst 1) x))
    ` }] });
    assert.deepEqual(sharedResources.state.teamChainPoints, { blue: 9 });
    assert.equal(sharedResources.state.units.find(unit => unit.id === 'h').actionPoints, 4);
    assert.equal(sharedResources.state.units.find(unit => unit.id === 'x').weaknessGauge.current, 14);
    const [call, assist] = sharedResources.events.filter(event => event.kind === 'skill_used').map(event => event.data);
    assert.equal(call.action.burstLevel, 1);
    assert.equal(assist.action.burstLevel, 0);
    assert.deepEqual(assist.parentAction, call.actionId);
    assert.deepEqual(sharedResources.events.find(event => event.kind === 'weakness_gauge_changed').data.actionId, assist.actionId);
    const attackAdvantage = await bothData({ op: 'batch', documents: [{ file: 'attack-advantage.battle', source: `
        (status edge (category buff) (attack_element_advantage water))
        (unit caster (element fire) (stats (speed 100) (max_hp 1000) (attack 100))
          (skill cast (input_targets none)
            (effect grant (targets self (apply edge)))
            (effect condition (each enemies (when (element_advantage actor target) (ap 1))))
            (effect old (targets enemies (scaled_damage (stat actor attack) 1 (critical never))))
            (effect new (targets enemies (integer_damage 1000 normal)))
            (effect clear (targets self (clear_buffs 1)))
            (effect restored (targets enemies (integer_damage 1000 normal)))))
        (unit dummy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
        (scenario (seed 0) (max_turns 1) (fighter a caster red (gauge 100))
          (fighter w dummy blue (element water)) (fighter d dummy blue (element dark)) (act a cast))
    ` }] });
    const attackRequests = id => attackAdvantage.events.filter(event =>
        event.kind === 'damage_resolved' && event.data.context.targetId === id).map(event => event.data.context.requested);
    assert.deepEqual(attackRequests('w'), [120, 120, 80]);
    assert.deepEqual(attackRequests('d'), [100, 100, 100]);
    assert.equal(attackAdvantage.state.units.find(unit => unit.id === 'w').actionPoints, 1);
    assert.equal(attackAdvantage.state.drawCount, '0');
    const periodic = await bothData({ op: 'batch', documents: [{ file: 'periodic-status.battle', source: `
        (status fire (category debuff) (duration owner_turn_end 3)
          (periodic_damage fire owner_turn_end (fixed 12) 1000 snapshot once))
        (unit caster (stats (speed 120) (max_hp 100))
          (skill cast (input_targets enemies 1)
            (effect mark (targets chosen (apply fire)))
            (effect blast (targets chosen (explode_dot (status fire) 1500 keep)))))
        (unit dummy (stats (speed 100) (max_hp 100)) (skill wait (input_targets none)))
        (scenario (seed 4) (max_turns 2) (fighter a caster red (gauge 100))
          (fighter b dummy blue (gauge 100)) (act a cast b) (act b wait))
    ` }] });
    assert.deepEqual(periodic.events.filter(event => event.kind === 'damage_resolved').map(({ data }) =>
        [data.context.actorId, data.context.attackHit, data.hpLost]),
    [['a', false, 18], ['a', false, 12]]);
    assert.equal(periodic.state.drawCount, '0');
    const integerClipBattle = { op: 'batch', documents: [{ file: 'integer-clip.battle', source: `
        (unit caster (stats (speed 120) (max_hp 100) (attack 5000) (critical_damage 250%) (critical_rate 100%) (penetration 30%))
          (skill cast (input_targets enemies 2)
            (effect clip (targets chosen (integer_damage 3600 roll
              (hit 50 6 reuse) (hit 200 0 reuse) (hit 50 10 reuse))))))
        (unit target (stats (speed 1) (max_hp 50000)) (skill wait (input_targets none)))
        (scenario (seed 2) (max_turns 1) (fighter a caster blue (gauge 100))
          (fighter b target red (defense 2000)) (fighter c target red) (act a cast b c))
    ` }] };
    const integerClip = await bothData(integerClipBattle);
    assert.equal(integerClip.state.drawCount, '0');
    assert.equal(integerClip.events.filter(event => event.kind === 'random_decision').length, 4);
    assert.deepEqual(integerClip.events
        .filter(event => event.kind === 'damage_resolved')
        .map(({ data }) => [data.context.targetId, data.context.requested, data.hpLost]),
    [['b', 18750, 18750], ['c', 45000, 45000]]);
    assert.deepEqual(await bothData(integerClipBattle), integerClip, 'Integer clip replay');
    const randomClipBattle = { ...integerClipBattle, documents: integerClipBattle.documents.map(document => ({
        ...document, source: document.source.replace('(critical_rate 100%)', '(critical_rate 50%)'),
    })) };
    const randomClip = await bothData(randomClipBattle);
    assert.equal(randomClip.state.drawCount, '2');
    assert.deepEqual(await bothData(randomClipBattle), randomClip, 'Integer clip replay with RNG draws');
    const conditionalAndDot = await bothData({ op: 'batch', documents: [{ file: 'conditional-and-dot.battle', source: `
        (unit caster (stats (speed 120) (max_hp 100) (attack 1000))
          (skill cast (input_targets enemies 1)
            (effect hit (targets chosen (integer_damage 100 critical
              (stat_rate (stat target max_hp) 30)
              (missing_targets_rate (target_count chosen) 200))))
            (effect dot (targets chosen (dot_damage (stat target max_hp) 30)))))
        (unit target (stats (speed 1) (max_hp 20000)) (skill wait (input_targets none)))
        (scenario (seed 2) (max_turns 1) (fighter a caster blue (gauge 100))
          (fighter b target red) (act a cast b))
    ` }] });
    assert.equal(conditionalAndDot.state.drawCount, '0');
    assert.deepEqual(conditionalAndDot.events
        .filter(event => event.kind === 'damage_resolved')
        .map(({ data }) => [data.context.kind, data.context.attackHit, data.context.requested, data.hpLost]),
    [['AttackDamageKind', true, 270, 270], ['PeriodicDamage', false, 600, 600]]);
    const dotScope = await bothData({ op: 'batch', documents: [{ file: 'dot-scope.battle', source: `
(status burn (category debuff) (stacking independent) (duration owner_turn_end 3)
  (periodic_damage fire owner_turn_end (fixed 10) 1000 dynamic once))
(status poison (category debuff) (duration owner_turn_end 3)
  (periodic_damage poison owner_turn_end (fixed 7) 1000 dynamic once))
(status amplify (category debuff)
  (interceptor incoming 0 (scale 150%) (dot_family fire) (source status_source)))
(unit caster (stats (speed 100) (max_hp 100))
  (skill cast (input_targets enemies 1) (effect burn (targets chosen (apply burn))))
  (skill blast (input_targets enemies 1)
    (effect grant (each chosen (apply burn) (apply poison) (apply amplify)))
    (effect count (each chosen (ap (dot_count target fire)) (ap (dot_count target fire actor))))
    (effect blast (targets chosen (explode_dot (family fire from actor) 1000 keep)))))
(unit dummy (stats (speed 80) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 2) (max_turns 3) (fighter a caster red (gauge 100)) (fighter c caster red (gauge 90))
  (fighter b dummy blue (gauge 80)) (act a cast b) (act c blast b) (act b wait))
    ` }] });
    assert.deepEqual(dotScope.events.filter(event => event.kind === 'damage_resolved')
        .map(({ data }) => [data.context.actorId, data.context.dotFamily, data.hpLost]),
    [['c', 'fire', 15], ['a', 'fire', 10], ['c', 'fire', 15], ['c', 'poison', 7]]);
    for (const request of [native, requestWasm]) await (await import("./verify-stealth.mjs")).verifyStealth(request);
    await (await import('./verify-buff-transfer.mjs')).verifyBuffTransfer(native,
        async request => (await wasm(request)).response);
    const copiedBuffBattle = await bothData({ op: 'batch', documents: [{ file: 'copied-buff.battle', source: `
        (status boon (category buff) (duration owner_turn_end 4))
        (unit caster (stats (speed 120) (max_hp 100))
          (skill cast (input_targets enemies 1)
            (effect grant (targets self (apply boon 8)))
            (effect change (targets chosen (copy_buffs 2)))))
        (unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
        (scenario (seed 0) (max_turns 1) (fighter a caster red (gauge 100))
          (fighter b dummy blue) (act a cast b))
    ` }] });
    const copiedBuffEvents = copiedBuffBattle.events.filter(event => event.kind === 'status_applied' || event.kind === 'status_removed');
    assert.equal(copiedBuffEvents.length, 2);
    assert.notEqual(copiedBuffEvents[0].data.status.instanceId, copiedBuffEvents[1].data.status.instanceId);
    assert.equal(copiedBuffBattle.state.drawCount, '0');
    const sourceLifetime = await bothData({ op: 'batch', documents: [{
        file: 'source-lifetime.battle', source: `
        (status mark (category debuff) (duration owner_turn_end 2) (ends_on_source_death true))
        (unit caster (stats (speed 120) (max_hp 100))
          (skill cast (input_targets enemies 1) (effect mark (targets chosen (apply mark)))))
        (unit holder (stats (speed 100) (max_hp 100))
          (skill react (input_targets none) (effect strike (targets enemies (damage 100)))))
        (scenario (seed 0) (max_turns 2) (fighter a caster blue (gauge 100))
          (fighter b holder red (gauge 100)) (act a cast b) (act b react))`,
    }] });
    const sourceDeath = sourceLifetime.events.find(event => event.kind === 'status_removed');
    assert.equal(sourceDeath?.data.reason, 'SourceDeath');
    assert.equal(sourceDeath.data.status.sourceId, 'a');
    assert.equal(sourceDeath.data.status.holderId, 'b');

    const contactBattle = { op: 'batch', documents: [{ file: 'contact-critical.battle', source: `
        (unit a (stats (speed 100) (max_hp 100) (critical_rate 25%))
          (skill strike (input_targets enemies 1)
            (effect hit (targets chosen (attack_contact roll_critical (critical_rate 25%)))))
          (passive (trigger award attack_contact owner 1 (when (event_critical)) (targets self (ap 7)))))
        (unit b (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
        (scenario (seed 2) (max_turns 1) (fighter a a blue (gauge 100)) (fighter b b red) (act a strike b))
    ` }] };
    const contact = await bothData(contactBattle);
    assert.equal(contact.state.drawCount, '1');
    assert.equal(contact.events.find(event => event.kind === 'unquantified_attack_hit').data.critical, true);
    assert.equal(contact.state.units.find(unit => unit.id === 'a').actionPoints, 7);
    assert.deepEqual(contact.damageCoverage, {
        resolvedRequests: 0, unquantifiedContacts: 1, modeledHpLost: '0', totalHpLost: null,
    });
    const knownZero = await bothData({ ...contactBattle, documents: contactBattle.documents.map(document => ({
        ...document, source: document.source.replace('(attack_contact roll_critical (critical_rate 25%))', '(damage 0)'),
    })) });
    assert.deepEqual(knownZero.damageCoverage, {
        resolvedRequests: 1, unquantifiedContacts: 0, modeledHpLost: '0', totalHpLost: '0',
    });
    const contactSearch = await bothData({ ...contactBattle, op: 'analyze_prefix', prefix: 0, depth: 1 });
    const namedAnalysis = { op: 'analyze_conditions', mode: 'exact', horizon: { maxDepth: 1 },
        documents: diagnosticRequest.documents,
        goals: [{ name: 'hit', condition: { kind: 'occurs', event: { kind: 'skill_used', actorId: 'a', skillId: 'hit' } } }] };
    const markState = { kind: 'compare', operator: 'eq', value: 1,
        metric: { kind: 'state', field: 'status_count', actorId: 'b', statusId: 'mark' } };
    const filteredExact = await diagnostics({ ...namedAnalysis, constraints: [{ name: 'mark scope', condition: markState }] });
    const halfMass = { numerator: '1', denominator: '2' };
    const wholeMass = { numerator: '1', denominator: '1' };
    assert.deepEqual(filteredExact.statistics.success, halfMass);
    assert.deepEqual(filteredExact.statistics.constraintExcluded, halfMass);
    assert.deepEqual(filteredExact.statistics.total, wholeMass);
    const unavailableExact = await diagnostics({ ...namedAnalysis, constraints: [{ name: 'missing anchor',
        checkpointAfter: { event: { kind: 'skill_used', actorId: 'b', skillId: 'wait' }, number: 1 }, condition: markState }] });
    assert.deepEqual(unavailableExact.statistics.indeterminate, wholeMass);
    assert.deepEqual(unavailableExact.statistics.constraintExcluded, { numerator: '0', denominator: '1' });
    const stoppedExact = await diagnostics({ ...namedAnalysis, budget: { maxSplits: 0 } });
    assert.deepEqual(stoppedExact.statistics.unexplored, wholeMass);
    assert(stoppedExact.counterexamples.some(example => example.reason === 'limit_reached' && example.detail === 'splits'));
    assert.equal(contactSearch.pathsWithUnquantifiedDamage, 1);
    assert.deepEqual(await bothData(contactBattle), contact, 'Critical contact replay');
    const boundaryDocuments = Array.from({ length: maxDocuments + 1 }, (_, index) =>
        ({ file: `limit-${index}.battle`, source: `(status limit-${index})` }));
    const boundaryCatalog = await bothData({ op: 'catalog', documents: boundaryDocuments.slice(0, maxDocuments) });
    assert.equal(boundaryCatalog.documents.length, maxDocuments);
    const boundaryScenario = { file: 'boundary-scenario.battle', source:
        '(unit limit-fighter (stats (speed 100) (max_hp 100)) (skill wait (input_targets none)))' +
        '(scenario (seed 1) (max_turns 1) (fighter a limit-fighter blue) (fighter b limit-fighter red))' };
    const boundaryBattle = await bothData({ op: 'validate', documents: [...boundaryDocuments.slice(1, maxDocuments), boundaryScenario] });
    assert.equal(boundaryBattle.unitCount, 2);
    for (const [documents, message] of [
        [boundaryDocuments, `1–${maxDocuments}`],
        [[{ file: 'size.battle', source: ' '.repeat(250_001) }], '250,000 characters'],
        [[{ file: 'depth.battle', source: '('.repeat(129) + ')'.repeat(129) }], '128 levels']
    ]) {
        const request = { op: 'catalog', documents };
        const response = (await wasm(request)).response;
        assert.equal(response.error?.code, 'document_limit');
        assert(response.error.message.includes(message));
        assert.deepEqual(response.error, (await native(request)).error);
    }
    const oversizedRoster = Array.from({ length: 33 }, (_, index) =>
        `(fighter unit-${index} test-unit ${index % 2 ? 'blue' : 'red'})`).join(' ');
    const oversizedBattle = { op: 'validate', documents: [{ file: 'roster.battle', source:
        `(unit test-unit (stats (speed 100) (max_hp 100)) (skill wait (input_targets none)))
         (scenario (seed 1) (max_turns 1) ${oversizedRoster})` }] };
    const rosterError = (await wasm(oversizedBattle)).response.error;
    assert.equal(rosterError?.code, 'scenario_limit');
    assert.deepEqual(rosterError, (await native(oversizedBattle)).error);
    console.log(`DSL accepts ${maxDocuments} documents and retains text size, nesting and participant limits`);
    const projection = ({ simulationId, decisionId, observations, engine, ...frame }) => {
        if (frame.decision) {
            const { presentation, ...decision } = frame.decision;
            return { ...frame, decision };
        }
        return frame;
    };
    async function sample(request, observe, source = tactical) {
        const start = await request({ op: 'prepare', documents: [{ file: 'observed.battle', source }], observe });
        let decision = await request({ op: 'advance', simulationId: start.simulationId, observe });
        const settled = [];
        for (const [skillId, targets] of [['opening', []], ['jab', ['b']]]) {
            const end = await request({ op: 'submit', decisionId: decision.decisionId, skillId, targets, observe });
            settled.push(end);
            if (skillId === 'opening') decision = await request({ op: 'advance', simulationId: end.simulationId, observe });
        }
        const automatic = [];
        let next = settled.at(-1);
        do {
            next = await request({ op: 'advance', simulationId: next.simulationId, observe });
            automatic.push(...next.events);
        } while (next.kind === 'turn_advanced');
        return { start, settled, next: { ...next, events: automatic } };
    }
    const plain = await sample(async request => data(await native(request)), false);
    const tracked = await sample(async request => data(await native(request)), true);
    const browserTracked = await sample(async request => data((await wasm(request)).response), true);
    assert.deepEqual(projection(plain.start), projection(tracked.start));
    assert.deepEqual(plain.settled.map(projection), tracked.settled.map(projection));
    assert.deepEqual(projection(plain.next), projection(tracked.next));
    assert.deepEqual(browserTracked.settled.map(projection), tracked.settled.map(projection));
    assert.deepEqual(browserTracked.settled.map(row => row.observations), tracked.settled.map(row => row.observations));
    assert.deepEqual(projection(browserTracked.next), projection(tracked.next));
    const stunned = tactical.replace('(effect follow', '(effect disable (targets chosen (apply stun)))\n    (effect follow');
    const skipped = await sample(async request => data(await native(request)), false, stunned);
    const skippedObserved = await sample(async request => data((await wasm(request)).response), true, stunned);
    assert(skipped.next.events.some(event => event.kind === 'action_skipped'));
    assert.deepEqual(projection(skipped.next), projection(skippedObserved.next));
    const atomic = tracked.settled.at(-1);
    const finishedActors = atomic.observations.filter(point => point.kind === 'action')
        .map(point => atomic.events[point.afterEvent - 1].data.skillId);
    assert.deepEqual(finishedActors, ['jab', 'echo', 'counter']);
    assert(atomic.events.some(event => event.kind === 'random_decision'));
    assert.equal(tracked.settled[0].state.extraTurn, 'a');
    console.log('Observed action boundaries preserve events, states and RNG on Native and WASM');
    const content = relay.filter(doc => doc.file.startsWith('content/'));
    const relayCatalog = await bothData({ op: 'catalog', documents: content });
    const striker = relayCatalog.units.find(unit => unit.id === 'striker');
    assert.deepEqual(striker.location.file, 'content/relay.battle');
    assert.equal(striker.skills.find(skill => skill.id === 'blitz').maxLevel, 2);
    assert(striker.unlocks.some(change => change.kind === 'equipment' && change.value === 'relay'));
    const definitions = [
        { file: 'unit.battle', source: '(unit fighter (stats (speed 100.25) (max_hp 100)) (skill hit (input_targets none) (effect a (targets self (apply mark))) (effect b (targets self (apply forever)))))' },
        { file: 'status.battle', source: '(status mark (duration until source_died)) (status forever (duration permanent))' }
    ];
    const catalog = await bothData({ op: 'catalog', documents: [
        ...definitions, { file: 'mixed.battle', source: '(scenario (seed 2) (max_turns 3))\n(unit helper (skill pass))' }
    ] });
    assert.equal(catalog.units.find(unit => unit.id === 'helper').location.line, '2');
    assert(!catalog.documents.find(doc => doc.file === 'mixed.battle').source.includes('(scenario'));
    for (const documents of [[definitions[0]], [...definitions, { ...definitions[0], file: 'duplicate.battle' }]]) {
        const request = { op: 'catalog', documents };
        const reply = (await wasm(request)).response;
        assert.equal(reply.error.code, 'dsl_semantic');
        assert.deepEqual(reply.error, (await native(request)).error);
    }
    const generated = await page.evaluate(async catalog => {
        const { generateScenario, emptyDraft, emptyParticipant } = await import('/src/scenario-builder/draft.ts');
        const a = emptyParticipant('a','fighter','blue');
        const b = { ...emptyParticipant('b','fighter','red'), stats: { speed: '100.24999999999999999', gauge: '101.125' } };
        const draft = { ...emptyDraft, seed: '18446744073709551615', limit: '1', participants: [a,b],
            actions: [{ actor: 'b', skill: 'hit', targets: '' }] };
        const output = generateScenario(draft, catalog, ['scenario-builder.battle']);
        if (JSON.stringify(output) !== JSON.stringify(generateScenario(draft, catalog, ['scenario-builder.battle']))) throw new Error('Nondeterministic DSL');
        for (const id of ['a) (act evil', 'b;evil', 'a']) {
            let rejected = false;
            try { generateScenario({ ...draft, participants: [a,{ ...b, id }] }, catalog); } catch { rejected = true; }
            if (!rejected) throw new Error('Invalid ID accepted: ' + id);
        }
        return output;
    }, catalog);
    assert.equal(generated.file, 'scenario-builder-2.battle');
    assert.match(generated.source, /100\.24999999999999999/);
    const builderDocs = [...catalog.documents, generated];
    await bothData({ op: 'validate', documents: builderDocs });
    const built = await bothData({ op: 'batch', documents: builderDocs });
    const authored = await bothData({ op: 'batch', documents: [...catalog.documents, {
        file: 'authored.battle', source: '(scenario (seed 18446744073709551615) (max_turns 1) (fighter a fighter blue) (fighter b fighter red (speed 100.24999999999999999) (gauge 101.125)) (act b hit))'
    }] });
    assert.deepEqual(built, authored);
    assert.deepEqual(built.state.units.map(unit => unit.id), ['a','b']);
    assert.deepEqual(built.state.units[0].baseStats.speed, { numerator: '401', denominator: '4' });
    const statuses = built.state.units[1].statuses;
    assert.equal(statuses.find(status => status.id === 'mark').duration.event, 'SourceDied');
    assert.equal(statuses.find(status => status.id === 'forever').duration.kind, 'permanent');

    const supply = await page.evaluate(async () => {
        const { resolveLibrary } = await import('/src/content-library/library.ts');
        const { mergeDocuments } = await import('/src/content-library/manifest.ts');
        const roots = ['outerplane/class-ap-gv1.11.801', 'outerplane/pve-observed-cp-gv1.11.801',
            'outerplane/outerplane-pve-chain-open', 'outerplane/talisman-mages-charm'];
        const resolved = await resolveLibrary([...roots, roots[0]]);
        const reused = mergeDocuments(resolved.documents.slice(0, 1), resolved.documents);
        return { docs: resolved.documents, unique: reused.length === roots.length };
    });
    assert(supply.unique);
    const suppliedCatalog = await bothData({ op: 'catalog', documents: supply.docs });
    assert(suppliedCatalog.rules.some(rule => rule.id === 'outerplane-natural-turn-ap'));
    assert(suppliedCatalog.rules.some(rule => rule.id === 'outerplane-pve-observed-isolated-color-cp'));
    assert.equal(suppliedCatalog.chainOpeners[0].id, 'outerplane-pve-chain-open');
    assert.equal(suppliedCatalog.equipment[0].id, 'talisman-mages-charm');
    const dormant = [{ file: 'c8-dormant.battle', source: `
        (unit idle (battle_type mage) (stats (speed 100) (max_hp 100)) (skill wait (input_targets none)))
        (scenario (seed 7) (max_turns 1) (fighter a idle blue (gauge 100)) (fighter b idle red) (act a wait))
    ` }];
    const previous = await bothData({ op: 'batch', documents: dormant });
    const supplied = await bothData({ op: 'batch', documents: [...supply.docs, ...dormant] });
    assert.deepEqual(supplied, previous);

    const supplyPicker = await browser.newPage();
    try {
        await supplyPicker.goto(url);
        await supplyPicker.getByRole('button', { name: '콘텐츠 도감', exact: true }).click();
        await supplyPicker.getByText('고급 콘텐츠 관리', { exact:true }).click();
        await supplyPicker.getByText('콘텐츠 라이브러리', { exact: true }).click();
        await supplyPicker.getByLabel('콘텐츠 유형').selectOption('rules');
        await supplyPicker.getByLabel('자원 규칙 검색').fill('class-ap-gv1.11.801');
        await supplyPicker.getByRole('button', { name: '문서 선택', exact: true }).click();
        const add = supplyPicker.getByRole('button', { name: '선택한 문서를 DSL 편집기에 추가', exact: true });
        await add.click();
        const file = 'content/packs/outerplane/rules/class-ap-gv1.11.801.battle';
        await supplyPicker.waitForFunction(file => {
            const workspace = JSON.parse(sessionStorage.getItem('battlelab.workspace.v1'));
            return workspace?.documents.filter(doc => doc.file === file).length === 1;
        }, file);
        await add.waitFor({ state: 'hidden' });
    } finally {
        await supplyPicker.close();
    }

    const equipmentDefinitions = [{ file: 'ranked-units.battle', source: `
        (unit caster (stats (speed 100) (max_hp 100) (attack 10))
          (equipment_max_hp seal 20%)
          (skill hit (input_targets enemies 1) (effect hit (each chosen (damage 1) (wg_damage 2)))))
        (unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
    ` }, { file: 'ranked-equipment.battle', source: `
        (equipment badge (passive (trigger opening entered_battle owner 1 (targets self (ap 2)))))
        (equipment seal
          (display_name Synthetic Seal)
          (passive (trigger opening entered_battle owner 1 (targets self (cp 1))))
          (passive (equipment seal (stars 6) (enhancement 10))
            (trigger opening entered_battle owner 1 (targets self (cp 3))))
          (wg_bonus hit (equipment seal (enhancement 10)) (if (action_kind selected) 1 0)))
    ` }];
    const equipmentCatalog = await bothData({ op: 'catalog', documents: equipmentDefinitions });
    assert.deepEqual(equipmentCatalog.equipment.map(row => row.id), ['badge', 'seal']);
    assert.equal(equipmentCatalog.equipment[1].displayName, 'Synthetic Seal');
    assert.equal(equipmentCatalog.equipment[1].location.file, 'ranked-equipment.battle');
    assert(equipmentCatalog.documents.some(doc => doc.file === 'ranked-equipment.battle'));
    const importedSupply = await page.evaluate(async catalog => {
        const { generateScenario, emptyDraft, emptyParticipant, ownedParticipant } = await import('/src/scenario-builder/draft.ts');
        const row = {
            contentId: 'caster', definitionId: 1, effectiveDefinitionId: 1, complete: true, evidence: 'FormulaDerived',
            stats: { speed: '100', max_hp: '120', attack: '10', defense: '0', effectiveness: '0', resilience: '0',
                critical_rate: '0%', critical_damage: '150%', penetration: '0%', damage_increase: '0%',
                damage_reduction: '0%', critical_damage_reduction: '0%', gauge: '100' },
            progress: { earnedLevel: 1, effectiveLevel: 1, maximumLevel: 1, transcendence: 0, displayStars: 1, plusSteps: 0 },
            skillLevels: [1, 1, 1], levels: { hit: 1 }, equipment: ['seal', 'badge'], sharedEquipment: ['seal'],
            equipmentRanks: { seal: { stars: 6, enhancement: 10 } }, gear: [], diagnostics: [], assumptions: [], unsupported: [],
        };
        const a = { ...ownedParticipant(row, { schema: 2, resource: 'synthetic', hash: 'synthetic' }, 'blue', false), id: 'a' };
        const draft = { ...emptyDraft, limit: '1', participants: [a, emptyParticipant('b', 'dummy', 'red')],
            actions: [{ actor: 'a', skill: 'hit', burst: '0', targets: 'b' }] };
        const missing = { ...catalog, equipment: catalog.equipment.filter(row => row.id !== 'seal') };
        let blocked = false;
        try { generateScenario(draft, missing); }
        catch (error) { blocked = error.message.includes('seal'); }
        const disabled = generateScenario({ ...draft,
            participants: [{ ...a, equipment: ['badge'] }, draft.participants[1]] }, missing);
        return { active: generateScenario(draft, catalog), disabled, blocked };
    }, equipmentCatalog);
    assert(importedSupply.blocked);
    const assembledEquipment = importedSupply.active;
    const disabledGear = await bothData({ op: 'batch', documents: [...equipmentDefinitions, importedSupply.disabled] });
    assert.equal(disabledGear.state.units.find(unit => unit.id === 'a').maxHp, 120);
    assert.equal(disabledGear.state.teamChainPoints?.blue ?? 0, 0);
    assert.match(assembledEquipment.source, /\(equipment \(seal \(stars 6\) \(enhancement 10\)\) badge\)/);
    const assembledWithWg = { ...assembledEquipment,
        source: assembledEquipment.source.replace('(fighter b dummy red)', '(fighter b dummy red (weakness_gauge 10))') };
    const fromImport = await bothData({ op: 'batch', documents: [...equipmentDefinitions, assembledWithWg] });
    const fromManual = await bothData({ op: 'batch', documents: [...equipmentDefinitions, { file: 'manual-equipment.battle', source: `
        (scenario (seed 42) (max_turns 1) (fighter a caster blue (gauge 100) (equipment (seal (stars 6) (enhancement 10)) badge))
          (fighter b dummy red (weakness_gauge 10)) (act a hit b))
    ` }] });
    assert.deepEqual(fromImport.events, fromManual.events);
    for (const result of [fromImport, fromManual]) {
        assert.equal(result.state.units.find(unit => unit.id === 'a').maxHp, 120);
        assert.equal(result.state.units.find(unit => unit.id === 'a').actionPoints, 2);
        assert.equal(result.state.teamChainPoints.blue, 3);
        assert.equal(result.state.units.find(unit => unit.id === 'b').weaknessGauge.current, 7);
    }
    const participants = ['x','y'].map(id => ({ id, team: id, speed: '100', gauge: '105' }));
    const order = await bothData({ op: 'analyze_turn_order', participants, actionCount: 4 });
    assert.deepEqual(order.turns.map(turn => turn.actorId), ['x','y','x','y']);
    assert.deepEqual(order.turns.map(turn => turn.time.numerator), ['0','0','1','1']);
    assert.equal(order.turns[0].before[0].gauge.numerator, '105');
    assert.equal(order.turns[0].after[0].gauge.numerator, '0');
    assert.equal(order.participants[0].actions, 2);
    assert.equal(order.participants[0].nextIn.numerator, '1');
    const maximum = await bothData({ op: 'analyze_turn_order', participants, actionCount: 250 });
    assert.equal(maximum.turns.length, 250);
    for (const [request, code] of [
        [{ op: 'analyze_turn_order', participants, actionCount: 251 }, 'analysis_limit'],
        [{ op: 'analyze_turn_order', participants: [{ ...participants[0], speed: '1e2' }], actionCount: 3 }, 'invalid_number']
    ]) {
        assert.equal((await wasm(request)).response.error.code, code);
        assert.equal((await native(request)).error.code, code);
    }
    console.log('Catalog, DSL generation, duration and turn analysis agree between Native and WASM');
    const terminal = fixtures['basic-battle.battle'].map(doc =>
        ({ ...doc, source: doc.source.replace('(speed 80) (max_hp 100)', '(speed 80) (max_hp 100) (hp 1)') }));
    const finishing = { op: 'batch', documents: terminal };
    const victory = data((await wasm(finishing)).response);
    assert.deepEqual(victory, data(await native(finishing)));
    assert.deepEqual(victory.outcome, { kind: 'victory', team: 'red' });
    assert(victory.events.some(event => event.kind === 'died' && event.data.targetId === 'b'));
    const large = relay.map(doc => ({ ...doc, source: doc.source.replace('(seed 42)', '(seed 18446744073709551615)') }));
    const largeReq = { op: 'batch', documents: large };
    const largeFrame = data((await wasm(largeReq)).response);
    assert.equal(largeFrame.state.seed, '18446744073709551615');
    assert.deepEqual(largeFrame, data(await native(largeReq)));
    const preciseDocs = relay.map(doc => ({ ...doc, source: doc.source.replace('(speed 120)', '(speed 120.000000000000001)') }));
    const precise = { op: 'prepare', documents: preciseDocs };
    const preciseBrowser = data((await wasm(precise)).response);
    const preciseNative = data(await native(precise));
    assert.deepEqual(comparable(preciseBrowser), comparable(preciseNative));
    assert.deepEqual(preciseBrowser.state.units[0].baseStats.speed,
        { numerator: '120000000000000001', denominator: '1000000000000000' });
    assert.equal((await wasm({ op: 'advance', simulationId: 4 })).response.error.code, 'invalid_request');
    const unknown = { op: 'missing' };
    assert.equal((await wasm(unknown)).response.error.code, 'unknown_operation');
    assert.equal((await native(unknown)).error.code, 'unknown_operation');

    async function both(request, makeNative = request) {
        const reply = await wasm(request);
        const a = data(reply.response);
        const b = data(await native(makeNative));
        assert.deepEqual(comparable(a), comparable(b));
        return { a, b, metrics: capture(reply) };
    }
    const prepare = await both({ op: 'prepare', documents: relay });
    const advance = frames => both({ op: 'advance', simulationId: frames.a.simulationId },
        { op: 'advance', simulationId: frames.b.simulationId });
    const submit = (frames, skillId, targets) => both({ op: 'submit', decisionId: frames.a.decisionId, skillId, targets },
        { op: 'submit', decisionId: frames.b.decisionId, skillId, targets });
    const firstDecision = await advance(prepare);
    const edits = (before, after) => relay.map(doc => ({ ...doc, source: doc.source.replace(before, after) }));
    async function errorCode(request, expected, nativeRequest = request) {
        assert.equal((await wasm(request)).response.error?.code, expected);
        assert.equal((await native(nativeRequest)).error?.code, expected);
    }
    for (const [stacks, silenced, available] of [[4, false, false], [5, false, true], [5, true, false]]) {
        const documents = [{ file: 'selection-conditions.battle', source: `
            (status resource (stacking independent))
            (status silence (category debuff) (duration owner_turn_end 2) (basic_skill_only true))
            (unit actor (stats (speed 150) (max_hp 100))
              (passive (trigger ready entered_battle owner 1 (each self
                ${'(apply resource) '.repeat(stacks)} ${silenced ? '(apply silence)' : ''})))
              (skill basic (slot 1) (input_targets none))
              (skill special (slot 3) (input_targets none)
                (select_when (>= (status_stacks actor resource) 5))))
            (unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
            (scenario (seed 0) (max_turns 1) (fighter a actor blue (gauge 100))
              (fighter b dummy red) (act a special))` }];
        const request = { op: 'prepare', documents, observe: true };
        const opened = { a: data((await wasm(request)).response), b: data(await native(request)) };
        const choice = await advance(opened);
        const special = choice.a.decision.presentation.find(option => option.skillId === 'special');
        assert.equal(special.available, available);
        assert.equal(special.reason, available ? null : 'condition');
        if (available) {
            await submit(choice, 'special', []);
            await bothData({ op: 'batch', documents });
        } else {
            const attempt = decisionId => ({ op: 'submit', decisionId, skillId: 'special', targets: [] });
            await errorCode(attempt(choice.a.decisionId), 'unavailable_skill', attempt(choice.b.decisionId));
            await errorCode({ op: 'batch', documents }, 'unavailable_skill');
        }
    }
    const provocation = [{ file: 'provocation.battle', source: `
        (status provoke (category debuff) (duration owner_turn_end 1) (provoke_to_source true))
        (unit source (stats (speed 1) (max_hp 100))
          (skill wait (input_targets none))
          (passive (trigger cast entered_battle owner 1 (targets enemies (apply provoke)))))
        (unit actor (stats (speed 150) (max_hp 100))
          (skill basic (slot 1) (input_targets unrestricted))
          (skill special (slot 2) (input_targets none)))
        (scenario (seed 0) (max_turns 1) (fighter a actor blue (gauge 100))
          (fighter b source red) (fighter c actor red (speed 1))
          (act a basic b))` }];
    const provoked = await advance(await both({ op: 'prepare', documents: provocation }));
    assert.deepEqual(provoked.a.decision.options.map(option => [option.skillId, option.eligibleTargets]), [['basic', ['b']]]);
    const wrongProvocationTarget = decisionId => ({ op: 'submit', decisionId, skillId: 'basic', targets: ['c'] });
    await errorCode(wrongProvocationTarget(provoked.a.decisionId), 'invalid_action', wrongProvocationTarget(provoked.b.decisionId));
    await submit(provoked, 'basic', ['b']);
    await bothData({ op: 'batch', documents: provocation });
    await errorCode({ op: 'batch', documents: edits('(act b mend d)', '') }, 'missing_action');
    await errorCode({ op: 'batch', documents: edits('(act a focus c)', '(act b mend d)') }, 'action_order_mismatch');
    const unknownPlan = edits('(act a focus c)', '(act a unknown c)');
    await errorCode({ op: 'batch', documents: unknownPlan }, 'unknown_skill');
    assert.equal((await wasm({ op: 'validate', documents: unknownPlan })).response.error.location.file, 'scenarios/relay.battle');
    const invalidSkill = frame => ({ op: 'submit', decisionId: frame.decisionId, skillId: 'unknown', targets: ['c'] });
    await errorCode(invalidSkill(firstDecision.a), 'unknown_skill', invalidSkill(firstDecision.b));
    await errorCode({ op: 'batch', documents: edits('(act a focus c)', '(act a focus r)') }, 'invalid_action');
    const wrong = frames => ({ op: 'submit', decisionId: frames.decisionId, skillId: 'focus', targets: ['absent'] });
    const invalid = (await wasm(wrong(firstDecision.a))).response;
    assert.equal(invalid.ok, false);
    assert.deepEqual(invalid.error, (await native(wrong(firstDecision.b))).error);
    const focus = await submit(firstDecision, 'focus', ['c']);
    const second = await advance(focus);
    const blitz = await submit(second, 'blitz', ['z']);
    const third = await advance(blitz);
    const onCooldown = frame => ({ op: 'submit', decisionId: frame.decisionId, skillId: 'blitz', targets: ['z'] });
    await errorCode(onCooldown(third.a), 'unavailable_skill', onCooldown(third.b));
    await errorCode({ op: 'batch', documents: edits('(act c reset)', '(act c blitz z)') }, 'unavailable_skill');
    const reset = await submit(third, 'reset', []);
    const hold = await submit(third, 'hold', []);
    const resetAgain = await submit(third, 'reset', []);
    assert.deepEqual(comparable(reset.a), comparable(resetAgain.a));
    assert.notDeepEqual(reset.a.state, hold.a.state);
    const cooldown = frame => frame.state.units.find(unit => unit.id === 'c').cooldowns.blitz ?? 0;
    assert.equal(cooldown(reset.a), 0);
    assert.equal(cooldown(hold.a), 1);
    await both({ op: 'inspect', id: third.a.decisionId }, { op: 'inspect', id: third.b.decisionId });
    await both({ op: 'release', id: third.a.decisionId }, { op: 'release', id: third.b.decisionId });
    assert.equal((await wasm({ op: 'inspect', id: third.a.decisionId })).response.error.code, 'unknown_handle');
    assert.equal((await native({ op: 'inspect', id: third.b.decisionId })).error.code, 'unknown_handle');

    console.log('Native/WASM decisions, branches and handle checks passed');
    const ping = capture(await wasm({ op: 'ping' }));
    const request = { op: 'batch', documents: relay };
    const warm = [];
    const warmNative = [];
    for (let i = 0; i < 10; i++) {
        warm.push(capture(await wasm(request)));
        const reply = await native(request);
        warmNative.push({ runtimeMs: reply.runtimeMs, ...reply.timings });
    }
    const fourth = await advance(reset);
    const barrage = await submit(fourth, 'barrage', []);
    const fifth = await advance(barrage);
    const mend = await submit(fifth, 'mend', ['d']);
    const final = await advance(mend);
    const batch = data(first.response);
    assert.deepEqual(final.a.state, batch.state);
    assert.deepEqual(final.a.outcome, batch.outcome);
    assert.equal(final.a.kind, batch.kind);
    assert.deepEqual([prepare, firstDecision, focus, second, blitz, third, reset, fourth, barrage, fifth, mend, final]
        .flatMap(row => row.a.events), batch.events);
    const sizes = { files: coldAssets.length, raw: 0, gzip: 0, brotli: 0 };
    for (const pathname of coldAssets) {
        const bytes = await readFile(path.join(publicDir, pathname));
        sizes.raw += bytes.length;
        sizes.gzip += gzipSync(bytes).length;
        sizes.brotli += brotliCompressSync(bytes, { params: { [constants.BROTLI_PARAM_QUALITY]: 5 } }).length;
    }
    await page.evaluate(async () => { testClient.terminate(); await testClient.initialize(); });
    assert.equal((await wasm({ op: 'inspect', id: prepare.a.simulationId })).response.error.code, 'unknown_handle');

    await verifyWorkspace(browser, url, native);
    if (!process.argv.includes('--without-server-workspace')) {
        await verifyServerWorkspace(browser, publicDir, native);
        console.log("Chromium WASM and SQLite server workspace verified");
    }
    console.log('Chromium workspace, restored comparison, and Native replay verified');

    const retry = await browser.newPage();
    const loader = '**/wasm/_framework/dotnet.js';
    await retry.route(loader, route => route.abort());
    await verifyRunComparison(browser, url, native);
    await verifyCombatContributions(browser, url, native);
    console.log('Chromium execution comparison workflow and Native replay verified');

    await retry.goto(url);
    await retry.getByRole('button', { name: '전투 시뮬레이터', exact: true }).click();
    await retry.locator('#initialize').click();
    await retry.waitForFunction(() => document.querySelector('#status').textContent === 'Worker 오류');
    assert.match(await retry.getByTestId('runtime-error').textContent(), /fetch|module/i);
    await retry.unroute(loader);
    await retry.getByRole('button', { name: '고급 DSL 편집' }).click();
    await retry.locator('#batch').click();
    await retry.getByText('안전 한도 도달', { exact: true }).waitFor();
    await retry.close();

    await verifyAnalysisUi(browser, url, native);
    await verifyFallbackUi(browser, url, native);
    await verifyInverseUi(browser, url, native);
    console.log('Chromium goal analysis workflow and Native replay verified');
    await verifyGearUi(browser, url, native);
    await (await import('./verify-joint-ui.mjs')).verifyJointUi(browser, url);
    await verifyStatComparison(browser, url, native);

    console.log(JSON.stringify({
        browser: browser.version(), os: platform() + ' ' + release(), cpu: cpus()[0].model,
        outcomes, sizes, workerCreateMs: init.workerCreateMs, workerInitMs: init.workerInitMs, startupRoundTripMs: init.roundTripMs,
        ping, firstBatch: capture(first), warmBatchMedian: medianMetrics(warm), warmNativeMedian: medianMetrics(warmNative),
        prepare: prepare.metrics, firstAdvance: firstDecision.metrics,
        reset: reset.metrics, hold: hold.metrics, resetAgain: resetAgain.metrics
    }, null, 2));
} finally {
    await browser?.close();
    await server?.close();
    runtime.close();
}
