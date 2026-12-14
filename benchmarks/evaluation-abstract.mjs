import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

// Synthetic integer model. The middle attack band loses damage, and a large
// hit may trigger a reaction that drains AP before the win check.
const damage = attack => Math.floor(attack / 8) - (attack >= 24 && attack < 40 ? 3 : 0);
const attackerFirst = speed => speed >= 100;
const initial = ap => ({ ap, total: 0, reacted: false });
const target = 55;
const threshold = 5;

function round(state, hit, first) {
    let ap = state.ap, total = state.total, reacted = state.reacted;
    for (const actor of first ? ['attack', 'guard'] : ['guard', 'attack']) {
        if (actor === 'guard') {
            ap = Math.min(6, ap + 2);
        } else {
            const boosted = ap >= 4;
            if (boosted) ap -= 4;
            const inflicted = hit + (boosted ? 3 : 0);
            total += inflicted;
            if (inflicted >= threshold && ap >= 2) {
                reacted = true;
                ap -= 2;
            }
        }
    }
    return { ap, total, reacted };
}

const goal = state => state.reacted && state.total >= target;
const attacks = max => Array.from({ length: max - 7 }, (_, i) => i + 8);
const speeds = Array.from({ length: 41 }, (_, i) => 80 + i);
const resources = [0, 1, 2, 3, 4, 5, 6];

function enumerate(max, depth) {
    const results = new Map();
    let actions = 0;
    for (const attack of attacks(max)) {
        for (const speed of speeds) {
            for (const ap of resources) {
                let state = initial(ap);
                for (let step = 0; step < depth; step++) {
                    state = round(state, damage(attack), attackerFirst(speed));
                    actions += 2;
                }
                results.set([attack, speed, ap].join(','), state);
            }
        }
    }
    return { results, actions };
}

function bands(values, signature) {
    const groups = [];
    for (const value of values) {
        const key = signature(value);
        const last = groups.at(-1);
        if (last?.key === key) last.hi = value;
        else groups.push({ lo: value, hi: value, key });
    }
    return groups;
}

const cells = max => bands(attacks(max), damage).flatMap(attack =>
    bands(speeds, attackerFirst).flatMap(speed =>
        resources.map(ap => ({ attack, speed, ap, size: (attack.hi - attack.lo + 1) * (speed.hi - speed.lo + 1) }))));

function classify(state, hitMax, remaining) {
    if (goal(state)) return true;
    if (state.total + (hitMax + 3) * remaining < target) return false;
    if (!state.reacted && (remaining === 0 || hitMax + 3 < threshold)) return false;
    if (remaining === 0) return false;
    return undefined;
}

function evaluateCells(input, depth, { early = false, merge = false } = {}) {
    let actions = 0, hits = 0, skipped = 0;
    const tables = Array.from({ length: depth }, () => new Map());
    const rows = input.map(({ attack, speed, ap, size }) => {
        const hit = attack.key, first = speed.key;
        let state = initial(ap);
        for (let step = 0; step < depth; step++) {
            if (early) {
                const fixed = classify(state, hit, depth - step);
                if (fixed !== undefined) {
                    skipped += 2 * (depth - step);
                    return { verdict: fixed, size };
                }
            }
            const table = tables[step];
            const key = merge ? [hit, first, state.ap, state.total, state.reacted].join(',') : '';
            if (merge && table.has(key)) {
                state = table.get(key);
                hits++;
            } else {
                state = round(state, hit, first);
                actions += 2;
                if (merge) table.set(key, state);
            }
        }
        return { verdict: goal(state), state, size };
    });
    const peakEntries = tables.reduce((total, table) => total + table.size, 0);
    return { rows, actions, hits, skipped, peakEntries };
}

function bounds(attackBand, order, aps, depth) {
    // Powerset of (AP, event flag), joined with an inclusive damage interval
    // per key. The input hit may vary at each step in this interpretation.
    const hitValues = [...new Set(attackBand.map(damage))];
    const hitMax = Math.max(...hitValues);
    let states = new Map(aps.map(ap => [ap * 2, { lo: 0, hi: 0 }]));
    let transitions = 0, classifications = 0;
    for (let step = 0; step <= depth; step++) {
        const remaining = depth - step;
        const known = [...states].map(([key, { lo, hi }]) => {
            const ap = Math.floor(key / 2), reacted = key % 2 === 1;
            const lower = classify({ ap, reacted, total: lo }, hitMax, remaining);
            const upper = classify({ ap, reacted, total: hi }, hitMax, remaining);
            return lower === upper ? lower : undefined;
        });
        if (known.every(value => value === true) || known.every(value => value === false)) {
            classifications++;
            if (remaining > 0) return { verdict: known[0], transitions, classifications, stop: step };
        }
        if (!remaining) break;
        const next = new Map();
        for (const [key, interval] of states) {
            const state = { ap: Math.floor(key / 2), total: 0, reacted: key % 2 === 1 };
            for (const first of order) {
                for (const hit of hitValues) {
                    const reached = round(state, hit, first);
                    const nextKey = reached.ap * 2 + Number(reached.reacted);
                    const prior = next.get(nextKey);
                    const lo = interval.lo + reached.total, hi = interval.hi + reached.total;
                    next.set(nextKey, prior ? { lo: Math.min(lo, prior.lo), hi: Math.max(hi, prior.hi) } : { lo, hi });
                    transitions++;
                }
            }
        }
        states = next;
    }
    const outcomes = [...states];
    const lo = Math.min(...outcomes.map(([, range]) => range.lo));
    const hi = Math.max(...outcomes.map(([, range]) => range.hi));
    const yes = outcomes.some(([key, range]) => key % 2 === 1 && range.hi >= target);
    const no = outcomes.some(([key, range]) => key % 2 === 0 || range.lo < target);
    return { verdict: !yes ? false : !no ? true : null, lo, hi, transitions, classifications, stop: depth };
}

function measure(run) {
    run();
    const ms = [];
    let result;
    for (let sample = 0; sample < 5; sample++) {
        result = undefined;
        const start = performance.now();
        result = run();
        ms.push(performance.now() - start);
    }
    ms.sort((a, b) => a - b);
    return { result, medianMs: ms[2], minMs: ms[0], maxMs: ms[4] };
}

function experiment(max, depth) {
    const oracle = measure(() => enumerate(max, depth));
    const partition = measure(() => cells(max));
    const variants = [
        ['partition', {}], ['merge', { merge: true }],
        ['early', { early: true }], ['combined', { early: true, merge: true }],
    ].map(([mode, options]) => {
        const { result, ...timing } = measure(() => evaluateCells(partition.result, depth, options));
        result.rows.forEach((row, i) => {
            const { attack, speed, ap } = partition.result[i];
            for (let a = attack.lo; a <= attack.hi; a++) {
                for (let s = speed.lo; s <= speed.hi; s++) {
                    const expected = oracle.result.results.get([a, s, ap].join(','));
                    assert.equal(row.verdict, goal(expected));
                    if (row.state) assert.deepEqual(row.state, expected);
                }
            }
        });
        const { rows, ...work } = result;
        return { mode, ...timing, ...work, accepted: rows.filter(row => row.verdict).reduce((sum, row) => sum + row.size, 0) };
    });

    // Mixed boxes deliberately keep correlations between order and immutable
    // attack abstract. Check each concrete terminal witness against its box.
    const boxes = [];
    for (let lo = 8; lo <= max; lo += 16) {
        const hi = Math.min(lo + 15, max);
        const { result, ...timing } = measure(() =>
            bounds(attacks(hi).slice(lo - 8), [false, true], resources, depth));
        let accepted = 0, count = 0;
        for (let attack = lo; attack <= hi; attack++) {
            for (const speed of speeds) {
                for (const ap of resources) {
                    const expected = oracle.result.results.get([attack, speed, ap].join(','));
                    if (result.lo !== undefined) assert(expected.total >= result.lo && expected.total <= result.hi);
                    if (result.verdict !== null) assert.equal(result.verdict, goal(expected));
                    accepted += Number(goal(expected));
                    count++;
                }
            }
        }
        // An unweighted single witness is a heuristic for the box, never a proof.
        const midpoint = oracle.result.results.get([Math.floor((lo + hi) / 2), 100, 3].join(','));
        boxes.push({ attack: [lo, hi], ...timing, ...result, count, accepted,
            heuristicAtMidpoint: goal(midpoint), oracleAcceptanceRate: accepted / count });
    }
    return { max, depth, inputs: oracle.result.results.size, oracleMs: oracle.medianMs,
        oracleActions: oracle.result.actions, partitionMs: partition.medianMs,
        cells: partition.result.length, variants, boxes };
}

assert(damage(24) < damage(23));
assert.notDeepEqual(round(initial(3), 5, true), round(initial(3), 5, false));
assert(round(initial(2), 5, true).ap < round(initial(2), 4, true).ap);
const cases = [[40, 4], [80, 4], [80, 12], [160, 24]].map(([max, depth]) => experiment(max, depth));
assert(cases.some(row => row.boxes.some(box => box.verdict === null)));
assert(cases.some(row => row.boxes.some(box => box.stop < row.depth)));
function specSpaceControl() {
    const source = new URL('./results/spec-space-search.json', import.meta.url);
    const { observedSpeed, frontier } = JSON.parse(readFileSync(source, 'utf8'));
    assert.equal(frontier.length, 390);
    const grouped = new Map();
    const rows = frontier.flatMap(({ stats: [speed, attack] }) => resources.map(ap => {
        const hit = damage(attack), first = speed >= observedSpeed;
        const key = [hit, first, ap].join(',');
        if (!grouped.has(key)) grouped.set(key, { attack: { key: hit }, speed: { key: first }, ap, size: 0 });
        grouped.get(key).size++;
        return { hit, first, ap, key };
    }));
    const inputs = [...grouped.values()];
    const indices = new Map([...grouped.keys()].map((key, index) => [key, index]));
    return [4, 12].map(depth => {
        const full = measure(() => rows.map(({ hit, first, ap }) => {
            let state = initial(ap);
            for (let step = 0; step < depth; step++) state = round(state, hit, first);
            return state;
        }));
        const batch = measure(() => evaluateCells(inputs, depth));
        const early = measure(() => evaluateCells(inputs, depth, { early: true }));
        rows.forEach(({ key }, index) => {
            const i = indices.get(key);
            assert.deepEqual(batch.result.rows[i].state, full.result[index]);
            assert.equal(early.result.rows[i].verdict, goal(full.result[index]));
        });
        return { depth, speedThreshold: observedSpeed, frontierRows: frontier.length, cases: rows.length,
            cells: inputs.length, accepted: full.result.filter(goal).length,
            full: { actions: 2 * rows.length * depth, ms: full.medianMs },
            batch: { actions: batch.result.actions, ms: batch.medianMs },
            early: { actions: early.result.actions, ms: early.medianMs } };
    });
}

const specSpace = specSpaceControl();
console.log(JSON.stringify({ node: process.version, platform: process.platform, arch: process.arch,
    peakRssBytes: process.resourceUsage().maxRSS * 1024, samples: 5, cases, specSpace }, null, 2));
