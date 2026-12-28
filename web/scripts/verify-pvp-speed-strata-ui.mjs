import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { lobbyFixture } from './pvp-lobby-fixture.mjs';
import { lobbyImport, parsePvpLobby } from '../src/scenario-builder/pvpLobby.ts';
import { pairedTransitions, seedCounts } from '../src/scenario-builder/pvpSamples.ts';

export async function verifyPvpSpeedStrataUi(browser,url,native,loc){
    const page=await browser.newPage({acceptDownloads:true,viewport:{width:1280,height:900}});page.setDefaultTimeout(60000);
    const b=(name,scope=page)=>scope.getByRole('button',{name,exact:true});
    const f=(name,scope=page)=>scope.getByLabel(name,{exact:true});
    const file=(name,buffer)=>({name,mimeType:'application/json',buffer:Buffer.from(buffer)});
    const {lobby,tables}=lobbyFixture();
    const match=lobby.PVPMatchInfo.MatchList[0];
    match.ItemList=match.ItemList.map((items,i)=>i?[]:items);
    const capture={PVPMatchInfo:{ExCharInfo:lobby.PVPMatchInfo.ExCharInfo.filter(c=>match.CharList.includes(c.CharUID)),MatchList:[match]}};
    const [team]=parsePvpLobby(JSON.stringify(capture));
    const draft={version:1,seed:'17',limit:'250',teams:['blue','red'],participants:Array.from({length:4},(_,i)=>({id:'a'+(i+1),
        definition:'speed-probe',team:'blue',stats:{speed:i?'1':'200'},element:'',levels:{},equipment:[],immunity:[],restrictions:[]})),actions:[]};
    const panel=page.locator('details[aria-label="PvP 상대 목록 승률"]');
    const workspace=page.getByRole('region',{name:'저장 작업공간'});
    const download=async(name,scope)=>{const d=page.waitForEvent('download');await b(name,scope).click();return JSON.parse(await readFile(await (await d).path(),'utf8'));};
    const run=async input=>{const r=await native(input);assert(r.ok,JSON.stringify(r.error));return r.data;};
    const compare=({evaluation,...rest})=>JSON.parse(JSON.stringify({...rest,evaluation},(k,v)=>['engine','classificationMs','samplingMs','sensitivityMs'].includes(k)?undefined:v));
    const hydrate=input=>({...input,teamSpec:{...input.teamSpec,inventory:{...input.teamSpec.inventory,files:lobbyImport(team,tables).files}}});
    const row=(region,name='상대 1')=>region.getByRole('region',{name,exact:true});
    const evidence=result=>result.evaluation.policies[0].results[0].evidence;
    try{
        await page.goto(url);if(loc==='server'){await b('설정').click();await f('실행 위치').selectOption('server');}
        await b('전투 시뮬레이터').click();await b('고급 DSL 편집').click();await b('새 문서 작업').click();
        await page.locator('label[aria-label="DSL 파일 가져오기"] input').setInputFiles(file('speed-probe.battle',
            '(unit speed-probe (stats (speed 200) (max_hp 1)) (skill strike (slot 1) (input_targets none) (effect damage (targets enemies (damage 1000000)))))'));
        await b('speed-probe.battle').waitFor();await b('시나리오 빌더').click();
        await f('초안 파일').setInputFiles(file('speed-draft.json',JSON.stringify(draft)));
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();await b('콘텐츠 검증').click();await b('현재 편성 분석').click();
        await panel.locator('summary').first().click();
        if(loc==='server')await f('계정 원본 및 인벤토리를 실행 서버로 보내기 허용',panel).check();
        await f('PvP 로비 JSON',panel).setInputFiles(file('pvp_info.json',JSON.stringify(capture)));
        await f('PvP 정적 테이블',panel).setInputFiles(tables.map(d=>file(d.file,d.source)));
        await panel.getByText(/상대 1 · 4자리/).waitFor();
        await panel.getByText('자리별 성장·계정 후보',{exact:true}).click();
        await f('가설 후보 JSON',panel).fill(JSON.stringify({slots:Array.from({length:4},()=>[{id:'level2',effectiveLevel:2,skills:{first:1,second:1,ultimate:1}}])}));
        await f('상대 정책별 가설 한도',panel).fill('1');
        await f('로비 평가 방식',panel).selectOption('seed');
        await f('부분 조립 및 위 정책 가정으로 Seed 표본 평가',panel).check();
        let snapshot=await page.evaluate(()=>sessionStorage.getItem('battlelab.builder.v1'));
        await b('상대 목록 Seed 표본 평가',panel).click();
        const seedResult=panel.getByRole('region',{name:'PvP Seed 표본 결과'});
        const selected=row(seedResult);await selected.getByText(/Seed 표본 64\/64개 실행/).waitFor();
        const exported=(await download('분석 내보내기',selected)).runs[0],request=hydrate(exported.input);
        assert.deepEqual(compare(await run(request)),compare(exported.result));
        assert.equal(Math.max(...exported.result.candidates[0].slots.map(s=>Number(s.stats.speed))),200);
        await selected.getByText('선택 상대 · 아군 속도 변화 비교',{exact:true}).click();
        await f('속도 후보 (최대 3개)',selected).fill('203 205 210');
        await f('초기 AG ON/OFF도 같은 Seed로 대조',selected).check();
        await b('동일 Seed 속도 비교 실행',selected).click();
        const speedResults=selected.getByRole('region',{name:'속도 비교 결과'});
        const tested=[];
        for(const ag of ['on','off']){
            let baseline;
            for(const speed of [200,203,205,210]){
                const cell=speedResults.getByRole('region',{name:'AG '+ag.toUpperCase()+' · 속도 '+speed+' · 첫 합법 행동',exact:true});
                await cell.waitFor();
                const variant={...request,documents:request.documents.map((d,i)=>i!==request.documents.length-1?d:{...d,source:d.source.replace('(fighter a1 speed-probe blue (speed 200))','(fighter a1 speed-probe blue (speed '+speed+'))').replace('(initial_gauge_random on)','(initial_gauge_random '+ag+')')})};
                delete variant.evidenceDetail;
                const observed=evidence(await run(variant)),count=seedCounts(observed,64);
                await cell.getByText(new RegExp('승리 '+count.groups.success+' · 패배 '+count.groups.failure+' · 미확정 '+count.groups.undetermined)).waitFor();
                if(speed===200)baseline=observed;
                else{const paired=pairedTransitions(baseline,observed);await cell.getByText(new RegExp('패→승 '+paired.lossToWin.length+' · 승→패 '+paired.winToLoss.length)).waitFor();}
                tested.push({ag,speed,win:count.groups.success});
            }
        }
        assert.equal(await page.evaluate(()=>sessionStorage.getItem('battlelab.builder.v1')),snapshot);
        console.log('PvP speed UI',loc,tested);
        // A representative actual transition is replayed with its same Seed.
        const transition=speedResults.getByRole('button',{name:/패→승 Seed .* 대표 기보 찾기/}).first();
        assert(await transition.count()>0,'expected a paired speed change');{await transition.click();await b('후보 기보 열기',speedResults).click();await page.getByRole('complementary',{name:'사건 이력'}).getByText(/strike/).first().waitFor();await b('분석').click();}
        // Give the two fastest actors a four-point AG head start. With the
        // actual assembled Delta speed 200, only a1+0 / rival+5 loses: 1/36.
        const rareDraft=structuredClone(draft);rareDraft.participants[0].stats.gauge='104';
        await b('시나리오 빌더').click();
        await f('초안 파일').setInputFiles(file('rare-draft.json',JSON.stringify(rareDraft)));
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();await b('콘텐츠 검증').click();await b('현재 편성 분석').click();
        if(!await panel.evaluate(el=>el.open))await panel.locator('summary').first().click();
        if(loc==='server')await f('계정 원본 및 인벤토리를 실행 서버로 보내기 허용',panel).check();
        await f('PvP 로비 JSON',panel).setInputFiles(file('pvp_info.json',JSON.stringify(capture)));
        await panel.getByText(/상대 1 · 4자리/).waitFor();
        await f('PvP 정적 테이블',panel).setInputFiles(tables.map(d=>file(d.file,d.source)));
        const profilesPanel=panel.getByText('자리별 성장·계정 후보',{exact:true}).locator('..');
        if(!(await profilesPanel.evaluate(el=>el.open)))await panel.getByText('자리별 성장·계정 후보',{exact:true}).click();
        await f('가설 후보 JSON',panel).fill(JSON.stringify({slots:Array.from({length:4},()=>[{id:'level2',effectiveLevel:2,skills:{first:1,second:1,ultimate:1}}])}));
        await f('상대 정책별 가설 한도',panel).fill('1');
        const gauges=panel.getByText('상대 초기 AG 설정',{exact:true}).locator('..');
        if(!(await gauges.evaluate(el=>el.open)))await panel.getByText('상대 초기 AG 설정',{exact:true}).click();
        await f('상대 1번 초기 AG (%)',panel).fill('100');
        snapshot=await page.evaluate(()=>sessionStorage.getItem('battlelab.builder.v1'));
        // Stratified UI: same assembled world; preserve Exact/Seed options.
        await f('로비 평가 방식',panel).selectOption('stratified');
        await f('부분 조립 및 위 정책 가정으로 층화 평가',panel).check();
        await f('층화 표본 한도',panel).fill('4096');
        await b('상대 목록 층화 평가',panel).click();
        await panel.getByRole('alert').filter({hasText:/2,000,000/}).waitFor();
        await f('층화 표본 한도',panel).fill('1');
        await f('PvP 탐색 노드 한도',panel).fill('100');
        await b('상대 목록 층화 평가',panel).click();
        const strata=panel.getByRole('region',{name:'PvP 층화 추정 결과'});
        const evaluated=row(strata);await evaluated.getByText(/층화 추정 ·/).waitFor();
        const limited=(await download('분석 내보내기',evaluated)).runs[0];
        const limitedNative=await run(hydrate(limited.input));assert.deepEqual(compare(limited.result),compare(limitedNative));
        assert.equal(limited.input.mode,'stratified');assert(!('goals' in limited.input));assert(!('budget' in limited.input));
        assert(Number(evidence(limited.result).mass.unrun.numerator)>0);
        const summary=strata.getByRole('region',{name:'공격 기준 비교'});
        await summary.getByRole('cell',{name:'평가 당시 편성 상대 1'}).getByText(/승리 추정.*미실행 (?!0%)/).waitFor();
        await f('층화 표본 한도',panel).fill('64');
        await b('상대 목록 층화 평가',panel).click();
        await evaluated.getByText(/층화 추정 ·/).waitFor();
        const completed=(await download('분석 내보내기',evaluated)).runs[0];
        assert.deepEqual(compare(completed.result),compare(await run(hydrate(completed.input))));
        assert.deepEqual(evidence(completed.result).mass.loss,{numerator:'1',denominator:'36'});
        await evaluated.getByText(/패배 .*\(1\/36\)/).waitFor();
        await summary.getByRole('cell',{name:'평가 당시 편성 상대 1'}).getByText(/승리 추정 97\.222% · 패배 추정 2\.778%/).waitFor();
        await b('대표 승패 기보 찾기',evaluated).click();
        await evaluated.getByText(/명시 초기 AG 보너스/).first().waitFor();
        const retained=(await download('분석 내보내기',evaluated)).runs[0].result.evaluation.policies[0].results[0].witnesses;
        assert(retained.win&&retained.loss);
        assert.equal(retained.loss.replay.initialGaugeBonuses.a1,0);assert.equal(retained.loss.replay.initialGaugeBonuses['pvp-lobby-slot-1'],5);
        await b('작업공간에 보관',evaluated).click();
        if(loc==='server')await f('저장 위치',workspace).selectOption('server');
        await f('새 작업 이름',workspace).fill('PvP stratified');await b('현재 작업 저장',workspace).click();
        const saved=workspace.getByRole('region',{name:'저장한 PvP 평가'});
        await saved.getByText(/명시 초기 AG 보너스/).first().waitFor();
        const archived=await download('작업 JSON 내보내기',workspace);
        const archivedWitness=archived.payload.record.runs[0].result.evaluation.policies[0].results[0].witnesses;
        for(const kind of ['win','loss']){assert.deepEqual(archivedWitness[kind]?.replay,retained[kind]?.replay);assert.deepEqual(archivedWitness[kind]?.actions,retained[kind]?.actions);assert.deepEqual(archivedWitness[kind]?.events,retained[kind]?.events);}
        assert.equal(archived.payload.record.runs[0].input.mode,'stratified');assert(!JSON.stringify(archived).includes('PVPMatchInfo'));
        await page.reload();if(loc==='server'){await b('설정').click();await f('실행 위치').selectOption('server');}
        await b('작업공간').click();if(loc==='server')await f('저장 위치',workspace).selectOption('server');
        await b('PvP stratified',workspace).click();
        await saved.getByText(/명시 초기 AG 보너스/).first().waitFor();
        if(loc==='server')await f('정제된 PvP 입력을 실행 서버로 보내기 허용',saved).check();
        await b('저장 입력으로 재실행',saved).click();await saved.getByRole('region',{name:'PvP 재실행 결과'}).getByText(/층화 추정 ·/).waitFor();
        assert.equal(await page.evaluate(()=>sessionStorage.getItem('battlelab.builder.v1')),snapshot);
        // Multiple lineups, each with an incomplete real assembly grid. The
        // comparison archive must preserve the missing cells and shared inputs.
        await b('전투 시뮬레이터').click();await b('시나리오 빌더').click();
        await f('초안 파일').setInputFiles(file('speed-draft.json',JSON.stringify(draft)));
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();await b('콘텐츠 검증').click();await b('현재 편성 분석').click();
        if(!await panel.evaluate(el=>el.open))await panel.locator('summary').first().click();
        if(loc==='server')await f('계정 원본 및 인벤토리를 실행 서버로 보내기 허용',panel).check();
        await f('PvP 로비 JSON',panel).setInputFiles(file('pvp_info.json',JSON.stringify(capture)));
        await panel.getByText(/상대 1 · 4자리/).waitFor();
        await f('PvP 정적 테이블',panel).setInputFiles(tables.map(d=>file(d.file,d.source)));
        await panel.getByText('자리별 성장·계정 후보',{exact:true}).click();
        const profile={id:'valid',effectiveLevel:2,skills:{first:1,second:1,ultimate:1}};
        await f('가설 후보 JSON',panel).fill(JSON.stringify({slots:[[profile,{...profile,id:'valid2'},{...profile,id:'invalid',transcendence:6}],...[1,2,3].map(()=>[profile])],
            accountProfiles:[{id:'default'},{id:'archive',archiveLevel:1,gifts:{}}]}));
        await f('상대 정책별 가설 한도',panel).fill('5');
        await f('로비 평가 방식',panel).selectOption('stratified');
        await f('층화 표본 한도',panel).fill('12');await f('PvP 탐색 노드 한도',panel).fill('20');
        await f('부분 조립 및 위 정책 가정으로 층화 평가',panel).check();
        await f('로비 편성 이름',panel).fill('Strata A');await b('현재 로비 편성 담기',panel).click();
        await f('로비 편성 이름',panel).fill('Strata B');await b('현재 로비 편성 담기',panel).click();
        await b('같은 로비 편성 비교',panel).click();
        const both=panel.getByRole('region',{name:'PvP 층화 추정 결과'});
        for(const name of ['Strata A','Strata B']){
            const cell=row(both,'상대 1 · '+name);await cell.getByText(/가설 6 · 시도 5 · 조립 불가 1 · 조립 미탐색 1/).waitFor();
            const r=(await download('분석 내보내기',cell)).runs[0];
            assert.deepEqual(compare(r.result),compare(await run(hydrate(r.input))));
        }
        await b('전체 비교 작업공간에 보관',both).click();
        if(loc==='server')await f('저장 위치',workspace).selectOption('server');
        await f('새 작업 이름',workspace).fill('PvP strata comparison');await b('현재 작업 저장',workspace).click();
        const multi=workspace.getByRole('region',{name:'저장한 PvP 비교'});await multi.getByText(/2개 편성 × 1개 상대/).waitFor();
        const matrix=await download('작업 JSON 내보내기',workspace);
        assert.equal(matrix.payload.record.cells.length,2);
        for(const c of matrix.payload.record.cells){assert.equal(c.record.runs[0].input.mode,'stratified');assert.deepEqual(c.record.runs[0].result.coverage,{total:6,attempted:5,unexplored:1,unassemblable:1});}
        if(loc==='server')await f('정제된 PvP 입력을 실행 서버로 보내기 허용',multi).check();
        await b('저장 입력으로 재실행',multi).click();
        const multiReplay=multi.getByRole('region',{name:'PvP 비교 재실행 결과'});
        await multiReplay.getByText(/가설 6 · 시도 5 · 조립 불가 1 · 조립 미탐색 1/).nth(1).waitFor();
        console.log('PvP stratified UI',loc,'native parity, limited mass, frozen root seed + actor AG witness and archive replay');
    }finally{await page.close();}
}
