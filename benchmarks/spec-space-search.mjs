import assert from 'node:assert/strict';

// Synthetic units: flat SPD/ATK/DEF, then additive rate basis points.
const zero = [0, 0, 0, 0, 0, 0];
const sum = (left, right) => left.map((x, i) => x + right[i]);
const key = state => [state.fast, state.cost, state.mask, ...state.raw].join(',');
const empty = { fast: 0, cost: 0, mask: 0, raw: zero, count: 1n, witness: [] };

function fixture(size, limit, sets = [0, 1]) {
    const slots = Array.from({ length: size }, (_, slot) => {
        const mains = slot % 2 === 0
            ? [[4, 0, 0, 0, 0, 0], [0, 8, 0, 0, 0, 0]]
            : [[0, 0, 7, 0, 0, 0], [0, 0, 0, 0, 800, 0]];
        return mains.flatMap((main, mainIndex) => sets.flatMap(fast => {
            const rows = [];
            for (let speed = 0; speed <= limit; speed++) {
                for (let attack = 0; attack <= limit - speed; attack++) {
                    for (let defense = 0; defense <= limit - speed - attack; defense++) {
                        // A slot cannot combine the flat defense main with defense sub.
                        if (main[2] > 0 && defense > 0) continue;
                        const rare = mainIndex === 1 && fast === 1 && speed === limit;
                        rows.push({ fast, cost: speed + attack + defense, mask: rare ? 1 : 0,
                            raw: sum(main, [speed * 3, attack * 5, defense * 4, 0, 0, 0]),
                            choice: [slot, mainIndex, fast ? 'speed' : 'attack', speed, attack, defense] });
                    }
                }
            }
            return rows;
        }));
    });
    return { slots, maxCost: size * limit - 1 };
}

function extend(state, option, maxCost) {
    const cost = state.cost + option.cost;
    if (cost > maxCost || (state.mask & option.mask) !== 0) return null;
    return { cost, fast: state.fast + option.fast, mask: state.mask | option.mask,
        raw: sum(state.raw, option.raw), count: state.count, witness: [...state.witness, option.choice] };
}

function settle(raw, fast, slots) {
    const base = [103, 119, 83], growth = [7, 11, 4];
    const set = [Math.floor(fast / 2) * 750, Math.floor((slots - fast) / 2) * 1000, 0];
    return base.map((value, i) => Math.floor((value + growth[i] + raw[i]) * (10000 + raw[i + 3] + set[i]) / 10000));
}

function timed(run) {
    const start = performance.now();
    const result = run();
    return { ...result, ms: +(performance.now() - start).toFixed(3) };
}

function solve(problem, algorithm, maximum = Infinity, target) {
    const { slots, maxCost } = problem;
    const suffix = Array.from({ length: slots.length + 1 }, () => zero);
    for (let i = slots.length - 1; i >= 0; i--) {
        const maxima = zero.map((_, j) => Math.max(...slots[i].map(row => row.raw[j])));
        suffix[i] = sum(maxima, suffix[i + 1]);
    }
    const results = new Map(), layers = [];
    let checked = 0, pruned = 0, complete = true;
    function record(state) {
        const stats = settle(state.raw, state.fast, slots.length);
        if (target && !target.every((x, i) => x === null || stats[i] >= x)) return;
        const id = [...stats, state.cost].join(',');
        const previous = results.get(id);
        if (previous) {
            previous.count += state.count;
            if (previous.witnesses.length < 2 && previous.witnesses.every(row => String(row) !== String(state.witness))) {
                previous.witnesses.push(state.witness);
            }
        } else results.set(id, { stats, cost: state.cost, count: state.count, witnesses: [state.witness] });
    }
    function tick() {
        if (checked === maximum) { complete = false; return false; }
        checked++;
        return true;
    }
    function visit(state, i) {
        if (target && algorithm === 'bound') {
            const upper = sum(state.raw, suffix[i]);
            // Credit both full sets simultaneously. This is pessimistic for pruning and safe for nonnegative stats.
            upper[3] += Math.floor(slots.length / 2) * 750;
            upper[4] += Math.floor(slots.length / 2) * 1000;
            const maxima = settle(upper, 0, 0);
            if (target.some((x, j) => x !== null && x > maxima[j])) { pruned++; return; }
        }
        if (i === slots.length) { record(state); return; }
        for (const option of slots[i]) {
            if (!tick()) return;
            const next = extend(state, option, maxCost);
            if (next) visit(next, i + 1);
            if (!complete) return;
        }
    }
    if (algorithm === 'compressed') {
        let layer = new Map([[key(empty), empty]]);
        for (const options of slots) {
            const next = new Map();
            for (const state of layer.values()) {
                for (const option of options) {
                    if (!tick()) break;
                    const child = extend(state, option, maxCost);
                    if (!child) continue;
                    const prior = next.get(key(child));
                    if (prior) prior.count += child.count;
                    else next.set(key(child), child);
                }
                if (!complete) break;
            }
            if (!complete) break;
            layer = next;
            layers.push(layer.size);
        }
        if (complete) for (const child of layer.values()) record(child);
    } else visit(empty, 0);
    return { results, checked, pruned, complete, layers,
        verdict: results.size ? 'witness' : complete ? 'infeasible' : 'budget_exhausted' };
}

const brief = ({ results, ...metrics }) => ({ ...metrics, statBudgetPairs: results.size });
const signature = results => [...results].map(([k, row]) => [k, String(row.count)]).sort();
const small = fixture(3, 2);
const full = timed(() => solve(small, 'enumerate'));
const compressed = timed(() => solve(small, 'compressed'));
assert.deepEqual(signature(compressed.results), signature(full.results));

const rows = [...full.results.values()];
const maxima = zero.slice(0, 3).map((_, i) => Math.max(...rows.map(row => row.stats[i])));
assert(rows.every(row => maxima.some((cap, i) => row.stats[i] < cap)));
const impossible = timed(() => solve(small, 'bound', Infinity, maxima));
const impossibleOracle = timed(() => solve(small, 'enumerate', Infinity, maxima));
assert.deepEqual(signature(impossible.results), signature(impossibleOracle.results));
assert.equal(impossible.verdict, 'infeasible');
assert.equal(solve(small, 'bound', 1, maxima).verdict, 'budget_exhausted');
for (const target of [[132, null, null], [130, 150, 95], [null, 160, 100]]) {
    const bounded = solve(small, 'bound', Infinity, target);
    assert.deepEqual(signature(bounded.results), signature(solve(small, 'enumerate', Infinity, target).results));
}
const observedSpeed = 132;
const possible = rows.filter(row => row.stats[0] === observedSpeed);
assert(possible.length > 0);
const support = possible.find(row => row.witnesses.length === 2);
assert(support);
const range = (rows, i) => [Math.min(...rows.map(row => row.stats[i])), Math.max(...rows.map(row => row.stats[i]))];
const setComparison = [0, 1].map(fast => {
    const exclusive = [...solve(fixture(3, 2, [fast]), 'compressed').results.values()];
    const matches = exclusive.filter(row => row.stats[0] >= observedSpeed);
    return { set: fast ? 'speed' : 'attack', speed: range(exclusive, 0), minimumOptionCost: matches.length
        ? Math.min(...matches.map(row => row.cost)) : null,
        attack: matches.length ? range(matches, 1) : null, defense: matches.length ? range(matches, 2) : null };
});
const frontier = rows.filter(row => !rows.some(other =>
    other.cost <= row.cost && other.stats.every((v, i) => v >= row.stats[i])
    && (other.cost < row.cost || other.stats.some((v, i) => v > row.stats[i]))));
const scaling = [[4, 2], [5, 2], [6, 2], [6, 3]].map(([slots, options]) => {
    const problem = fixture(slots, options);
    return { slots, options, rawCartesian: String(problem.slots.reduce((n, slot) => n * BigInt(slot.length), 1n)),
        ...brief(timed(() => solve(problem, 'compressed', 2_000_000))) };
});
console.log(JSON.stringify({ node: process.version, full: brief(full), compressed: brief(compressed),
    independentMaxima: maxima, jointMaxima: brief(impossible), jointOracle: brief(impossibleOracle),
    observedSpeed, conditional: [1, 2].map(i => range(possible, i)), setComparison,
    minimumOptionCost: Math.min(...possible.map(row => row.cost)), alternative: { ...support, count: String(support.count) },
    frontier: frontier.map(({ stats, cost }) => ({ stats, cost })), scaling, processMaxRssKiB: process.resourceUsage().maxRSS }, null, 2));
