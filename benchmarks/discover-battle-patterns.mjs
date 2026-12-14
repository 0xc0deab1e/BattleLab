import assert from 'node:assert/strict';
import { d27Request } from '../web/scripts/verify-d27-gauge.mjs';
import { nativeRuntime } from '../web/scripts/native-runtime.mjs';

const runtime = nativeRuntime('Release');
const run = async request => {
    const response = await runtime.request(request);
    assert(response.ok, JSON.stringify(response.error));
    return response.data;
};
const fixtures = await d27Request('ame-split');
const grid = (width, dimension) => Array.from({ length: width ** dimension }, (_, id) => ({
    id, coordinates: Array.from({ length: dimension }, (_, axis) => Math.floor(id / width ** axis) % width)
}));
const key = features => JSON.stringify(features);

async function d27([x, y]) {
    const speed = [240 + 3 * x, 144 + 3 * y];
    const documents = fixtures.documents.map((doc, i) => i !== fixtures.documents.length - 1 ? doc : ({
        ...doc, source: doc.source.replace('(speed 270)', '(speed ' + speed[0] + ')')
            .replace('(speed 171)', '(speed ' + speed[1] + ')')
    }));
    return { speed, request: { op: 'analyze_prefix', prefix: 2, depth: 0, documents } };
}

function synthetic([x, y, z = 0], seed) {
    const source = `(status spark)
      (unit probe (stats (speed 100) (max_hp 100))
        (skill survey (input_targets none)
          (effect setup (targets self (ap 12)))
          (effect valley (when (and (>= (stat actor attack) 106) (< (stat actor attack) 109))
            (targets self (ap -18))))
          (effect interaction (when (and (>= (stat actor defense) 104) (>= (stat actor attack) 109))
            (targets self (ap ${z + 6}))))
          (effect rare (when (and (and (>= (stat actor attack) 110) (<= (stat actor attack) 111)) (>= (stat actor defense) 109))
            (each self (chance 12.5% (apply spark) (ap 0)))))))
      (unit marker (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
      (scenario (seed ${seed}) (max_turns 1)
        (fighter a probe blue (gauge 100) (ap 10) (attack ${100 + x}) (defense ${100 + y}))
        (fighter b marker red)
        (act a survey))`;
    return [{ file: 'discovery-synthetic.battle', source }];
}

async function evaluate(kind, coordinates) {
    if (kind === 'd27') {
        const { speed, request } = await d27(coordinates);
        const data = await run(request);
        assert(data.complete);
        return { values: speed, categorical: [data.actor], metric: null, calls: 1 };
    }
    coordinates = coordinates.map((value, axis) => coordinates.length === 3 && axis < 2 ? value * 2 : value);
    const outcomes = [];
    for (const seed of [0, 1, 6, 77]) {
        const data = await run({ op: 'batch', documents: synthetic(coordinates, seed) });
        const ap = data.state.units.find(unit => unit.id === 'a').actionPoints;
        const effects = data.events.filter(event => event.kind === 'action_points_changed' || event.kind === 'status_applied');
        outcomes.push({ seed, ap, spark: effects.some(event => event.data.statusId === 'spark'), effects });
    }
    return { categorical: [Math.sign(outcomes[0].ap - 22), outcomes.some(outcome => outcome.spark)],
        metric: outcomes[0].ap, outcomes, calls: outcomes.length };
}

function randomOrder(n, seed) {
    const ids = Array.from({ length: n }, (_, i) => i);
    for (let i = ids.length - 1; i > 0; i--) {
        seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
        const j = Math.floor(seed / 2 ** 32 * (i + 1));
        [ids[i], ids[j]] = [ids[j], ids[i]];
    }
    return ids;
}
function halton(index, base) {
    let value = 0;
    for (let denominator = base; index > 0; denominator *= base) {
        value += (index % base) / denominator;
        index = Math.floor(index / base);
    }
    return value;
}

function sampling(points, get, width, dimension, budget, method, seed) {
    const start = performance.now();
    const sampled = new Map(), discoveries = new Map(), witnesses = new Map();
    let repeated = 0, adaptiveChecks = 0, calls = 0;
    const neighbors = id => points[id].coordinates.flatMap((coord, axis) =>
        [-1, 1].filter(d => coord + d >= 0 && coord + d < width).map(d => id + d * width ** axis));
    const take = id => {
        if (sampled.has(id)) { repeated++; return; }
        const row = get(id);
        calls += row.calls;
        const name = key(row.categorical);
        if (!discoveries.has(name)) discoveries.set(name, id);
        for (const other of neighbors(id)) {
            if (!sampled.has(other)) continue;
            const prev = sampled.get(other);
            const difference = row.metric === null ? null : row.metric - prev.metric;
            if (key(prev.categorical) === name && !difference) continue;
            const category = [key(prev.categorical), name].sort().join('/');
            const signature = category + '/' + Math.abs(difference ?? 0);
            if (!witnesses.has(signature)) witnesses.set(signature, { ids: [other, id], difference });
        }
        sampled.set(id, row);
    };
    if (method === 'uniform') {
        const steps = Math.floor(budget ** (1 / dimension));
        const lattice = grid(steps, dimension).map(point => point.coordinates.reduce((id, x, axis) =>
            id + Math.round(x * (width - 1) / Math.max(1, steps - 1)) * width ** axis, 0));
        for (const id of [...lattice, ...randomOrder(points.length, 17)]) {
            take(id);
            if (sampled.size === budget) break;
        }
    } else if (method === 'random') {
        randomOrder(points.length, seed).slice(0, budget).forEach(take);
    } else {
        let index = 0;
        const primes = [2, 3, 5];
        while (sampled.size < budget) {
            const id = primes.slice(0, dimension).reduce((total, p, axis) =>
                total + Math.floor(halton(index + 1, p) * width) * width ** axis, 0);
            index++;
            if (method === 'adaptive' && index % 2 === 0 && witnesses.size) {
                const frontier = [...new Set([...witnesses.values()].flatMap(row => row.ids.flatMap(neighbors)))];
                adaptiveChecks += frontier.length;
                const unexplored = frontier.find(point => !sampled.has(point));
                if (unexplored !== undefined) { take(unexplored); continue; }
            }
            take(id);
        }
    }
    return { method, seed, budget, calls, classes: discoveries.size, witnesses: witnesses.size, repeated, adaptiveChecks,
        selectionMs: +(performance.now() - start).toFixed(3), discoveries: [...discoveries],
        witnessRows: [...witnesses.values()] };
}

try {
    const reports = [];
    for (const [kind, width, dimension] of [['synthetic', 13, 2], ['d27', 13, 2], ['synthetic', 7, 3]]) {
        const points = grid(width, dimension);
        const start = performance.now(), outputs = [];
        for (const point of points) outputs.push(await evaluate(kind, point.coordinates));
        const engineMs = performance.now() - start;
        const get = id => outputs[id];
        const oracle = sampling(points, get, width, dimension, points.length, 'uniform', 0);
        const results = [];
        for (const budget of [25, 64]) {
            for (const method of ['uniform', 'random', 'halton', 'adaptive']) {
                for (const seed of method === 'random' ? [9, 31, 77, 201, 303] : [0]) {
                    results.push(sampling(points, get, width, dimension, budget, method, seed));
                }
            }
        }
        const views = new Set([...oracle.discoveries.map(([, id]) => id),
            ...oracle.witnessRows.flatMap(row => row.ids)]);
        const witnesses = [];
        for (const id of views) {
            assert.deepEqual(await evaluate(kind, points[id].coordinates), get(id), String(id));
            witnesses.push({ ...points[id], ...get(id) });
        }
        const rare = witnesses.find(row => row.categorical[1] === true);
        let rareExact;
        if (rare) {
            const values = rare.coordinates.map((value, axis) => dimension === 3 && axis < 2 ? value * 2 : value);
            const exact = await run({ op: 'analyze_conditions', mode: 'exact', documents: synthetic(values, 0),
                horizon: { maxDepth: 1 },
                goals: [{ name: 'observed spark', condition: { kind: 'occurs',
                    event: { kind: 'status_applied', actorId: 'a', statusId: 'spark' } } }] });
            rareExact = exact.statistics;
            assert.equal(rareExact.complete, true);
            assert.deepEqual(rareExact.success, { numerator: '1', denominator: '8' });
        }
        reports.push({ kind, width, dimension, points: points.length, engineMs: +engineMs.toFixed(1),
            engineCalls: oracle.calls, oracle, results, witnesses, rareExact });
    }
    console.log(JSON.stringify({ reports, nodeMaxRssKiB: process.resourceUsage().maxRSS }, null, 2));
} finally { runtime.close(); }
