import assert from 'node:assert/strict';
import { openAdvancedGoals, openAnalysis } from './workbench-nav.mjs';
import { santaDraft } from './verify-analysis-ui.mjs';

export async function verifyWorkbenchUi(browser, url, location = 'wasm') {
    const measurements = [];
    for (const viewport of [{width:1280,height:900}, {width:390,height:844}]) {
        const page = await browser.newPage({ viewport });
        page.setDefaultTimeout(15000);
        const button = name => page.getByRole('button', { name, exact: true });
        const screen = key => page.locator(`main[data-screen=${key}]`);
        const initial = santaDraft(true);
        await page.addInitScript(docs => sessionStorage.setItem('battlelab.workspace.v1', JSON.stringify({
            version:1, fixture:'', documents:docs, active:0, theme:'dark', last:null, branches:[]
        })), [{file:'empty.battle',source:''}]);
        try {
            await page.goto(url);
            await screen('builder').waitFor();
            if (location === 'server') {
                await button('설정').click();
                await page.getByLabel('실행 위치', { exact: true }).selectOption('server');
                await button('시나리오 빌더').click();
            }
            await page.getByLabel('초안 파일').setInputFiles({
                name: 'synthetic-workbench.json', mimeType: 'application/json', buffer: Buffer.from(JSON.stringify(initial))
            });
            await page.getByText(/초안을 열었습니다. 참가자 3명/).waitFor();
            await page.getByRole('button', {name:'정의 불러오기',exact:true}).click();
            await page.getByRole('dialog', {name:'콘텐츠 도감'}).waitFor();
            await page.keyboard.press('Escape');
            await button('콘텐츠 검증').click();
            await button('편성 검증').click();
            await page.getByText(/검증 완료 · 3개 객체/).waitFor();
            const measurement = await page.evaluate(() => ({
                width: document.documentElement.scrollWidth,
                builderHeight: Math.round(document.querySelector('.builder').getBoundingClientRect().height),
                visibleControls: [...document.querySelectorAll('.builder :is(button,input,select,textarea)')].filter(el => el.getClientRects().length).length
            }));
            assert.equal(measurement.width, viewport.width);
            assert.equal(await page.getByRole('region', {name:'편성 목표 분석'}).count(), 0);
            measurements.push({viewport, ...measurement});

            await openAnalysis(page);
            const goal = page.getByRole('region', {name:'편성 목표 분석'});
            await openAdvancedGoals(page);
            await goal.getByText('분석 조건 텍스트 (Analysis DSL)', {exact:true}).click();
            const text = goal.getByRole('textbox', {name:'분석 조건 텍스트',exact:true});
            await text.fill('GOAL "산타 S3 두 번" AT FINAL: COUNT SKILL "santa" USING "gifty-holiday" AS selected >= 2');
            await button('텍스트를 GUI에 적용').click();
            await button('목표 분석 실행').click();
            await goal.getByText('성공 1 경로', {exact:true}).waitFor();
            await openAnalysis(page, '장비 최적화');
            const gear = goal.getByText('장비 배정 최적화', {exact:true});
            await gear.click();
            await button('장비 가져오기').click();
            await page.getByRole('dialog', {name:'내 계정'}).waitFor();
            await page.keyboard.press('Escape');
            await page.waitForFunction(() => document.activeElement?.textContent === '장비 가져오기');
            await button('작업공간').click();
            await button('내 계정').click();
            await page.getByRole('dialog', {name:'내 계정'}).waitFor();
            await openAnalysis(page);
            assert.match(await text.inputValue(), /산타 S3 두 번/);
            await goal.getByText('성공 1 경로', {exact:true}).waitFor();
            await button('시나리오 빌더').click();
            await button('전투 시작').click();
            await page.getByTestId('unit-santa').waitFor();
        } finally { await page.close(); }
    }
    console.log(`Workbench Chromium (${location}):`, JSON.stringify(measurements));
}
