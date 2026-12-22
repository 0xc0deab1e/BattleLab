import { openAnalysis } from './workbench-nav.mjs';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

const fixture = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8'));
// Numeric (not quoted) account IDs intentionally exceed JS safe integer limits.
const bigWeapon = '18446744073709551610';
const bigOwner = '18446744073709551611';
const inventory = fixture.inventory.files.map(doc => ({ ...doc, source: doc.source
    .replace(/("ItemUID":)301(?=[,}])/g, (_all, key) => key + bigWeapon)
    .replace(/("CharUID":)101(?=[,}])/g, (_all, key) => key + bigOwner) }));

const participant = (id, definition, team, stats, levels = {}) =>
    ({ id, definition, team, stats, element: '', levels, equipment: [], immunity: [], restrictions: [] });
const draft = { version: 1, seed: '77', limit: '1', teams: ['blue', 'red'],
    libraryRoots: ['outerplane/santa-sweetheart-luna', 'outerplane/delta', 'synthetic/reserve', 'outerplane/talisman-mages-charm'],
    participants: [
        participant('santa', 'santa-sweetheart-luna', 'blue', { speed: '200', gauge: '90', ap: '120', growth: '5' }),
        participant('delta', 'delta', 'blue', { gauge: '90' }),
        participant('foe', 'reserve', 'red', { speed: '224', max_hp: '20000', gauge: '90' })
    ], actions: [{ actor: 'santa', skill: 'santas-spree', burst: '0', targets: '' }] };

export async function verifyGearUi(browser, url, native, init, location = "wasm") {
    const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
    if (init) await init(page);
    const buttons = (name, root = page) => root.getByRole('button', {name, exact:true});
    const field = (name, root = page) => root.getByLabel(name, {exact:true});
    const panel = page.getByRole('region', { name:'장비 배정 최적화' });
    const payload = rows => rows.map(doc => ({ name:doc.file, mimeType:'application/json', buffer:Buffer.from(doc.source) }));
    async function download(name) {
        const pending = page.waitForEvent('download');
        await buttons(name, panel).click();
        return JSON.parse(await readFile(await (await pending).path(), 'utf8'));
    }
    try {
        await page.goto(url);
        if (location === "server") {
            await buttons('설정').click();
            await field('실행 위치').selectOption('server');
            await page.getByRole('checkbox', {name:'계정 원본 및 인벤토리를 실행 서버로 보내기 허용', exact:true}).check();
        }
        await buttons('시나리오 빌더').click();
        await field('초안 파일').setInputFiles({ name:'d29.json', mimeType:'application/json', buffer:Buffer.from(JSON.stringify(draft)) });
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        await buttons('콘텐츠 검증').click();
        await buttons('편성 검증').click();
        await page.getByText(/검증 완료 · 3개 객체/).waitFor();
        await buttons('보유에서 추가').click();
        await page.getByText('OUTERPLANE 계정 가져오기', {exact:true}).click();
        await field('정적 테이블').setInputFiles(payload(inventory.filter(doc => !/^(user_|synchro)/.test(doc.file))));
        await field('계정 JSON').setInputFiles(payload(inventory.filter(doc => /^(user_|synchro)/.test(doc.file))));
        await field('이 탭에서 장비 인벤토리도 불러오기 (자동 저장하지 않음)').check();
        await buttons('스탯 조립').click();
        await field('보유 캐릭터').waitFor();
        await buttons('가져오기 닫기').click();
        await page.locator('.participant-order button').filter({ has: page.locator('[title="santa"]') }).click();
        const spec = page.locator('details[aria-label="유효 스펙 비교"]');
        await spec.getByText('유효 스펙 비교 (계정 기준)', { exact: true }).click();
        await field('스펙 비교 교체할 보유 장비', spec).selectOption('302');
        await field('스펙 비교 가상 유효 레벨', spec).fill('120');
        await buttons('계정과 가상 스펙 비교', spec).click();
        const previews = spec.getByRole('region', { name: '유효 스펙 비교 결과' });
        await previews.getByText('현재 장착 · 스냅샷의 현재 장착', { exact: true }).waitFor();
        await previews.getByText('선택 장비 재배정 · 보유 장비 구성 확인', { exact: true }).waitFor();
        await previews.getByText('가상 캐릭터 성장 · 확인된 제약 위반', { exact: true }).waitFor();
        assert.match(await page.getByTestId('generated-dsl').textContent(), /\(speed 200\)/, 'The preview does not change the draft');
        await openAnalysis(page, '스탯 역탐색');
        const goal = page.getByRole('region', { name: '편성 목표 분석' });
        await field('분석 목표', goal).selectOption('count');
        await field('목표 참가자', goal).selectOption('santa');
        await field('목표 스킬', goal).selectOption('santas-spree');
        await field('비교 조건', goal).selectOption('gte');
        await field('기준값', goal).fill('1');
        await field('직접 행동 깊이', goal).fill('1');
        await goal.locator('summary').getByText('스탯 역탐색', { exact: true }).click();
        const inverse = goal.getByRole('region', { name: '스탯 역탐색', exact: true });
        await field('변수 1 참가자', inverse).selectOption('santa');
        await field('변수 1 스탯', inverse).selectOption('speed');
        await field('변수 1 후보', inverse).fill('230, 250');
        await buttons('역탐색 실행', inverse).click();
        const tuples = inverse.getByRole('table', { name: '역탐색 후보' });
        await tuples.getByRole('button', { name: /^230 ·/ }).click();
        await inverse.getByText(/같은 장비 구성으로 선택 축 모두 일치 · 현재 장착/).waitFor();
        await tuples.getByRole('button', { name: /^250 ·/ }).click();
        await inverse.getByText(/함께 만족하는 보유 구성을 찾지 못했습니다/).waitFor();
        await openAnalysis(page, '장비 최적화');
        await page.getByText('장비 배정 최적화', {exact:true}).click();
        await buttons('현재 목표를 장비 제약으로 복사', panel).click();
        await field('분석 목표', goal).selectOption('checkpoint');
        await field('비교 참가자', goal).selectOption('santa');
        await field('비교 수치', goal).selectOption('ap');
        await field('기준값', goal).fill('200');
        await field('santa 보유 캐릭터', panel).selectOption(bigOwner);
        await field('delta 보유 캐릭터', panel).selectOption('102');
        await field('다른 캐릭터의 장착 장비 재배정 허용', panel).check();
        await buttons('교체 슬롯 추가', panel).click();
        await buttons('교체 슬롯 추가', panel).click();
        await field('슬롯 2 참가자', panel).selectOption('delta');
        await panel.getByText('장비 후보 자동 제안', { exact: true }).click();
        await field('장비 제안 상한', panel).fill('1');
        await field('현재 장착자', panel).selectOption('unequipped');
        const proposal = panel.getByRole('list', { name: '장비 제안 미리보기' });
        assert.equal(await proposal.getByRole('listitem').count(), 1, 'The equipped baseline stays even when excluded by filters');
        await buttons('이 슬롯의 선택을 제안으로 교체', panel).click();
        await field('현재 장착자', panel).selectOption('');
        await field('장비 6 · 정의 201', panel).check();
        await buttons('슬롯 1 후보 1개', panel).click();
        await field('장비 1 · 정의 201', panel).check();
        await buttons('교체 슬롯 추가', panel).click();
        await field('슬롯 3 종류', panel).selectOption('talisman');
        await field('빈 슬롯 후보', panel).check();
        await buttons('교체 슬롯 추가', panel).click();
        await field('슬롯 4 참가자', panel).selectOption('delta');
        await field('슬롯 4 종류', panel).selectOption('talisman');
        await field('장비 5 · 정의 95083', panel).check();
        await field('장비 목적함수', panel).selectOption('attack');
        await field('장비 행동 정책', panel).selectOption('priorities');
        await field('배정 평가 한도', panel).fill('1');
        await buttons('장비 배정 탐색', panel).click();
        await panel.getByText(/합법 배정 6 · 평가 1 · 미탐색 5 · 중복 배정 제외 10/).waitFor();
        await panel.getByText(/최적성 미증명/).waitFor();
        await field('배정 평가 한도', panel).fill('6');
        await buttons('장비 배정 탐색', panel).click();
        await panel.getByText(/선택한 후보 범위에서 최적성 증명/).waitFor();
        const summary = await download('장비 결과 JSON 내보내기');
        assert.equal(summary.redacted, true);
        assert.equal(summary.request.inventory, undefined);
        for (const secret of [bigWeapon,bigOwner,'user_character.json','user_item.json'])
            assert(!JSON.stringify(summary).includes(secret), 'Default export excludes ' + secret);
        assert.equal(summary.result.candidates[summary.result.bestIndex].stats.santa.speed,'230');
        assert.equal(summary.result.baseline.specEvidence.santa.status, 'SnapshotEquipped');
        assert(summary.result.candidates.some(candidate => Object.values(candidate.specEvidence).some(row => row.status === 'SnapshotInventory')));
        assert(summary.result.candidates.some(candidate => candidate.verdict !== 'success' && candidate.objective?.numerator === '173'),
            'Greater attack does not override failure of the AP/initiative goal');
        await field(/계정 원본·전체 인벤토리/, panel).check();
        const full = await download('계정 원본 포함 재현 JSON 내보내기');
        assert.equal(full.redacted, false);
        const replay = await native(full.request);
        assert(replay.ok, JSON.stringify(replay.error));
        const stripEngine = ({engine, ...value}) => { assert(engine); return value; };
        assert.deepEqual(stripEngine(replay.data), stripEngine(full.result));
        const transfer = full.result.candidates.findIndex(row => row.assignment.some(assignment =>
            assignment.slot === 'weapon' && assignment.characterId === '102' && assignment.itemId === bigWeapon));
        assert(transfer >= 0);
        await field('평가 배정', panel).selectOption(String(transfer));
        await buttons('선택한 장비 배정 적용', panel).click();
        await page.waitForFunction(() => document.querySelector('[data-testid=generated-dsl]')?.textContent.includes('(speed 218)'));
        await buttons('원래 장비 편성으로 복귀', panel).click();
        assert.match(await page.getByTestId('generated-dsl').textContent(), /\(speed 200\)/);
        await field('평가 배정', panel).selectOption(String(full.result.bestIndex));

        await buttons('선택한 장비 배정 적용', panel).click();
        await page.waitForFunction(() => document.querySelector('[data-testid=generated-dsl]')?.textContent.includes('(speed 230)'));
        assert.match(await page.getByTestId('generated-dsl').textContent(), /talisman-mages-charm/);
        await buttons('적용 편성으로 전투 실행', panel).click();
        await page.getByTestId('unit-santa').waitFor();
        await buttons('시나리오 빌더').click();
        await page.locator('.participant-order button').filter({ has: page.locator('[title="santa"]') }).click();
        await page.getByText('가상 스탯 변경', { exact: true }).click();
        await page.getByText('고급 가상 스탯', { exact: true }).click();
        await field('가상 관통력').fill('17%');
        await openAnalysis(page, '장비 최적화');
        await panel.getByText(/연결된 참가자에 가상 스탯이 있습니다/).waitFor();
        assert(await buttons('장비 배정 탐색', panel).isDisabled());
        await buttons('시나리오 빌더').click();
        await buttons('가상 관통력 원복').click();
        await openAnalysis(page, '장비 최적화');
        assert(await buttons('장비 배정 탐색', panel).isEnabled());
        await buttons('원래 장비 편성으로 복귀', panel).click();
        assert.match(await page.getByTestId('generated-dsl').textContent(), /\(speed 200\)/);
        assert(!String(await page.getByTestId('generated-dsl').textContent()).includes(bigWeapon));
        await field('장비 목적함수', panel).selectOption('min_changes');
        await buttons('장비 배정 탐색', panel).click();
        await panel.getByText(/점수는 현재 장착 배정에서/).waitFor();
        const minimum = await download('장비 결과 JSON 내보내기');
        assert.equal(minimum.result.candidates[minimum.result.bestIndex].objective.numerator, '0');
        await buttons('선택한 장비 배정 적용', panel).click();
        await page.waitForFunction(() => document.querySelector('[data-testid=generated-dsl]')?.textContent.includes('(speed 230)'));
        await buttons('원래 장비 편성으로 복귀', panel).click();
        assert.match(await page.getByTestId('generated-dsl').textContent(), /\(speed 200\)/);
        await field('장비 목적함수', panel).selectOption('damage');
        await field('피해 출처', panel).selectOption('a:santa');
        await field('피해 대상', panel).selectOption('t:red');
        await buttons('장비 배정 탐색', panel).click();
        await panel.getByText(/실행한 목적함수:.*누적 HP 피해 기대값 최대화/).waitFor();
        const ranked = await download('장비 결과 JSON 내보내기');
        assert.deepEqual(ranked.request.objective, { kind: 'damage', direction: 'maximize',
            metric: { kind: 'damage', source: { actorId: 'santa' }, target: { teamId: 'red' } } });
        assert(ranked.result.candidates[ranked.result.bestIndex].objective);
        await buttons('슬롯 1 후보 2개', panel).click();
        await field('장비 1 · 정의 201', panel).uncheck();
        assert(await buttons('선택한 장비 배정 적용', panel).isDisabled(), 'An edited candidate set cannot apply a previous result');
        console.log('D29 Chromium gear allocation, optimization proof, privacy, Native parity, and apply/undo passed');
    } finally { await page.close(); }
}
