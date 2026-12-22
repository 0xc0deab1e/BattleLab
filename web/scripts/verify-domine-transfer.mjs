import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

export async function verifyDomineTransfer(native, wasm) {
    const pack = new URL('../../content/packs/outerplane/', import.meta.url);
    const registration = JSON.parse(await readFile(new URL('registrations/gnosis-domine.json', pack), 'utf8'));
    const unit = registration.entries.find(entry => entry.id === 'gnosis-domine');
    const files = [unit.file, ...unit.dependencies.map(ref => `statuses/${ref.split('/')[1]}.battle`)];
    const production = await Promise.all(files.map(async file => ({
        file, source: await readFile(new URL(file, pack), 'utf8'),
    })));
    async function compare(request) {
        const host = await native(request);
        const browser = await wasm(request);
        assert(host.ok, JSON.stringify(host.error));
        assert(browser.ok, JSON.stringify(browser.error));
        const { engine: hostEngine, ...hostData } = host.data;
        const { engine: browserEngine, ...browserData } = browser.data;
        assert.deepEqual(browserData, hostData);
        return hostData;
    }

    for (const [level, skill, target, expectedMass] of [
        [3, 'fading-light', ' e', { numerator: '1', denominator: '5' }],
        [5, 'return-to-origin', '', { numerator: '3', denominator: '4' }],
    ]) {
        // Synthetic parties for the official 4/7 transfer rule, with two possible recipients.
        const source = `
            (status test-first (category buff) (duration owner_turn_end 4))
            (status test-second (category buff) (duration owner_turn_end 3))
            (unit donor (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none))
              (passive (trigger setup entered_battle owner 1 (each self (apply test-first) (apply test-second)))))
            (unit idle (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
            (scenario (seed 17) (max_turns 1)
              (fighter u gnosis-domine blue (gauge 100) (critical_rate 0%) (levels (${skill} ${level})))
              (fighter ally idle blue)
              (fighter e donor red) (fighter f donor red)
              (act u ${skill}${target}))
        `;
        const documents = [...production, { file: 'domine-transfer.battle', source }];
        const seeded = await compare({ op: 'batch', documents });
        assert(seeded.events.some(event => event.kind === 'status_removed' &&
            ['test-first', 'test-second'].includes(event.data.statusId)));
        const exact = await compare({
            op: 'analyze_conditions', mode: 'exact', horizon: { maxDepth: 1 }, documents,
            goals: [{ name: 'ally receives first', condition: {
                kind: 'compare', operator: 'eq', value: 1,
                metric: { kind: 'state', field: 'status_count', actorId: 'ally', statusId: 'test-first' },
            } }],
        });
        assert.deepEqual(exact.statistics.success, expectedMass, skill);
    }
    return 'Domine S1 and S3 fixed Seed/Exact agree on Native and WASM';
}
