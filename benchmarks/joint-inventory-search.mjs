import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { nativeRuntime } from '../web/scripts/native-runtime.mjs';

const readRequest = async name => JSON.parse(await readFile(new URL('../examples/analysis/' + name, import.meta.url), 'utf8'));
const source = await readRequest('gear-request.json');
const host = nativeRuntime('Release');
const request = async input => {
    const reply = await host.request(input);
    assert(reply.ok, JSON.stringify(reply.error));
    return reply.data;
};

function fixture(characterCount, weaponCount, extraSlot, depth) {
    const input = structuredClone(source);
    const update = (name, change) => {
        const file = input.inventory.files.find(row => row.file === name);
        const payload = JSON.parse(file.source);
        change(payload);
        file.source = JSON.stringify(payload);
    };
    update('user_character.json', ({ CharList }) => {
        for (let i = 1; i < characterCount; i++) {
            CharList.push({ ...CharList[0], CharUID: 110 + i, Exp: 200 + 300 * i });
        }
    });
    update('user_item.json', ({ ItemList }) => {
        for (const item of ItemList) {
            if ([301, 302, 306].includes(item.ItemUID) || (extraSlot && item.ItemUID === 303)) item.CharUID = 0;
        }
        for (let i = 2; i < weaponCount; i++) {
            ItemList.push({ ...ItemList[1], ItemUID: 310 + i, Exp: 100 * i });
        }
    });
    const weapons = Array.from({ length: weaponCount }, (_, i) => i < 2 ? String(301 + i) : String(310 + i));
    for (const slot of input.slots.filter(row => row.slot === 'weapon')) slot.candidates = weapons;
    if (extraSlot) input.slots.push({ actorId: 'santa', slot: 'helmet', candidates: ['303', null] });
    input.horizon.maxDepth = depth;
    input.budget = { maxNodes: 48, maxCombinations: 128 };
    input.documents.at(-1).source = input.documents.at(-1).source.replace('(max_turns 1)', '(max_turns ' + depth + ')');
    const policies = ['santas-spree', 'santa-cannon', 'gifty-holiday'].map(first =>
        ({ kind: 'priorities', actors: [{ actorId: 'santa', choices: [
            { skillId: first, burstLevel: 0, targets: first === 'santas-spree' ? [] : ['foe'] },
            ...(first === 'santas-spree' ? [] : [{ skillId: 'santas-spree', burstLevel: 0, targets: [] }])
        ] }] }));
    return { input, policies, parties: Array.from({ length: characterCount }, (_, i) => i ? String(110 + i) : '101') };
}

const rational = value => value ? Number(value.numerator) / Number(value.denominator) : null;
const assignmentKey = row => JSON.stringify(row.assignment.map(option => [option.slot, option.itemId]));
const max = rows => rows.reduce((best, row) => {
    if (!best) return row;
    if (row.feasible !== best.feasible) return row.feasible ? row : best;
    return row.attack > best.attack ? row : best;
}, null);

function methods(table, parties, gear, policies) {
    const measurements = [];
    const candidates = (ps, gs, qs) => ps.flatMap(p => gs.flatMap(g => qs.map(q => table.get(JSON.stringify([p, g, q])))));
    const initialParty = parties.at(-1), initialGear = gear[0];
    for (const method of ['party-first', 'gear-first', 'alternate', 'joint-25%', 'joint']) {
        const start = performance.now(), evaluated = new Set();
        const compare = (ps, gs, qs, cap) => {
            const rows = candidates(ps, gs, qs).slice(0, cap);
            rows.forEach(row => evaluated.add(row));
            return max(rows);
        };
        let best;
        if (method === 'joint' || method === 'joint-25%') {
            best = compare(parties, gear, policies, method === 'joint' ? table.size : Math.max(1, Math.floor(table.size / 4)));
        } else if (method === 'party-first') {
            const fixed = compare(parties, [initialGear], [0]);
            best = compare([fixed.party], gear, policies);
        } else if (method === 'gear-first') {
            const fixed = compare([initialParty], gear, [0]);
            best = compare(parties, [fixed.gear], policies);
        } else {
            let party = initialParty, assignment = initialGear, policy = 0;
            let current = compare([party], [assignment], [policy]);
            for (;;) {
                const p = max([current, compare(parties, [assignment], [policy])]);
                const g = max([p, compare([p.party], gear, [policy])]);
                best = max([g, compare([g.party], [g.gear], policies)]);
                if (best === current) break;
                current = best;
                ({ party, gear: assignment, policy } = best);
            }
        }
        measurements.push({ method, ...best, evaluated: evaluated.size, untested: table.size - evaluated.size,
            proven: evaluated.size === table.size && best.feasible, selectionMs: +(performance.now() - start).toFixed(3) });
    }
    return measurements;
}

async function study(characterCount, weaponCount, extraSlot, depth) {
    const { input, policies, parties } = fixture(characterCount, weaponCount, extraSlot, depth);
    const table = new Map(), batches = [], gear = new Set();
    const start = performance.now();
    for (const party of parties) {
        for (const [policy, selected] of policies.entries()) {
            const result = await request({ ...input, policy: selected,
                actors: [{ ...input.actors[0], characterId: party }, input.actors[1]] });
            assert.equal(result.untested.length, 0);
            assert.equal(result.candidates.length, result.legalAssignments);
            for (const row of result.candidates) {
                assert(['success', 'failure'].includes(row.verdict), JSON.stringify(row.evidence));
                const signature = assignmentKey(row);
                gear.add(signature);
                const key = JSON.stringify([party, signature, policy]);
                assert(!table.has(key), JSON.stringify(row.assignment));
                table.set(key, { party, policy, gear: signature, feasible: row.verdict === 'success',
                    attack: rational(row.objective), speed: Number(row.stats.santa.speed) });
            }
            batches.push({ party, policy, duplicates: result.duplicateAssignmentsExcluded,
                legal: result.legalAssignments, engineEvaluations: 1 + result.candidates.filter(row => row.changes.length).length,
                engineProven: result.isProvenOptimal, bestAttack: result.bestIndex == null ? null : rational(result.candidates[result.bestIndex].objective) });
        }
    }
    const buildMs = +(performance.now() - start).toFixed(2);
    assert.equal(table.size, parties.length * gear.size * policies.length);
    const strategies = methods(table, parties, [...gear], policies.map((_, i) => i));
    const best = strategies.at(-1);
    if (best.feasible) assert.equal(best.attack, Math.max(...batches.map(row => row.bestAttack ?? -Infinity)));
    const staticBest = [...table.values()].reduce((a, b) => a.attack >= b.attack ? a : b);
    return { characterCount, weaponCount, extraSlot, depth, rows: table.size, buildMs, batches,
        strategies, staticBest, candidateRows: [...table.values()] };
}

try {
    const control = await request(source);
    assert.equal(control.legalAssignments, 6);
    assert(control.isProvenOptimal);
    const partyControl = await request(await readRequest('party-request.json'));
    const cases = [];
    for (const dimensions of [[2, 2, false, 1], [3, 3, false, 1], [4, 4, true, 2]]) cases.push(await study(...dimensions));
    console.log(JSON.stringify({ control: { gearLegal: control.legalAssignments, partyCandidates: partyControl.candidates?.length },
        cases, nodeMaxRssKiB: process.resourceUsage().maxRSS }, null, 2));
} finally {
    host.close();
}
