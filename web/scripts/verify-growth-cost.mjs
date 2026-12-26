import assert from 'node:assert/strict';
import { chromium } from 'playwright';
import { createServer } from 'vite';
import { growthTable, projectGrowth, remainingCost, skillInvestmentCost, specialInvestmentCost, confirmedSpecialInvestment, confirmedSpecialInvestments, combinedInvestmentCost } from '../src/scenario-builder/growthCost.ts';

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

const equipment = growthTable.parse({ ...raw, specialEquip: {
    ee:[{ level:1, gold:50, materials:[manual(1)] }, { level:3, gold:150, materials:[manual(2)] }],
    talisman:[{ level:1, gold:75, materials:[manual(3)] }]
} });
const special = specialInvestmentCost(equipment, { kind:'ee', from:0, to:3 });
assert.deepEqual(special.known.map(({id,count}) => [id,count]), [['gold',200],['101',3]]);
assert.deepEqual(special.missing, ['전용장비 +2 비용 미확인']);
assert.deepEqual(specialInvestmentCost(equipment, { kind:'talisman', from:0, to:1 }).known.map(x => x.count), [75,3]);
assert.deepEqual(specialInvestmentCost(undefined, { kind:'ee', from:0, to:1 }).known, []);
const ee = { definitionId:17, slot:'exclusive', stars:6, enhancement:0, breakthrough:0 };
const up = { ...ee, enhancement:10 };
const ranks = { test:{ stars:6, enhancement:0 } }, ranked = { test:{ stars:6, enhancement:10 } };
const check = (inventory, after = up, newRank = ranked, effects = ['test','test-plus10']) =>
    confirmedSpecialInvestment('ee', 10, inventory, [ee], [after], ranks, newRank, [], ['test'], effects);
assert.deepEqual(check([ee]), {kind:'ee',from:0,to:10});
assert.equal(check([{...ee,enhancement:null}]), undefined);
assert.equal(check([ee,ee]), undefined);
assert.equal(check([ee], {...up,definitionId:18}), undefined);
assert.equal(check([ee], up, {test:{stars:5,enhancement:10}}), undefined);
assert.equal(check([ee], {...up,breakthrough:1}), undefined);
assert.equal(check([ee], up, ranked, ['test','test-plus10','other']), undefined);

const talisman = { definitionId:18, slot:'talisman', stars:6, enhancement:0, breakthrough:0 };
const both = (after = [up, {...talisman, enhancement:1}], afterRanks = {...ranked, tal:{stars:6,enhancement:1}},
    effects = ['test','test-plus10','tal']) => confirmedSpecialInvestments([{kind:'ee',target:10},{kind:'talisman',target:1}],
        [ee,talisman], [ee,talisman], after, {...ranks,tal:{stars:6,enhancement:0}}, afterRanks,
        ['tal'], ['test','tal'], effects);
assert.deepEqual(both(), [{kind:'ee',from:0,to:10},{kind:'talisman',from:0,to:1}]);
assert.equal(both([up,{...talisman,definitionId:19,enhancement:1}]), undefined);
assert.equal(both(undefined, {...ranked,tal:{stars:5,enhancement:1}}), undefined);
assert.equal(both(undefined, {...ranked,tal:{stars:6,enhancement:1,breakthrough:1}}), undefined);
assert.equal(both(undefined, undefined, ['test','test-plus10','tal','other']), undefined);
const skillStep = [{id:'s1',from:1,to:2}];
const eeStep = {kind:'ee',from:0,to:1}, talStep = {kind:'talisman',from:0,to:1};
const sharedTable = growthTable.parse({...raw, specialEquip:{
    ee:[{level:1,gold:200,materials:[manual(4)]}],
    talisman:[{level:1,gold:75,materials:[manual(3)]}]
}});
for (const [skills,specials,gold,material] of [
    [skillStep,[eeStep],300,6], [skillStep,[talStep],175,5],
    [[],[eeStep,talStep],275,7], [skillStep,[eeStep,talStep],375,9]
]) {
    const combined = combinedInvestmentCost(sharedTable,'3',skills,specials);
    assert.deepEqual(combined.known.map(({id,count}) => [id,count]), [['gold',gold],['101',material]]);
    assert.deepEqual(combined.missing,[]);
}
const shared = combinedInvestmentCost(sharedTable,'3',skillStep,[eeStep]);
assert.equal(remainingCost(shared.known[0].count,'250'),50);
assert.equal(remainingCost(shared.known[1].count,'5'),1);
assert.equal(remainingCost(shared.known[0].count,''),undefined);
const partial = combinedInvestmentCost(equipment,'3',skillStep,[{...eeStep,to:3},talStep]);
assert.deepEqual(partial.known.map(({id,count})=>[id,count]),[['gold',375],['101',8]]);
assert.deepEqual(partial.missing,['전용장비 +2 비용 미확인']);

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
