import assert from 'node:assert/strict';
import { mkdir } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import { createServer } from 'vite';

const web = fileURLToPath(new URL('../', import.meta.url));
const dev = await createServer({root:web,server:{host:'127.0.0.1',port:0}});
await dev.listen();
const browser = await chromium.launch({executablePath:process.env.BATTLELAB_CHROMIUM});
try {
    const context = await browser.newContext({viewport:{width:1440,height:1000}});
    const page = await context.newPage();
    page.setDefaultTimeout(18_000);
    const errors = [];
    page.on('pageerror', error=>errors.push(error.message));
    const button = (name, at=page)=>at.getByRole('button',{name,exact:true});
    const draft = () => page.evaluate(()=>JSON.parse(sessionStorage.getItem('battlelab.builder.v1')));
    const count = n => page.waitForFunction(n=>JSON.parse(sessionStorage.getItem('battlelab.builder.v1'))?.participants.length===n,n);
    await page.addInitScript(() => {
        if (!sessionStorage.getItem('battlelab.workspace.v1')) sessionStorage.setItem('battlelab.workspace.v1', JSON.stringify({
            version:1, fixture:'', documents:[{file:'d45.battle', source:''}], active:0, theme:'dark', last:null, branches:[]
        }));
    });
    await page.goto(dev.resolvedUrls.local[0]);
    await button('시나리오 빌더').click();
    await button('새 편성').click();
    await button('고체력 더미 추가').click(); await count(1);
    console.log('D45 fixture: dummy added');
    assert.equal((await draft()).participants[0].team,'red');
    await button('아군 캐릭터 추가').click();
    const modal = page.getByRole('dialog');
    const picker = modal.getByRole('region',{name:'도감 캐릭터 선택'});
    await picker.getByLabel('이름 검색',{exact:true}).fill('루나');
    await picker.getByLabel('속성',{exact:true}).selectOption('earth');
    await picker.getByLabel('직업',{exact:true}).selectOption('공격형');
    console.log('D45 fixture: catalog filters set');
    const names = await picker.locator('.character-choice strong').allTextContents();
    assert.deepEqual(names,['산타 걸프렌드 루나']);
    await button('산타 걸프렌드 루나 아군에 추가',modal).click(); await count(2);
    await button('산타 걸프렌드 루나 아군에 추가',modal).click(); await count(3);
    await button('산타 걸프렌드 루나 적군에 추가',modal).click(); await count(4);
    assert(await modal.isVisible());
    assert.equal(await picker.getByLabel('이름 검색',{exact:true}).inputValue(),'루나');
    assert.equal(await picker.getByLabel('직업',{exact:true}).inputValue(),'공격형');
    const screenshots=process.env.D45_SCREENSHOTS;
    if(screenshots){
        await mkdir(screenshots,{recursive:true});
        await page.screenshot({path:screenshots+'/d45-lineup.png'});
    }
    await button('내 계정',modal).click();
    await modal.getByText('조립된 카드 가져오기',{exact:true}).click();
    const cardInput=modal.getByLabel('조립 카드 JSON',{exact:true});
    const chooser=page.waitForEvent('filechooser');
    await cardInput.click(); await chooser;
    // Native Chromium cancel reports a cancel event rather than a data change.
    await cardInput.dispatchEvent('cancel',{bubbles:true});
    assert(await modal.isVisible());
    assert.equal(await cardInput.inputValue(),'');
    const version=(await (await page.request.get(new URL('library/index.json',page.url()).href)).json()).packs.find(p=>p.id==='outerplane').version;
    const single={format:'battlelab-outerplane-assembled-card',version:1,source:'stat-assembly',units:'battlelab-dsl-v1',
        dataVersion:{schema:1,resource:'synthetic',hash:'d45'},content:{pack:'outerplane',version,definition:'santa-sweetheart-luna'},
        identity:{definitionId:2000001,effectiveDefinitionId:2000001,fusionDefinitionId:null},
        progress:{earnedLevel:60,effectiveLevel:60,maximumLevel:100,transcendence:3,displayStars:3,plusSteps:0},
        stats:{attack:'140',defense:'100',max_hp:'5000',speed:'198',critical_rate:'0',critical_damage:'1.5',
            effectiveness:'0',resilience:'0',penetration:'0',damage_increase:'0',damage_reduction:'0',critical_damage_reduction:'0'},skillLevels:[null,null,null],levels:{},effects:[],complete:true,diagnosticCount:0};
    const file=(name,data)=>({name,mimeType:'application/json',buffer:Buffer.from(JSON.stringify(data))});
    await cardInput.setInputFiles([file('trial-a.json',single),file('trial-b.json',{...single,stats:{...single.stats,speed:'201'}}),file('invalid.json',{...single,version:9})]);
    const stage=modal.getByRole('region',{name:'가져온 조립 카드',exact:true});
    await stage.locator('.card-choice').nth(1).waitFor();
    await modal.getByRole('alert').getByText(/invalid.json/).waitFor();
    assert(await modal.isVisible());
    assert(await button('아군에 일괄 추가',stage).isEnabled());
    await stage.getByRole('checkbox',{name:/trial-b.json/}).uncheck();
    await button('아군에 일괄 추가',stage).click(); await count(5);
    await button('목록에만 등록',stage).click();
    await modal.getByRole('region',{name:'등록된 조립 카드',exact:true}).locator('.card-choice').nth(1).waitFor();
    assert((await draft()).participants.at(-1).imported);
    await button('콘텐츠 도감',modal).click();
    assert.equal(await picker.getByLabel('속성',{exact:true}).inputValue(),'earth');
    await button('산타 걸프렌드 루나 아군에 추가',modal).click(); await count(6);
    assert(await button('산타 걸프렌드 루나 아군에 추가',modal).isDisabled());
    assert(await button('산타 걸프렌드 루나 적군에 추가',modal).isEnabled());
    await button('가져오기 닫기',modal).click();
    await button('전투 시작').click();
    await page.getByTestId('unit-fighter-1').waitFor().catch(async error=>{
        console.error(await page.getByRole('alert').allTextContents(), errors);
        throw error;
    });
    if(screenshots)await page.screenshot({path:screenshots+'/d45-battle.png'});
    await page.reload();
    await button('시나리오 빌더').click();
    await button('보유에서 추가').click();
    await page.getByRole('dialog').getByText(/조립된 카드 가져오기 · 2장/).click();
    assert.equal(await page.getByRole('dialog').getByRole('region',{name:'등록된 조립 카드',exact:true}).locator('.card-choice').count(),2);
    assert.deepEqual(errors,[]);
    console.log('D45 Chromium: dummy first, attribute/role search, cancel, both sides, partial cards & mixed import, capacity, execution and card reuse after reload.');
} finally { await browser.close(); await dev.close(); }
