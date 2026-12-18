import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFile, writeFile } from 'node:fs/promises';
import { nativeRuntime } from '../web/scripts/native-runtime.mjs';
import { multiPartyExample } from '../web/scripts/verify-multi-party.mjs';

const inputFile = new URL('./fixtures/multi-party-pareto.json', import.meta.url);
const resultFile = new URL('./results/multi-party-pareto.json', import.meta.url);
const readJson = async file => JSON.parse(await readFile(file, 'utf8'));
const hash = value => createHash('sha256').update(JSON.stringify(value)).digest('hex');

function requestFor(base, variant) {
    const request = structuredClone(base);
    for (const battle of request.battles) {
        const { id, request: local } = battle;
        if (variant.weights?.[id] !== undefined) battle.weight = variant.weights[id];
        if (variant.objectives?.[id]) local.objective = variant.objectives[id];
        if (variant.maxCombinations?.[id] !== undefined) local.budget.maxCombinations = variant.maxCombinations[id];
    }
    return request;
}

function capture(report) {
    const { battles, ...allocation } = report;
    return { ...allocation, battles: battles.map(battle => ({ ...battle,
        candidates: battle.candidates.map(({ index, party, equippedItemIds, loadoutStatus, determinate, result }) => {
            const candidate = { index, party, equippedItemIds };
            if (loadoutStatus !== undefined) candidate.loadoutStatus = loadoutStatus;
            if (determinate !== undefined) candidate.determinate = determinate;
            if (result !== undefined) candidate.result = result && { verdict: result.verdict, objective: result.objective };
            return candidate;
        })
    })) };
}

const intersects = (left, right) => left.some(id => right.includes(id));
const objective = row => row.result?.objective;
const qualified = row => row.loadoutStatus === 'evaluatable' && row.determinate === true &&
    row.result?.verdict === 'success' && objective(row) != null;

function enumerate(request, report) {
    assert.equal(request.goal, 'sum');
    assert.equal(request.battles.length, 2);
    const [north, south] = report.battles;
    assert.deepEqual(report.battles.map(row => row.id), request.battles.map(row => row.id));
    for (const battle of report.battles) {
        const indices = battle.candidates.map(row => row.index);
        assert.deepEqual(indices, [...new Set(indices)].sort((a, b) => a - b));
    }
    const owned = (candidate, battle) => candidate.party.filter(unit =>
        unit.teamId === request.battles[battle].request.party.teamId).map(unit => unit.instanceId);
    const rows = report.assignments;
    assert.equal(rows.length, north.candidates.length * south.candidates.length);
    assert.equal(rows.length, report.candidateAssignments);
    let index = 0;
    let visited = 0;
    const evaluated = [];
    const unresolved = [];
    const conflicts = { character_reuse: 0, equipment_reuse: 0 };
    for (const a of north.candidates) for (const b of south.candidates) {
        const row = rows[index];
        assert.equal(row.index, index++);
        assert.deepEqual(row.choices, [{ battleId: north.id, candidateIndex: a.index }, { battleId: south.id, candidateIndex: b.index }]);
        const characterConflict = request.characterReuse === 'forbid' && intersects(owned(a, 0), owned(b, 1));
        const equipmentConflict = request.equipmentReuse === 'forbid' && intersects(a.equippedItemIds, b.equippedItemIds);
        if (characterConflict || equipmentConflict) {
            const reason = characterConflict ? 'character_reuse' : 'equipment_reuse';
            assert.equal(row.status, reason);
            assert.equal(row.score, null);
            conflicts[reason]++;
            continue;
        }
        const inBudget = visited < (request.maxAssignments ?? 4096);
        if (inBudget) visited++;
        else assert.equal(row.status, 'unexplored_assignment');

        const eligible = inBudget && qualified(a) && qualified(b);
        assert.equal(row.status === 'scored' && row.determinate, eligible, `eligibility of assignment ${row.index}`);
        if (eligible) evaluated.push({ index: row.index, vector: [objective(a), objective(b)], score: row.score });
        else if (!row.determinate) unresolved.push(row.index);
    }
    assert.equal(visited, report.visitedAssignments);
    return { evaluated, unresolved, conflicts, compatible: rows.length - conflicts.character_reuse - conflicts.equipment_reuse };
}

function compare(left, right) {
    const difference = BigInt(left.numerator) * BigInt(right.denominator) - BigInt(right.numerator) * BigInt(left.denominator);
    return difference > 0n ? 1 : difference < 0n ? -1 : 0;
}

function relations(row, evaluated) {
    const dominators = [];
    const equalVectors = [];
    for (const other of evaluated) {
        if (other.index === row.index) continue;
        const axes = other.vector.map((value, axis) => compare(value, row.vector[axis]));
        if (axes.every(order => order === 0)) equalVectors.push(other.index);
        else if (axes.every(order => order >= 0)) dominators.push(other.index);
    }
    return { ...row, dominators, equalVectors };
}

// Independently express both axes as integers in a common unit, then check every
// ordered comparison and reconstruct the weighted scalar ties from those integers.
function checkWithIntegers(request, rows) {
    const unit = rows.flatMap(row => row.vector).reduce((product, value) => {
        const denominator = BigInt(value.denominator);
        assert(denominator > 0n);
        return product * denominator;
    }, 1n);
    const weights = request.battles.map(battle => {
        const weight = battle.weight ?? 1;
        assert(Number.isSafeInteger(weight) && weight > 0);
        return BigInt(weight);
    });
    const scaled = rows.map(({ index, vector, score }) => {
        const [x, y] = vector.map(value => BigInt(value.numerator) * (unit / BigInt(value.denominator)));
        const total = weights[0] * x + weights[1] * y;
        assert.equal(total * BigInt(score.denominator), BigInt(score.numerator) * unit, `scalar score ${index}`);
        return { index, x, y, total };
    });
    for (const [i, row] of scaled.entries()) {
        const others = scaled.filter(other => other.index !== row.index);
        assert.deepEqual(rows[i].equalVectors, others.filter(other => other.x === row.x && other.y === row.y).map(other => other.index));
        assert.deepEqual(rows[i].dominators, others.filter(other =>
            other.x >= row.x && other.y >= row.y && other.x + other.y > row.x + row.y).map(other => other.index));
    }
    const highest = scaled.reduce((best, row) => best === null || row.total > best ? row.total : best, null);
    return scaled.filter(row => row.total === highest).map(row => row.index);
}

function analyze(request, report) {
    const { evaluated, unresolved, conflicts, compatible } = enumerate(request, report);
    const rows = evaluated.map(row => relations(row, evaluated));
    const frontier = rows.filter(row => row.dominators.length === 0);
    const scalarBest = rows.reduce((best, row) => !best || compare(row.score, best.score) > 0 ? row : best, null);
    const scalarTies = rows.filter(row => compare(row.score, scalarBest.score) === 0).map(row => row.index);
    assert.deepEqual(scalarTies, checkWithIntegers(request, rows));

    const selected = rows.find(row => row.index === report.bestIndex);
    if (selected) assert.equal(selected.index, scalarBest.index);
    if (report.isProvenOptimal) {
        assert.deepEqual(unresolved, []);
        assert(selected, 'A proven scalar optimum must be in the certified set');
    }
    const alternatives = frontier.filter(row => row.index !== scalarBest?.index);
    return { compatible, conflicts, unresolved, rows, frontier: frontier.map(row => row.index),
        scope: unresolved.length ? 'evaluated_only' : 'complete_fixture',
        scalarTies, certifiedScalarBest: scalarBest?.index ?? null,
        distinctTradeoffs: alternatives.filter(row => !row.equalVectors.includes(scalarBest.index)).map(row => row.index),
        belowScalarOptimum: frontier.filter(row => !scalarTies.includes(row.index)).map(row => row.index) };
}

const mode = process.argv[2];
assert([undefined, '--write', '--audit'].includes(mode), 'Use --write to record a run or --audit to check the saved evidence');
const input = await readJson(inputFile);
const base = await multiPartyExample();
const saved = mode === '--write' ? null : await readJson(resultFile);
const runtime = mode === '--audit' ? null : nativeRuntime('Release');
const experiments = [];
try {
    for (const variant of input.cases) {
        const request = requestFor(base, variant);
        let evidence;
        if (runtime) {
            const response = await runtime.request(request);
            assert(response.ok, JSON.stringify(response.error));
            evidence = capture(response.data);
        } else evidence = saved.experiments.find(row => row.id === variant.id).evidence;
        experiments.push({ id: variant.id, requestSha256: hash(request), evidence, analysis: analyze(request, evidence) });
    }
} finally { runtime?.close(); }

// Resource domains must stay identical even when an objective or budget changes.
const resources = experiment => experiment.evidence.battles.map(battle => battle.candidates.map(candidate =>
    [candidate.index, candidate.party, candidate.equippedItemIds]));
for (const experiment of experiments.slice(1)) assert.deepEqual(resources(experiment), resources(experiments[0]));

const output = { ...input, experiments };
if (mode === '--write') await writeFile(resultFile, JSON.stringify(output, null, 2) + '\n');
else if (mode === '--audit') assert.deepEqual(output, saved);
else {
    // Assembly fingerprints identify the recorded build and can vary across builds.
    const withoutEngine = record => ({ ...record, experiments: record.experiments.map(({ evidence: { engine, ...evidence }, ...row }) =>
        ({ ...row, evidence })) });
    assert.deepEqual(withoutEngine(output), withoutEngine(saved));
}
for (const { id, analysis } of experiments) {
    console.log(`${id}: ${analysis.rows.length}/${analysis.compatible} certified, frontier [${analysis.frontier}], ` +
        `scalar ties [${analysis.scalarTies}], unresolved [${analysis.unresolved}]`);
}
