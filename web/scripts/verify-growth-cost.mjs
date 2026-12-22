import assert from 'node:assert/strict';
import { chromium } from 'playwright';
import { createServer } from 'vite';
import { growthTable, projectGrowth, remainingCost, skillInvestmentCost } from '../src/scenario-builder/growthCost.ts';

const manual = count => ({ item:{ id:'101', name:{ kr:'합성 교본' } }, count });
const skill = [{ level:2, gold:100, manuals:[manual(2)] }, { level:3, gold:200, manuals:[manual(4)] }];
const raw = { xpCurve:[0,9,27], affinityCurve:[0,10,30],
    limitBreak:{ 1:[], 2:[], 3:[{fromLevel:100,toLevel:105,pieces:50,gold:5000}] },
    skillUpgrade:{ 1:[], 2:[], 3:skill }, specialEquip:{ ee:[], talisman:[] }, fusion:[] };
const table = growthTable.parse(raw);
assert.deepStrictEqual(projectGrowth(table,'skill',1,3,'3','').map(x=>x.count), [300,6]);
assert.deepStrictEqual(projectGrowth(table,'skill',2,3,'3','').map(x=>x.count), [200,4]);
assert.deepStrictEqual(projectGrowth(table,'level',2,3,'3','').map(x=>x.count), [18]);
assert.deepStrictEqual(projectGrowth(table,'limit',100,105,'3','').map(x=>x.count), [50,5000]);
assert.throws(()=>projectGrowth(table,'limit',100,110,'3',''));
assert.throws(()=>projectGrowth(table,'ee',0,1,'3',''));
assert.equal(remainingCost(300,''),undefined);
assert.equal(remainingCost(300,'90'),210);
const costs = skillInvestmentCost(table, '3', [
    { id:'s1', from:1, to:4 }, { id:'s3', from:2, to:3 }, { id:'s2', to:3 },
]);
assert.deepEqual(costs.known.map(item => [item.id, item.count]), [['gold',500],['101',10]]);
assert.deepEqual(costs.missing, ['s1 Lv 4 비용 미확인','s2 기준 단계 미확인']);
assert.deepEqual(skillInvestmentCost(undefined, '3', [{ id:'s1', from:1, to:2 }]).known, []);
assert.deepEqual(skillInvestmentCost(table, '', [{ id:'s1', from:1, to:2 }]).known, []);
const duplicate = growthTable.parse({ ...raw, skillUpgrade:{ ...raw.skillUpgrade, 3:[...skill, skill[0]] } });
assert.equal(skillInvestmentCost(duplicate, '3', [{ id:'s1', from:1, to:3 }]).missing.length, 1);

if (process.argv.includes('--browser')) {
    const server = await createServer({ publicDir:process.env.BATTLELAB_WEB_PUBLIC, server:{host:'127.0.0.1',port:0,hmr:false,watch:null} });
    await server.listen();
    let browser;
    try {
        browser = await chromium.launch({ executablePath:process.env.BATTLELAB_CHROMIUM });
        const page = await browser.newPage();
        await page.goto(server.resolvedUrls.local[0]);
        await page.getByRole('button',{name:'내 계정',exact:true}).click();
        await page.getByText('성장 재료·골드 계산',{exact:true}).click();
        await page.getByLabel('성장 표 JSON').setInputFiles({ name:'synthetic-growth.json',mimeType:'application/json',buffer:Buffer.from(JSON.stringify(raw)) });
        await page.getByLabel('목표 단계').fill('3');
        await page.getByText('골드 300 필요',{exact:false}).waitFor();
        await page.getByLabel('골드 보유량').fill('90');
        await page.getByText('부족량 210',{exact:false}).waitFor();
    } finally {
        await browser?.close();
        await server.close();
    }
}
console.log('Growth cost projections verified');
