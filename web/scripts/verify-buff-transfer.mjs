import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

export async function verifyBuffTransfer(native, wasm) {
    const data = response => {
        assert(response.ok, JSON.stringify(response.error));
        return response.data;
    };
    const comparable = ({ engine, ...result }) => result;
    const run = async request => {
        const result = data(await native(request));
        if (wasm) assert.deepEqual(comparable(data(await wasm(request))), comparable(result));
        return result;
    };
    const buffBattle = await run({ op: 'batch', documents: [{ file: 'transferred-buff.battle', source: `
        (status boon (category buff) (duration owner_turn_end 4))
        (unit caster (stats (speed 120) (max_hp 100))
          (skill cast (input_targets enemies 1)
            (effect grant (targets chosen (apply boon 8)))
            (effect change (targets chosen (steal_buff boon)))))
        (unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
        (scenario (seed 0) (max_turns 1) (fighter a caster red (gauge 100))
          (fighter b dummy blue) (act a cast b))
    ` }] });
    const buffEvents = buffBattle.events.filter(event => event.kind === 'status_applied' || event.kind === 'status_removed');
    assert.deepEqual(buffEvents.map(event => event.kind), ['status_applied', 'status_removed', 'status_applied']);
    assert.equal(buffEvents[1].data.reason, 'Transferred');
    assert.equal(buffBattle.state.drawCount, '0');
    const buffScope = await run({ op: 'batch', documents: [{ file: 'buff-scope.battle', source: `
(status first (category buff) (duration owner_turn_end 3) (stacking add_stacks 3))
(status second (category buff) (duration owner_turn_end 4))
(status locked (category buff) (dispellable false))
(status special (category unique))
(unit caster (stats (speed 100) (max_hp 100))
  (skill cast (input_targets enemies 1)
    (effect give (each chosen (apply first 7) (apply first 7) (apply second 4) (apply locked) (apply special)))
    (effect take (targets chosen (steal_random_buffs 2)))))
(unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 13) (max_turns 1) (fighter a caster red (gauge 100)) (fighter b dummy blue) (act a cast b))
    ` }] });
    const randomTransfers = buffScope.events.filter(event => event.kind === 'status_removed' && event.data.reason === 'Transferred');
    assert.deepEqual(randomTransfers.map(event => event.data.statusId).sort(), ['first', 'second']);
    const moved = randomTransfers.find(event => event.data.statusId === 'first').data.status;
    assert.equal(moved.stacks, 2);
    assert.equal(moved.remainingTurns, 3);
    assert.equal(buffScope.state.drawCount, '1');

    const file = 'c-buff-all.battle';
    const source = await readFile(new URL(`../../tests/BattleLab.Dsl.Tests/fixtures/${file}`, import.meta.url), 'utf8');
    const documents = [{ file, source }];
    const all = await run({ op: 'batch', documents });
    const transfers = all.events.filter(event => event.kind === 'status_removed' && event.data.reason === 'Transferred');
    assert.deepEqual(transfers.map(({ data }) => [data.statusId, data.status.sourceId, data.status.remainingTurns]),
        [['first', 'b', 3], ['second', 'b', 4], ['third', 'c', null]]);
    assert.equal(all.state.drawCount, '0');

    const exact = { op: 'diagnose_analysis', mode: 'exact', depth: 1, documents,
        goals: ['first', 'second', 'third'].map(statusId =>
            ({ name: statusId, event: 'status_applied', actorId: 'a', statusId })) };
    const certain = await run({ ...exact, budget: { maxSplits: 0 } });
    assert.deepEqual(certain.statistics.success, { numerator: '1', denominator: '1' });
    assert.deepEqual(certain.statistics.unexplored, { numerator: '0', denominator: '1' });

    // A single explicit activation gate controls both transfers from b.
    const attemptedSource = source
        .replace('(targets enemies (steal_all_buffs))', '(each chosen (attempt buff_steal 50% ignore check (steal_all_buffs)))')
        .replace('(act a cast d)', '(act a cast b)');
    const singleTarget = { ...exact, goals: exact.goals.slice(0, 2) };
    const attempted = await run({ ...singleTarget, documents: [{ file, source: attemptedSource }] });
    assert.deepEqual(attempted.statistics.success, { numerator: '1', denominator: '2' });
    assert.deepEqual(attempted.statistics.failure, { numerator: '1', denominator: '2' });
    const randomRoute = attempted.counterexamples[0].replay.route.filter(step => step.kind === 'random');
    assert.equal(randomRoute.length, 1);
    assert.equal(randomRoute[0].outcome, false);

    const resistedSource = attemptedSource.replace('50% ignore check', '50% normal check')
        .replace('(unit pair (stats (speed 1) (max_hp 100))', '(unit pair (stats (speed 1) (max_hp 100) (resilience 100))');
    const resisted = await run({ ...singleTarget, documents: [{ file, source: resistedSource }] });
    assert.deepEqual(resisted.statistics.success, { numerator: '1', denominator: '4' });

    const immuneSource = attemptedSource.replace('(status locked (category buff) (dispellable false))',
        '(status locked (category buff) (dispellable false) (immunity buff_steal))');
    const immune = await run({ ...singleTarget, documents: [{ file, source: immuneSource }], budget: { maxSplits: 0 } });
    assert.deepEqual(immune.statistics.failure, { numerator: '1', denominator: '1' });
}
