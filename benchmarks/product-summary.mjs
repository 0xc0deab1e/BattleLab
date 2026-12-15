import assert from 'node:assert/strict';
import { readFile, writeFile } from 'node:fs/promises';
import { nativeRuntime } from '../web/scripts/native-runtime.mjs';

const [fixturesFile, exportFile] = process.argv.slice(2);
assert(fixturesFile, 'Expected profiling fixture JSON');
const fixtures = new Map(JSON.parse(await readFile(fixturesFile, 'utf8')).map(row => [row.id, row.request]));
const runtime = nativeRuntime('Release');
const summary = request => ({ ...request, evidenceDetail: 'summary' });

function project(evidence) {
    if (evidence.kind !== 'seed') return evidence;
    const groups = new Map();
    for (const sample of evidence.samples) {
        if (!groups.has(sample.status)) {
            groups.set(sample.status, { status: sample.status, count: 0, representativeSeed: sample.seed });
        }
        groups.get(sample.status).count++;
    }
    return {
        kind: 'seed_summary', complete: evidence.complete, sampleCount: evidence.samples.length,
        groups: [...groups.values()].sort((a, b) => a.status < b.status ? -1 : Number(a.status !== b.status)),
        unrunSeedCount: evidence.unrunSeeds.length, firstUnrunSeed: evidence.unrunSeeds[0] ?? null,
        successLowerBound: evidence.successLowerBound, successUpperBound: evidence.successUpperBound
    };
}

function expected(result) {
    const row = candidate => ({ ...candidate, evidence: project(candidate.evidence) });
    const data = { ...result, input: summary(result.input), candidates: result.candidates.map(row) };
    if (data.baseline) data.baseline = row(data.baseline);
    return data;
}

const execute = async request => {
    const start = performance.now();
    const response = await runtime.request(request);
    const ms = performance.now() - start;
    assert(response.ok, JSON.stringify(response.error));
    return { response, sample: { roundTripMs: ms, runtimeMs: response.runtimeMs,
        analysisMs: response.timings.analysisMs, bytes: Buffer.byteLength(JSON.stringify(response)) } };
};
function multiSeed(id, count) {
    const request = fixtures.get(id);
    return { ...request, seeds: Array.from({ length: count }, (_, seed) => String(seed)) };
}

const cases = [
    ['one-seed', multiSeed('seed-1', 1)],
    ['seed-sweep', multiSeed('speed-inverse-32', 32)],
    ['gear-6', multiSeed('gear-4-slots', 32)],
    ['party-56', multiSeed('party-8', 32)],
    ['capped', { ...multiSeed('speed-inverse-32', 32), budget: { maxSeeds: 4, maxCombinations: 5, maxNodes: 10 } }],
    ['exact-control', fixtures.get('exact-6')]
];

try {
    const records = [];
    for (const [id, request] of cases) {
        const full = await execute(request);
        const compact = await execute(summary(request));
        assert.deepEqual(compact.response.data, expected(full.response.data), id);
        const detailed = [], grouped = [];
        for (let i = 0; i < 8; i++) {
            if (i % 2) {
                grouped.push((await execute(summary(request))).sample);
                detailed.push((await execute(request)).sample);
            } else {
                detailed.push((await execute(request)).sample);
                grouped.push((await execute(summary(request))).sample);
            }
        }
        records.push({ id, candidates: full.response.data.candidates.length,
            detailed: detailed.slice(1), summary: grouped.slice(1) });
    }
    const invalid = await runtime.request({ ...cases[0][1], evidenceDetail: 'other' });
    assert.equal(invalid.ok, false);
    assert.equal(invalid.error.code, 'invalid_analysis');
    if (exportFile) await writeFile(exportFile, JSON.stringify(cases.flatMap(([id, request]) => [
        { id: 'evidence-' + id + '-full', request }, { id: 'evidence-' + id + '-summary', request: summary(request) }
    ])));
    console.log(JSON.stringify({ node: process.version, platform: process.platform, records }, null, 2));
} finally {
    runtime.close();
}
