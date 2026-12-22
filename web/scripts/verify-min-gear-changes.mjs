import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

export async function verifyMinGearChanges(native, compare) {
    const fixture = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8'));
    // Synthetic variant of D24. Santa starts without a weapon and both weapons cross the 210 speed target.
    const request = {
        ...fixture,
        documents: fixture.documents.map(doc => ({ ...doc, source: doc.source.replace('(speed 224)', '(speed 210)') })),
        inventory: { ...fixture.inventory, files: fixture.inventory.files.map(doc => ({
            ...doc, source: doc.file === 'user_item.json'
                ? doc.source.replace('"ItemUID":301,"ItemID":201,"CharUID":101', '"ItemUID":301,"ItemID":201,"CharUID":0')
                : doc.source
        })) },
        slots: fixture.slots.slice(0, 2),
        goals: fixture.goals.slice(0, 1)
    };
    const snapshot = { ...request.inventory, op: 'import_outerplane', includeInventory: true };
    const data = reply => {
        assert(reply.ok, JSON.stringify(reply.error));
        const { engine, ...value } = reply.data;
        return value;
    };
    const before = data(await native(snapshot));
    const ranked = data(await native(request));
    const min = { ...request, objective: { kind: 'min_changes' } };
    const result = data(await native(min));
    if (compare) assert.deepEqual(data(await compare(min)), result);
    assert.equal(result.baseline.verdict, 'failure');
    const winner = result.candidates[result.bestIndex];
    assert.deepEqual(winner.changes, [{ characterId: '101', slot: 'weapon', before: null, after: '301' }]);
    assert.equal(winner.objective.numerator, '1');
    assert.equal(winner.stats.santa.attack, '141');
    assert(result.isProvenOptimal);
    const attackWinner = ranked.candidates[ranked.bestIndex];
    assert.equal(attackWinner.stats.santa.attack, '173');
    assert.equal(attackWinner.changes.length, 2);
    assert(attackWinner.changes.some(change => change.characterId === '102'));
    const capped = data(await native({ ...min, budget: { ...min.budget, maxCombinations: 1 } }));
    assert.equal(capped.bestIndex, null);
    assert(capped.untested.length > 0 && !capped.isProvenOptimal);
    const zero = data(await native({ ...fixture, objective: min.objective, budget: { ...fixture.budget, maxCombinations: 1 } }));
    assert.equal(zero.candidates[zero.bestIndex].objective.numerator, '0');
    assert(zero.isProvenOptimal && zero.untested.length > 0);
    assert.deepEqual(data(await native(snapshot)), before);
    console.log('Minimum gear changes: 1 slot at attack 141, maximum attack 173 at 2 slots, baseline 0 and budget cutoff verified');
}
