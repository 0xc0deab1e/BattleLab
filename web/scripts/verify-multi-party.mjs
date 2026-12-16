import assert from 'node:assert/strict';
import { pathToFileURL } from 'node:url';
import { jointExample } from './verify-joint.mjs';
import { nativeRuntime } from './native-runtime.mjs';

const score = value => Number(value.numerator) / Number(value.denominator);
const compare = (value = 0) => [{ name: 'initial attack', condition: { kind: 'compare',
    metric: { kind: 'state', field: 'stat', stat: 'attack', actorId: 'santa' }, operator: 'gte', value } }];

export async function multiPartyExample() {
    const first = await jointExample();
    const scenario = first.documents.find(row => row.file === 'candidate.battle');
    scenario.source = scenario.source.replace(/^\s*\(fighter delta .*$/m, '');
    first.party.baselineInstances = { santa: '101' };
    first.slots = [{ actorId: 'santa', slot: 'weapon', candidates: ['301', '302'] }];
    first.goals = compare();
    first.objective = { kind: 'attack', actorId: 'santa' };
    const second = structuredClone(first);
    second.mode = 'exact';
    delete second.seeds;
    delete second.budget.maxNodes;
    const defense = second.documents.find(row => row.file === 'candidate.battle');
    defense.source = defense.source.replace('(max_hp 20000)', '(max_hp 14000)');
    return { op: 'optimize_multi_party', characterReuse: 'forbid', equipmentReuse: 'forbid', goal: 'sum',
        battles: [{ id: 'north', request: first }, { id: 'south', request: second }] };
}

export async function verifyMultiParty(evaluate) {
    const run = async request => {
        const response = await evaluate(request);
        assert(response.ok, JSON.stringify(response.error));
        return response.data;
    };
    const input = await multiPartyExample();
    const joint = await run(input);
    assert.equal(joint.candidateAssignments, 16);
    assert.equal(joint.independentBest.status, 'character_reuse');
    assert(joint.assignments.some(row => row.status === 'equipment_reuse'));
    const possible = [];
    for (const a of joint.battles[0].candidates) for (const b of joint.battles[1].candidates) {
        const sameCharacter = a.party.find(unit => unit.actorId === 'santa').instanceId ===
            b.party.find(unit => unit.actorId === 'santa').instanceId;
        const sameItem = a.equippedItemIds.some(id => b.equippedItemIds.includes(id));
        if (!sameCharacter && !sameItem && a.result?.objective && b.result?.objective)
            possible.push(score(a.result.objective) + score(b.result.objective));
    }
    const best = joint.assignments.find(row => row.index === joint.bestIndex);
    assert.equal(score(best.score), Math.max(...possible));
    const reuse = await run({ ...input, equipmentReuse: 'allow' });
    assert(reuse.visitedAssignments > joint.visitedAssignments);
    const capped = await run({ ...input, maxAssignments: 1 });
    assert.equal(capped.visitedAssignments, 1);
    assert.equal(capped.isProvenOptimal, false);
    assert(capped.assignments.some(row => row.status === 'unexplored_assignment'));
    const impossible = structuredClone(input);
    impossible.goal = 'all_success';
    impossible.battles[1].request.goals = compare(999999);
    const failed = await run(impossible);
    assert.equal(failed.bestIndex, null);
    assert(failed.assignments.some(row => row.status === 'goal_failed'));
    const fixed = structuredClone(input);
    fixed.characterReuse = 'allow';
    fixed.battles.forEach(({ request }) => {
        request.party.slots[0].candidates = request.party.slots[0].candidates.filter(row => row.id === '101');
        request.slots = [];
    });
    const fixedResult = await run(fixed);
    assert.equal(fixedResult.assignments[0].status, 'equipment_reuse');
    assert(fixedResult.battles[0].candidates[0].equippedItemIds.includes('303'));
    const below = structuredClone(input);
    below.battles[0].request.budget.maxCombinations = 1;
    assert((await run(below)).assignments.some(row => row.status === 'unexplored_battle'));
    return { possible: possible.length, best: score(best.score), plans: joint.candidateAssignments };
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    const native = nativeRuntime('Release');
    try { console.log(await verifyMultiParty(native.request)); }
    finally { native.close(); }
}
