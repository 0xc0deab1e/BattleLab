import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import { createServer } from 'vite';

const web = fileURLToPath(new URL('../', import.meta.url));
const server = await createServer({ root: web, server: { host: '127.0.0.1', port: 0 } });
await server.listen();
const browser = await chromium.launch({ executablePath: process.env.BATTLELAB_CHROMIUM });
const url = server.resolvedUrls.local[0];
const workspaceKey = 'battlelab.workspace.v1', draftKey = 'battlelab.builder.v1';
const fixtures = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8')).inventory.files;
const upload = (name, source) => ({name, mimeType:'application/json', buffer: Buffer.from(typeof source === 'string' ? source : JSON.stringify(source))});

async function session() {
    const context = await browser.newContext({ acceptDownloads: true });
    const page = await context.newPage();
    page.setDefaultTimeout(18_000);
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.addInitScript(key => {
        window.d451CatalogRequests = 0;
        const post = Worker.prototype.postMessage;
        Worker.prototype.postMessage = function(message, ...rest) {
            if (message?.request?.op === 'catalog') window.d451CatalogRequests++;
            return post.call(this, message, ...rest);
        };
        if (!sessionStorage.getItem(key)) sessionStorage.setItem(key, JSON.stringify({
            version:1, fixture:'', documents:[{file:'d451.battle', source:''}], active:0, theme:'dark', last:null, branches:[]
        }));
    }, workspaceKey);
    await page.goto(url);
    const button = (name, at=page) => at.getByRole('button', {name, exact:true});
    const dialog = page.getByRole('dialog');
    const staged = dialog.getByRole('region', {name:'가져온 조립 카드', exact:true});
    const saved = dialog.getByRole('region', {name:'등록된 조립 카드', exact:true});
    const draft = () => page.evaluate(key=>JSON.parse(sessionStorage.getItem(key)),draftKey);
    const count = n => page.waitForFunction(({key,n})=>JSON.parse(sessionStorage.getItem(key))?.participants.length===n,{key:draftKey,n});
    const file = dialog.getByLabel('조립 카드 JSON',{exact:true});
    const openOwn = async () => {
        await button('시나리오 빌더').click();
        await button('보유에서 추가').click();
        const summary=dialog.locator('summary').filter({hasText:/^조립된 카드 가져오기/});
        await summary.waitFor();
        if (!await file.isVisible()) await summary.click();
    };
    const close = () => button('가져오기 닫기',dialog).click();
    const reset = async () => {
        page.once('dialog', popup=>popup.accept());
        await button('새 편성').click();
        await count(0);
    };
    const version = (await (await page.request.get(new URL('library/index.json',url).href)).json()).packs.find(row=>row.id==='outerplane').version;
    return {page,button,dialog,staged,saved,file,draft,count,openOwn,close,reset,version,context,errors};
}

function card(version, speed, extra={}) {
    return {
        format:'battlelab-outerplane-assembled-card', version:1, source:'stat-assembly', units:'battlelab-dsl-v1',
        dataVersion:{schema:1,resource:'synthetic',hash:'d451'},
        content:{pack:'outerplane',version,definition:'santa-sweetheart-luna'},
        identity:{definitionId:2000125,effectiveDefinitionId:2000125,fusionDefinitionId:null},
        progress:{earnedLevel:60,effectiveLevel:60,maximumLevel:100,transcendence:3,displayStars:3,plusSteps:0},
        stats:{attack:'140',defense:'100',max_hp:'5000',speed:String(speed),critical_rate:'0.05',critical_damage:'1.5',
            effectiveness:'0',resilience:'0',penetration:'0',damage_increase:'0',damage_reduction:'0',critical_damage_reduction:'0'},
        skillLevels:[3,1,2],levels:{'santa-cannon':3,'santas-spree':1,'gifty-holiday':2},
        effects:[{id:'talisman-mages-charm',rank:{stars:6,enhancement:9},shared:true}],
        complete:true,diagnosticCount:0,...extra
    };
}

function matches(p, original, team) {
    assert.equal(p.team,team);
    assert.equal(p.definition,original.content.definition);
    assert.equal(p.imported.complete,original.complete);
    for (const [key,value] of Object.entries(original.stats)) assert.equal(p.stats[key],value,key);
    assert.deepEqual(p.levels,Object.fromEntries(Object.entries(original.levels).map(([key,value])=>[key,String(value)])));
    assert.deepEqual(p.equipment,original.effects.map(row=>row.id));
    assert.deepEqual(p.equipmentRanks,Object.fromEntries(original.effects.flatMap(row=>row.rank?[[row.id,row.rank]]:[])));
    assert.deepEqual(p.sharedEquipment,original.effects.filter(row=>row.shared).map(row=>row.id));
}

const checked = async region => region.getByRole('checkbox').evaluateAll(nodes=>nodes.filter(node=>node.checked && !node.disabled).length);
const validChoice = (region, speed) => region.getByRole('checkbox',{name:new RegExp(String(speed))});

try {
    const h=await session(), {staged,saved,file,button,dialog,page}=h;
    try {
        const originals=[190,191,192,193].map(speed=>card(h.version,speed));
        originals[1] = card(h.version,191,{complete:false,diagnosticCount:1,skillLevels:[null,1,2],
            levels:{'santas-spree':1,'gifty-holiday':2}});
        await h.openOwn();
        await file.setInputFiles(originals.map((row,index)=>upload('hero-'+index+'.json',row)));
        const allies=button('아군에 일괄 추가',staged);
        await allies.waitFor();
        assert.equal(await checked(staged),4,'all runnable files should be selected initially');
        assert.equal(await dialog.getByRole('checkbox',{name:/이 카드의 부분 계산 사용/}).count(),0);
        const catalogBefore = await page.evaluate(()=>window.d451CatalogRequests);
        await allies.click();
        await h.count(4);
        assert.equal(await page.evaluate(()=>window.d451CatalogRequests)-catalogBefore,1,
            'a four-card lineup must load and compile its shared definitions once');
        const roots=(await h.draft()).libraryRoots;
        assert.equal(new Set(roots).size,roots.length);
        assert(roots.includes('outerplane/talisman-mages-charm'));
        let roster = (await h.draft()).participants;
        assert.deepEqual(roster.map(row=>row.stats.speed),originals.map(row=>row.stats.speed),'preserve file order');
        roster.forEach((row,index)=>matches(row,originals[index],'blue'));

        const incomplete = card(h.version,194);
        delete incomplete.stats.critical_rate;
        // All are intentionally imported again: existing registry entries are still runnable.
        await file.setInputFiles([
            ...originals.map((row,index)=>upload('duplicate-'+index+'.json',row)),
            upload('missing-required.json',incomplete),upload('malformed.json','{')
        ]);
        await dialog.getByText(/malformed\.json/).first().waitFor();
        await staged.getByText(/missing-required\.json|전투에 필요한 조립 스탯/).first().waitFor();
        assert.equal(await checked(staged),4);
        assert(await allies.isDisabled());
        assert.equal((await h.draft()).participants.length,4);

        // Add a dummy to the other side, leaving only three slots; do not silently slice.
        await h.close();
        await button('고체력 더미 추가').click();
        await h.count(5);
        await h.openOwn();
        const enemies=button('적군에 일괄 추가',staged);
        assert(await enemies.isDisabled());
        await validChoice(staged,193).uncheck();
        assert.equal(await checked(staged),3);
        await enemies.click();
        await h.count(8);
        roster=(await h.draft()).participants;
        roster.slice(-3).forEach((row,index)=>matches(row,originals[index],'red'));

        await h.close();
        await h.reset();
        await page.reload();
        await h.openOwn();
        await saved.waitFor();
        await saved.getByLabel('이름 검색',{exact:true}).fill('루나');
        await saved.getByLabel('속성',{exact:true}).selectOption('earth');
        for(const speed of [190,193]) await validChoice(saved,speed).check();
        await button('아군에 일괄 추가',saved).click();
        await h.count(2);
        roster=(await h.draft()).participants;
        assert.deepEqual(roster.map(row=>row.stats.speed).sort(),['190','193']);
        assert.deepEqual(h.errors,[]);
    } finally { await h.context.close(); }

    const a=await session();
    try {
        await a.openOwn();
        await a.file.setInputFiles(upload('my-experiment.json',card(a.version,277)));
        await a.button('목록에만 등록',a.staged).click();
        await validChoice(a.saved,277).waitFor();
        await a.dialog.locator('summary').filter({hasText:/^OUTERPLANE 계정 가져오기/}).click();
        const location = a.dialog.getByLabel('조립 카드 저장 위치',{exact:true});
        const account = a.dialog.getByLabel('계정 JSON',{exact:true});
        await a.dialog.getByLabel('정적 테이블',{exact:true}).setInputFiles(fixtures.filter(row=>!/^(user_|synchro)/.test(row.file))
            .map(row=>upload(row.file,row.source)));
        const selectAccount = async change => {
            await account.setInputFiles(fixtures.filter(row=>/^(user_|synchro)/.test(row.file)).map(row=>{
                if (row.file!=='user_item.json') return upload(row.file,row.source);
                const source=JSON.parse(row.source);
                if (change) source.ItemList[0].SubOptionList[0].Level=2;
                return upload(row.file,source);
            }));
        };
        await selectAccount(false);
        await a.button('스탯 조립',a.dialog).click();
        await validChoice(a.saved,230).waitFor();
        await location.selectOption({label:'계정 목록 1 갱신'});
        await selectAccount(true);
        await a.button('스탯 조립',a.dialog).click();
        await validChoice(a.saved,230).waitFor({state:'detached'});
        await validChoice(a.saved,277).waitFor();
        // The two account characters replace the previous snapshot, not append to it.
        assert.equal(await a.saved.getByRole('checkbox').count(),3);
        await a.page.reload();
        await a.openOwn();
        await validChoice(a.saved,277).waitFor();
        assert.equal(await a.saved.getByRole('checkbox').count(),3);
        assert.deepEqual(a.errors,[]);
    } finally { await a.context.close(); }
    console.log('D45.1 Chromium: four files → one action, mixed partial/invalid/required, capacity correction, repeat import, saved filters/reload, matching loadouts and account refresh isolation.');
} finally {
    await browser.close();
    await server.close();
}
