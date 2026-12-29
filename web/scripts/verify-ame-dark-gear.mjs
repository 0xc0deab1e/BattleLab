import assert from 'node:assert/strict';
import { loadLibrary, withManifest } from './library-assets.mjs';

export async function verifyAmeDarkGear(native, wasm) {
    return withManifest(async schema => {
        const { resolver, files } = await loadLibrary(schema);
        const documents = resolver.resolve(['outerplane/mystic-sage-ame']).map(({ pack, entry }) => ({
            file: schema.documentName(pack, entry.file),
            source: files.get(schema.assetPath(pack, entry.file)).toString('utf8'),
        }));
        assert(documents.some(d => d.file.includes('equipment/mystic-sage-ame-ee.battle')));
        async function compare(request) {
            const host = await native(request), browser = await wasm(request);
            assert(host.ok, JSON.stringify(host.error));
            assert(browser.ok, JSON.stringify(browser.error));
            const { engine: _native, ...hostData } = host.data;
            const { engine: _wasm, ...browserData } = browser.data;
            assert.deepEqual(browserData, hostData);
            return hostData;
        }
        const witness = `(unit witness (stats (speed 1) (max_hp 100000) (defense 0))
            (skill hold (input_targets none)))`;
        const actor = gear => `(fighter a mystic-sage-ame blue (growth 3) (gauge 100)
            (attack 1000) (critical_rate 0%) (damage_increase 0%) ${gear})`;
        for (const [gear, damage] of [
            ['', 1440], ['(equipment mystic-sage-ame-ee)', 1684],
            ['(equipment (mystic-sage-ame-ee (enhancement 10)))', 1771],
            ['(equipment (mystic-sage-ame-ee (enhancement 10)) mystic-sage-ame-ee-plus10)', 1771],
        ]) {
            const source = `${witness}(scenario (seed 41) (max_turns 1) ${actor(gear)}
                (fighter d witness red (element dark)) (fighter l witness red (element light))
                (act a sacred-paw))`;
            const result = await compare({ op: 'batch', documents: [...documents, { file: 'ame-dark-gear.battle', source }] });
            const hp = id => result.state.units.find(unit => unit.id === id).hp;
            assert.deepEqual([hp('d'), hp('l')], [100000 - damage, 98800]);
        }
        const source = `${witness}(scenario (seed 41) (max_turns 1)
            ${actor('(equipment (mystic-sage-ame-ee (enhancement 10)) mystic-sage-ame-ee-plus10)')}
            (fighter d witness red (element dark)) (act a repent d))`;
        const exact = await compare({
            op: 'analyze_conditions', mode: 'exact', horizon: { maxDepth: 1 },
            documents: [...documents, { file: 'ame-dark-gear-exact.battle', source }],
            goals: [{ name: 'dark target damage', condition: {
                kind: 'compare', operator: 'lte', value: 100000 - 2000 - 1918,
                metric: { kind: 'state', field: 'hp', actorId: 'd' },
            } }],
        });
        assert.deepEqual(exact.statistics.success, { numerator: '1', denominator: '1' });
        return 'Ame dark gear Native/WASM Seed and Exact agree';
    });
}
