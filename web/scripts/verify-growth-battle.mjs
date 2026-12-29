import assert from 'node:assert/strict';
import { chromium } from 'playwright';
import { readFile } from 'node:fs/promises';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { browserHost } from './execution-hosts.mjs';

const participant = (id, definition, team, stats, levels = {}) =>
    ({ id, definition, team, stats, levels, element: '', equipment: [], immunity: [], restrictions: [] });
const draft = { version: 1, seed: '77', limit: '3', teams: ['blue', 'red'],
    libraryRoots: ['outerplane/santa-sweetheart-luna', 'synthetic/reserve'],
    participants: [
        // Synthetic base attack 500 × 1.28 for 5++; compare 6★ × 1.30.
        participant('santa', 'santa-sweetheart-luna', 'blue',
            { speed:'200', attack:'640', growth:'5', critical_rate:'0%', gauge:'100' }),
        participant('foe', 'reserve', 'red', { speed:'1', max_hp:'50000' }),
    ],
    actions: [
        { actor:'santa', skill:'gifty-holiday', burst:'0', targets:'foe' },
        { actor:'santa', skill:'santas-spree', burst:'0', targets:'' },
        { actor:'santa', skill:'santa-cannon', burst:'0', targets:'foe' },
    ] };
export async function verifySkillInvestmentUi(browser, url, location = 'server') {
    const page = await browser.newPage({viewport:{width:1280,height:900}});
    try {
        const button = (name, root = page) => root.getByRole('button', {name, exact:true});
        const field = (name, root = page) => root.getByLabel(name, {exact:true});
        const manual = count => ({ item:{ id:'101', name:{ kr:'합성 교본' } }, count });
        const raw = { xpCurve:[], affinityCurve:[], limitBreak:{ 1:[], 2:[], 3:[] },
            skillUpgrade:{ 1:[], 2:[], 3:[{ level:2, gold:100, manuals:[manual(2)] },
                { level:3, gold:200, manuals:[manual(4)] }, { level:4, gold:300, manuals:[manual(6)] }] },
            specialEquip:{ ee:[], talisman:[] }, fusion:[] };
        await page.goto(url);
        const batches = [];
        const recordBatch = request => {
            if (request.method() === 'POST' && request.url().includes('/execute/')) batches.push(request.postData() ?? '');
        };
        page.on('request', recordBatch);
        await button('설정').click();
        await field('실행 위치').selectOption(location);
        await button('시나리오 빌더').click();
        const dose = { ...draft, limit:'1', actions: draft.actions.slice(0, 1) };
        await field('초안 파일').setInputFiles({name:'synthetic-skill-investment.json',mimeType:'application/json',buffer:Buffer.from(JSON.stringify(dose))});
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        await button('콘텐츠 검증').click();
        const panel = page.locator('details[aria-label="성장 전투 비교"]');
        await panel.getByText('성장·장비의 전투 결과 비교', {exact:true}).click();
        await button('현재 편성을 기준으로 고정',panel).click();
        await panel.getByText('스킬 강화 투자 대안 만들기', {exact:true}).click();
        for (const level of ['2','4']) {
            await field('기프티 홀리데이 투자 목표',panel).selectOption(level);
            await field('대안 이름',panel).fill('투자 Lv ' + level);
            await button('스킬 투자 대안 담기',panel).click();
        }
        await button('같은 조건으로 전투 비교',panel).click();
        const results = panel.getByRole('region',{name:'성장 전투 비교 결과'});
        await results.waitFor();
        const row = name => results.getByRole('row').filter({hasText:name});
        const readDamage = async name => Number((await row(name).locator('td').nth(1).innerText()).split(' (')[0].replaceAll(',',''));
        const [base, two, four] = await Promise.all(['기준 ·','투자 Lv 2','투자 Lv 4'].map(readDamage));
        assert(base > 0 && two > base && four > two, JSON.stringify({base,two,four}));
        await row('투자 Lv 4').getByText('전체 비용 미확인',{exact:true}).waitFor();
        assert.equal(await field('기프티 홀리데이 강화').inputValue(), '');
        const load = table => field('스킬 성장 표 JSON',panel).setInputFiles({name:'synthetic-costs.json',
            mimeType:'application/json',buffer:Buffer.from(JSON.stringify(table))});
        await load(raw);
        await panel.getByText('입력 파일: synthetic-costs.json',{exact:true}).waitFor();
        await field('스킬 비용 표 등급',panel).selectOption('3');
        await row('투자 Lv 4').getByText('전체 비용 미확인',{exact:true}).waitFor();
        await field('확인한 성장 표 버전',panel).fill('합성 테스트');
        await row('투자 Lv 2').getByText(/골드 100 필요 · 부족량 미확인/).waitFor();
        await row('투자 Lv 4').getByText(/합성 교본 12 필요 · 부족량 미확인/).waitFor();
        await field('합성 교본 보유량',panel).fill('3');
        await field('골드 보유량',panel).fill('250');
        await row('투자 Lv 2').getByText(/골드 100 필요 · 부족량 0/).waitFor();
        await row('투자 Lv 4').getByText(/골드 600 필요 · 부족량 350/).waitFor();
        await row('투자 Lv 4').getByText(/합성 교본 12 필요 · 부족량 9/).waitFor();
        await button('같은 조건으로 전투 비교',panel).click();
        await row('투자 Lv 4').getByText(/골드 600 필요 · 부족량 350/).waitFor();
        assert.equal(await readDamage('투자 Lv 4'), four);
        await load({ ...raw, skillUpgrade:{ ...raw.skillUpgrade, 3:raw.skillUpgrade[3].filter(x => x.level !== 3) } });
        await field('확인한 성장 표 버전',panel).fill('합성 테스트 · 누락');
        await row('투자 Lv 4').getByText('전체 비용 미확인',{exact:true}).waitFor();
        await row('투자 Lv 4').getByText(/골드 400 확인된 소계/).waitFor();
        assert.equal(await field('기프티 홀리데이 강화').inputValue(), '');
        assert(batches.every(payload => !payload.includes('합성 교본') && !payload.includes('synthetic-costs.json')));
        assert(location === 'server' ? batches.length > 0 : batches.length === 0);
        return { base, two, four, costMissing:true, originalLevel:1 };
    } finally { await page.close(); }
}

export async function verifyGrowthBattleUi(browser, url) {
    console.log('Skill investment HTTP Native', await verifySkillInvestmentUi(browser, url));
    const page = await browser.newPage({viewport:{width:1280,height:900}});
    try {
        const button = (name, root = page) => root.getByRole('button', {name, exact:true});
        const field = (name, root = page) => root.getByLabel(name, {exact:true});
        await page.goto(url);
        await button('설정').click();
        await field('실행 위치').selectOption('server');
        await button('시나리오 빌더').click();
        await field('초안 파일').setInputFiles({name:'growth-battle.json',mimeType:'application/json',buffer:Buffer.from(JSON.stringify(draft))});
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        await button('콘텐츠 검증').click();
        const panel = page.locator('details[aria-label="성장 전투 비교"]');
        await panel.getByText('성장·장비의 전투 결과 비교', {exact:true}).click();
        await button('현재 편성을 기준으로 고정',panel).click();
        await field('초월 단계').selectOption('6');
        await  page.getByLabel(/^공격력선택 /).fill('650');
        await field('대안 이름',panel).fill('6성');
        await button('현재 캐릭터를 대안에 담기',panel).click();
        await field('기프티 홀리데이 강화').selectOption('5');
        await field('대안 이름',panel).fill('6성 + 궁극기 Lv5');
        await button('현재 캐릭터를 대안에 담기',panel).click();
        await field('가상 교체 캐릭터',panel).selectOption('aer');
        await button('가상 교체 설정',panel).click();
        await panel.getByText(/가상 교체는 계정 장비를 옮기지 않습니다/).waitFor();
        await field('대안 이름',panel).fill('아에르 가상 확보');
        await button('현재 캐릭터를 대안에 담기',panel).click();
        await panel.getByRole('alert').getByText(/스킬이 없습니다/).waitFor();
        await page.getByText('일괄 실행용 행동 계획 3개', {exact:true}).click();
        await field('행동 1 스킬').fill('gone-surfing');
        await field('행동 2 스킬').fill('to-the-beach');
        await field('행동 2 대상').fill('foe');
        await field('행동 3 스킬').fill('whatever');
        await button('현재 캐릭터를 대안에 담기',panel).click();
        await button('같은 조건으로 전투 비교',panel).click();
        const results = panel.getByRole('region',{name:'성장 전투 비교 결과'});
        await results.waitFor();
        const outputs = (await results.locator('tbody tr').all()).map(async row => ({
            name:await row.locator('th').innerText(),
            damage:Number((await row.locator('td').nth(1).innerText()).replaceAll(',','')),
        }));
        const [baseline, six, sixLv5, aer] = await Promise.all(outputs);
        assert(baseline.damage > 0);
        assert.equal(await results.getByLabel('평가 당시 모델 적용 범위').count(),4);
        await results.getByLabel('평가 당시 모델 적용 범위').first().getByText(/아군 확인된 미지원 효과 확인 불가/).waitFor();
        assert(six.damage > baseline.damage, JSON.stringify({baseline,six}));
        assert(sixLv5.damage > six.damage, JSON.stringify({six,sixLv5}));
        assert(aer.name.includes('아에르 가상 확보') && aer.name.includes('가상 전투 설정'));
        assert(aer.damage > 0 && aer.damage !== baseline.damage, JSON.stringify(aer));
        await button('기준과 A/B 비교',results).last().click();
        await page.getByText('최초 행동 순서 차이:',{exact:false}).waitFor();
        console.log(JSON.stringify({baseline,six,sixLv5,aer}));

        // Same-definition speed change with no automatic action reorder.
        // All start gauges default to zero; speed 230 vs 200 flips at 170 vs 200.
        const order = { ...draft, limit:'2', libraryRoots:['outerplane/aer'], participants:[
            participant('ally','aer','blue',{ speed:'230', max_hp:'50000', attack:'15' }),
            participant('foe','aer','red',{ speed:'200', max_hp:'50000', attack:'15' }),
        ], actions:[
            { actor:'ally', skill:'whatever', targets:'foe', burst:'0' },
            { actor:'foe', skill:'whatever', targets:'ally', burst:'0' },
        ] };
        await button('시나리오 빌더').click();
        await field('초안 파일').setInputFiles({name:'growth-order.json',mimeType:'application/json',buffer:Buffer.from(JSON.stringify(order))});
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        await button('콘텐츠 검증').click();
        if (await panel.getAttribute('open') === null)
            await panel.getByText('성장·장비의 전투 결과 비교', {exact:true}).click();
        await button('현재 편성을 기준으로 고정',panel).click();
        const stats = page.getByText('고급 전투 스탯',{exact:true});
        if (await stats.locator('xpath=..').getAttribute('open') === null) await stats.click();
        await page.getByLabel(/^속도선택 /).fill('170');
        async function captureNamed(name) {
            await field('대안 이름',panel).fill(name);
            await button('현재 캐릭터를 대안에 담기',panel).click();
        }
        await captureNamed('B0 기존 행동');
        const actionEditor = page.getByText('일괄 실행용 행동 계획 2개',{exact:true});
        if (await actionEditor.locator('xpath=..').getAttribute('open') === null) await actionEditor.click();
        async function setActor(n, actor) {
            await field('행동 '+n+' 객체').selectOption(actor);
            await field('행동 '+n+' 스킬').fill('whatever');
            await field('행동 '+n+' 대상').fill(actor==='foe' ? 'ally' : 'foe');
        }
        await setActor(1,'foe');
        await setActor(2,'ally');
        await panel.getByRole('checkbox',{name:'현재 행동 계획을 대안에 사용'}).check();
        await captureNamed('B1 수동 순서');
        // Illegal candidate follows the right first actor but attempts its turn twice.
        // This subsequent edit must not alter the earlier B1 capture.
        await setActor(2,'foe');
        await captureNamed('B2 잘못된 순서');

        await button('같은 조건으로 전투 비교',panel).click();
        await results.waitFor();
        const row = name => results.getByRole('row').filter({hasText:name});
        await row('B0 기존 행동').getByText('실행 실패',{exact:false}).waitFor();
        await row('B2 잘못된 순서').getByText('실행 실패',{exact:false}).waitFor();
        for (const name of ['B0 기존 행동','B2 잘못된 순서']) {
            await row(name).getByText('실패 원인',{exact:true}).click();
            await row(name).getByText(/Action order mismatch/).waitFor();
        }
        await row('B1 수동 순서').getByText(/성장·장비 \+ 별도 행동 계획/).waitFor();
        assert.match(await row('기준 ·').locator('td').first().innerText(), /^ally ·/);
        assert.match(await row('B1 수동 순서').locator('td').first().innerText(), /^foe ·/);
        assert.equal(await button('기준과 A/B 비교',results).count(),1);
        await button('기준과 A/B 비교',row('B1 수동 순서')).click();
        const comparison = page.getByRole('region',{name:'전투 실행 비교'});
        async function assertFirstActors() {
            await comparison.getByRole('note').filter({hasText:'성장·장비와 행동 계획을 함께 바꾼 비교입니다.'}).waitFor();
            const download = page.waitForEvent('download');
            await button('실행 비교 JSON 내보내기',comparison).click();
            const exported = JSON.parse(await readFile(await (await download).path(),'utf8'));
            assert.equal(exported.basis,'growth_and_plan');
            assert.equal(exported.comparison.firstOrder.ordinal,1);
            assert.equal(exported.comparison.firstOrder.left.value.data.actorId,'ally');
            assert.equal(exported.comparison.firstOrder.right.value.data.actorId,'foe');
        }
        await assertFirstActors();

        // Persist and reopen the completed comparison through the local workspace,
        // not the transient candidate authoring UI.
        await button('작업공간').click();
        const workspace = page.getByRole('region',{name:'저장 작업공간'});
        await field('저장할 자료',workspace).selectOption('comparison');
        await field('새 작업 이름',workspace).fill('선턴 장비와 행동 계획');
        await button('현재 작업 저장',workspace).click();
        await button('선턴 장비와 행동 계획',workspace).waitFor();
        await page.reload();
        await button('작업공간').click();
        await button('선턴 장비와 행동 계획',workspace).click();
        await button('원본 작업 열기',workspace).click();
        await assertFirstActors();
        console.log(JSON.stringify({baselineFirst:'ally', alternateFirst:'foe', samePlanRejected:true, illegalPlanRejected:true, workspaceReopen:true}));
    } finally { await page.close(); }
}

if (resolve(process.argv[1] ?? '') === fileURLToPath(import.meta.url)) {
    const host = await browserHost(fileURLToPath(new URL('../', import.meta.url)), true);
    let browser;
    try {
        await host.listen();
        browser = await chromium.launch({ executablePath:process.env.BATTLELAB_CHROMIUM });
        const url = host.resolvedUrls.local[0];
        if (process.argv.includes('--skill-investment-both')) {
            const native = await verifySkillInvestmentUi(browser, url);
            const wasm = await verifySkillInvestmentUi(browser, url, 'wasm');
            assert.deepEqual(wasm, native);
            console.log('Skill investment HTTP Native = Chromium WASM', native);
        } else await verifyGrowthBattleUi(browser, url);
    } finally { await browser?.close(); await host.close(); }
}
