import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { chromium } from 'playwright';
import { browserHost } from './execution-hosts.mjs';
import { nativeRuntime } from './native-runtime.mjs';
import { lobbyFixture } from './pvp-lobby-fixture.mjs';

const file=(name,data)=>({name,mimeType:'application/json',buffer:Buffer.from(data)});
const stripEngine=({engine,...rest})=>rest;
const draft={version:1,seed:'12',limit:'2',teams:['blue','red'],participants:[
    {id:'a',definition:'lobby-probe',team:'blue',stats:{gauge:'100'},element:'',levels:{},equipment:[],immunity:[],restrictions:[]}
],actions:[]};
export async function verifyPvpLobbyUi(browser,url,native,loc='wasm'){
    const page=await browser.newPage({acceptDownloads:true});
    try{
        page.setDefaultTimeout(20000);
        const button=(name,scope=page)=>scope.getByRole('button',{name,exact:true});
        const field=(name,scope=page)=>scope.getByLabel(name,{exact:true});
        await page.goto(url);
        if(loc==='server'){
            await button('설정').click();
            await field('실행 위치').selectOption('server');
        }
        await button('전투 시뮬레이터').click();
        await button('고급 DSL 편집').click();
        await button('새 문서 작업').click();
        await page.locator('label[aria-label="DSL 파일 가져오기"] input').setInputFiles(file('lobby-probe.battle',
            '(unit lobby-probe (stats (speed 1000) (max_hp 10000)) (skill hit (input_targets none) (effect damage (targets enemies (damage 1000000)))))'));
        await page.getByRole('button',{name:'lobby-probe.battle'}).waitFor();
        await button('시나리오 빌더').click();
        await field('초안 파일').setInputFiles(file('lobby-draft.json',JSON.stringify(draft)));
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        await button('콘텐츠 검증').click();
        await button('현재 편성 분석').click();
        const panel=page.locator('details[aria-label="PvP 상대 목록 승률"]');
        await panel.locator('summary').first().click();
        if(loc==='server')await field('계정 원본 및 인벤토리를 실행 서버로 보내기 허용',panel).check();
        const {lobby,tables}=lobbyFixture();
        await field('PvP 로비 JSON',panel).setInputFiles(file('pvp_info.json',JSON.stringify(lobby)));
        await panel.getByText(/상대 3 · 4자리/).waitFor();
        await field('PvP 정적 테이블',panel).setInputFiles(tables.map(d=>file(d.file,d.source)));
        await field('부분 조립 및 위 정책 가정으로 조건부 승률 계산',panel).check();
        await field('PvP 최대 행동 깊이',panel).fill('2');
        await button('상대 목록 승률 평가',panel).click();
        const results=panel.getByRole('region',{name:'PvP 조건부 승률 결과'});
        await results.getByText('상대 3',{exact:true}).waitFor({timeout:60000});
        assert.equal(await results.getByText(/조건부 승률 100% ~ 100%/).count(),3,await results.innerText());
        for(let i=0;i<3;i++){
            const promise=page.waitForEvent('download');
            await button('분석 내보내기',results).nth(i).click();
            const download=await promise;
            const raw=await readFile(await download.path(),'utf8');
            assert(!raw.includes('synthetic-private-name')&&!raw.includes('9007199254741000'));
            const {input,result}=JSON.parse(raw);
            const nativeReply=await native(input);
            assert(nativeReply.ok,JSON.stringify(nativeReply.error));
            assert.deepEqual(stripEngine(result),stripEngine(nativeReply.data));
        }
        assert.deepEqual(await page.evaluate(()=>JSON.parse(sessionStorage.getItem('battlelab.builder.v1'))).then(v=>v.participants.map(p=>p.id)),['a']);
        console.log('PvP lobby UI',loc,'3 teams vs Native parity; original draft preserved');
    }finally{await page.close();}
}
if(process.argv[1] && import.meta.url===pathToFileURL(process.argv[1]).href){
    const loc=process.argv.includes('--http')?'server':'wasm',config=process.env.BATTLELAB_CONFIGURATION??'Debug';
    const host=await browserHost(fileURLToPath(new URL('../',import.meta.url)),loc==='server',config);
    let browser;const native=nativeRuntime(config);
    try{await host.listen();browser=await chromium.launch(process.env.BATTLELAB_CHROMIUM?{executablePath:process.env.BATTLELAB_CHROMIUM}:{});await verifyPvpLobbyUi(browser,host.resolvedUrls.local[0],native.request,loc);}
    finally{await browser?.close();native.close();await host.close();}
}
