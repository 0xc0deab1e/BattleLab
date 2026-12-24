import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
import {lobbyFixture} from './pvp-lobby-fixture.mjs';
import {lobbyImport,parsePvpLobby} from '../src/scenario-builder/pvpLobby.ts';

// Existing synthetic static table + ordinary weapon definition with a public
// text-only passive ID. The fixture uses synthetic stats, not GV802 real stats.
const omitted='equipment-passive/754';
function coverageFixture(){
    const {lobby,tables}=lobbyFixture();
    const edit=(name,fn)=>{const file=tables.find(d=>d.file===name),data=JSON.parse(file.source);fn(data);file.source=JSON.stringify(data);};
    edit('equipment.json',data=>{data['754']={...data['201'],name:'Surefire Greatsword (synthetic)'};});
    edit('equipment-passives.json',data=>{data['754']={name:'Destruction',textByTier:['single-target max-HP damage effect (model fixture)']};});
    const [deferred,,invalid]=lobby.PVPMatchInfo.MatchList;
    deferred.ItemList[0].find(item=>item.ItemID===201).ItemID=754;
    lobby.PVPMatchInfo.ExCharInfo.find(c=>c.CharUID===invalid.CharList[0]).TransStar=7;
    return {lobby,tables};
}
const file=(name,data)=>({name,mimeType:'application/json',buffer:Buffer.from(data)});
export async function verifyPvpModelCoverage(browser,url,native,loc){
    const {lobby,tables}=coverageFixture(),teams=parsePvpLobby(JSON.stringify(lobby));
    async function request(input){const reply=await native(input);assert(reply.ok,JSON.stringify(reply.error));return reply.data;}
    const imported=[]; // evaluate sequentially against the JSONL host
    for(const team of teams.slice(0,2))imported.push(await request(lobbyImport(team,tables,1)));
    assert(imported[0].characters[0].unsupported.includes(omitted));
    assert(!imported[1].characters[0].unsupported.includes(omitted));
    const ally=(report)=>{
        const row=report.characters[0];
        // Equivalent to ownedParticipant with an explicit speed/HP probe.
        return {id:'owned-ally',definition:row.contentId,team:'blue',stats:{...row.stats,growth:String(row.progress.displayStars),speed:'1',hp:'1'},
            element:'',levels:Object.fromEntries(Object.entries(row.levels).map(([id,level])=>[id,String(level)])),
            equipment:row.equipment,equipmentRanks:row.equipmentRanks,sharedEquipment:row.sharedEquipment,immunity:[],restrictions:[],
            imported:{version:report.version,evidence:row.evidence,progress:row.progress,definitionId:row.definitionId,
                effectiveDefinitionId:row.effectiveDefinitionId,gear:row.gear,complete:row.complete,
                diagnostics:row.diagnostics.map(d=>d.code),assumptions:row.assumptions,unsupported:row.unsupported}};
    };
    const draft=(index,win)=>({version:1,seed:'17',limit:'250',teams:['blue','red'],libraryRoots:['outerplane/delta'],
        participants:[{id:'coverage-probe',definition:'coverage-probe',team:'blue',
            stats:{gauge:'100',attack:win?'2000':'1'},element:'',levels:{},equipment:[],immunity:[],restrictions:[]},ally(imported[index])],actions:[]});
    const page=await browser.newPage({acceptDownloads:true,viewport:{width:1280,height:900}});page.setDefaultTimeout(30000);
    const b=(name,scope=page)=>scope.getByRole('button',{name,exact:true});
    const f=(name,scope=page)=>scope.getByLabel(name,{exact:true});
    const panel=page.locator('details[aria-label="PvP 상대 목록 승률"]'),workspace=page.getByRole('region',{name:'저장 작업공간'});
    async function load(value){
        await b('시나리오 빌더').click();await f('초안 파일').setInputFiles(file('coverage-draft.json',JSON.stringify(value)));
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();await b('콘텐츠 검증').click();await b('현재 편성 분석').click();
    }
    const download=async(name,scope)=>{const p=page.waitForEvent('download');await b(name,scope).click();return JSON.parse(await readFile(await (await p).path(),'utf8'));};
    const compare=({evaluation,...rest})=>({...rest,evaluation:evaluation&&Object.fromEntries(Object.entries(evaluation).filter(([key])=>key!=='engine'))});
    try{
        await page.goto(url);if(loc==='server'){await b('설정').click();await f('실행 위치').selectOption('server');}
        await b('전투 시뮬레이터').click();await b('고급 DSL 편집').click();await b('새 문서 작업').click();
        await page.locator('label[aria-label="DSL 파일 가져오기"] input').setInputFiles(file('coverage-probe.battle',
            '(unit coverage-probe (stats (speed 50) (max_hp 1)) (skill strike (slot 1) (input_targets none) (effect damage (when (> (stat actor attack) 1000) (targets enemies (damage 1000000))))))'));
        await b('coverage-probe.battle').waitFor();await load(draft(0,true));
        if(!await panel.evaluate(el=>el.open))await panel.locator('summary').first().click();
        if(loc==='server')await f('계정 원본 및 인벤토리를 실행 서버로 보내기 허용',panel).check();
        await f('PvP 로비 JSON',panel).setInputFiles(file('pvp_info.json',JSON.stringify(lobby)));
        await panel.getByText(/상대 3 · 4자리/).waitFor();
        await f('PvP 정적 테이블',panel).setInputFiles(tables.map(d=>file(d.file,d.source)));
        await f('초기 행동 게이지 난수',panel).selectOption('off');
        const profile={id:'chosen',effectiveLevel:2,transcendence:5,skills:{first:1,second:1,ultimate:1}};
        await panel.getByText('자리별 성장·계정 후보',{exact:true}).click();
        const setProfiles=async first=>f('가설 후보 JSON',panel).fill(JSON.stringify({slots:[first,...Array.from({length:3},()=>[profile])],accountProfiles:[{id:'chosen',archiveLevel:0,gifts:{}}]}));
        await setProfiles([profile]);await f('상대 정책별 가설 한도',panel).fill('1');
        await f('부분 조립 및 위 정책 가정으로 조건부 승률 계산',panel).check();
        await f('로비 편성 이름',panel).fill('Deferred ally');await b('현재 로비 편성 담기',panel).click();
        await load(draft(1,false));await f('로비 편성 이름',panel).fill('Supported ally');await b('현재 로비 편성 담기',panel).click();
        await b('같은 로비 편성 비교',panel).click();
        const results=panel.getByRole('region',{name:'PvP 조건부 승률 결과'});
        const row=(slot,name)=>results.getByRole('region',{name:'상대 '+slot+' · '+name,exact:true});
        const matrix=results.getByRole('region',{name:'공격 기준 비교'});
        await row(3,'Supported ally').waitFor();console.log('model coverage matrix ready');await f('최소 조건부 승률 (%)',matrix).fill('90');
        const cell=(slot,name)=>matrix.getByRole('cell',{name:name+' 상대 '+slot,exact:true});
        for(const [name,win] of [['Deferred ally',true],['Supported ally',false]]){
            for(const slot of [1,2]){
                const r=row(slot,name),c=cell(slot,name);
                await c.getByText(win?/기준 충족/:/기준 미충족/).waitFor();
                await c.getByText(/불완전 0/).waitFor();
                const text=win?'100% ~ 100%':'0% ~ 0%';
                await r.getByText(new RegExp('조건부 승률 '+text)).waitFor();
                const scope=c.locator('[aria-label="모델 적용 범위"]');
                await scope.getByText(new RegExp('모델 미지원 효과 · 아군 '+(win?'1':'0')+'자리.*상대 '+(slot===1?'1':'0')+'/1가설')).waitFor();
                await scope.getByText(/모델 미확인 · 아군 [12]자리/).waitFor(); // manual attacker / possible partial account
                const exported=await download('분석 내보내기',r),entry=exported.runs[0];
                assert.equal(exported.allyCoverage[1].unsupported.includes(omitted),win);
                const input={...entry.input,teamSpec:{...entry.input.teamSpec,inventory:{...entry.input.teamSpec.inventory,files:lobbyImport(teams[slot-1],tables).files}}};
                assert.deepEqual(compare(entry.result),compare(await request(input)));
                assert.equal(entry.result.candidates[0].slots[0].unsupported.includes(omitted),slot===1);
                assert.equal(entry.result.evaluation.policies[0].results[0].evidence.complete,true);console.log('coverage cell verified',name,slot);
            }
            await cell(3,name).getByText(/불확정/).waitFor();
            await row(3,name).getByText(/조립 불가 1/).waitFor();
        }
        const frozen=row(1,'Deferred ally');
        await frozen.getByText('평가 당시 아군 모델 적용 근거',{exact:true}).click();
        await frozen.getByText('미지원 효과: '+omitted,{exact:true}).waitFor();
        await frozen.getByRole('region',{name:'team-spec-1',exact:true}).getByText(new RegExp('상대 1번 자리 · 미지원 효과: '+omitted)).waitFor();
        // Changing the working draft must not rewrite the captured ally snapshot.
        await load(draft(1,true));
        await frozen.getByText('미지원 효과: '+omitted,{exact:true}).waitFor();
        await b('전체 비교 작업공간에 보관',results).click();
        if(loc==='server')await f('저장 위치',workspace).selectOption('server');
        await f('새 작업 이름',workspace).fill('Model coverage');await b('현재 작업 저장',workspace).click();
        const archive=workspace.getByRole('region',{name:'저장한 PvP 비교'});
        await archive.getByText(/2개 편성 × 3개 상대/).waitFor();
        const stored=await download('작업 JSON 내보내기',workspace);console.log('coverage archive stored');
        const packed=stored.payload.record.cells.find(c=>c.lineupIndex===0&&c.slot===1).record;
        assert.deepEqual(packed.allyCoverage.map(c=>c.position),[1,2]);
        assert(packed.allyCoverage[1].unsupported.includes(omitted));
        assert(!JSON.stringify(packed.allyCoverage).includes('owned-ally'));
        assert(!JSON.stringify(stored).includes('synthetic-private-name'));
        await page.reload();if(loc==='server'){await b('설정').click();await f('실행 위치').selectOption('server');}
        await b('작업공간').click();if(loc==='server')await f('저장 위치',workspace).selectOption('server');
        await b('Model coverage',workspace).click();
        const saved=archive.getByRole('region',{name:'Deferred ally 상대 1',exact:true});
        await saved.getByText(/모델 미지원 효과 · 아군 1자리.*상대 1\/1가설/).waitFor();
        const control=archive.getByRole('region',{name:'Supported ally 상대 2',exact:true});
        await control.getByText(/모델 미지원 효과 · 아군 0자리.*상대 0\/1가설/).waitFor();
        if(loc==='server')await f('정제된 PvP 입력을 실행 서버로 보내기 허용',archive).check();
        await b('저장 입력으로 재실행',archive).click();
        const replay=archive.getByRole('region',{name:'PvP 비교 재실행 결과'});
        await replay.getByRole('region',{name:'Deferred ally 상대 1',exact:true}).getByText(/모델 미지원 효과 · 아군 1자리.*상대 1\/1가설/).waitFor();
        // Legacy version with no ally metadata: archived opponent evidence remains
        // known, but ally coverage must not become an empty supported list.
        const old=structuredClone(stored);old.info.name='Legacy model coverage';
        for(const c of old.payload.record.cells)if(c.record)delete c.record.allyCoverage;
        await f('작업 JSON 가져오기',workspace).setInputFiles(file('legacy-model-coverage.json',JSON.stringify(old)));
        await b('Legacy model coverage',workspace).waitFor();await b('Legacy model coverage',workspace).click();
        await archive.getByRole('region',{name:'Deferred ally 상대 1',exact:true}).getByText(/모델 미지원 효과 · 아군 확인 불가 · 상대 1\/1가설/).waitFor();
        // Different hypotheses on fixed equipment: assembled candidate, failure,
        // and unexplored candidate remain separate from deferred effect metadata.
        await b('전투 시뮬레이터').click();await load(draft(0,true));
        if(!await panel.evaluate(el=>el.open))await panel.locator('summary').first().click();
        if(loc==='server')await f('계정 원본 및 인벤토리를 실행 서버로 보내기 허용',panel).check();
        await f('PvP 로비 JSON',panel).setInputFiles(file('pvp_info.json',JSON.stringify(lobby)));
        await panel.getByText(/상대 3 · 4자리/).waitFor();await f('PvP 정적 테이블',panel).setInputFiles(tables.map(d=>file(d.file,d.source)));
        await panel.getByText('자리별 성장·계정 후보',{exact:true}).click();await setProfiles([profile,{...profile,id:'conflict',transcendence:7},{...profile,id:'unrun'}]);
        await f('상대 정책별 가설 한도',panel).fill('2');await f('초기 행동 게이지 난수',panel).selectOption('off');
        await f('부분 조립 및 위 정책 가정으로 조건부 승률 계산',panel).check();
        await b('상대 목록 승률 평가',panel).click();
        const partial=results.getByRole('region',{name:'상대 1',exact:true});
        await partial.getByText(/가설 3 · 시도 2 · 조립 불가 1 · 조립 미탐색 1/).waitFor();
        await partial.getByText(/모델 미지원 효과 · 아군 1자리.*상대 1\/1가설/).waitFor();
        console.log('PvP model coverage',loc,'actual Import + 4-slot assembly, Exact conditional 100/0, deferred/control, missing, archive freeze/legacy/replay');
    }catch(error){console.log('model-coverage failure',await panel.innerText().catch(()=>''));throw error;}finally{await page.close();}
}
