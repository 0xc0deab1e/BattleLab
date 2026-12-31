import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import { nativeRuntime } from './native-runtime.mjs';
import { verifyPartyUi } from './verify-party-ui.mjs';
import { verifyPveAffinity } from './verify-pve-affinity.mjs';
import { verifyAssembledCards } from './verify-assembled-cards.mjs';
import { verifyExecutionLocationUi } from './verify-execution-location-ui.mjs';
import { verifyTrainingUi } from './verify-training-ui.mjs';
import { verifyWorkbenchUi } from './verify-workbench-ui.mjs';
import { verifyGrowthBattleUi } from './verify-growth-battle.mjs';
import { browserHost } from './execution-hosts.mjs';
import { jointExample } from './verify-joint.mjs';
import { multiPartyExample } from './verify-multi-party.mjs';
import { opponentExample } from './verify-opponents.mjs';
import { boundaryExample } from './verify-boundaries.mjs';
import { verifyJointUi } from './verify-joint-ui.mjs';
import { verifyOpponentUi } from './verify-opponent-ui.mjs';
import { verifyBoundaryUi } from './verify-inverse-ui.mjs';
import { verifyEquipmentGrowthUi } from './verify-equipment-growth-ui.mjs';
import { verifyOwnedPveUi } from './verify-owned-pve.mjs';
import { verifyPvpLobbyUi } from './verify-pvp-lobby.mjs';
import { sharedTurnBudgetRequests } from './verify-shared-turn-budget.mjs';
import { breakSettlementRequests } from './verify-break-settlement.mjs';

const fixture = file => readFile(new URL(`../../${file}`, import.meta.url), 'utf8');
const documents = await Promise.all(['examples/scenarios/relay.battle', 'examples/content/relay.battle']
    .map(async file => ({ file, source: await fixture(file) })));
const inverse = JSON.parse(await fixture('examples/analysis/inverse-request.json'));
const gear = JSON.parse(await fixture('examples/analysis/gear-request.json'));
const party = JSON.parse(await fixture('examples/analysis/party-request.json'));
const { op, variables, minSuccess, policy, ...analysis } = inverse;
const fallbackDocuments = [{ file: 'battle-end.battle', source: `
(unit attacker (stats (speed 100) (max_hp 100))
  (skill strike (input_targets enemies 1) (effect hit (targets chosen (damage 100)))))
(unit defender (stats (speed 1) (max_hp 100)) (skill ultimate (input_targets none)))
(scenario (seed 1) (max_turns 2) (fighter a attacker blue (gauge 101)) (fighter b defender red) (act a strike b))` }];
const fallback = { op: 'analyze_conditions', documents: fallbackDocuments, horizon: { maxDepth: 1 }, goals: [{
    name: 'damage before ultimate', condition: { kind: 'compare', operator: 'eq', value: 100,
        metric: { kind: 'damage', range: { kind: 'before', fallback: 'battle_end',
            anchor: { event: { kind: 'skill_used', actorId: 'b', skillId: 'ultimate' }, number: 1 } } } }
}] };
const requests = [
    { op: 'batch', documents },
    { ...analysis, op: 'analyze_conditions', mode: 'exact' },
    { ...analysis, op: 'analyze_conditions', mode: 'seed', budget: { maxNodes: 30 } },
    inverse, gear, party, { op: 'import_outerplane', ...gear.inventory, includeInventory: true },
    await jointExample(), await multiPartyExample(), opponentExample, boundaryExample('ap'),
    { ...fallback, mode: 'seed' }, { ...fallback, mode: 'exact' },
    ...await sharedTurnBudgetRequests(), ...breakSettlementRequests()
];
const configuration = process.env.BATTLELAB_CONFIGURATION ?? 'Debug';
const host = await browserHost(fileURLToPath(new URL('../', import.meta.url)), true, configuration);
const native = nativeRuntime(configuration);
let browser;
try {
    await host.listen();
    browser = await chromium.launch({ executablePath: process.env.BATTLELAB_CHROMIUM });
    const page = await browser.newPage();
    await page.goto(host.resolvedUrls.local[0]);
    await page.evaluate(async () => {
        const { WasmExecutionClient, ServerExecutionClient, compareExecution, comparableResponse } =
            await import('/src/execution/client.ts');
        const { BattleLabStorageClient } = await import('/src/execution/storage.ts');
        const wasm = new WasmExecutionClient(), server = new ServerExecutionClient();
        globalThis.execution = { wasm, server, compareExecution, comparableResponse, storage: new BattleLabStorageClient() };
    });
    for (const request of requests) {
        const compare = await page.evaluate(input => execution.compareExecution(input, [execution.wasm, execution.server]), request);
        assert.equal(compare.equal, true, JSON.stringify(compare.outcomes.map(result => result.transportError ?? result.location)));
        const expected = await native.request(request);
        const clean = await page.evaluate(input => execution.comparableResponse(input), expected);
        for (const outcome of compare.outcomes) {
            assert(outcome.reply.engine && outcome.reply.response.ok, request.op);
            const actual = await page.evaluate(input => execution.comparableResponse(input), outcome.reply.response);
            assert.deepEqual(actual, clean, request.op);
            if (outcome.location === 'server') {
                assert(outcome.reply.timing.httpRuntimeMs >= outcome.reply.timing.runtimeMs - 0.001);
                if (request.documents) assert.match(outcome.reply.contentHash, /^[0-9a-f]{64}$/);
            }
        }
    }
    const stepped = await page.evaluate(async documents => {
        const { wasm, server, comparableResponse } = execution;
        const prepare = client => client.request({ op: 'prepare', documents, observe: true });
        const [w, h] = await Promise.all([prepare(wasm), prepare(server)]);
        const wId = w.response.data.simulationId, hId = h.response.data.simulationId;
        const invalid = await server.request({ op: 'advance', simulationId: wId });
        const advance = (client, simulationId) => client.request({ op: 'advance', simulationId, observe: true });
        const [wa, ha] = await Promise.all([advance(wasm, wId), advance(server, hId)]);
        const submit = (client, reply) => client.request({
            op: 'submit', decisionId: reply.response.data.decisionId, skillId: 'focus', targets: ['c'], observe: true
        });
        const [ws, hs] = await Promise.all([submit(wasm, wa), submit(server, ha)]);
        const strip = reply => {
            const comparable = comparableResponse(reply.response);
            delete comparable.data.simulationId;
            delete comparable.data.decisionId;
            return comparable;
        };
        const saved = await execution.storage.create({ kind: 'scenario', name: 'Relay', request: { op: 'batch', documents } });
        const run = await execution.storage.rerun(saved.metadata.id);
        return { wId, hId, invalid: invalid.response.error.code, prepared: [strip(w), strip(h)],
            advanced: [strip(wa), strip(ha)], submitted: [strip(ws), strip(hs)], replayed: run.artifact.result };
    }, documents);
    assert.notEqual(stepped.wId, stepped.hId);
    assert.equal(stepped.invalid, 'unknown_handle');
    for (const key of ['prepared', 'advanced', 'submitted']) assert.deepEqual(...stepped[key]);
    const localPrepared = await native.request({ op: 'prepare', documents, observe: true });
    const localAdvanced = await native.request({ op: 'advance', simulationId: localPrepared.data.simulationId, observe: true });
    const localSubmitted = await native.request({ op: 'submit', decisionId: localAdvanced.data.decisionId,
        skillId: 'focus', targets: ['c'], observe: true });
    const { engine, simulationId, decisionId, ...localData } = localSubmitted.data;
    assert.deepEqual(stepped.submitted[0].data, localData);
    assert.deepEqual(stepped.replayed.data, (await native.request({ op: 'batch', documents })).data);
    await page.evaluate(async () => {
        await execution.server.close();
        await execution.wasm.close();
    });
    await verifyAssembledCards(browser, host.resolvedUrls.local[0]);
    await verifyPveAffinity(browser, host.resolvedUrls.local[0], native.request);
    await verifyExecutionLocationUi(browser, host.resolvedUrls.local[0]);
    await verifyGrowthBattleUi(browser, host.resolvedUrls.local[0]);
    await verifyTrainingUi(browser, host.resolvedUrls.local[0]);
    await verifyTrainingUi(browser, host.resolvedUrls.local[0], 'server');
    await verifyPartyUi(browser, host.resolvedUrls.local[0], input => native.request(input));
    await verifyWorkbenchUi(browser, host.resolvedUrls.local[0]);
    await verifyWorkbenchUi(browser, host.resolvedUrls.local[0], 'server');
    await verifyJointUi(browser, host.resolvedUrls.local[0], undefined, 'server', native.request);
    await verifyOpponentUi(browser, host.resolvedUrls.local[0], native.request, undefined, 'server');
    await verifyBoundaryUi(browser, host.resolvedUrls.local[0], native.request, undefined, 'server');
    await verifyEquipmentGrowthUi(browser, host.resolvedUrls.local[0], native.request);
    await verifyOwnedPveUi(browser, host.resolvedUrls.local[0], native.request, 'server');
    await verifyOwnedPveUi(browser, host.resolvedUrls.local[0], native.request, 'wasm');
    await verifyPvpLobbyUi(browser, host.resolvedUrls.local[0], native.request, 'server');
    await verifyPvpLobbyUi(browser, host.resolvedUrls.local[0], native.request, 'wasm');
    const {verifyPvpArchiveReview}=await import('./verify-pvp-archive-review.mjs');
    await verifyPvpArchiveReview(browser,host.resolvedUrls.local[0],'local');
    await verifyPvpArchiveReview(browser,host.resolvedUrls.local[0],'server');
    console.log(`Chromium WASM, HTTP Native and Console agree on ${requests.length} requests, Relay steps and SQLite replay; new HTTP analysis journeys passed.`);
} finally {
    native.close();
    await browser?.close();
    await host.close();
}
