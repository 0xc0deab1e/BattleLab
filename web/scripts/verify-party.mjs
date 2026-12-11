import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { nativeRuntime } from './native-runtime.mjs';

const request = JSON.parse(await readFile(new URL('../../examples/analysis/party-request.json', import.meta.url), 'utf8'));
const runtime = nativeRuntime();
const run = async query => {
    const response = await runtime.request(query);
    assert(response.ok, JSON.stringify(response.error));
    return response.data;
};
try {
    const result = await run(request);
    assert.deepEqual([result.slotProduct, result.legalAssignments, result.evaluatedCount], [4, 2, 2]);
    assert.deepEqual(result.candidates.map(row => row.verdict), ['success', 'failure']);
    assert.equal(result.baseline.objective.numerator, '10');
    assert.equal(result.candidates[result.bestIndex].objective.numerator, '30');
    assert(result.isProvenOptimal);
    assert.deepEqual(result.candidates[0].assignment.map(row => row.actorId), ['a', 'b', 'fixed', 'foe']);
    assert.deepEqual(result.candidates[0].assignment.slice(2), result.baseline.assignment.slice(2));
    assert.deepEqual(await run(request), result);
    const partial = await run({ ...request, budget: { ...request.budget, maxCombinations: 1 } });
    assert.equal(partial.bestIndex, 0);
    assert.equal(partial.isProvenOptimal, false);
    assert(partial.budgetExhausted && partial.untestedCount === 1);
    const reversed = await run({ ...request, slots: [...request.slots].reverse() });
    assert.deepEqual(reversed.candidates.map(row => row.verdict), ['failure', 'success']);
    assert.deepEqual(reversed.candidates[1].assignment, result.candidates[0].assignment);
    const constraint = { name: 'Attack limit', condition: { kind: 'compare',
        metric: { kind: 'state', field: 'stat', stat: 'attack', actorId: 'a' }, operator: 'lt', value: 20 } };
    assert.equal((await run({ ...request, constraints: [constraint] })).candidates[0].verdict, 'constraint_excluded');
    const { seeds, ...rest } = request;
    const exact = await run({ ...rest, mode: 'exact', objective: { kind: 'success_probability' },
        budget: { ...request.budget, maxAttempts: 16, maxSplits: 8 } });
    assert.deepEqual(exact.candidates[0].evidence.successLowerBound, { numerator: '1', denominator: '1' });
    assert.deepEqual(exact.candidates[0].evidence.successUpperBound, exact.candidates[0].evidence.successLowerBound);
    const invalid = await run({ ...request, documents: request.documents.map(doc => ({
        ...doc, source: doc.source.replace('(fighter foe reserve red))', '(fighter foe reserve red) (act a warm))')
    })) });
    assert.equal(invalid.candidates[1].verdict, 'execution_error');
    assert.match(invalid.candidates[1].evidence.message, /unknown_skill/);
    assert.equal(invalid.isProvenOptimal, false);
    const instances = await run({ ...request, duplicates: 'instance', baselineInstances: { a: '1', b: '2', fixed: '3' },
        slots: request.slots.map(slot => ({ ...slot, candidates: slot.candidates.map((candidate, index) =>
            ({ ...candidate, instanceId: slot.actorId === 'b' && index === 1 ? '3' : String(index + 1) })) })) });
    assert.equal(instances.legalAssignments, 1);
    assert.deepEqual(instances.candidates[0].assignment.map(row => row.instanceId), ['2', '1', '3', null]);
    console.log('Party enumeration, order, constraints, instance uniqueness, Exact and budget checks passed.');
} finally {
    runtime.close();
}
