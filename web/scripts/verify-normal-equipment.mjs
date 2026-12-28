import { verifyReceivedHealing } from './verify-received-healing.mjs';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { chromium } from 'playwright';
import { browserHost } from './execution-hosts.mjs';
import { startServer } from './http-runtime.mjs';
import { nativeRuntime } from './native-runtime.mjs';
import { opponentSpecExample } from './verify-opponent-specs.mjs';
import { verifyNormalEquipmentActions } from './verify-normal-equipment-actions.mjs';
import { verifyNormalEquipmentRecovery } from './verify-normal-equipment-recovery.mjs';
import { verifyNormalEquipmentStatusEffects } from './verify-normal-equipment-status.mjs';
import { verifyNormalGearStacks } from './verify-normal-gear-stacks.mjs';
import { verifyNormalEquipmentShields } from './verify-normal-equipment-shields.mjs';
import { verifyLostHpGear } from './verify-normal-gear-lost-hp.mjs';

// Synthetic stat tables and account IDs. The equipment definition IDs, tiers
// and expected combat deltas come from GV 1.11.802 and the public item specs.
const fixture = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8'));
const fixedAttack = '(integer_damage 1000 normal (attack_rate 1000 1000))';
const referenceSkills = `
(unit santa-sweetheart-luna (stats (speed 100) (max_hp 10000) (attack 1000))
  (skill santa-cannon (slot 1) (input_targets enemies 1)
    (effect hit (targets chosen ${fixedAttack})) (burst 1 1 0))
  (skill santas-spree (slot 2) (input_targets enemies 1) (damage_policy area allow_revival)
    (effect hit (targets enemies ${fixedAttack})))
  (skill gifty-holiday (slot 3) (input_targets enemies 1)
    (effect hit (targets chosen ${fixedAttack})))
  (skill double-hit (input_targets enemies 1)
    (effect one (targets chosen ${fixedAttack}))
    (effect two (targets chosen ${fixedAttack}))))
(unit target (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
`;
const gearId = (id, slot = 'weapon') => `outerplane-${slot}-${id}`;
const equipment = (id, tier, slot) => `(${gearId(id, slot)} (breakthrough ${tier}))`;
const damage = result => result.events.filter(e => e.kind === 'damage_resolved').map(e => e.data.hpLost);
const gauge = (result, id) => {
    const value = result.state.units.find(unit => unit.id === id).gauge;
    return Number(value.numerator) / Number(value.denominator);
};
const attack = (skillId, targets = ['foe']) => ({ skillId, burstLevel: 0, targets });
const goal = (id, field, operator, value) => ({
    name: `${id} ${field} ${operator} ${value}`,
    condition: { kind: 'compare', metric: { kind: 'state', actorId: id, field }, operator, value }
});

function update(inventory, file, change) {
    const entry = inventory.files.find(row => row.file === file);
    const source = JSON.parse(entry.source);
    change(source);
    entry.source = JSON.stringify(source);
}

function loadout(inventory, equipped = 772, tier = 0) {
    const extraAxes = [[19, 'ST_HP', 'hp'], [20, 'ST_DEF', 'def'], [21, 'ST_RES', 'resRate']];
    update(inventory, 'equipment.json', data => {
        for (const id of [772, 769, 755]) data[id] = { ...data[201], grade: 'unique', star: 6 };
    });
    update(inventory, 'enhance.json', data => {
        data.expCurves['weapon|unique|6'] = Array.from({ length: 11 }, (_, level) => level * 100);
        data.reforge = { countByStar: { 6: 6 }, ascendedBonus: 3, maxTicksPerSub: 6 };
    });
    update(inventory, 'equipment-passives.json', data => {
        // An opaque marker suffices to exercise the implemented/deferred boundary.
        for (const id of [772, 769, 755, 207]) data[id] = { textByTier: ['opaque to the runtime'] };
    });
    update(inventory, 'options.json', data => {
        for (const [id, st] of extraAxes) data[id] = { st, ap: 'add', v: 1 };
    });
    update(inventory, 'stat-keys.json', data => {
        for (const [, stat, key] of extraAxes) data[stat] = { add: { key, percent: key === 'resRate' } };
    });
    update(inventory, 'user_item.json', data => {
        const base = data.ItemList.find(item => item.ItemUID === 301);
        const weapon = { ...base, ItemID: equipped, BreakLimitLevel: tier, SmeltingCount: 3,
            SubOptionList: base.SubOptionList.filter(x => x.OptionID === 12).concat(
                extraAxes.map(([OptionID]) => ({ OptionID, Level: 0, BaseLevel: 0 }))) };
        data.ItemList = data.ItemList.filter(item => ![301, 302, 306].includes(item.ItemUID)).concat([
            weapon, { ...weapon, ItemID: 755, ItemUID: 307, CharUID: 0, BreakLimitLevel: 2 },
            { ...base, ItemID: 207, ItemUID: 308, OptionList: [], SubOptionList: [] }
        ]);
    });
    return inventory;
}

const battleRequest = (actor, act = '(act a santa-cannon foe)', extra = '') => ({
    op: 'batch', documents: [{ file: 'normal-equipment.battle', source: `
        ${referenceSkills}
        (scenario (seed 7) (max_turns 1) ${actor} (fighter foe target red) ${extra} ${act})
    ` }]
});
const fighter = (gear = '', hp = 10000) =>
    `(fighter a santa-sweetheart-luna blue (gauge 100) (growth 6) (ap 20) (hp ${hp}) ${gear ? `(equipment ${gear})` : ''})`;

const comparable = ({ engine, ...data }) => {
    if (data.evaluation?.engine) {
        const { engine: _, ...evaluation } = data.evaluation;
        return { ...data, evaluation };
    }
    return data;
};
const unwrap = response => {
    assert(response.ok, JSON.stringify(response.error));
    return response.data;
};

async function verifyHealingLoadout(run) {
    function equip(inventory, tiers) {
        loadout(inventory, 776, 4);
        update(inventory, 'equipment.json', data => {
            data[776] = { ...data[772] };
            ['helmet', 'gloves', 'armor', 'shoes'].forEach((slot, i) => {
                data[501+i] = { ...data[202], slot, armorSetId: '10' };
            });
        });
        update(inventory, 'enhance.json', data => { data.expCurves['shoes|test|5'] = [0,100,200]; });
        update(inventory, 'equipment-passives.json', data => { data[776] = { textByTier: ['opaque'] }; });
        update(inventory, 'sets.json', data => {
            const option = v => ({ st:'ST_VAMPIRIC', ap:'OAT_ADD', v });
            data[10] = { levels:[
                { level:1, breakLimitCounts:[0,1,2,3], p2:option(100), p4:option(50) },
                { level:2, breakLimitCounts:[4], p2:option(120), p4:option(70) }
            ] };
        });
        update(inventory, 'user_item.json', data => {
            const base = data.ItemList.find(x => x.ItemUID === 301);
            data.ItemList = [base, ...Array.from(tiers, (tier, i) => ({
                ...base, ItemUID:303+i, ItemID:501+i, BreakLimitLevel:Number(tier), SubOptionList:[], SmeltingCount:0
            }))];
        });
        return inventory;
    }
    for (const [tiers, rate] of [['4',0],['00',100],['44',120],['0000',150],['4400',170],['4444',190]]) {
        const inventory = equip(structuredClone(fixture.inventory), tiers);
        const row = (await run({...inventory, op:'import_outerplane'})).characters[0];
        assert(row.complete, JSON.stringify(row.diagnostics));
        assert.equal(Number(row.stats.lifesteal ?? 0), rate);
        assert.equal(row.equipmentRanks[gearId(776)].breakthrough, 4);
        assert(!row.unsupported.includes('equipment-passive/776'));
    }

    const gear = await run({...fixture, inventory:equip(structuredClone(fixture.inventory), '00'),
        actors:[fixture.actors[0]], slots:[
            {actorId:'santa',slot:'weapon',candidates:['301',null]},
            {actorId:'santa',slot:'helmet',candidates:['303',null]}
        ], goals:[goal('santa','hp','eq',121),goal('santa','hp','eq',101),goal('santa','hp','eq',1)],
        documents:[{file:'gear.battle',source:referenceSkills+`
            (scenario (seed 7) (max_turns 1) (fighter santa santa-sweetheart-luna blue (hp 1) (gauge 100))
                (fighter foe target red))` }],
        policy:{kind:'priorities',actors:[{actorId:'santa',choices:[attack('santa-cannon')]}]}
    });
    assert.equal(gear.candidates.length,4);
    for (const candidate of gear.candidates) {
        const has = item => candidate.assignment.some(x => x.itemId === item);
        const index = !has('303') ? 2 : has('301') ? 0 : 1;
        assert.deepEqual(candidate.goalObservations.map(x=>x.observed[0]), [0,1,2].map(i=>i===index?'Yes':'No'));
    }

    const opponent = await opponentSpecExample();
    equip(opponent.teamSpec.inventory, '00');
    opponent.documents = [{file:'opponent.battle',source:referenceSkills+`
        (scenario (seed 7) (max_turns 1) (fighter a target blue)
          ${opponent.teamSpec.actors.map(({actorId},i) =>
            `(fighter ${actorId} santa-sweetheart-luna red (hp 1) (gauge ${i===0?100:0}))`).join(' ')})` }];
    opponent.teamSpec.actors = opponent.teamSpec.actors.map(({actorId}) =>
        ({actorId,choices:[attack('santa-cannon',['a'])]}));
    opponent.goals = [goal('r1','hp','eq',121)];
    const policies = (await run(opponent)).evaluation.policies;
    assert(policies[0].results.length && policies[0].results.every(x=>x.goalObservations[0].observed[0]==='Yes'));
}

export async function verifyNormalEquipment(native, peers = [], healingOnly = false) {
    const run = async request => {
        const expected = unwrap(await native(request));
        for (const peer of peers) assert.deepEqual(comparable(unwrap(await peer(request))), comparable(expected));
        return expected;
    };
    await verifyHealingLoadout(run);
    await verifyReceivedHealing(run);
    if (healingOnly) return {};
    const execute = (gear, act, hp, extra) => run(battleRequest(fighter(gear, hp), act, extra));
    assert.deepEqual(damage(await execute('')), [1000]);
    assert.deepEqual(damage(await execute(gearId(772))), [1000]);
    for (const [tier, bonus] of [200, 250, 300, 350, 400].entries()) {
        const basic = await execute(equipment(tier === 4 ? 93483 : 772, tier), '(act a santa-cannon (burst 1) foe)');
        assert.deepEqual(damage(basic), [1000 + bonus]);
        const assurance = await execute(equipment(tier === 4 ? 93383 : 769, tier), '(act a santas-spree foe)', 7000);
        assert.deepEqual(damage(assurance), [1000 + bonus]);
        const momentum = await execute(equipment(tier === 4 ? 92013 : 755, tier));
        assert.equal(gauge(momentum, 'a'), [5, 6, 7.5, 8.5, 10][tier]);
    }
    assert.deepEqual(damage(await execute(equipment(769, 4), '(act a santas-spree foe)', 6999)), [1000]);
    assert.deepEqual(damage(await execute(equipment(772, 0), '(act a gifty-holiday foe)')), [1000]);
    const area = await execute(equipment(755, 4), '(act a santas-spree foe)', 10000, '(fighter second target red)');
    assert.deepEqual(damage(area), [1000, 1000]);
    assert.equal(gauge(area, 'a'), 0);
    assert.equal(gauge(await execute(equipment(755, 4), '(act a santa-cannon (burst 1) foe)'), 'a'), 10);
    const double = await execute(equipment(755, 2), '(act a double-hit foe)');
    assert.deepEqual(damage(double), [1000, 1000]);
    assert.equal(gauge(double, 'a'), 7.5);
    const duplicate = await native(battleRequest(fighter(`${equipment(769, 0)} ${equipment(755, 0)}`)));
    assert(!duplicate.ok && /at most one normal weapon/.test(JSON.stringify(duplicate.error)));

    const inventory = loadout(structuredClone(fixture.inventory));
    const importRequest = { ...inventory, op: 'import_outerplane', includeInventory: true };
    const account = await run(importRequest);
    const row = account.characters[0];
    assert(row.complete, JSON.stringify(row.diagnostics));
    assert.deepEqual(row.equipmentRanks[gearId(772)], { stars: 6, enhancement: 0, breakthrough: 0 });
    assert.deepEqual(row.equipmentRanks[gearId(207, 'accessory')], { stars: 5, enhancement: 0, breakthrough: 0 });
    assert(row.unsupported.includes('equipment-passive/207'));
    assert(!row.unsupported.includes('equipment-passive/772'));
    assert(account.inventory.items.some(item => item.itemId === '301' && item.definitionId === 772));
    const missingWeapon = structuredClone(importRequest);
    update(missingWeapon, 'user_item.json', ({ ItemList }) => { ItemList.find(x => x.ItemUID === 301).CharUID = 0; });
    const unarmed = (await run(missingWeapon)).characters[0];
    assert(!unarmed.equipment.includes(gearId(772)));
    assert(unarmed.equipment.includes(gearId(207, 'accessory')));
    const projected = await run({ ...importRequest, includeInventory: false, specPreview: {
        position: 1, swapItemId: '301', equipmentGrowth: { breakthrough: 4 },
        growthCandidates: [[{ itemId: '301', growth: { breakthrough: 2 } }]]
    } });
    const grown = projected.specPreview.rows.find(item => item.kind === 'equipment_growth');
    assert(grown.growth.battleReady, JSON.stringify(grown.diagnostics));
    assert.equal(grown.equipmentRanks[gearId(772)].breakthrough, 4);
    assert.equal(projected.specPreview.growthCandidates[0].equipmentRanks[gearId(772)].breakthrough, 2);
    const generated = (id, stats, ranks) =>
        `(fighter ${id} santa-sweetheart-luna blue (stat_source assembled) (gauge 100) ` +
        Object.entries(stats).map(([key, value]) => `(${key} ${value})`).join(' ') +
        ' (equipment ' + Object.entries(ranks).map(([key, rank]) => `(${key} (breakthrough ${rank.breakthrough}))`).join(' ') + '))';
    assert.deepEqual(damage(await run(battleRequest(generated('a', row.stats, row.equipmentRanks)))), [1200]);
    assert.deepEqual(damage(await run(battleRequest(generated('a', grown.stats, grown.equipmentRanks)))), [1400]);

    const gear = await run({ ...fixture, inventory, goals: [goal('foe', 'hp', 'lte', 8800), goal('santa', 'gauge', 'gte', 7.5)],
        documents: [{ file: 'gear.battle', source: referenceSkills + `
            (scenario (seed 7) (max_turns 1) (fighter santa santa-sweetheart-luna blue (gauge 100))
                (fighter foe target red))` }],
        actors: [fixture.actors[0]], slots: [
            { actorId: 'santa', slot: 'weapon', candidates: ['301', '307', null] },
            { actorId: 'santa', slot: 'accessory', candidates: ['308', null] }
        ], policy: { kind: 'priorities', actors: [{ actorId: 'santa', choices: [attack('santa-cannon')] }] }
    });
    assert.deepEqual(gear.baseline.goalObservations.map(x => x.observed), [['Yes'], ['No']]);
    for (const weapon of ['301', '307', null]) for (const accessory of ['308', null]) {
        const has = (candidate, slot, id) => candidate.assignment.some(x => x.slot === slot && x.itemId === id);
        const candidate = gear.candidates.find(item => has(item, 'weapon', weapon) && has(item, 'accessory', accessory));
        assert(candidate, JSON.stringify(gear.candidates));
        assert.deepEqual(candidate.goalObservations.map(x => x.observed), [
            [weapon === '301' ? 'Yes' : 'No'], [weapon === '307' ? 'Yes' : 'No']
        ]);
        assert.equal(candidate.deferred.santa.includes('equipment-passive/207'), accessory !== null);
    }
    // The new entry effect must be available after real Import and gear
    // reconfiguration, not only when manually written in the scenario.
    const entryInventory = structuredClone(inventory);
    update(entryInventory, 'equipment.json', data => { data[1783] = { ...data[207] }; });
    update(entryInventory, 'equipment-passives.json', data => { data[1783] = { ...data[207] }; });
    update(entryInventory, 'user_item.json', ({ ItemList }) => {
        ItemList.find(item => item.ItemUID === 308).ItemID = 1783;
    });
    const entryAccount = await run({ ...entryInventory, op: 'import_outerplane', includeInventory: true });
    const entryRow = entryAccount.characters[0];
    assert(entryRow.equipment.includes(gearId(1783, 'accessory')));
    assert(!entryRow.unsupported.includes('equipment-passive/1783'));
    const entryStatus = 'outerplane-critical-damage-down';
    let witness;
    for (let seed = 0; seed < 24 && witness === undefined; seed++) {
        const input = battleRequest(generated('a', entryRow.stats, entryRow.equipmentRanks));
        input.documents[0].source = input.documents[0].source.replace('(seed 7)', `(seed ${seed})`);
        const result = await run(input);
        if (result.state.units.find(unit => unit.id === 'foe').statuses.some(status => status.id === entryStatus))
            witness = seed;
    }
    assert.notEqual(witness, undefined, 'equipped Import Scorn witness');
    const entryCandidates = await run({ ...fixture, inventory: entryInventory, seeds: [String(witness)],
        goals: [{ name: 'Scorn enemy weakening', condition: { kind: 'compare',
            metric: { kind: 'state', actorId: 'foe', field: 'status_count', statusId: entryStatus },
            operator: 'eq', value: 1 } }],
        documents: [{ file: 'entry-gear.battle', source: referenceSkills + `
            (scenario (seed ${witness}) (max_turns 1) (fighter santa santa-sweetheart-luna blue (gauge 100))
                (fighter foe target red))` }],
        actors: [fixture.actors[0]], slots: [{ actorId: 'santa', slot: 'accessory', candidates: ['308', null] }],
        policy: { kind: 'priorities', actors: [{ actorId: 'santa', choices: [attack('santa-cannon')] }] }
    });
    const on = entryCandidates.candidates.find(item => item.assignment.some(x => x.itemId === '308'));
    const off = entryCandidates.candidates.find(item => item.assignment.some(x => x.itemId === null));
    assert(on && off);
    assert.deepEqual(on.goalObservations[0].observed, ['Yes']);
    assert.deepEqual(off.goalObservations[0].observed, ['No']);
    assert(!on.deferred.santa.includes('equipment-passive/1783'));

    const opponent = await opponentSpecExample();
    loadout(opponent.teamSpec.inventory, 755, 2);
    opponent.documents = [{ file: 'opponent.battle', source: referenceSkills + `
        (scenario (seed 7) (max_turns 1) (fighter a target blue)
          ${opponent.teamSpec.actors.map(({ actorId }, i) =>
            `(fighter ${actorId} santa-sweetheart-luna red (gauge ${i === 0 ? 100 : 0}))`).join(' ')})` }];
    opponent.teamSpec.actors = opponent.teamSpec.actors.map(({ actorId }) =>
        ({ actorId, choices: [attack('santa-cannon', ['a'])] }));
    opponent.goals = [goal('r1', 'gauge', 'gte', 7.5)];
    const report = await run(opponent);
    assert(report.evaluation.policies[0].results.every(item => item.goalObservations[0].observed[0] === 'Yes'));
    update(opponent.teamSpec.inventory, 'user_item.json', ({ ItemList }) => { ItemList.find(x => x.ItemUID === 301).CharUID = 0; });
    const without = await run(opponent);
    assert(without.evaluation.policies[0].results.every(item => item.goalObservations[0].observed[0] === 'No'));
    await verifyNormalEquipmentActions(native, peers);
    await verifyNormalEquipmentRecovery(native, peers);
    await verifyNormalEquipmentStatusEffects(native, peers);
    await verifyNormalGearStacks(native, peers);
    await verifyNormalEquipmentShields(native, peers);
    await verifyLostHpGear(run);
    return { account, run };
}

export async function verifyNormalEquipmentPersistence(page, account, run) {
    const documents = [{ file: 'normal-units.battle', source: referenceSkills }];
    const catalog = unwrap(await run({ op: 'catalog', documents }));
    const source = await page.evaluate(async ({ account, catalog }) => {
        const { ownedParticipant, generateFighter, emptyDraft, saveDraft, openDraft } =
            await import('/src/scenario-builder/draft.ts');
        const { assembleCard, parseAssembledCard, cardCharacter } = await import('/src/scenario-builder/assembledCard.ts');
        const row = account.characters[0];
        const card = parseAssembledCard(JSON.stringify(assembleCard(row, account.version, 'test')));
        const actor = ownedParticipant(cardCharacter(card, 'probe'), account.version, 'blue', false);
        actor.id = 'a';
        actor.stats.gauge = '100';
        const error = saveDraft({ ...emptyDraft, participants: [actor] });
        const restored = openDraft();
        if (error || restored.warning) throw new Error(error || restored.warning);
        return generateFighter(restored.draft.participants[0], catalog);
    }, { account, catalog });
    assert.match(source, /outerplane-weapon-772 \(stars 6\) \(enhancement 0\) \(breakthrough 0\)/);
    assert.match(source, /outerplane-accessory-207/);
    assert.deepEqual(damage(unwrap(await run(battleRequest(source)))), [1200]);
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    const native = nativeRuntime();
    let http, vite, browser;
    try {
        if (process.argv.includes('--native-only')) {
            await verifyNormalEquipment(native.request, [], process.argv.includes('--healing-only'));
            console.log('Native normal equipment checks passed');
        } else {
            http = await startServer();
            vite = await browserHost(fileURLToPath(new URL('../', import.meta.url)), false);
            await vite.listen();
            browser = await chromium.launch();
            const page = await browser.newPage();
            await page.goto(new URL('fixtures.json', vite.resolvedUrls.local[0]).href);
            const initialized = await page.evaluate(async () => {
                const { BattleLabClient } = await import('/src/wasm/client.ts');
                globalThis.normalEquipmentClient = new BattleLabClient();
                return normalEquipmentClient.initialize();
            });
            unwrap(initialized.response);
            const wasm = request => page.evaluate(async input =>
                (await normalEquipmentClient.request(input)).response, request);
            const { account } = await verifyNormalEquipment(native.request, [http.request, wasm], process.argv.includes('--healing-only'));
            if (account) await verifyNormalEquipmentPersistence(page, account, wasm);
            console.log('Native, HTTP Native and Chromium WASM normal equipment checks passed');
        }
    } finally {
        native.close();
        await browser?.close();
        await vite?.close();
        await http?.close();
    }
}
