import assert from 'node:assert/strict';
import { tactical } from './kifu-fixture.mjs';

export async function verifyObservations(browser, url, finished) {
    const page = await browser.newPage();
    try {
        await page.goto(url);
        const result = await page.evaluate(async ({ finished, tactical }) => {
            const { adjacentObservation, observationsAt, lastObservation, lineFrom, root, validChoice, effectiveMode } = await import('/src/simulator/kifu.ts');
            const { makeStore } = await import('/src/simulator/store.ts');
            const { WasmExecutionClient } = await import('/src/execution/client.ts');
            const equal = (actual, expected) => {
                if (JSON.stringify(actual) !== JSON.stringify(expected))
                    throw new Error(JSON.stringify({ actual, expected }));
            };
            let edges = 0;
            for (const tail of Object.keys(finished.nodes)) {
                const owners = [root, ...lineFrom(finished, tail).map(node => node.id)];
                const expected = owners.flatMap(owner => observationsAt(finished, owner).map((_, index) => ({ owner, index })));
                const actual = [];
                let cursor = { owner: root, index: 0 };
                while (cursor) {
                    actual.push(cursor);
                    const next = adjacentObservation(finished, tail, cursor, 1);
                    if (next) equal(adjacentObservation(finished, tail, next, -1), cursor);
                    cursor = next;
                    edges++;
                }
                equal(actual, expected);
                for (const owner of owners) {
                    const frames = observationsAt(finished, owner);
                    equal(lastObservation(finished, owner), { owner, index: frames.length - 1 });
                    equal(frames.filter(frame => frame.kind === 'decision').length <= 1, true);
                    if (frames.some(frame => frame.kind === 'decision')) equal(frames.at(-1).kind, 'decision');
                }
            }
            const handles = new Set();
            let maximum = 0, hold;
            const factory = (location) => {
                equal(location, 'wasm');
                const client = new WasmExecutionClient();
                return {
                    location,
                    close: async () => { handles.clear(); await client.close(); },
                    request: async request => {
                        if (request.op === 'release') {
                            equal(handles.delete(request.id), true);
                        } else if ('simulationId' in request || 'decisionId' in request) {
                            equal(handles.has(request.simulationId ?? request.decisionId), true);
                        }
                        if (hold && request.op === 'advance') await hold;
                        const reply = await client.request(request);
                        if (reply.response.ok) {
                            const data = reply.response.data;
                            if (data.simulationId) handles.add(data.simulationId);
                            if (data.decisionId) handles.add(data.decisionId);
                            maximum = Math.max(maximum, handles.size);
                        }
                        return reply;
                    }
                };
            };
            const storage = new Map();
            const saved = { getItem: key => storage.get(key), setItem: (key, value) => storage.set(key, value), removeItem: key => storage.delete(key) };
            const store = makeStore(saved, factory);
            const view = () => store.position(store.getState().record);
            const point = () => observationsAt(store.getState().record, view().cursor.owner).at(view().cursor.index);
            await store.start('prepare', [{ file: 'tactics.battle', source: tactical }]);
            let unblock;
            hold = new Promise(resolve => { unblock = resolve; });
            const late = store.advance();
            store.viewAt(root);
            const requested = view();
            unblock();
            hold = undefined;
            await late;
            equal(view(), requested);
            await store.completeView();
            equal(point().decision.actorId, 'a');
            const initial = store.getState().record;
            const opening = { skillId: 'opening', burstLevel: 0, targets: [] };
            equal(validChoice(point().decision, opening), true);
            equal(validChoice(point().decision, { ...opening, targets: ['b'] }), false);
            const beforeInvalid = view();
            await store.submit({ ...opening, targets: ['b'] });
            equal(Boolean(store.getState().error), true);
            equal(store.getState().record, initial);
            equal(view(), beforeInvalid);
            await store.restore({ ...initial, engine: 'older-engine' });
            equal(store.getState().error?.code, 'incompatible_engine');
            equal(store.getState().record, initial);
            equal(view(), beforeInvalid);
            equal(handles.size <= 1, true);
            await store.submit(opening, 'auto-once');
            const original = view().cursor.owner;
            equal(store.getState().record.nodes[original].action.selectedBy, 'auto');
            equal(store.getState().record.settings, initial.settings);
            await store.completeView();
            let random = 0x48ac;
            for (let iteration = 0; iteration < 63; iteration++) {
                random = (Math.imul(random, 1664525) + 1013904223) >>> 0;
                try {
                    const data = store.getState().record;
                    const choices = [root, ...Object.keys(data.nodes)];
                    if (iteration % 7 === 0) {
                        store.terminate();
                        store.viewAt(root);
                        await store.completeView();
                        equal(point().decision.actorId, 'a');
                    } else if (iteration % 7 === 1) {
                        await store.submit(opening);
                        await store.completeView();
                        equal(view().cursor.owner, original);
                    } else if (iteration % 7 === 2) {
                        store.viewAt(root);
                        await store.completeView();
                        await store.submit({ skillId: 'heal', burstLevel: 0, targets: ['a'] }, 'manual', true);
                        await store.completeView();
                        equal(point().decision.actorId, 'b');
                    } else if (iteration % 7 === 3) {
                        const alt = Object.values(data.nodes).find(node => node.action.skill === 'heal');
                        if (alt) await store.deleteBranch(alt.id);
                    } else if (iteration % 7 === 4) {
                        store.viewAt(choices[random % choices.length]);
                        await store.completeView();
                        const previous = view();
                        const settings = { ...data.settings, teams: { blue: 'auto' }, actors: { a: 'manual' } };
                        store.setSettings(settings);
                        equal(effectiveMode(settings, 'a', 'blue'), 'manual');
                        equal(effectiveMode(settings, 'ally', 'blue'), 'auto');
                        equal(view(), previous);
                        store.setSettings(data.settings);
                    } else {
                        store.move(random % 2 ? -1 : 1);
                        equal(store.getState().record, data);
                    }
                    equal(Boolean(point()), true);
                    equal(store.getState().record.initialCheck, initial.initialCheck);
                    equal(Boolean(store.getState().record.nodes[original]), true);
                    equal(store.getState().error, null);
                    equal(handles.size <= 1, true);
                } catch (error) { throw new Error('observation sequence seed 0x48ac iteration ' + iteration + ': ' + error.message); }
            }
            store.terminate();
            return { edges, maximum };
        }, { finished, tactical });
        assert(result.edges > 30);
        assert(result.maximum <= 3);
    } finally {
        await page.close();
    }
}
