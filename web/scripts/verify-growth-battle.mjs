import assert from 'node:assert/strict';
import { chromium } from 'playwright';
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
const host = await browserHost(fileURLToPath(new URL('../', import.meta.url)), true);
let browser;
try {
    await host.listen();
    browser = await chromium.launch({ executablePath:process.env.BATTLELAB_CHROMIUM });
    const page = await browser.newPage({viewport:{width:1280,height:900}});
    const button = (name, root = page) => root.getByRole('button', {name, exact:true});
    const field = (name, root = page) => root.getByLabel(name, {exact:true});
    await page.goto(host.resolvedUrls.local[0]);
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
    assert(six.damage > baseline.damage, JSON.stringify({baseline,six}));
    assert(sixLv5.damage > six.damage, JSON.stringify({six,sixLv5}));
    assert(aer.name.includes('아에르 가상 확보') && aer.name.includes('가상 전투 설정'));
    assert(aer.damage > 0 && aer.damage !== baseline.damage, JSON.stringify(aer));
    await button('기준과 A/B 비교',results).last().click();
    await page.getByText('최초 행동 순서 차이:',{exact:false}).waitFor();
    console.log(JSON.stringify({baseline,six,sixLv5,aer}));
} finally { await browser?.close(); await host.close(); }
