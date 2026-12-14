import assert from 'node:assert/strict';

// 40 requested: 10 transferred, 3 absorbed, 8 actually lost by victim, 19 overkill.
const fixture = `
(status shield (interceptor incoming 10 (shield)))
(status guard (interceptor other_ally_incoming 5 (share 1/4)))
(unit lead (stats (speed 100) (max_hp 100))
  (skill strike (slot 1) (input_targets enemies 1)
    (effect hit (targets chosen (damage 40)))
    (effect contact (targets enemies (attack_contact)))
    (effect heal (targets self (heal 50)))
    (effect spend (targets self (spend_hp 5)))
    (effect take-extra-turn (targets self (extra_turn))))
  (skill spare (slot 2) (input_targets none))
  (skill aid (slot 3) (input_targets none)
    (effect heal (targets other_allies (heal 50)))
    (effect revive (targets (life enemies dead) (revive 30)))))
(unit victim (stats (speed 70) (max_hp 100))
  (skill wait (input_targets none))
  (passive (trigger defend entered_battle owner 1 (targets self (apply shield 3)))))
(unit protector (stats (speed 80) (max_hp 100))
  (skill wait (input_targets none))
  (passive (trigger guard-team entered_battle owner 1 (targets self (apply guard))))
  (passive (trigger restore skill_used enemy 1 (targets self (heal 9)))))
(scenario (seed 42) (max_turns 2)
    (fighter a lead blue (gauge 95) (hp 80))
    (fighter d lead blue (hp 95))
    (fighter b victim red (hp 8))
    (fighter c protector red (hp 70))
    (act a strike b)
    (act a aid))
`;
const file = 'combat-contributions.battle';

export async function verifyCombatContributions(browser, url, native, setup = async () => {}) {
    const request = { op: 'batch', documents: [{ file, source: fixture }] };
    const result = await native(request);
    assert(result.ok, JSON.stringify(result.error));
    const events = result.data.events;
    const resolved = events.filter(event => event.kind === 'damage_resolved').map(({data}) => data);
    assert.deepEqual(resolved.map(row => [row.context.actorId, row.context.targetId, row.hpLost]), [['a','b',8],['a','c',10]]);
    assert.equal(resolved[0].absorbed, 3);
    assert.equal(resolved[0].overkill, 19);
    assert(resolved[1].context.transfer);
    assert.deepEqual(events.filter(event => event.kind === 'healed').map(({data}) => [data.targetId,data.after-data.before]), [
        ['a',20],['c',9],['d',5]
    ]);
    assert(events.some(event => event.kind === 'hp_cost_paid'));
    assert(events.some(event => event.kind === 'revived' && event.data.targetId === 'b'));
    assert(events.some(event => event.kind === 'effect_activated' && event.data.action.actorId === 'c'));

    const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.addInitScript(doc => sessionStorage.setItem('battlelab.workspace.v1', JSON.stringify({
        version: 1, fixture: '', documents: [doc], active: 0, theme: 'dark', last: null, branches: []
    })), request.documents[0]);
    await setup(page);

    const area = page.getByTestId('combat-contributions');
    const toggle = area.locator('summary', { hasText: '전투 기여도' });
    const button = name => page.getByRole('button', { name, exact: true });
    const workerIdle = () => page.locator('#status').getByText('실행 가능', {exact: true}).waitFor();
    const metric = area.getByLabel('공통 지표');
    const position = area.getByLabel('기보 관측 지점');
    const total = id => area.locator(`[data-contribution-actor="${id}"] strong`).textContent();
    async function seek(label) {
        const index = await position.locator('option').filter({ hasText: label }).getAttribute('value');
        await position.selectOption(index);
    }
    try {
        await page.goto(url);
        await page.getByRole('button', { name: '전투 시뮬레이터', exact: true }).click();
        await button('고급 DSL 편집').click();
        await page.locator('#batch').click();
        await workerIdle();
        await toggle.click();
        await area.getByText(/일괄 실행에는 중간 시각이 없어/).waitFor();
        assert.equal(await area.locator('svg').count(), 0);
        assert.equal(await total('a'), '≥ 18');

        await page.locator('#prepare').click();
        await workerIdle();
        await button('다음 단계').click();
        await page.getByRole('radio', {name:'strike', exact:true}).check();
        await page.locator('[data-target-id=b]').check();
        await button('행동 제출').click();
        await workerIdle();
        await page.getByTestId('playback-position').getByText(/추가|정산|행동 직전/).waitFor();
        if (!await page.getByRole('radio', {name:'aid', exact:true}).isEnabled()) await button('다음 단계').click();
        await page.getByRole('radio', {name:'aid', exact:true}).check();
        await button('행동 제출').click();
        await workerIdle();
        if (!(await toggle.evaluate(element => element.parentElement.open))) await toggle.click();

        await seek(/행동 완료 · lead · 아군 1 \/ aid/);
        await page.getByTestId('playback-position').getByText(/aid/).waitFor();
        const charts = area.locator('svg');
        assert.equal(await charts.count(), 2);
        for (const attr of ['data-end-time', 'data-max-hp'])
            assert.equal(await charts.nth(0).getAttribute(attr), await charts.nth(1).getAttribute(attr));
        assert.notEqual(await charts.first().getAttribute('data-end-time'), '0');
        const observers = await position.locator('option').allTextContents();
        const strike = observers.find(row => row.includes('lead · 아군 1 / strike') && row.includes('행동 완료'));
        const aid = observers.find(row => row.includes('lead · 아군 1 / aid') && row.includes('행동 완료'));
        assert(strike && aid);
        assert.equal(strike.split(' · ')[0], aid.split(' · ')[0], 'extra turn must retain elapsed time');
        assert.notEqual(strike.split(' · ')[1], aid.split(' · ')[1], 'same-time checkpoints remain separately selectable');
        assert.equal(await total('a'), '≥ 18');

        await area.locator('[data-contribution-actor=a] input').uncheck();
        assert.equal(await area.locator('[data-series="a"]').count(), 0);
        assert.equal(await total('a'), '≥ 18', 'hiding a series does not change the ledger');
        await area.locator('[data-contribution-actor=a] input').check();
        await metric.selectOption('received');
        assert.equal(await total('b'), '≥ 8');
        assert.equal(await total('c'), '≥ 10');

        await metric.selectOption('healed');
        assert.equal(await total('a'), '≥ 25', '20 effective, then 5 effective; no duplicate from hp_changed or cost');
        assert.equal(await total('d'), '≥ 0', 'attribute ally healing to the caster, not the recipient');
        assert.equal(await total('c'), '≥ 0', 'non-skill healing cannot be credited speculatively');
        await area.getByText(/출처 미확정 회복 9 HP/).waitFor();
        await seek(/행동 완료 · lead · 아군 1 \/ strike/);
        assert.equal(await total('a'), '20', 'do not include future observations at a matching timestamp');
        assert.equal(await area.getByText(/출처 미확정 회복/).count(), 0);
        // Select the decision before both original actions; create a real sibling and switch between them.
        await position.selectOption(await position.locator('option').filter({hasText: /행동 직전/}).first().getAttribute('value'));
        assert.equal(await total('a'), '0');
        await page.getByRole('radio', {name:'spare', exact:true}).check();
        await button('행동 제출').click();
        await workerIdle();
        await metric.selectOption('dealt');
        assert.equal(await total('a'), '0');
        assert.equal(await area.getByText(/미산정 공격 접촉/).count(), 0);
        await page.getByRole('region', {name:'전투 기보'}).locator('.kifu-action').filter({hasText:'strike'}).click();
        await workerIdle();
        assert.equal(await total('a'), '≥ 18');
    } finally { await page.close(); }
    assert.deepEqual(errors, []);
    console.log('Combat contributions: capped HP, transfer, shield, overkill, unknown damage, scoped ally healing, non-healing revival/HP cost, and exact kifu cursor verified');
}
