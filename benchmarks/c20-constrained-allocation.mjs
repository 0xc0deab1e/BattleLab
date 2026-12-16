import assert from 'node:assert/strict';
import { writeFile } from 'node:fs/promises';
import { cpus, platform, release } from 'node:os';
import { nativeRuntime } from '../web/scripts/native-runtime.mjs';
import { multiPartyExample } from '../web/scripts/verify-multi-party.mjs';

const gcd = (a, b) => b === 0n ? a : gcd(b, a % b);
const overlap = (a, b) => a.some(item => b.includes(item));
const earlier = (a, b) => a.findIndex((value, i) => value !== b[i]);

function problem(domains, goal, allowCharacters, allowEquipment) {
    const compatible = (a, b) => (allowCharacters || !overlap(a.characters, b.characters)) &&
        (allowEquipment || !overlap(a.equipment, b.equipment));
    const eligible = row => row.status !== 'rejected' && (goal === 'success_count' || row.status !== 'failure');
    const upper = row => row.status === 'unknown' ? (goal === 'success_count' ? 1n : null) : row.score;
    // A row is known only after the runtime has returned a determinate verdict.
    const value = rows => {
        if (!rows.every(eligible)) return { kind: 'rejected' };
        if (rows.some(row => row.status === 'unknown')) return { kind: 'unknown' };
        const score = goal === 'all_success' ? 1n : rows.reduce((sum, row) => sum + row.score, 0n);
        return { kind: 'known', score };
    };
    return { domains, goal, compatible, eligible, upper, value };
}

function search(input, mode, limit = Infinity) {
    const { domains, goal, eligible, value, upper, compatible } = input;
    const stats = { nodes: 0, assignments: 0, knownFeasible: 0, uncertainFeasible: 0,
        invalidAssignments: 0, removedCandidates: 0, checks: 0, bounded: 0 };
    const plan = Array(domains.length);
    let best = null;
    let cut = false;
    const compatibleCounted = (a, b) => {
        stats.checks++;
        return compatible(a, b);
    };
    const accept = () => {
        stats.assignments++;
        const result = value(plan);
        if (result.kind === 'rejected') { stats.invalidAssignments++; return; }
        if (result.kind === 'unknown') { stats.uncertainFeasible++; return; }
        stats.knownFeasible++;
        const ids = plan.map(row => row.id);
        const difference = best ? earlier(ids, best.ids) : -1;
        if (!best || result.score > best.score ||
            (result.score === best.score && difference >= 0 && ids[difference] < best.ids[difference])) {
            best = { score: result.score, ids };
        }
    };
    function enter() {
        if (stats.nodes === limit) { cut = true; return false; }
        stats.nodes++;
        return true;
    }
    function linear(depth) {
        if (!enter()) return;
        if (depth === domains.length) {
            if (mode === 'enumeration' &&
                plan.some((row, index) => plan.slice(0, index).some(other => !compatibleCounted(row, other)))) {
                stats.assignments++;
                stats.invalidAssignments++;
            } else accept();
            return;
        }
        if (mode === 'bound' && best) {
            let maximum = goal === 'all_success' ? 1n : 0n;
            const remaining = domains.slice(depth);
            const scores = remaining.map(rows => rows.filter(eligible).map(upper));
            const assigned = plan.slice(0, depth).map(upper);
            if (scores.some(row => row.length === 0)) { stats.bounded++; return; }
            if (goal !== 'all_success' && ![...scores.flat(), ...assigned].includes(null)) {
                maximum = scores.reduce((sum, row) => sum + row.reduce((a, b) => a > b ? a : b),
                    assigned.reduce((sum, score) => sum + score, 0n));
            } else if (goal !== 'all_success') maximum = null;
            // Keep tied branches for the C14 tie order and keep any potentially unresolved branch.
            if (maximum !== null && maximum < best.score && ![...plan.slice(0, depth), ...remaining.flat()]
                .some(row => row.status === 'unknown')) { stats.bounded++; return; }
        }
        for (const row of domains[depth]) {
            if (cut) break;
            if (mode !== 'enumeration' &&
                (!eligible(row) || plan.slice(0, depth).some(other => !compatibleCounted(row, other)))) {
                stats.removedCandidates++;
                continue;
            }
            plan[depth] = row;
            linear(depth + 1);
        }
    }
    // Binary table constraints on candidate IDs. The table is built before search
    // and arc consistency removes values with no support in another battle.
    const modelStart = performance.now();
    const table = new Map();
    if (mode === 'cp') {
        for (const [i, left] of domains.entries()) {
            for (const [j, right] of domains.entries()) {
                if (i >= j) continue;
                for (const a of left) for (const b of right) {
                    if (!compatibleCounted(a, b)) table.set(`${i}/${a.id}/${j}/${b.id}`, true);
                }
            }
        }
    }
    const modelMs = performance.now() - modelStart;
    const supports = (i, a, j, b) => !(i < j
        ? table.has(`${i}/${a.id}/${j}/${b.id}`)
        : table.has(`${j}/${b.id}/${i}/${a.id}`));
    function cp(remaining) {
        if (!enter()) return;
        let changed = true;
        while (changed) {
            changed = false;
            for (const [i, rows] of remaining.entries()) {
                const supported = rows.filter(a => remaining.every((other, j) => i === j ||
                    other.some(b => { stats.checks++; return supports(i, a, j, b); })));
                stats.removedCandidates += rows.length - supported.length;
                if (supported.length === 0) return;
                if (supported.length < rows.length) { remaining[i] = supported; changed = true; }
            }
        }
        let next = -1;
        for (const [index, rows] of remaining.entries()) {
            if (rows.length > 1 && (next < 0 || rows.length < remaining[next].length)) next = index;
        }
        if (next < 0) {
            remaining.forEach((rows, i) => { [plan[i]] = rows; });
            accept();
            return;
        }
        for (const row of remaining[next]) {
            if (cut) break;
            const child = remaining.slice();
            child[next] = [row];
            cp(child);
        }
    }
    const searchStart = performance.now();
    if (mode === 'cp') {
        const filtered = domains.map(rows => rows.filter(eligible));
        stats.removedCandidates += domains.reduce((sum, rows, i) => sum + rows.length - filtered[i].length, 0);
        cp(filtered);
    } else linear(0);
    const uncertain = cut || stats.uncertainFeasible > 0;
    return { best: best && { ...best, score: String(best.score) }, cut, stats, uncertain,
        proof: uncertain ? 'open' : best ? 'optimal' : 'infeasible',
        modelMs, searchMs: performance.now() - searchStart };
}

const variants = ['enumeration', 'early', 'bound', 'cp'];
function benchmark(name, input, budget) {
    const full = variants.map(mode => ({ mode, result: search(input, mode) }));
    const reference = full[0].result;
    for (const { mode, result } of full) {
        assert.deepEqual(result.best, reference.best, mode);
        assert.equal(result.proof, reference.proof, mode);
    }
    const heapBefore = process.memoryUsage().heapUsed;
    const runs = variants.map((mode, i) => {
        const samples = Array.from({ length: 7 }, () => {
            const { modelMs, searchMs } = search(input, mode);
            return { modelMs, searchMs, totalMs: modelMs + searchMs };
        });
        const capped = search(input, mode, budget);
        assert(capped.cut ? capped.proof === 'open' : capped.proof === reference.proof);
        if (capped.best) assert(BigInt(capped.best.score) <= BigInt(reference.best.score));
        const regret = capped.best && reference.best ? String(BigInt(reference.best.score) - BigInt(capped.best.score)) : null;
        return { mode, ...full[i].result, samples, capped: { ...capped, regret } };
    });
    return { name, goal: input.goal, domainSizes: input.domains.map(rows => rows.length), budget, runs,
        heapDelta: process.memoryUsage().heapUsed - heapBefore, processPeakRssKiB: process.resourceUsage().maxRSS };
}

const synthetic = (battles, candidates, pools, failed, uncertain = false) =>
    Array.from({ length: battles }, (_, battle) => Array.from({ length: candidates }, (_, id) => ({
        id, characters: [String((id + battle) % pools)], equipment: [String((3 * id + 2 * battle) % (pools + 1))],
        status: uncertain && id === 0 ? 'unknown' : id === candidates - 1 ? 'rejected'
            : (id + battle) % 5 < failed ? 'failure' : 'success',
        score: BigInt((candidates - id) * (battle + 1))
    })));
const cases = [
    benchmark('sparse', problem(synthetic(3, 8, 23, 1), 'sum', false, false), 40),
    benchmark('dense', problem(synthetic(5, 9, 7, 1), 'sum', false, false), 120),
    benchmark('dense-reuse', problem(synthetic(5, 9, 7, 1), 'sum', true, true), 120),
    benchmark('infeasible', problem(synthetic(5, 6, 4, 0), 'all_success', false, true), 80),
    benchmark('uncertain-count', problem(synthetic(3, 6, 11, 2, true).map(rows => rows.map(row =>
        ({ ...row, score: row.status === 'success' ? 1n : 0n }))), 'success_count', false, false), 40)
];
assert.equal(cases.find(row => row.name === 'infeasible').runs[0].proof, 'infeasible');
assert.equal(cases.find(row => row.name === 'uncertain-count').runs[0].proof, 'open');

const runtime = nativeRuntime('Release');
const runtimeRuns = [];
try {
    const base = await multiPartyExample();
    for (const budget of [1, 4]) {
        const request = structuredClone(base);
        request.battles[0].request.budget.maxCombinations = budget;
        const start = performance.now();
        const response = await runtime.request(request);
        const runtimeMs = performance.now() - start;
        assert(response.ok, JSON.stringify(response.error));
        const report = response.data;
        let denominator = 1n;
        for (const battle of report.battles) for (const row of battle.candidates) {
            if (!row.result?.objective) continue;
            const divisor = BigInt(row.result.objective.denominator);
            denominator = denominator / gcd(denominator, divisor) * divisor;
        }
        const domains = report.battles.map((battle, index) => battle.candidates.map(row => {
            const objective = row.result?.objective;
            const status = row.loadoutStatus === 'rejected' ? 'rejected'
                : !row.determinate ? 'unknown'
                : row.result?.verdict === 'failure' ? 'failure'
                : row.result?.verdict === 'success' && objective ? 'success' : 'unknown';
            return { id: row.index, status, evidence: row.loadoutStatus ?? 'unexplored_battle',
                characters: row.party.filter(unit => unit.teamId === request.battles[index].request.party.teamId)
                    .map(unit => unit.instanceId),
                equipment: row.equippedItemIds,
                score: objective ? BigInt(objective.numerator) * (denominator / BigInt(objective.denominator)) : 0n };
        }));
        const measured = benchmark(`c14-budget-${budget}`, problem(domains, 'sum', false, false), 12);
        const certified = report.assignments.filter(row => row.status === 'scored' && row.determinate);
        const optimal = certified.reduce((best, row) => {
            const score = BigInt(row.score.numerator) * (denominator / BigInt(row.score.denominator));
            return !best || score > best.score ? { score, ids: row.choices.map(choice => choice.candidateIndex) } : best;
        }, null);
        assert.deepEqual(measured.runs[0].best, optimal && { ...optimal, score: String(optimal.score) });
        runtimeRuns.push({ ...measured, evaluationBudget: budget, runtimeMs, engine: report.engine,
            evaluations: report.battles.map(row => row.evaluations), runtimeBestIndex: report.bestIndex,
            runtimeProven: report.isProvenOptimal, denominator: String(denominator),
            evidence: domains.map(rows => rows.map(({ score, ...row }) => ({ ...row, score: String(score) }))) });
    }
} finally { runtime.close(); }

const output = { referenceMain: 'fd895761a561cf6999809663cab58a8521669391',
    environment: { node: process.version, os: platform() + ' ' + release(), cpu: cpus()[0].model },
    samples: 7, warmup: 1, cases, runtimeRuns };
await writeFile(process.argv[2] ?? 'benchmarks/results/c20-constrained-allocation.json', JSON.stringify(output, null, 2));
console.log(`C20: ${cases.length + runtimeRuns.length} cases matched exhaustive known results and proof status`);
