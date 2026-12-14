import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

const range = count => Array.from({ length: count }, (_, index) => index);
const example = async name => JSON.parse(await readFile(new URL(
    `../../examples/analysis/${name}-request.json`, import.meta.url), 'utf8'));

export async function profilingFixtures(documents) {
    const [inverse, gear, party] = await Promise.all(['inverse', 'gear', 'party'].map(example));
    const fixtures = [];
    function add(id, request) {
        fixtures.push({ id, request });
    }

    const polar = documents('d16-ame-delta-polar-loop');
    const scenario = polar.at(-1);
    const actions = scenario.source.match(/^\s*\(act [^\r\n]+/gm).map(line => line.trim());
    assert.equal(actions.length, 7);
    for (const depth of [1, 3, 7]) {
        const prefix = depth === 7 ? scenario.source : scenario.source
            .slice(0, scenario.source.indexOf(actions[0])).trimEnd()
            .replace('(max_turns 7)', `(max_turns ${depth})`) + '\n' + actions.slice(0, depth).join('\n') + ')';
        add(`battle-${depth}`, { op: 'batch', documents: [...polar.slice(0, -1), { ...scenario, source: prefix }] });
    }
    add('battle-reaction', { op: 'batch', documents: documents('d16-notia-mandala') });

    const coin = inverse.documents[0];
    const roll = '(each self (chance 50% (ap 1) (ap 0)))';
    assert(coin.source.includes(roll));
    for (const rolls of [1, 3, 6]) {
        const source = coin.source.replace(roll, `(sequence ${Array(rolls).fill(roll).join(' ')})`);
        const request = { ...inverse, documents: [{ ...coin, source }],
            variables: [{ ...inverse.variables[0], values: [0] }],
            budget: { ...inverse.budget, maxNodes: 512, maxAttempts: 512, maxSplits: 128 } };
        add(`exact-${rolls}`, request);
        if (rolls === 6) add('exact-capped', { ...request, budget: { ...request.budget, maxSplits: 8 } });
    }
    add('exact-lisha', {
        op: 'diagnose_analysis', mode: 'exact', depth: 2, documents: documents('lisha-attack-up-cycle'),
        goals: [{ name: 'lightning-bolt', event: 'skill_used', actorId: 'l', skillId: 'lightning-bolt', minimum: 2 }]
    });

    const { budget: exactBudget, ...base } = inverse;
    const seed = { ...base, mode: 'seed', budget: { maxNodes: exactBudget.maxNodes },
        variables: [{ ...inverse.variables[0], values: [0] }] };
    for (const count of [1, 8, 32]) {
        add(`seed-${count}`, { ...seed, seeds: range(count).map(String) });
    }
    add('seed-capped', { ...seed, seeds: range(32).map(String), budget: { ...seed.budget, maxSeeds: 8 } });
    for (const count of [2, 8, 32]) {
        add(`inverse-${count}`, { ...inverse, variables: [{ ...inverse.variables[0], values: range(count) }] });
    }
    for (const count of [4, 40, 250]) {
        add(`order-${count}`, { op: 'analyze_turn_order', actionCount: count,
            participants: [296, 208, 190, 160, 173, 182, 70, 60].map((speed, index) => ({
                id: `actor-${index}`, team: index < 4 ? 'blue' : 'red', speed: String(speed), gauge: '0'
            })) });
    }

    add('gear-2-slots', { ...gear, slots: gear.slots.slice(0, 2) });
    add('gear-4-slots', gear);
    add('gear-capped', { ...gear, budget: { ...gear.budget, maxCombinations: 2 } });
    add('party-2', party);
    const partyDoc = party.documents[0];
    for (const size of [4, 8]) {
        // Extra synthetic choices share the skill and stats of reserve, with distinct definition IDs.
        const names = range(size - 2).map(index => `extra-${index}`);
        const extras = names.map(name => `(unit ${name} (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))`);
        const request = { ...party, documents: [{ ...partyDoc, source: [...extras, partyDoc.source].join('\n') }],
            slots: party.slots.map(slot => ({ ...slot, candidates: [...slot.candidates, ...names.map(name => ({
                id: `${slot.actorId}-${name}`, definitionId: name, fighter: `(fighter ${slot.actorId} ${name} blue (gauge 100))`
            }))] })), budget: { ...party.budget, maxCombinations: 64 } };
        add(`party-${size}`, request);
        if (size === 8) add('party-capped', { ...request, budget: { ...request.budget, maxCombinations: 8 } });
    }

    add('battle-counter', { op: 'batch', documents: documents('aisla-granted-counter') });
    const speedSource = partyDoc.source.replaceAll(' (gauge 100)', '');
    for (const count of [2, 8, 32]) {
        const speeds = range(count).map(index => 100 - count / 2 + index);
        add(`speed-inverse-${count}`, { ...seed, documents: [{ ...partyDoc, source: speedSource }],
            goals: party.goals, seeds: ['42'], minSuccess: 1,
            variables: [{ actorId: 'a', field: 'speed', values: speeds }] });
    }
    return fixtures;
}

export function workSummary(data) {
    return { kind: data.kind, events: data.events?.length, turns: data.turns?.length,
        slotProduct: data.slotProduct, legalAssignments: data.legalAssignments,
        evaluatedCount: data.evaluatedCount, completedCount: data.completedCount, untestedCount: data.untestedCount,
        budgetExhausted: data.budgetExhausted, isProvenOptimal: data.isProvenOptimal };
}
