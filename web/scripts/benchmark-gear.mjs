import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { cpus, release } from 'node:os';
import { nativeRuntime } from './native-runtime.mjs';

const request = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8'));
const inventory = { ...request.inventory, files: request.inventory.files.map(file => {
    if (file.file !== 'user_item.json') return file;
    const data = JSON.parse(file.source);
    data.ItemList.find(item => item.ItemUID === 302).CharUID = 0;
    return { ...file, source: JSON.stringify(data) };
}) };
const cases = [
    ['one variable actor, two weapon choices', { ...request, inventory, slots: request.slots.slice(0, 1) }],
    ['two variable actors, two weapon slots', { ...request, slots: request.slots.slice(0, 2) }],
    ['two variable actors, four slots', request]
];
const runtime = nativeRuntime();
const results = [];
try {
    for (const [label, input] of cases) {
        const rows = [];
        let expected;
        for (let sample = -2; sample < 7; sample++) {
            const response = await runtime.request(input);
            assert(response.ok, JSON.stringify(response.error));
            if (expected) assert.deepEqual(response.data, expected);
            else expected = response.data;
            if (sample >= 0) rows.push(response.timings.analysisMs);
        }
        rows.sort((left, right) => left - right);
        results.push({ label, slotProduct: expected.slotProduct, nodes: expected.assignmentNodes, legal: expected.legalAssignments,
            minMs: rows[0], medianMs: rows[3], maxMs: rows[6] });
    }
    console.log(JSON.stringify({ cpu: cpus()[0]?.model, release: release(), warmup: 2, samples: 7, results }, null, 2));
} finally {
    runtime.close();
}
