import assert from 'node:assert/strict';
import { test } from 'node:test';
import { boundedGrowthCandidates } from '../src/scenario-builder/gearGrowthCandidates.ts';

const item = (itemId, slot) => ({ itemId, slot, enhancement: 9, breakthrough: 3, subOptions: [] });
const flags = { enhancement: true, breakthrough: true, reforge: false, activate: false };

test('fully enumerates a small box, including compound and two-slot growth', () => {
    const result = boundedGrowthCandidates([item('1', 'weapon'), item('2', 'boots')], flags, 32);
    assert.equal(result.total, 15n);
    assert.equal(result.candidates.length, 15);
    assert.equal(new Set(result.candidates.map(row => JSON.stringify(row))).size, 15);
    assert.deepEqual(result.candidates.at(-1), [
        { itemId: '1', growth: { enhancement: 10, breakthrough: 4 } },
        { itemId: '2', growth: { enhancement: 10, breakthrough: 4 } }
    ]);
});
test('bounded, deterministic coverage keeps hypothetical ranks and options as separate candidates', () => {
    const items = Array.from({ length: 6 }, (_, i) => ({
        ...item(String(i + 1), 'slot' + i), enhancement: 0, breakthrough: 0,
        subOptions: Array.from({ length: 4 }, (_, j) => ({ id: j + 1, level: 0, baseLevel: 0 }))
    }));
    const modes = { ...flags, reforge: true, activate: true };
    const result = boundedGrowthCandidates(items, modes, 12);
    assert.equal(result.total, 142560n ** 6n - 1n);
    assert.equal(result.candidates.length, 12);
    assert.equal(new Set(result.candidates.map(row => JSON.stringify(row))).size, 12);
    assert.deepEqual(result, boundedGrowthCandidates(items, modes, 12));
    assert.throws(() => boundedGrowthCandidates(items, modes, 33));
});
