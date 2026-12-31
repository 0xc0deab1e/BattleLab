import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { chromium } from 'playwright';
import { browserHost } from './execution-hosts.mjs';
import { nativeRuntime } from './native-runtime.mjs';

const example = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8'));
const inventory = structuredClone(example.inventory);
inventory.version.resource = '1.11.903';
function edit(file, change) {
    const row = inventory.files.find(item => item.file === file);
    row.source = JSON.stringify(change(JSON.parse(row.source)));
}
const steps = amount => [20, 40, 60, 80, 100].map(level => [level, amount]);
edit('version.json', row => ({ ...row, resVersion: inventory.version.resource }));
edit('trust-character.json', () => Array.from({ length: 101 }, (_, i) => Math.max(0, i - 1) * 100));
edit('characters.json', row => {
    Object.assign(row['2000125'], { trust: { stat: 'def', steps: steps(200) }, giftInfusion: 400 });
    row['2000125'].ingredients.classPassive = { defPct: 30 };
    Object.assign(row['2000099'], { trust: { stat: 'hp', steps: steps(80) }, giftInfusion: 200 });
    return row;
});
edit('user_character.json', row => ({ ...row, CharList: row.CharList.map((character, i) =>
    ({ ...character, TrustExp: i ? 9900 : 1900, ResetTrustLevel: 0 })) }));

const content = [{
    file: 'synthetic-affinity.battle',
    source: `
(unit santa-sweetheart-luna (stats (speed 100) (max_hp 20000))
  (skill strike (slot 1) (input_targets enemies 1) (effect hit (targets chosen (integer_damage 1000 normal))))
  (skill second (slot 2) (input_targets none))
  (skill third (slot 3) (input_targets none)))
(unit delta (stats (speed 100) (max_hp 20000))
  (skill strike (slot 1) (input_targets enemies 1) (effect hit (targets chosen (integer_damage 1000 normal))))
  (skill second (slot 2) (input_targets none))
  (skill third (slot 3) (input_targets none)))
(unit target (stats (speed 1) (max_hp 200000)) (skill idle (input_targets none)))
`
}];
const metric = (row, field) => {
    const { numerator, denominator } = row.effectiveStats[field];
    return Number(numerator) / Number(denominator);
};

export async function verifyPveAffinity(browser, url, native) {
    const page = await browser.newPage();
    try {
        await page.goto(new URL('fixtures.json', url).href);
        const run = async input => {
            const baseline = await native(input);
            assert(baseline.ok, JSON.stringify(baseline.error));
            const replies = await page.evaluate(async input => {
                const { WasmExecutionClient, ServerExecutionClient, comparableResponse } = await import('/src/execution/client.ts');
                globalThis.affinityClients ??= [new WasmExecutionClient(), new ServerExecutionClient()];
                return Promise.all(affinityClients.map(async client => comparableResponse((await client.request(input)).response)));
            }, input);
            const expected = await page.evaluate(async reply => (await import('/src/execution/client.ts')).comparableResponse(reply), baseline);
            // Team-spec evaluation nests the instance-specific engine build identifier.
            for (const result of [expected, ...replies]) {
                if (result.data?.kind === 'opponent_team_spec_evaluation' && result.data.evaluation)
                    delete result.data.evaluation.engine;
            }
            for (const reply of replies) assert.deepEqual(reply, expected);
            return baseline.data;
        };
        const roster = await run({ ...inventory, op: 'import_outerplane' });
        const [santa, delta] = roster.characters;
        assert.equal(santa.stats.affinity_defense, '260');
        assert.equal(delta.stats.affinity_hp, '400');
        assert.equal(santa.stats.daily_gift_eligible, '400');
        assert.equal(delta.stats.daily_gift_eligible, '200');
        const catalog = await run({ op: 'catalog', documents: content });
        const sources = await page.evaluate(async ({ roster, catalog }) => {
            const { draftSchema, emptyDraft, emptyParticipant, generateScenario, ownedParticipant } = await import('/src/scenario-builder/draft.ts');
            const base = {
                ...emptyDraft, limit: '2',
                participants: [...roster.characters.map((row, i) => {
                    const actor = ownedParticipant(row, roster.version, 'blue', true);
                    return { ...actor, id: i ? 'delta' : 'santa', stats: { ...actor.stats, gauge: i ? '100' : '120' },
                        equipment: [], levels: {} };
                }), emptyParticipant('enemy', 'target', 'red')],
                actions: ['santa', 'delta'].map(actor => ({ actor, skill: 'strike', targets: 'enemy', burst: '0' }))
            };
            const modes = [
                ['pve', null], ['pve', 'santa'], ['pve', 'delta'], ['pvp', 'santa'],
                ['monad_gate', 'delta'], ['dimensional_singularity', 'santa']
            ];
            return modes.map(([mode, dailyGiftActor]) => {
                const original = draftSchema.parse({ ...base, dailyGiftActor: dailyGiftActor ?? undefined });
                const restored = draftSchema.parse(JSON.parse(JSON.stringify(original)));
                const source = draft => generateScenario(draft, catalog).source.replace('(scenario', '(scenario (battle_mode ' + mode + ')');
                return [mode, dailyGiftActor, source(original), source(restored)];
            });
        }, { roster, catalog });
        const unboosted = new Map();
        for (const [mode, active, original, restored] of sources) {
            assert.equal(original, restored);
            const documents = [...content, { file: 'synthetic-lineup.battle', source: restored }];
            const { state, events } = await run({ op: 'batch', documents });
            const [first, second] = state.units;
            const enabled = mode === 'pve' || mode === 'dimensional_singularity';
            assert.equal(metric(first, 'defense'), Number(santa.stats.defense) + (enabled ? 260 : 0));
            assert.equal(second.maxHp, Number(delta.stats.max_hp) + (enabled ? 400 : 0));
            assert.equal(second.hp, second.maxHp);
            for (const [actor, row, rate] of [['santa', santa, 0.4], ['delta', delta, 0.2]]) {
                const hit = events.find(event => event.kind === 'damage_resolved' && event.data.context.actorId === actor);
                assert(hit, actor);
                if (mode === 'pve' && !active) unboosted.set(actor, hit.data.hpLost);
                else if (mode === 'pve') {
                    if (active === actor) assert(hit.data.hpLost > unboosted.get(actor));
                    else assert.equal(hit.data.hpLost, unboosted.get(actor));
                }
                const expected = Number(row.stats.damage_increase) + (active === actor && mode !== 'pvp' ? rate : 0);
                assert(Math.abs(metric(state.units.find(unit => unit.id === actor), 'damageIncrease') - expected) < 1e-8);
            }
        }
        const teamSource = sources[0][3].replace('(fighter delta delta blue', '(fighter delta delta blue (team_talisman (defense 77 100))');
        const team = await run({ op: 'batch', documents: [...content, { file: 'synthetic-team.battle', source: teamSource }] });
        assert.equal(metric(team.state.units[0], 'defense'), (Number(santa.stats.defense) + 260) * 11 / 10);
        assert.equal(metric(team.state.units[1], 'defense'), Number(delta.stats.defense) * 11 / 10);
        for (const declaration of ['(daily_gift enemy)', '(daily_gift santa) (daily_gift delta)']) {
            const source = sources[0][3].replace('(scenario', '(scenario ' + declaration);
            const result = await native({ op: 'batch', documents: [...content, { file: 'invalid-affinity.battle', source }] });
            assert.equal(result.ok, false);
        }
        const gear = await run({ ...example, inventory });
        assert(gear.candidates.some(candidate => candidate.stats.santa?.affinity_defense === '260'));
        const opponentFiles = structuredClone(inventory.files);
        const characterFile = opponentFiles.find(row => row.file === 'user_character.json');
        const original = JSON.parse(characterFile.source).CharList;
        characterFile.source = JSON.stringify({ CharList: [0, 1, 2, 3].map(i => ({ ...original[i % 2], CharUID: 501 + i })) });
        opponentFiles.find(row => row.file === 'user_item.json').source = '{"ItemList":[]}';
        const substitutions = [0, 1, 2, 3].map(i => ({
            actorId: 'op' + i, position: i + 1, profiles: [{ id: 'observed' }]
        }));
        const defs = ['santa-sweetheart-luna', 'delta'];
        const opponentSource = `(scenario (battle_mode pve) (seed 3) (max_turns 1)
            (fighter ally target blue (gauge 100))
            ${substitutions.map(({actorId}, i) => `(fighter ${actorId} ${defs[i % 2]} red)`).join(' ')})`;
        const opponentInventory = { ...inventory, files: opponentFiles };
        const opponentRoster = await run({ ...opponentInventory, op: 'import_outerplane' });
        const opponentMaxHp = Number(opponentRoster.characters[1].stats.max_hp) + 400;
        const opponent = await run({ op: 'evaluate_opponent_team_specs', mode: 'exact', teamId: 'blue',
            documents: [...content, { file: 'synthetic-opponents.battle', source: opponentSource }],
            teamSpec: { inventory: opponentInventory, slots: substitutions,
                accountProfiles: [{ id: 'observed' }], budget: 1, firstLegal: true },
            policies: [{ id: 'idle', firstLegal: true }], horizon: { maxDepth: 1 }, minSuccess: 1,
            goals: [{ name: 'affinity HP', condition: { kind: 'compare', metric: { kind: 'state', field: 'hp', actorId: 'op1' },
                operator: 'eq', value: opponentMaxHp } }] });
        assert.equal(opponent.candidates[0].slots[0].stats.affinity_defense, '260');
        assert.equal(opponent.candidates[0].slots[1].stats.affinity_hp, '400');
        assert.deepEqual(opponent.evaluation.policies[0].results[0].success.lower, { numerator: '1', denominator: '1' });
        console.log('PvE affinity: Import, mode settlement, daily gift, saved draft, gear and opponent rebuild on three hosts.');
    } finally {
        await page.evaluate(async () => { await Promise.all((globalThis.affinityClients ?? []).map(client => client.close())); });
        await page.close();
    }
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    const host = await browserHost(fileURLToPath(new URL('../', import.meta.url)), true);
    const native = nativeRuntime();
    let browser;
    try {
        await host.listen();
        browser = await chromium.launch({ executablePath: process.env.BATTLELAB_CHROMIUM });
        await verifyPveAffinity(browser, host.resolvedUrls.local[0], native.request);
    } finally { native.close(); await browser?.close(); await host.close(); }
}
