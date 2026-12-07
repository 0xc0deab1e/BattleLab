import assert from 'node:assert/strict';
import test from 'node:test';
import { convertDamageData } from './convert.mjs';

const commit = '0'.repeat(40);
const resVersion = 'synthetic';
const fixture = {
    commit,
    source: {
        resVersion,
        characters: { unit: { id: 'unit', skills: [{ slot: 1, id: 's' }, { slot: 21, id: 'burst' }] } },
        skills: {
            s: { id: 's', levels: [{ level: 1, damageFactor: 0 }, { level: 2 }], hits: [] },
            burst: {
                id: 'burst', levels: [{ level: 1, damageFactor: 1200, buffIds: ['rate', 'unknown'] }],
                hits: [{ id: 'h', damageFactor: 333, maxHitCount: 0, isAdditive: true }],
                variants: [{ key: 'base', trigger: 'Burst', clip: { name: 'c', events: [
                    { id: 'h', factor: 333, count: 2 }, { id: 'h', factor: 333, count: 0 },
                    { id: 'effect', factor: 5, count: 1 },
                ] } }],
            },
        },
    },
    buffs: { resVersion, buffs: {
        rate: [{ level: 1, type: 'BT_DMG_TARGET_STAT', stat: 'ST_HP', value: 30, createType: 'ATTACK_START', conditionType: 'COND' }],
    } },
    config: { resVersion, config: { MISSED_DAMAGE_RATE: 500 } },
    animations: { unit: { clips: { c: [] } } },
    overrides: { characters: { unit: { unitId: 'outerplane/test', slots: { 21: 's3' } } },
        skillFactors: { s: { 2: 400 }, removed: { 1: 500 } } },
};

test('converts source definitions and overlays deterministically without altering either', () => {
    const input = structuredClone(fixture);
    const first = convertDamageData(input);
    assert.deepEqual(input, fixture);
    assert.deepEqual(first, convertDamageData(structuredClone(fixture)));
    assert.equal(first.source.commit, commit);
    assert.deepEqual(first.skills.s.levels, [
        { level: 1, originalFactor: 0, factor: 0 }, { level: 2, originalFactor: null, factor: 400 },
    ]);
    assert.deepEqual(first.characters.unit.slots[1], {
        id: 'burst', slot: 21, burstLevel: 3, battleLabSkillId: 's3', animationClips: ['c'],
    });
    const clip = first.skills.burst.variants[0].clip;
    assert.equal(clip.totalFactor, 1004);
    assert.deepEqual(clip.events.map(event => [event.id, event.repetitions, event.kind]), [
        ['h', 2, 'hit-definition'], ['h', 1, 'hit-definition'], ['effect', 1, 'unresolved-event'],
    ]);
    assert.equal(first.skills.burst.hits[0].isAdditive, true);
    assert.deepEqual(first.buffs.rate[0], {
        ...fixture.buffs.buffs.rate[0], interpretation: 'rate-expression',
    });
    assert.deepEqual(first.diagnostics.map(row => row.kind).sort(), [
        'manual-buff-binding', 'missing-buff', 'unknown-skill-factor', 'unmapped-slot',
        'unmatched-factor-override', 'unresolved-event',
    ]);
    assert.equal(first.coverage.linkedSlots, 1);
    assert.equal(first.coverage.unlinkedSlots, 1);
});

test('rejects mixed source versions', () => {
    assert.throws(() => convertDamageData({ ...fixture, config: { resVersion: 'different' } }), /versions disagree/);
});
