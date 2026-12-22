import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { chromium } from 'playwright';
import { browserHost } from './execution-hosts.mjs';
import { nativeRuntime } from './native-runtime.mjs';
import { lobbyFixture } from './pvp-lobby-fixture.mjs';
import { lobbyImport, parsePvpLobby } from '../src/scenario-builder/pvpLobby.ts';

const file=(name,data)=>({name,mimeType:'application/json',buffer:Buffer.from(data)});
const stripEngine=({evaluation,...rest})=>({
    ...rest,evaluation:evaluation && Object.fromEntries(Object.entries(evaluation).filter(([key])=>key!=='engine'))
});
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
            `(unit lobby-probe (stats (speed 50) (max_hp 1))
                (skill a-light (slot 1) (input_targets none) (effect damage (if (> (stat actor attack) 1000)
                    (each enemies (when (> (stat target max_hp) 530) (additional_damage 1000000)))
                    (targets enemies (damage 530)))))
                (skill z-heavy (slot 3) (input_targets none) (effect damage (targets enemies (damage 1000000)))))`));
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
        // Public synthetic progression separates the low-HP and durable teams.
        const [,durable,conflict]=lobby.PVPMatchInfo.MatchList;
        for(const row of lobby.PVPMatchInfo.ExCharInfo){
            if(durable.CharList.includes(row.CharUID)) row.Exp=9900;
            if(row.CharUID===conflict.CharList[0]) row.TransStar=7;
        }
        const teams=parsePvpLobby(JSON.stringify(lobby));
        await field('PvP 로비 JSON',panel).setInputFiles(file('pvp_info.json',JSON.stringify(lobby)));
        await panel.getByText(/상대 3 · 4자리/).waitFor();
        await field('PvP 정적 테이블',panel).setInputFiles(tables.map(d=>file(d.file,d.source)));
        await field('부분 조립 및 위 정책 가정으로 조건부 승률 계산',panel).check();
        await field('아군 정책',panel).selectOption('both');
        await field('상대 정책',panel).selectOption('both');
        await panel.getByText('자리별 성장·계정 후보',{exact:true}).click();
        const skills={first:1,second:1,ultimate:1};
        await field('가설 후보 JSON',panel).fill(JSON.stringify({
            slots:[[{id:'공개 랭크 5',transcendence:5,skills},{id:'추가 강화',skills:{first:5,second:5,ultimate:5}}],
                ...Array.from({length:3},()=>[{id:'스킬 1',skills}])],
            accountProfiles:[{id:'공개값 유지'}]
        }));
        await field('상대 정책별 가설 한도',panel).fill('1');
        await field('PvP 최대 행동 깊이',panel).fill('4');
        const originalDraft=await page.evaluate(()=>sessionStorage.getItem('battlelab.builder.v1'));
        await button('상대 목록 승률 평가',panel).click();
        const results=panel.getByRole('region',{name:'PvP 조건부 승률 결과'});
        await results.getByText('상대 3',{exact:true}).waitFor({timeout:60000});
        const opponent=(index)=>results.getByRole('region',{name:'상대 '+index,exact:true});
        assert.equal(await opponent(1).getByText(/조건부 승률 100% ~ 100%/).count(),4,await results.innerText());
        assert.equal(await opponent(2).getByText(/아군 첫 합법 행동 · 조건부 승률 0% ~ 0%/).count(),2,await results.innerText());
        assert.equal(await opponent(2).getByText(/아군 합법 행동 우선순위 · 조건부 승률 100% ~ 100%/).count(),2);
        assert.equal(await opponent(3).getByText(/조립 불가 · pvp-lobby-slot-1/).count(),2);
        assert.equal(await opponent(3).getByText(/조립 미탐색 1/).count(),2);
        assert.equal(await opponent(3).getByText(/조건부 승률/).count(),0);
        for(let i=0;i<3;i++){
            const promise=page.waitForEvent('download');
            await button('분석 내보내기',results).nth(i).click();
            const download=await promise;
            const raw=await readFile(await download.path(),'utf8');
            for (const privateValue of ['synthetic-private-name','9007199254741000','not a combat field','user_character.json','user_item.json'])
                assert(!raw.includes(privateValue));
            const {runs}=JSON.parse(raw);
            assert.equal(runs.length,2);
            for(const {input,result} of runs){
                assert.equal(input.teamSpec.inventory.files,undefined);
                input.teamSpec.inventory.files=lobbyImport(teams[i],tables).files;
                const nativeReply=await native(input);
                assert(nativeReply.ok,JSON.stringify(nativeReply.error));
                assert.deepEqual(stripEngine(result),stripEngine(nativeReply.data));
                assert.equal(result.evaluation?.policies[0].aggregate.weighted??null,null);
                if(i===1){
                    const capped=await native({...input,budget:{...input.budget,maxNodes:1}});
                    assert(capped.ok,JSON.stringify(capped.error));
                    assert.deepEqual(capped.data.evaluation.policies[0].results[0].success,{
                        lower:{numerator:'0',denominator:'1'},upper:{numerator:'1',denominator:'1'}
                    });
                }
            }
        }
        await button('첫 조립 후보 시작 상태 열기',opponent(1)).click();
        await page.getByTestId('unit-pvp-lobby-slot-1').waitFor();
        assert.equal(await page.evaluate(()=>sessionStorage.getItem('battlelab.builder.v1')),originalDraft);
        console.log('PvP lobby UI',loc,'100% favorable, 0% → 100% by policy, unassemblable, and unexplored; Native parity and draft preservation');
        await button('시나리오 빌더').click();
        await button('현재 편성 분석').click();
        if (!await panel.evaluate(el=>el.open)) await panel.locator('summary').first().click();
        await field('로비 편성 이름',panel).fill('기준 편성');
        await button('현재 로비 편성 담기',panel).click();
        await button('시나리오 빌더').click();
        const alternate=structuredClone(draft);
        alternate.participants[0].stats.attack='1200';
        await field('초안 파일').setInputFiles(file('lobby-alternate.json',JSON.stringify(alternate)));
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        await button('콘텐츠 검증').click();
        await button('현재 편성 분석').click();
        await field('로비 편성 이름',panel).fill('대안 편성');
        await button('현재 로비 편성 담기',panel).click();
        await field('아군 정책',panel).selectOption('first');
        await field('상대 정책',panel).selectOption('first');
        const beforeCompare=await page.evaluate(()=>sessionStorage.getItem('battlelab.builder.v1'));
        await button('같은 로비 편성 비교',panel).click();
        const cell=(slot,name)=>results.getByRole('region',{name:'상대 '+slot+' · '+name,exact:true});
        await cell(3,'대안 편성').waitFor({timeout:60000});
        const expected=[[100,0],[0,100]];
        for(const [j,label] of ['기준 편성','대안 편성'].entries()){
            for(let i=1;i<=3;i++){
                const row=cell(i,label);
                if(i!==3) assert.equal(await row.getByText(new RegExp('조건부 승률 '+expected[j][i-1]+'% ~ '+expected[j][i-1]+'%')).count(),1,await row.innerText());
                else {
                    assert.equal(await row.getByText(/조립 불가 · pvp-lobby-slot-1/).count(),1);
                    assert.equal(await row.getByText(/조립 미탐색 1/).count(),1);
                    assert.equal(await row.getByText(/조건부 승률/).count(),0);
                }
                const promise=page.waitForEvent('download');
                await button('분석 내보내기',row).click();
                const download=await promise;
                const raw=await readFile(await download.path(),'utf8');
                assert(!raw.includes('synthetic-private-name')&&!raw.includes('not a combat field')&&!raw.includes('user_item.json'));
                const {lineup,runs:[{input,result}]}=JSON.parse(raw);
                assert.equal(lineup,j+1); assert.equal(input.teamSpec.inventory.files,undefined);
                input.teamSpec.inventory.files=lobbyImport(teams[i-1],tables).files;
                const reply=await native(input);
                assert(reply.ok,JSON.stringify(reply.error));
                assert.deepEqual(stripEngine(result),stripEngine(reply.data));
            }
        }
        assert.equal(await page.evaluate(()=>sessionStorage.getItem('battlelab.builder.v1')),beforeCompare);
        await button('이 로비 편성 적용',cell(1,'기준 편성')).click();
        await page.waitForFunction(()=>!JSON.parse(sessionStorage.getItem('battlelab.builder.v1')).participants[0].stats.attack);
        await button('로비 편성 원복',panel).click();
        await page.waitForFunction(()=>JSON.parse(sessionStorage.getItem('battlelab.builder.v1')).participants[0].stats.attack==='1200');
        assert.equal(await page.evaluate(()=>sessionStorage.getItem('battlelab.builder.v1')),beforeCompare);
        await field('PvP 탐색 노드 한도',panel).fill('1');
        await button('같은 로비 편성 비교',panel).click();
        await cell(3,'대안 편성').waitFor({timeout:60000});
        assert.equal(await cell(2,'기준 편성').getByText(/조건부 승률 0% ~ 100%.*미탐색 100%/).count(),1,
            await cell(2,'기준 편성').innerText());
        console.log('Same lobby lineups',loc,'100/0% → 0/100%, unmatched third opponent, draft preserved and apply/undo verified; Native parity');

    }finally{await page.close();}
}
if(process.argv[1] && import.meta.url===pathToFileURL(process.argv[1]).href){
    const loc=process.argv.includes('--http')?'server':'wasm',config=process.env.BATTLELAB_CONFIGURATION??'Debug';
    const host=await browserHost(fileURLToPath(new URL('../',import.meta.url)),loc==='server',config);
    let browser;const native=nativeRuntime(config);
    try{await host.listen();browser=await chromium.launch(process.env.BATTLELAB_CHROMIUM?{executablePath:process.env.BATTLELAB_CHROMIUM}:{});await verifyPvpLobbyUi(browser,host.resolvedUrls.local[0],native.request,loc);}
    finally{await browser?.close();native.close();await host.close();}
}
