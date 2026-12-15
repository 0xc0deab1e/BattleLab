import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { nativeRuntime } from './native-runtime.mjs';
import { startServer } from './http-runtime.mjs';
import { jointExample } from './verify-joint.mjs';
import { opponentExample } from './verify-opponents.mjs';
import { boundaryExample } from './verify-boundaries.mjs';

const fixture = file => readFile(new URL(`../../${file}`, import.meta.url), 'utf8');
const documents = await Promise.all(['examples/scenarios/relay.battle', 'examples/content/relay.battle']
    .map(async file => ({ file, source: await fixture(file) })));
const inverse = JSON.parse(await fixture('examples/analysis/inverse-request.json'));
const gear = JSON.parse(await fixture('examples/analysis/gear-request.json'));
const configuration = process.env.BATTLELAB_CONFIGURATION ?? 'Debug';
const native = nativeRuntime(configuration);
const server = await startServer({}, configuration);
const comparable = response => {
    if (!response.ok) return { version: response.version, error: response.error };
    const { engine, ...data } = response.data;
    return { version: response.version, data };
};
const post = (path, data, headers = {}) => server.fetch(path, {
    method: 'POST', headers: { 'Content-Type': 'application/json', ...headers }, body: JSON.stringify(data)
});
const api = '/api/v1';
try {
    const { variables, minSuccess, policy, ...analysis } = inverse;
    const joint = await jointExample(), boundary = boundaryExample('ap');
    for (const request of [
        { op: 'validate', documents }, { op: 'batch', documents }, inverse, gear, joint, opponentExample, boundary,
        { ...joint, budget: { maxCombinations: 129 } },
        { ...opponentExample, hypotheses: [] },
        { ...boundary, variable: { ...boundary.variable, values: [1] } },
        { op: 'import_outerplane', ...gear.inventory, includeInventory: true },
        { ...analysis, op: 'analyze_conditions', mode: 'exact' },
        { ...analysis, op: 'analyze_conditions', mode: 'seed', budget: { maxNodes: 20 } },
        { ...inverse, budget: { maxCombinations: 1 } },
        { op: 'validate', documents: [{ file: 'broken.battle', source: '(scenario' }] }
    ]) {
        const actual = await server.request(request);
        assert.deepEqual(comparable(actual), comparable(await native.request(request)), request.op);
    }
    async function session() {
        const response = await server.fetch(`${api}/sessions`, { method: 'POST' });
        assert.equal(response.status, 201);
        return (await response.json()).id;
    }
    const [a, b] = await Promise.all([session(), session()]);
    const prepare = { op: 'prepare', documents };
    const first = await server.request(prepare, a);
    const second = await server.request(prepare, b);
    assert(first.ok && second.ok);
    assert.notEqual(first.data.simulationId, second.data.simulationId);
    const lost = await server.request({ op: 'advance', simulationId: first.data.simulationId }, b);
    assert.equal(lost.error.code, 'unknown_handle');
    const [step, local] = await Promise.all([
        server.request({ op: 'advance', simulationId: first.data.simulationId }, a),
        native.request(prepare).then(prepared => native.request({ op: 'advance', simulationId: prepared.data.simulationId }))
    ]);
    assert(step.ok && local.ok);
    const stripHandles = ({ simulationId, decisionId, ...data }) => data;
    assert.deepEqual(stripHandles(step.data), stripHandles(local.data));
    assert.equal((await server.fetch(`${api}/sessions/${a}`, { method: 'DELETE' })).status, 204);
    assert.equal((await post(`${api}/sessions/${a}/execute/advance`, { simulationId: first.data.simulationId })).status, 404);
    assert.equal((await post(`${api}/execute/ping`, { op: 'batch' })).status, 400);
    assert.equal((await post(`${api}/execute/ping`, {}, { Origin: 'http://external.invalid' })).status, 403);
    assert.equal((await post(`${api}/execute/ping`, { extra: 'x'.repeat(2_000_001) })).status, 413);
    assert.equal((await post(`${api}/execute/ping`, {}, { 'Content-Type': 'text/plain' })).status, 415);
    for (const operation of ['evaluate_opponents', 'find_battle_boundaries'])
        assert.equal((await post(`${api}/execute/${operation}`, { padding: 'x'.repeat(2_000_001) })).status, 413);
    const paddedJoint = await post(`${api}/execute/optimize_joint`, { ...joint, padding: 'x'.repeat(2_000_001) });
    assert.equal(paddedJoint.status, 200);
    assert.deepEqual(comparable(await paddedJoint.json()), comparable(await native.request(joint)));
    assert.equal((await post(`${api}/execute/optimize_joint`, { op: 'evaluate_opponents' })).status, 400);
    assert.equal((await post(`${api}/execute/optimize_joint`, { ...joint }, { Origin: 'http://external.invalid' })).status, 403);
    const generated = await server.fetch('/openapi/v1.json');
    assert.equal(generated.status, 200);
    const contract = await generated.json();
    assert.match(contract.openapi, /^3\./);
    for (const operation of ['batch', 'validate', 'analyze_conditions', 'inverse_search', 'optimize_gear', 'import_outerplane', 'optimize_joint', 'evaluate_opponents', 'find_battle_boundaries']) {
        const path = contract.paths[`${api}/execute/${operation}`].post;
        assert(path.requestBody.content['application/json']);
        assert(path.responses['200'] && path.responses['413']);
    }
    assert(contract.paths[`${api}/sessions/{id}/execute/submit`].post.responses['409']);
    console.log('Server, Native Runtime, session isolation and OpenAPI agree.');
} finally {
    native.close();
    await server.close();
}
