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
        await button('가설 폼 열기',panel).click();
        const form=panel.getByRole('group',{name:'가설 후보 폼'});
        await field('자리별 가설 사용 (일괄 스킬 가정 대신)',form).check();
        const slot=i=>form.getByRole('group',{name:'상대 자리 '+i,exact:true});
        for(let i=1;i<=4;i++){
            const row=slot(i);
            await field('후보 ID',row).fill(i===1?'공개 랭크 5':'스킬 1');
            for(let k=1;k<=3;k++) await field('S'+k+' 스킬 가정',row).fill('1');
        }
        await field('초월 가정',slot(1)).fill('5');
        await button('자리 후보 추가',slot(1)).click();
        await field('후보 ID',slot(1)).nth(1).fill('추가 강화');
        await field('유효 레벨 가정',slot(1)).nth(1).fill('10');
        for(let k=1;k<=3;k++) await field('S'+k+' 스킬 가정',slot(1)).nth(1).fill('5');
        await field('계정 보정 후보 사용',form).check();
        const accounts=form.getByRole('group',{name:'공통 계정 후보'});
        await field('계정 후보 ID',accounts).fill('공개값 유지');
        const formJson=JSON.parse(await field('가설 후보 JSON',panel).inputValue());
        assert.deepEqual(formJson,{slots:[[{id:'공개 랭크 5',transcendence:5,skills},{id:'추가 강화',effectiveLevel:10,skills:{first:5,second:5,ultimate:5}}],
            ...Array.from({length:3},()=>[{id:'스킬 1',skills}])],accountProfiles:[{id:'공개값 유지'}]});
        await field('상대 정책별 가설 한도',panel).fill('1');
        await field('PvP 최대 행동 깊이',panel).fill('4');
        const originalDraft=await page.evaluate(()=>sessionStorage.getItem('battlelab.builder.v1'));
        const gaugePolicy=field('초기 행동 게이지 난수',panel);
        const results=panel.getByRole('region',{name:'PvP 조건부 승률 결과'});
        const opponent=(index)=>results.getByRole('region',{name:'상대 '+index,exact:true});
        // The ON default is explicitly budget-limited: preserve uncertainty and the
        // frozen scenario policy. The deterministic legacy fixture below uses OFF.
        assert.equal(await gaugePolicy.inputValue(),'on');
        await field('PvP 탐색 노드 한도',panel).fill('1');
        await button('상대 목록 승률 평가',panel).click();
        await opponent(3).waitFor({timeout:60000});
        const onDownload=page.waitForEvent('download');
        await button('분석 내보내기',opponent(1)).click();
        const onRun=JSON.parse(await readFile(await (await onDownload).path(),'utf8')).runs[0];
        assert(onRun.input.documents.some(doc=>doc.source.includes('(initial_gauge_random on)')));
        assert(onRun.result.evaluation.policies[0].results.some(row=>row.evidence.kind==='exact'&&BigInt(row.evidence.unexplored.numerator)>0n));
        onRun.input.teamSpec.inventory.files=lobbyImport(teams[0],tables).files;
        const onNative=await native(onRun.input);
        assert(onNative.ok,JSON.stringify(onNative.error));
        assert.deepEqual(stripEngine(onRun.result),stripEngine(onNative.data));
        await gaugePolicy.selectOption('off');
        await field('PvP 탐색 노드 한도',panel).fill('3000');
        await button('상대 목록 승률 평가',panel).click();
        await opponent(3).waitFor({timeout:60000});
        assert.equal(await opponent(1).getByText(/조건부 승률 100% ~ 100%/).count(),4,await results.innerText());
        assert.equal(await opponent(2).getByText(/아군 첫 합법 행동 · 조건부 승률 0% ~ 0%/).count(),2,await results.innerText());
        assert.equal(await opponent(2).getByText(/아군 합법 행동 우선순위 · 조건부 승률 100% ~ 100%/).count(),2);
        assert.equal(await opponent(3).getByText(/조립 불가 · pvp-lobby-slot-1/).count(),2);
        assert.equal(await opponent(3).getByText(/조립 미탐색 1/).count(),2);
        assert.equal(await opponent(3).getByText(/조건부 승률/).count(),0);
        const singleMatrix=results.getByRole('region',{name:'공격 기준 비교'});
        await singleMatrix.getByRole('cell',{name:'평가 당시 편성 상대 1'}).getByText('조건부 범위 100% ~ 100%').waitFor();
        await singleMatrix.getByRole('cell',{name:'평가 당시 편성 상대 2'}).getByText('조건부 범위 0% ~ 100%').waitFor();
        await singleMatrix.getByRole('cell',{name:'평가 당시 편성 상대 3'}).getByText('비교할 결과 없음').waitFor();
        await singleMatrix.getByText(/비교 판단 보류/).waitFor();
        const detailLink=singleMatrix.getByRole('cell',{name:'평가 당시 편성 상대 1'}).getByRole('link',{name:'상세 결과·기보 보기'});
        assert.equal(await detailLink.getAttribute('href'),'#'+await opponent(1).getAttribute('id'));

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
                assert(input.documents.some(doc=>doc.source.includes('(initial_gauge_random off)')));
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
        // Both growth candidates are considered on the same form-generated
        // and manually edited JSON contract, not an invented profile default.
        const downloadRow=async row=>{
            const promise=page.waitForEvent('download');
            await button('분석 내보내기',row).click();
            return JSON.parse(await readFile(await (await promise).path(),'utf8'));
        };
        await field('상대 정책별 가설 한도',panel).fill('2');
        await button('상대 목록 승률 평가',panel).click();
        await opponent(3).waitFor({timeout:60000});
        const fromForm=await downloadRow(opponent(1));
        assert.equal(fromForm.runs[0].result.coverage.attempted,2);
        assert.deepEqual(fromForm.runs[0].input.teamSpec.slots.map(s=>s.profiles),formJson.slots);
        await field('가설 후보 JSON',panel).fill(JSON.stringify(formJson));
        await button('상대 목록 승률 평가',panel).click();
        await opponent(3).waitFor({timeout:60000});
        assert.deepEqual(await downloadRow(opponent(1)),fromForm);
        await field('상대 정책별 가설 한도',panel).fill('1');
        await button('상대 목록 승률 평가',panel).click();
        await opponent(3).waitFor({timeout:60000});
        console.log('PvP profile form and JSON equivalence',loc,'verified');
        // The live panel remains mounted when the draft changes; prior predictions
        // must be explicitly distinguished even without a reload.
        await button('시나리오 빌더').click();
        const changedAttack=structuredClone(draft);
        changedAttack.participants[0].stats.attack='1200';
        await field('초안 파일').setInputFiles(file('changed-attack.json',JSON.stringify(changedAttack)));
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        await button('콘텐츠 검증').click();
        await button('현재 편성 분석').click();
        await results.getByText(/평가 당시 아군과 현재 편성이 다릅니다/).waitFor();
        await singleMatrix.getByText(/비교 판단 보류 · 진행 중, 이전 평가 또는 비교 상대 부족/).waitFor();
        assert.equal(await opponent(1).getByText(/조건부 승률 100% ~ 100%/).count(),4);
        const rival=opponent(2).getByRole('region',{name:'상대 정책 · 첫 합법 행동',exact:true});
        const lossRow=rival.getByRole('region',{name:'아군 첫 합법 행동 · team-spec-1 대표 경로',exact:true});
        const winRow=rival.getByRole('region',{name:'아군 합법 행동 우선순위 · team-spec-1 대표 경로',exact:true});
        await button('대표 승패 기보 찾기',lossRow).click();
        await lossRow.getByText(/관측된 승리 경로 없음/).waitFor();
        await button('패배 기보 열기',lossRow).click();
        const timeline=page.getByRole('complementary',{name:'사건 이력'});
        await timeline.getByText(/a-light/).first().waitFor();
        await button('분석').click();
        await button('대표 승패 기보 찾기',winRow).click();
        await winRow.getByText(/관측된 패배 경로 없음/).waitFor();
        await button('승리 기보 열기',winRow).click();
        await timeline.getByText(/z-heavy/).first().waitFor();
        await button('분석').click();
        assert.equal(await opponent(3).getByRole('button',{name:'대표 승패 기보 찾기'}).count(),0);
        await button('상대 목록 승률 평가',panel).click();
        await opponent(3).waitFor({timeout:60000});
        assert.equal(await opponent(1).getByText(/아군 첫 합법 행동 · 조건부 승률 0% ~ 0%/).count(),2);
        assert.equal(await opponent(2).getByText(/아군 첫 합법 행동 · 조건부 승률 100% ~ 100%/).count(),2);
        assert.equal(await results.getByText(/평가 당시 아군과 현재 편성이 다릅니다/).count(),0);
        await button('시나리오 빌더').click();
        await field('초안 파일').setInputFiles(file('lobby-draft.json',JSON.stringify(draft)));
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        await button('콘텐츠 검증').click();
        await button('현재 편성 분석').click();
        await button('상대 목록 승률 평가',panel).click();
        await opponent(3).waitFor({timeout:60000});
        console.log('PvP stale result + frozen win/loss witnesses',loc,'verified');
        await button('첫 조립 후보 시작 상태 열기',opponent(1)).click();
        await page.getByTestId('unit-pvp-lobby-slot-1').waitFor();
        assert.equal(await page.evaluate(()=>sessionStorage.getItem('battlelab.builder.v1')),originalDraft);
        await button('분석').click();
        const archiveResult = opponent(2);
        await button('작업공간에 보관',archiveResult).click();
        const workspace=page.getByRole('region',{name:'저장 작업공간'});
        const saving=field('저장할 자료',workspace);
        assert.equal(await saving.inputValue(),'pvp');
        if(loc==='server') await field('저장 위치',workspace).selectOption('server');
        await field('새 작업 이름',workspace).fill('PvP archive test');
        await button('현재 작업 저장',workspace).click();
        const saved=workspace.getByRole('region',{name:'저장한 PvP 평가'});
        await saved.getByText(/로비 상대 2번/).waitFor();
        assert.equal(await field('실제 경기 결과',saved).inputValue(),'unknown');
        assert.equal(await saved.getByText(/아군 첫 합법 행동 · 조건부 승률 0% ~ 0%/).count(),2);
        assert.equal(await saved.getByText(/조립 미탐색 1/).count(),2);
        await field('실제 경기 결과',saved).selectOption('win');
        await field('실제 결과 메모',saved).fill('synthetic actual outcome');
        await button('실제 결과 저장',saved).click();
        await workspace.getByText('실제 결과를 저장했습니다.').waitFor();

        const archived=page.waitForEvent('download');
        await button('작업 JSON 내보내기',workspace).click();
        const bytes=await readFile(await (await archived).path(),'utf8');
        for(const secret of ['synthetic-private-name','9007199254741000','not a combat field','user_character.json',
            'user_item.json','PVPMatchInfo']) assert(!bytes.includes(secret),secret);
        const record=JSON.parse(bytes).payload.record;
        assert.deepEqual(record.actual,{outcome:'win',note:'synthetic actual outcome',matchCondition:'unknown'});
        assert.equal(record.runs.length,2);
        assert.equal(record.slot,2);

        // Change the live lineup, reload, then recover the separate saved prediction.
        await button('시나리오 빌더').click();
        const changed=structuredClone(draft);
        changed.participants[0].stats.gauge='42';
        await field('초안 파일').setInputFiles(file('changed.json',JSON.stringify(changed)));
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        const changedDraft=await page.evaluate(()=>sessionStorage.getItem('battlelab.builder.v1'));
        assert.notEqual(changedDraft,originalDraft);
        await page.reload();
        if(loc==='server'){
            await button('설정').click();
            await field('실행 위치').selectOption('server');
        }
        await button('작업공간').click();
        if(loc==='server') await field('저장 위치',workspace).selectOption('server');
        await button('PvP archive test',workspace).click();
        await saved.getByText(/로비 상대 2번/).waitFor();
        assert.equal(await field('실제 경기 결과',saved).inputValue(),'win');
        if(loc==='server') await field('정제된 PvP 입력을 실행 서버로 보내기 허용',saved).check();
        await button('저장 입력으로 재실행',saved).click();
        const rerun=saved.getByRole('region',{name:'PvP 재실행 결과'});
        await rerun.getByText(/아군 첫 합법 행동 · 조건부 승률 0% ~ 0%/).first().waitFor();
        assert.equal(await rerun.getByText(/아군 합법 행동 우선순위 · 조건부 승률 100% ~ 100%/).count(),2);
        assert.equal(await page.evaluate(()=>sessionStorage.getItem('battlelab.builder.v1')),changedDraft);
        await field('작업 JSON 가져오기',workspace).setInputFiles(file('restored-workspace.json',bytes));
        await button('PvP archive test',workspace).nth(1).waitFor();
        await workspace.getByRole('region',{name:'선택한 저장 작업'}).getByText(/실제 결과 승리/).waitFor();
        assert.equal(await button('PvP archive test',workspace).count(),2);
        const malformed=JSON.parse(bytes);
        const table=malformed.payload.record.inventory.tables.find(doc=>doc.file==='version.json');
        table.source=JSON.stringify({...JSON.parse(table.source), accessToken:'not-for-storage'});
        await field('작업 JSON 가져오기',workspace).setInputFiles(file('unsafe-workspace.json',JSON.stringify(malformed)));
        await workspace.getByRole('alert').filter({hasText:/계정·인증 필드/}).waitFor();
        assert.equal(await button('PvP archive test',workspace).count(),2);
        console.log('PvP workspace',loc,'archived, actual result updated, exported/imported and re-executed after changing lineup');
        console.log('PvP lobby UI',loc,'100% favorable, 0% → 100% by policy, unassemblable, and unexplored; Native parity and draft preservation');
        // Reload cleared the transient lobby. Reopen the original draft and restore
        // exactly the same public roster, static kit, and comparison settings.
        await button('시나리오 빌더').click();
        await field('초안 파일').setInputFiles(file('lobby-draft.json',JSON.stringify(draft)));
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        await button('콘텐츠 검증').click();
        await button('현재 편성 분석').click();
        if (!await panel.evaluate(el=>el.open)) await panel.locator('summary').first().click();
        await gaugePolicy.selectOption('off');
        if(loc==='server')await field('계정 원본 및 인벤토리를 실행 서버로 보내기 허용',panel).check();
        await field('PvP 로비 JSON',panel).setInputFiles(file('pvp_info.json',JSON.stringify(lobby)));
        await panel.getByText(/상대 3 · 4자리/).waitFor();
        await field('PvP 정적 테이블',panel).setInputFiles(tables.map(d=>file(d.file,d.source)));
        await field('부분 조립 및 위 정책 가정으로 조건부 승률 계산',panel).check();
        const hypotheses=panel.getByText('자리별 성장·계정 후보',{exact:true});
        await hypotheses.click();
        await field('가설 후보 JSON',panel).fill(JSON.stringify({
            slots:[[{id:'공개 랭크 5',transcendence:5,skills},{id:'추가 강화',skills:{first:5,second:5,ultimate:5}}],
                ...Array.from({length:3},()=>[{id:'스킬 1',skills}])],
            accountProfiles:[{id:'공개값 유지'}]
        }));
        await field('상대 정책별 가설 한도',panel).fill('1');
        await field('PvP 최대 행동 깊이',panel).fill('4');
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
        const matrix=results.getByRole('region',{name:'공격 기준 비교'});
        assert.equal(await matrix.getByRole('cell',{name:'기준 편성 상대 1'}).getByText(/불확정/).count(),1);
        assert.equal(await matrix.getByRole('cell',{name:'대안 편성 상대 2'}).getByText(/불확정/).count(),1);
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
        await field('PvP 탐색 노드 한도',panel).fill('3000');
        await field('가설 후보 JSON',panel).fill(JSON.stringify({
            slots:Array.from({length:4},(_,i)=>[{id:'기본',skills,...(i===0?{transcendence:5}:{})}]),accountProfiles:[{id:'공개값 유지'}]
        }));
        await button('같은 로비 편성 비교',panel).click();
        await cell(3,'대안 편성').waitFor({timeout:60000});
        assert.equal(await matrix.getByRole('cell',{name:'기준 편성 상대 1'}).getByText(/기준 충족/).count(),1);
        assert.equal(await matrix.getByRole('cell',{name:'기준 편성 상대 2'}).getByText(/기준 미충족/).count(),1);
        assert.equal(await matrix.getByRole('cell',{name:'대안 편성 상대 2'}).getByText(/기준 충족/).count(),1);
        assert.equal(await matrix.getByRole('cell',{name:'대안 편성 상대 3'}).getByText(/불확정/).count(),1);
        await matrix.getByRole('cell',{name:'기준 편성 상대 1'}).getByText('조건부 범위 100% ~ 100%').waitFor();
        await matrix.getByRole('cell',{name:'대안 편성 상대 2'}).getByText('조건부 범위 100% ~ 100%').waitFor();
        assert.equal(await matrix.getByText(/비교 판단 보류/).count(),2);
        await button('전체 비교 작업공간에 보관',results).click();
        if(loc==='server')await field('저장 위치',workspace).selectOption('server');
        await field('새 작업 이름',workspace).fill('PvP full lobby comparison');
        await button('현재 작업 저장',workspace).click();
        const full=workspace.getByRole('region',{name:'저장한 PvP 비교'});
        await full.getByText(/2개 편성 × 3개 상대/).waitFor();
        const savedCell=(name,slot,parent=full)=>parent.getByRole('region',{name:name+' 상대 '+slot,exact:true});
        await field('실제 경기 조합',full).selectOption('1:2');
        await field('실제 경기 결과',full).selectOption('win');
        await field('실제 결과 메모',full).fill('chosen only');
        await button('실제 결과 저장',full).click();
        await workspace.getByText('실제 결과를 저장했습니다.').waitFor();
        assert.equal(await savedCell('대안 편성',2).getByText('실제 결과 승리').count(),1);
        assert.equal(await full.getByText('실제 결과 미확인',{exact:true}).count(),5);
        const d=page.waitForEvent('download');
        await button('작업 JSON 내보내기',workspace).click();
        const comparisonBytes=await readFile(await (await d).path(),'utf8');
        for(const secret of ['synthetic-private-name','9007199254741000','not a combat field','user_character.json','user_item.json','PVPMatchInfo'])assert(!comparisonBytes.includes(secret),secret);
        const comparison=JSON.parse(comparisonBytes).payload.record;
        assert.equal(comparison.cells.length,6);
        assert.equal(comparison.inventories.length,3);
        assert.deepEqual(comparison.actual,{outcome:'win',note:'chosen only',matchCondition:'unknown',lineupIndex:1,slot:2});
        assert.equal(comparison.documents.filter(doc=>doc.file==='version.json').length,1);
        await button('시나리오 빌더').click();
        await field('초안 파일').setInputFiles(file('changed.json',JSON.stringify(changed)));
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        const finalDraft=await page.evaluate(()=>sessionStorage.getItem('battlelab.builder.v1'));
        await page.reload();
        if(loc==='server'){await button('설정').click();await field('실행 위치').selectOption('server');}
        await button('작업공간').click();
        if(loc==='server')await field('저장 위치',workspace).selectOption('server');
        await button('PvP full lobby comparison',workspace).click();
        await full.getByText(/2개 편성 × 3개 상대/).waitFor();
        assert.equal(await field('실제 경기 조합',full).inputValue(),'1:2');
        if(loc==='server')await field('정제된 PvP 입력을 실행 서버로 보내기 허용',full).check();
        await button('저장 입력으로 재실행',full).click();
        const fullRerun=full.getByRole('region',{name:'PvP 비교 재실행 결과'});
        await fullRerun.waitFor({timeout:60000});
        assert.equal(await savedCell('기준 편성',1,fullRerun).getByText(/조건부 승률 100% ~ 100%/).count(),1);
        assert.equal(await savedCell('대안 편성',2,fullRerun).getByText(/조건부 승률 100% ~ 100%/).count(),1);
        assert.equal(await savedCell('대안 편성',3,fullRerun).getByText(/조립 불가 · pvp-lobby-slot-1/).count(),1);
        assert.equal(await page.evaluate(()=>sessionStorage.getItem('battlelab.builder.v1')),finalDraft);
        await field('작업 JSON 가져오기',workspace).setInputFiles(file('restored-comparison.json',comparisonBytes));
        await button('PvP full lobby comparison',workspace).nth(1).waitFor();
        assert.equal(await savedCell('대안 편성',2).getByText('실제 결과 승리').count(),1);
        const extraneous=JSON.parse(comparisonBytes);
        const pool=extraneous.payload.record;
        pool.documents.push({file:'unused.json',source:'{"accessToken":"unreferenced-secret"}'});
        pool.inventories.push({...pool.inventories[0],tableRefs:[pool.documents.length-1]});
        await field('작업 JSON 가져오기',workspace).setInputFiles(file('comparison-unused-pool.json',JSON.stringify(extraneous)));
        await button('PvP full lobby comparison',workspace).nth(2).waitFor();
        const cleaned=page.waitForEvent('download');
        await button('작업 JSON 내보내기',workspace).click();
        const cleanBytes=await readFile(await (await cleaned).path(),'utf8');
        assert(!cleanBytes.includes('unreferenced-secret'));
        assert.deepEqual(JSON.parse(cleanBytes).payload.record,comparison);
        const invalidChoice=JSON.parse(comparisonBytes);
        invalidChoice.payload.record.actual.lineupIndex=3;
        await field('작업 JSON 가져오기',workspace).setInputFiles(file('invalid-comparison-choice.json',JSON.stringify(invalidChoice)));
        await workspace.getByRole('alert').filter({hasText:/참조가 유효하지 않습니다/}).waitFor();
        assert.equal(await button('PvP full lobby comparison',workspace).count(),3);
        const corrupted=JSON.parse(comparisonBytes);
        corrupted.payload.record.documents.find(doc=>doc.file==='version.json').source='{"accessToken":"secret"}';
        await field('작업 JSON 가져오기',workspace).setInputFiles(file('unsafe-comparison.json',JSON.stringify(corrupted)));
        await workspace.getByRole('alert').filter({hasText:/계정·인증 필드/}).waitFor();
        assert.equal(await button('PvP full lobby comparison',workspace).count(),3);
        console.log('PvP comparison archive',loc,'six cells, one actual choice, shared public tables, restore/replay/import and privacy verified');
        console.log('Same lobby lineups',loc,'100/0% → 0/100%, unmatched third opponent, draft preserved and apply/undo verified; Native parity');

    }finally{await page.close();}
    await verifyPvpSeedUi(browser,url,native,loc);
    await (await import("./verify-pvp-model-coverage.mjs")).verifyPvpModelCoverage(browser,url,native,loc);
    await (await import("./verify-pvp-speed-strata-ui.mjs")).verifyPvpSpeedStrataUi(browser,url,native,loc);
    await (await import("./verify-pvp-owned-gear.mjs")).verifyPvpOwnedGear(browser,url,native,loc);
}
async function verifyPvpSeedUi(browser,url,native,loc){
    const page=await browser.newPage({acceptDownloads:true,viewport:{width:1280,height:900}});
    const button=(name,scope=page)=>scope.getByRole('button',{name,exact:true});
    const field=(name,scope=page)=>scope.getByLabel(name,{exact:true});
    const requested=['0','2','7'];
    const panel=page.locator('details[aria-label="PvP 상대 목록 승률"]');
    const results=panel.getByRole('region',{name:'PvP Seed 표본 결과'});
    const workspace=page.getByRole('region',{name:'저장 작업공간'});
    const {lobby,tables}=lobbyFixture();
    for(const row of lobby.PVPMatchInfo.ExCharInfo)if(lobby.PVPMatchInfo.MatchList[1].CharList.includes(row.CharUID))row.Exp=9900;
    const teams=parsePvpLobby(JSON.stringify(lobby));
    const download=async(name,scope)=>{
        const promise=page.waitForEvent('download');await button(name,scope).click();return JSON.parse(await readFile(await (await promise).path(),'utf8'));
    };
    const checkRuns=async(row,slot)=>{
        const data=await download('분석 내보내기',row);
        for(const {input,result} of data.runs){
            assert.equal(input.mode,'seed');assert.deepEqual(input.seeds,requested);
            assert.equal(input.budget.maxSeeds,requested.length);assert(!('maxAttempts' in input.budget));
            input.teamSpec.inventory.files=lobbyImport(teams[slot-1],tables).files;
            const reply=await native(input);assert(reply.ok,JSON.stringify(reply.error));assert.deepEqual(stripEngine(result),stripEngine(reply.data));
        }
        assert.equal(await row.getByText(/조건부 승률/).count(),0);
    };
    async function loadDraft(value){
        await button('시나리오 빌더').click();
        await field('초안 파일').setInputFiles(file('seed-draft.json',JSON.stringify(value)));
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        await button('콘텐츠 검증').click();await button('현재 편성 분석').click();
    }
    async function loadLobby(){
        if(!await panel.evaluate(el=>el.open))await panel.locator('summary').first().click();
        if(loc==='server')await field('계정 원본 및 인벤토리를 실행 서버로 보내기 허용',panel).check();
        await field('PvP 로비 JSON',panel).setInputFiles(file('pvp_info.json',JSON.stringify(lobby)));
        await panel.getByText(/상대 3 · 4자리/).waitFor();
        await field('PvP 정적 테이블',panel).setInputFiles(tables.map(d=>file(d.file,d.source)));
        await field('초기 행동 게이지 난수',panel).selectOption('off');
        await field('로비 평가 방식',panel).selectOption('seed');
        await field('로비 Seed 목록',panel).fill(requested.join(' '));
        await field('PvP 상대 스킬 가정',panel).selectOption('1');
        await field('부분 조립 및 위 정책 가정으로 Seed 표본 평가',panel).check();
        await field('PvP 최대 행동 깊이',panel).fill('4');
    }
    try{
        await page.goto(url);
        if(loc==='server'){await button('설정').click();await field('실행 위치').selectOption('server');}
        await button('전투 시뮬레이터').click();await button('고급 DSL 편집').click();await button('새 문서 작업').click();
        await page.locator('label[aria-label="DSL 파일 가져오기"] input').setInputFiles(file('lobby-probe.battle',
            `(unit lobby-probe (stats (speed 50) (max_hp 1))
                (skill a-light (slot 1) (input_targets none) (effect damage (if (> (stat actor attack) 1000)
                    (each enemies (when (> (stat target max_hp) 530) (additional_damage 1000000)))
                    (targets enemies (damage 530)))))
                (skill z-heavy (slot 3) (input_targets none) (effect damage (targets enemies (damage 1000000)))))`));
        await page.getByRole('button',{name:'lobby-probe.battle'}).waitFor();
        await loadDraft(draft);await loadLobby();
        await field('아군 정책',panel).selectOption('both');
        await field('상대 정책',panel).selectOption('both');
        // Invalid input must not execute partial evaluation.
        await field('로비 Seed 목록',panel).fill('1 01');
        await button('상대 목록 Seed 표본 평가',panel).click();
        await panel.getByRole('alert').filter({hasText:/서로 다른 Seed/}).waitFor();
        assert.equal(await results.count(),0);
        const single=slot=>results.getByRole('region',{name:'상대 '+slot,exact:true});
        // Shared execution cap derives from the declared policy/hypothesis budget,
        // not the number of assembled worlds for an individual opponent.
        await field('로비 Seed 목록',panel).fill(Array.from({length:64},(_,i)=>String(i)).join(' '));
        await field('PvP 탐색 노드 한도',panel).fill('5000');
        await field('상대 정책별 가설 한도',panel).fill('12');
        await button('상대 목록 Seed 표본 평가',panel).click();
        await single(3).waitFor({timeout:60000});
        for(let slot=1;slot<=3;slot++){
            assert.equal(await single(slot).getByText(/Seed 표본 16\/64개 실행.*미실행 48개/).count(),4);
            const capped=await download('분석 내보내기',single(slot));
            assert(capped.runs.every(run=>run.input.seeds.length===64&&run.input.budget.maxSeeds===16));
        }
        await field('PvP 탐색 노드 한도',panel).fill('3000');
        await field('상대 정책별 가설 한도',panel).fill('1');
        await field('로비 Seed 목록',panel).fill(requested.join(' '));
        await button('상대 목록 Seed 표본 평가',panel).click();
        await single(3).waitFor({timeout:60000});
        for(let slot=1;slot<=3;slot++)await checkRuns(single(slot),slot);
        const singleSeedMatrix=results.getByRole('region',{name:'공격 기준 비교'});
        await singleSeedMatrix.getByRole('cell',{name:'평가 당시 편성 상대 1'}).getByText(/가설·정책별 요청 3개 기준.*승리 3개.*미실행 0개/).waitFor();
        await singleSeedMatrix.getByRole('cell',{name:'평가 당시 편성 상대 2'}).getByText(/가설·정책별 요청 3개 기준.*승리 0 ~ 3개/).waitFor();
        const loss=single(2).getByRole('region',{name:'상대 정책 · 첫 합법 행동',exact:true})
            .getByRole('region',{name:'아군 첫 합법 행동 · team-spec-1 대표 경로',exact:true});
        const win=single(2).getByRole('region',{name:'상대 정책 · 첫 합법 행동',exact:true})
            .getByRole('region',{name:'아군 합법 행동 우선순위 · team-spec-1 대표 경로',exact:true});
        await button('대표 승패 기보 찾기',loss).click();
        await loss.getByText(/관측된 승리 경로 없음/).waitFor();await button('패배 기보 열기',loss).click();
        await page.getByRole('complementary',{name:'사건 이력'}).getByText(/a-light/).first().waitFor();await button('분석').click();
        await button('대표 승패 기보 찾기',win).click();
        await win.getByText(/관측된 패배 경로 없음/).waitFor();await button('승리 기보 열기',win).click();
        await page.getByRole('complementary',{name:'사건 이력'}).getByText(/z-heavy/).first().waitFor();await button('분석').click();
        await button('작업공간에 보관',single(2)).click();
        if(loc==='server')await field('저장 위치',workspace).selectOption('server');
        await field('새 작업 이름',workspace).fill('PvP Seed one');await button('현재 작업 저장',workspace).click();
        const saved=workspace.getByRole('region',{name:'저장한 PvP 평가'});
        await saved.getByText(/로비 상대 2번/).waitFor();
        const one=await download('작업 JSON 내보내기',workspace);
        for(const run of one.payload.record.runs)assert.deepEqual(run.input.seeds,requested);
        // Reload and restore the actual record (without the original lobby).
        await page.reload();
        if(loc==='server'){await button('설정').click();await field('실행 위치').selectOption('server');}
        await button('작업공간').click();
        if(loc==='server')await field('저장 위치',workspace).selectOption('server');
        await button('PvP Seed one',workspace).click();
        await saved.getByText(/로비 상대 2번/).waitFor();
        if(loc==='server')await field('정제된 PvP 입력을 실행 서버로 보내기 허용',saved).check();
        await button('저장 입력으로 재실행',saved).click();
        const rerun=saved.getByRole('region',{name:'PvP 재실행 결과'});
        await rerun.getByText(/Seed 표본 3\/3개 실행/).first().waitFor();
        assert.equal(await rerun.getByText(/패배 3개/).count(),2);
        assert.equal(await rerun.getByText(/승리 3개/).count(),2);
        // Same explicit seed list, across every opponent and two frozen lineups.
        await loadDraft(draft);await loadLobby();
        await field('로비 편성 이름',panel).fill('Seed 기준');await button('현재 로비 편성 담기',panel).click();
        const alternative=structuredClone(draft);alternative.participants[0].stats.attack='1200';
        await loadDraft(alternative);
        await field('로비 편성 이름',panel).fill('Seed 대안');await button('현재 로비 편성 담기',panel).click();
        await button('같은 로비 편성 비교',panel).click();
        const cell=(slot,name)=>results.getByRole('region',{name:'상대 '+slot+' · '+name,exact:true});
        await cell(3,'Seed 대안').waitFor({timeout:60000});
        for(const name of ['Seed 기준','Seed 대안'])for(let slot=1;slot<=3;slot++)await checkRuns(cell(slot,name),slot);
        const matrix=results.getByRole('region',{name:'공격 기준 비교'});
        assert.equal(await matrix.getByText(/표본 비교 · Exact 판정 없음/).count(),6);
        assert.equal(await matrix.getByLabel('최소 조건부 승률 (%)').count(),0);
        await matrix.getByRole('cell',{name:'Seed 기준 상대 1'}).getByText(/요청 3개 기준.*승리 3개/).waitFor();
        await matrix.getByRole('cell',{name:'Seed 대안 상대 2'}).getByText(/요청 3개 기준.*승리 3개/).waitFor();
        assert.equal(await cell(1,'Seed 기준').getByText(/승리 3개/).count(),1);
        assert.equal(await cell(2,'Seed 기준').getByText(/패배 3개/).count(),1);
        assert.equal(await cell(1,'Seed 대안').getByText(/패배 3개/).count(),1);
        assert.equal(await cell(2,'Seed 대안').getByText(/승리 3개/).count(),1);
        await button('전체 비교 작업공간에 보관',results).click();
        if(loc==='server')await field('저장 위치',workspace).selectOption('server');
        await field('새 작업 이름',workspace).fill('PvP Seed comparison');await button('현재 작업 저장',workspace).click();
        const archive=workspace.getByRole('region',{name:'저장한 PvP 비교'});
        await archive.getByText(/2개 편성 × 3개 상대/).waitFor();
        const whole=await download('작업 JSON 내보내기',workspace);
        assert.equal(whole.payload.record.cells.length,6);
        for(const cell of whole.payload.record.cells)for(const run of cell.record.runs)assert.deepEqual(run.input.seeds,requested);
        await field('작업 JSON 가져오기',workspace).setInputFiles(file('seed-comparison.json',JSON.stringify(whole)));
        await button('PvP Seed comparison',workspace).nth(1).waitFor();
        if(loc==='server')await field('정제된 PvP 입력을 실행 서버로 보내기 허용',archive).check();
        await button('저장 입력으로 재실행',archive).click();
        const replay=archive.getByRole('region',{name:'PvP 비교 재실행 결과'});
        await replay.getByText(/Seed 표본 3\/3개 실행/).first().waitFor({timeout:60000});
        assert.equal(await replay.getByText(/Seed 표본 3\/3개 실행/).count(),6);
        assert.equal(await replay.getByText(/조건부 승률/).count(),0);
        console.log('PvP Seed lobby',loc,'common explicit set, Native parity, witnesses, single/multi archive and no Exact threshold claim');
    }finally{await page.close();}
}
if(process.argv[1] && import.meta.url===pathToFileURL(process.argv[1]).href){
    const loc=process.argv.includes('--http')?'server':'wasm',config=process.env.BATTLELAB_CONFIGURATION??'Debug';
    const host=await browserHost(fileURLToPath(new URL('../',import.meta.url)),loc==='server',config);
    let browser;const native=nativeRuntime(config);
    try{await host.listen();browser=await chromium.launch(process.env.BATTLELAB_CHROMIUM?{executablePath:process.env.BATTLELAB_CHROMIUM}:{});await verifyPvpLobbyUi(browser,host.resolvedUrls.local[0],native.request,loc);}
    finally{await browser?.close();native.close();await host.close();}
}
