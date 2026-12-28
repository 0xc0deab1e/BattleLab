import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { pathToFileURL } from 'node:url';
import { nativeRuntime } from './native-runtime.mjs';
import { opponentSpecExample } from './verify-opponent-specs.mjs';

const fixture = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8'));
const genuine = (probability, target = '(role event_source)') => `(passive (trigger personal attack_hit enemy (per_action 1)
    (target owner) (kind counter) (boundary after_turn_settlement) (probability ${probability}%)
    (targets ${target}) (use_skill personal-hit keep)))`;
const units = ({ suppress = false, intrinsic = '', incapacitated = false, attackerDies = false,
    targetEligible = true, defender = 'guard' } = {}) => `
(status stunned (category debuff) (duration owner_turn_end 2) (blocks_action true))
(unit attacker (stats (speed 100) (max_hp 10000))
 (skill hit (slot 1) (input_targets enemies 1) ${suppress ? '(prevents_enemy_responses true)' : ''}
   (effect one (targets chosen (damage 100)))
   (effect two (targets chosen (damage 100)))
   ${incapacitated ? '(effect disable (targets chosen (apply stunned)))' : ''}
   ${attackerDies ? '(effect self-death (targets self (defeat test)))' : ''}))
(unit ${defender} (stats (speed 1) (max_hp 10000)) ${intrinsic}
 (passive (trigger after-counter counter_skill_finished owner unlimited (targets self (ap 3))))
 (skill basic (slot 1) (input_targets ${targetEligible ? 'enemies 1' : 'none'})
   (effect damage (targets chosen (damage 70)))
   (effect wg (targets (contacts action) (wg_damage 2))))
 (skill second (slot 2) (selectable false))
 (skill ultimate (slot 3) (selectable false))
 (skill personal-hit (selectable false) (input_targets enemies 1)
   (effect damage (targets chosen (damage 91)))))
`;
const documents = (rate, { seed = 1, lethal = false, bothEquipped = false, ...options } = {}) => [{ file: 'armor-counter.battle', source:
    units(options) + `(scenario (seed ${seed}) (max_turns 1)
    (fighter a attacker blue (gauge 100) (weakness_gauge 10) ${bothEquipped ? '(counter_rate 1000)' : ''})
    (fighter b guard red ${lethal ? '(hp 50)' : ''} ${rate ? `(counter_rate ${rate})` : ''})
    (fighter reserve guard blue)
    (act a hit b))` }];
const batch = (rate, options) => ({ op: 'batch', documents: documents(rate, options) });
const goal = actorId => ({ name: 'Counter damage', condition: { kind: 'compare', operator: 'lt', value: 10000,
    metric: { kind: 'state', field: 'hp', actorId } } });
const exact = (rate, options) => ({ op: 'analyze_conditions', mode: 'exact', documents: documents(rate, options),
    horizon: { maxDepth: 1 }, goals: [goal('a')] });
const mass = (numerator, denominator = 1) => ({ numerator: String(numerator), denominator: String(denominator) });
const unit = (result, id) => result.state.units.find(row => row.id === id);
const counters = result => result.events.filter(e => e.kind === 'skill_used' && e.data.action.actionKind === 'Counter');

function update(inventory, file, change) {
    const row = inventory.files.find(entry => entry.file === file);
    const data = JSON.parse(row.source);
    change(data);
    row.source = JSON.stringify(data);
}

// GV802 set 7 values only. The account and item templates are synthetic.
function armorInventory(input, tiers) {
    const inventory = structuredClone(input);
    update(inventory, 'equipment.json', data => {
        ['helmet', 'gloves', 'armor', 'shoes'].forEach((slot, i) => {
            data[501 + i] = { ...data[202], slot, armorSetId: '7' };
        });
    });
    update(inventory, 'enhance.json', data => { data.expCurves['shoes|test|5'] = [0, 100, 200]; });
    update(inventory, 'sets.json', data => {
        const option = v => ({ st: 'ST_COUNTER_RATE', ap: 'OAT_ADD', v });
        data[7] = { levels: [
            { level: 1, breakLimitCounts: [0, 1, 2, 3], p2: option(120), p4: option(80) },
            { level: 2, breakLimitCounts: [4], p2: option(150), p4: option(100) },
        ] };
    });
    update(inventory, 'stat-keys.json', data => { data.ST_COUNTER_RATE = { add: { key: 'counter', percent: true } }; });
    update(inventory, 'user_item.json', data => {
        const base = data.ItemList.find(item => item.ItemUID === 301);
        data.ItemList = Array.from(tiers, (tier, i) => ({ ...base, ItemUID: 501 + i, ItemID: 501 + i,
            BreakLimitLevel: Number(tier), SubOptionList: [], SmeltingCount: 0 }));
    });
    return inventory;
}

const read = response => {
    assert(response.ok, JSON.stringify(response.error));
    return response.data;
};
const normalize = data => JSON.parse(JSON.stringify(data, (key, value) => key === 'engine' ? undefined : value));

export function counterArmorRequests() {
    return [batch(1000), batch(250, { seed: 3 }), exact(250), exact(250, { intrinsic: genuine(60) }),
        { ...armorInventory(fixture.inventory, '4400'), op: 'import_outerplane' }];
}

export async function verifyCounterArmor(native, peers = []) {
    const run = async request => {
        const result = read(await native(request));
        for (const peer of peers) assert.deepEqual(normalize(read(await peer(request))), normalize(result));
        return result;
    };

    for (const [rate, probability] of [[0, mass(0)], [120, mass(3, 25)], [150, mass(3, 20)],
        [200, mass(1, 5)], [230, mass(23, 100)], [250, mass(1, 4)]]) {
        const result = await run(exact(rate));
        assert.deepEqual(result.statistics.success, probability, `multi-hit ${rate}‰`);
        assert.deepEqual(result.statistics.successUpperBound, probability);
    }
    for (const options of [{ suppress: true }, { incapacitated: true }, { lethal: true },
        { attackerDies: true }, { targetEligible: false }]) {
        const result = await run(batch(1000, options));
        assert.equal(counters(result).length, 0, JSON.stringify(options));
        assert.equal(unit(result, 'b').actionPoints, 0);
    }
    const sample = await run(batch(1000));
    assert.equal(counters(sample).length, 1);
    assert.equal(counters(sample)[0].data.triggerId, 'armor-set-counter');
    assert.equal(unit(sample, 'a').hp, 9930);
    assert.equal(unit(sample, 'a').weaknessGauge.current, 8);
    assert.equal(unit(sample, 'b').actionPoints, 3);

    const personal = await run(batch(1000, { intrinsic: genuine(100) }));
    assert.deepEqual(counters(personal).map(e => e.data.action.skillId), ['personal-hit']);
    assert.equal(unit(personal, 'a').hp, 9909);
    assert.equal(unit(personal, 'b').actionPoints, 3);
    const fallback = await run(batch(1000, { intrinsic: genuine(100, 'self'), bothEquipped: true }));
    assert.deepEqual(counters(fallback).map(e => e.data.triggerId), ['armor-set-counter']);
    assert.equal(unit(fallback, 'a').hp, 9930);
    // The existing personal trigger retries a failed roll on the second hit.
    // Armor contributes one 25% roll on the remaining 16% of branches.
    assert.deepEqual((await run(exact(0, { intrinsic: genuine(60) }))).statistics.success, mass(21, 25));
    assert.deepEqual((await run(exact(250, { intrinsic: genuine(60) }))).statistics.success, mass(22, 25));
    let success, failure;
    for (let seed = 1; seed <= 16 && (!success || !failure); seed++) {
        const request = batch(250, { seed });
        const result = await run(request);
        if (counters(result).length) success = request;
        else failure = request;
    }
    assert(success && failure, 'Seed success and failure witnesses');
    assert.deepEqual(normalize(await run(success)), normalize(await run(success)));

    for (const [tiers, rate] of [['4', 0], ['00', 120], ['44', 150], ['0000', 200], ['4400', 230], ['4444', 250]]) {
        const result = await run({ ...armorInventory(fixture.inventory, tiers), op: 'import_outerplane' });
        const wearer = result.characters.find(row => row.position === 1);
        assert(wearer.complete, JSON.stringify(wearer.diagnostics));
        assert(!wearer.unsupported.includes('ST_COUNTER_RATE'));
        assert.equal(Number(wearer.stats.counter_rate ?? 0), rate);
    }
    const { seeds, ...gear } = fixture;
    const candidate = await run({ ...gear, mode: 'exact', actors: [gear.actors[0]],
        inventory: armorInventory(fixture.inventory, '00'),
        slots: [{ actorId: 'santa', slot: 'helmet', candidates: ['501', null] }], goals: [goal('a')],
        policy: { kind: 'priorities', actors: [{ actorId: 'a', choices: [{ skillId: 'hit', burstLevel: 0, targets: ['santa'] }] }] },
        documents: [{ file: 'armor-counter-candidate.battle', source: units({ defender: 'santa-sweetheart-luna' }) +
            `(scenario (seed 1) (max_turns 1) (fighter a attacker blue (gauge 100))
                (fighter santa santa-sweetheart-luna red))` }],
    });
    assert.equal(candidate.candidates.length, 2);
    for (const row of candidate.candidates) {
        const equipped = row.assignment[0].itemId === '501';
        assert.equal(Number(row.stats.santa.counter_rate ?? 0), equipped ? 120 : 0);
        assert.deepEqual(row.evidence.success, equipped ? mass(3, 25) : mass(0));
    }

    const opponent = await opponentSpecExample();
    opponent.documents = [{ file: 'armor-counter-opponent.battle', source: units({ defender: 'santa-sweetheart-luna' }) +
        `(scenario (seed 1) (max_turns 1) (fighter a attacker blue (gauge 100))
        ${opponent.teamSpec.actors.map(({ actorId }) => `(fighter ${actorId} santa-sweetheart-luna red)`).join(' ')})` }];
    opponent.policies[0].actors[0].choices = [{ skillId: 'hit', burstLevel: 0, targets: ['r1'] }];
    opponent.teamSpec.actors = opponent.teamSpec.actors.map(({ actorId }) => ({ actorId,
        choices: [{ skillId: 'basic', burstLevel: 0, targets: ['a'] }] }));
    opponent.goals = [goal('a')];
    opponent.teamSpec.inventory = armorInventory(opponent.teamSpec.inventory, '44');
    const outcomes = result => {
        assert(result.evaluation, JSON.stringify(result.candidates));
        return result.evaluation.policies[0].results.map(row => row.success);
    };
    const checkWorlds = async expected => {
        const rows = outcomes(await run(opponent));
        assert(rows.length > 0);
        for (const row of rows) assert.deepEqual(row, { lower: expected, upper: expected });
    };
    await checkWorlds(mass(3, 20));
    update(opponent.teamSpec.inventory, 'user_item.json', ({ ItemList }) => { ItemList[0].CharUID = 0; });
    await checkWorlds(mass(0));
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    const native = nativeRuntime('Release');
    try {
        await verifyCounterArmor(native.request);
        console.log('Counter armor probabilities, reactions, assembly, reassembly and opponent hypotheses passed');
    } finally { native.close(); }
}
