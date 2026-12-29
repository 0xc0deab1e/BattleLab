import assert from 'node:assert/strict';
import { test } from 'node:test';
import { boundedGrowthCandidates } from '../src/scenario-builder/gearGrowthCandidates.ts';
// Run the comparison-model regressions with the existing web-tools CI entry point.
import './pve-coverage.test.mjs';

const item = (itemId, slot) => ({
    itemId, slot, enhancement: 9,
    growthLimits: { enhancements: [10], breakthroughs: [4], remainingReforges: 0, reforgeRows: [], unresolved: {} }
});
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
        itemId: String(i + 1), slot: 'slot' + i, enhancement: 0,
        growthLimits: {
            enhancements: Array.from({ length: 10 }, (_, j) => j + 1),
            breakthroughs: [1, 2, 3, 4],
            remainingReforges: 6,
            reforgeRows: Array.from({ length: 4 }, (_, j) => ({ row: j + 1, increments: 5 })),
            activation: { enhancement: 10, reforges: 6 },
            unresolved: {}
        }
    }));
    const modes = { ...flags, reforge: true, activate: true };
    const result = boundedGrowthCandidates(items, modes, 12);
    // Four rows with cap 5: C(10,4) - 4 ways to spend at most 6, and
    // C(9,3) - 4 ways to spend exactly 6 for activation. Both can pair with ranks.
    const perSlot = 206n * 11n * 5n + 80n * 5n;
    assert.equal(result.total, perSlot ** 6n - 1n);
    assert.equal(result.candidates.length, 12);
    assert.equal(new Set(result.candidates.map(row => JSON.stringify(row))).size, 12);
    for (const edits of result.candidates) for (const { growth } of edits) {
        const increments = (growth.reforge ?? []).reduce((total, row) => total + row.increments, 0);
        assert(increments <= 6);
        if (growth.activate) {
            assert.equal(increments, 6);
            assert.equal(growth.enhancement, 10);
        }
    }
    assert(result.candidates.some(edits => edits.some(({ growth }) => growth.activate)));
    assert(result.candidates.some(edits => edits.some(({ growth }) => !growth.activate)));
    assert.deepEqual(result, boundedGrowthCandidates(items, modes, 12));
    assert.throws(() => boundedGrowthCandidates(items, modes, 33));
});

test('distinguishes missing Runtime limits from a known exhausted reforge budget', () => {
    const { growthLimits, ...withoutLimits } = item('1', 'weapon');
    const modes = { ...flags, enhancement: false, breakthrough: false, reforge: true };
    assert.deepEqual(boundedGrowthCandidates([withoutLimits], modes, 1), {
        total: 0n, candidates: [], unresolved: ['gear-growth-limits-unavailable']
    });
    assert.deepEqual(boundedGrowthCandidates([{ ...withoutLimits, growthLimits }], modes, 1), {
        total: 0n, candidates: [], unresolved: []
    });
});

test('target probes retain captured row numbers, unknown alternatives and mixed fallback', () => {
    const items = [item('1', 'weapon'), item('2', 'boots')];
    for (const gear of items) Object.assign(gear.growthLimits, {
        remainingReforges: 1, reforgeRows: [{ row: 1, increments: 1 }, { row: 4, increments: 1 }],
        activation: { enhancement: 10, reforges: 1 }
    });
    items[1].growthLimits.reforgeRows[1].increasingAxis = 'speed';
    const modes = { ...flags, activate: true, reforge: true };
    const target = { axis: 'speed', min: 3, max: 3 };
    const baseline = boundedGrowthCandidates(items, modes, 2);
    const focused = boundedGrowthCandidates(items, modes, 2, target);
    assert.equal(focused.total, baseline.total);
    assert.deepEqual(focused.candidates[0][0].growth.reforge, [{ row: 4, increments: 1 }]);
    assert.deepEqual(focused.candidates[0].map(edit => edit.itemId), ['2']);
    assert.deepEqual(focused.candidates[1], baseline.candidates[0]);
    for (const other of [{ ...target, axis: 'attack' }, { ...target, min: 0, max: 0 }])
        assert.deepEqual(boundedGrowthCandidates(items, modes, 2, other), baseline);
    const only = { ...flags, enhancement: false, breakthrough: false, reforge: true };
    assert.deepEqual(boundedGrowthCandidates(items, only, 32, target), boundedGrowthCandidates(items, only, 32));
});
