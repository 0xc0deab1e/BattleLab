import assert from 'node:assert/strict';
import test from 'node:test';
import { exclusiveFamilies, exclusiveRank, restoreEquipment, setExclusive, setOtherEquipment, setSharedEquipment } from '../src/scenario-builder/experimentEquipment.ts';

const source = () => ({
    equipment:['luna-ee-plus10', 'talisman-mages-charm'],
    equipmentRanks:{ 'talisman-mages-charm':{stars:6,enhancement:0} },
    sharedEquipment:['talisman-mages-charm'],
    stats:{ attack:'4000' }, imported:{ evidence:'ImportedAssembledCard' }
});

test('reattaching a normal weapon restores its tier without affecting the accessory', () => {
    const weapon = 'outerplane-weapon-772';
    const accessory = 'outerplane-accessory-207';
    const original = { equipment: [weapon, accessory], equipmentRanks: {
        [weapon]: { stars: 6, enhancement: 10, breakthrough: 4 },
        [accessory]: { stars: 5, enhancement: 5, breakthrough: 1 }
    } };
    const removed = { ...original, ...setOtherEquipment(original, weapon, false) };
    assert.deepEqual(removed.equipment, [accessory]);
    assert.equal(removed.equipmentRanks[weapon], undefined);
    const restored = { ...removed, ...setOtherEquipment(removed, weapon, true) };
    assert.deepEqual(restored.equipmentRanks, original.equipmentRanks);
});

test('an old exclusive alias is shown as +10 and one ranked slot replaces it', () => {
    const p = source(), families = exclusiveFamilies('luna', true, p.equipment);
    assert.deepEqual(exclusiveRank(p, families[0]), { enhancement:10 });
    const low = {...p, ...setExclusive(p, families, families[0], { enhancement:9 })};
    assert.deepEqual(low.equipment, ['talisman-mages-charm','luna-ee']);
    assert.deepEqual(low.equipmentRanks['luna-ee'], { enhancement:9 });
    const high = {...low, ...setExclusive(low, families, families[0], { enhancement:10 })};
    assert.equal(high.equipment.filter(id => id === 'luna-ee-plus10').length, 1);
    assert.deepEqual(high.equipmentBaseline.equipment, p.equipment);
    const off = {...high, ...setExclusive(high, families)};
    assert.deepEqual(off.equipment, ['talisman-mages-charm']);
    assert.deepEqual({...off, ...restoreEquipment(off), equipmentBaseline:undefined}, {...p, equipmentBaseline:undefined});
    assert.deepEqual(p.equipment, ['luna-ee-plus10', 'talisman-mages-charm']);
});
test('the same exclusive slot cannot retain the two Core Fusion Lisha variants', () => {
    const p = {...source(), equipment:['lisha-ee','lisha-ee-plus10']};
    const families = exclusiveFamilies('core-fusion-lisha', true, [...p.equipment, 'core-fusion-lisha-ee']);
    const next = setExclusive(p, families, families[0], { enhancement:0 });
    assert.deepEqual(next.equipment, ['core-fusion-lisha-ee']);
    assert.deepEqual(next.equipmentBaseline.equipment, p.equipment);
    assert.deepEqual(exclusiveFamilies('custom', false,['custom-ee','custom-ee-plus10']), []);
});
test('talisman star and rank changes preserve unrelated equipment and the original assembly', () => {
    const p = source();
    const next = {...p, ...setSharedEquipment(p, ['talisman-mages-charm','talisman-rogues-charm'], 'talisman-rogues-charm', { stars:6, enhancement:10 })};
    assert.deepEqual(next.equipment, ['luna-ee-plus10','talisman-rogues-charm']);
    assert.deepEqual(next.sharedEquipment, ['talisman-rogues-charm']);
    assert.equal(next.equipmentRanks['talisman-mages-charm'], undefined);
    assert.equal(next.stats, p.stats);
    assert.equal(next.imported, p.imported);
    const manual = {...next, ...setOtherEquipment(next, 'manual-gate', true)};
    assert.deepEqual({...manual, ...restoreEquipment(manual), equipmentBaseline:undefined}, {...p, equipmentBaseline:undefined});
});

test('Ember historical +10 alias cannot remain active at +9, and shared equipment remains declared', () => {
    const base = 'summer-knights-dream-ember-ee';
    const older = 'summer-ember-ee-plus10';
    const p = {...source(), equipment:[older]};
    const families = exclusiveFamilies('summer-knights-dream-ember', true, [base, base + '-plus10', older], new Set([base]));
    assert.equal(exclusiveRank(p,families[0]).enhancement,10);
    const next = setExclusive(p, families, families[0], { enhancement:9 });
    assert.deepEqual(next.equipment,[base]);
    assert(next.sharedEquipment.includes(base));
    assert.deepEqual(restoreEquipment({...p,...next}).equipment,[older]);
});
