import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { chromium } from 'playwright';
import { createServer } from 'vite';
import { browserHost } from './execution-hosts.mjs';
import { lobbyFixture } from './pvp-lobby-fixture.mjs';
import { parsePvpLobby } from '../src/scenario-builder/pvpLobby.ts';

// Synthetic saved outputs, not claims about live matches or estimates from test inputs.
const rat=(n,d=1)=>({numerator:String(n),denominator:String(d)});
const bound=(low,high=low)=>({lower:low,upper:high});
const exact=(win,partial=false)=>({kind:'exact',complete:!partial,success:rat(win),failure:rat(partial?0:1-win),
    indeterminate:rat(partial?1:0),total:rat(1),unexplored:rat(0),error:rat(0),policyRejected:rat(0),constraintExcluded:rat(0),
    successLowerBound:rat(win),successUpperBound:rat(partial?1:win),attempts:'1',choiceNodes:'0',splits:'0',
    attemptLimitReached:false,nodeLimitReached:false,splitLimitReached:false,errors:[]});
const seed={kind:'seed',complete:false,samples:[{seed:'1',status:'success',error:null},{seed:'2',status:'undetermined',error:null}],
    unrunSeeds:['3'],successLowerBound:rat(1,3),successUpperBound:rat(1)};
const strata={kind:'initial_gauge_analysis',complete:false,strategy:'first_actor',actors:[],reversiblePairs:[],gridPoints:36,
    classificationAssignments:36,samples:2,sampleBudgetRemaining:0,firstActorCompared:0,firstActorMismatches:0,strata:[],
    mass:{win:rat(0),loss:rat(35,36),draw:rat(0),unresolved:rat(0),unrun:rat(1,36),error:rat(0)},
    sensitivity:[],unrunSensitivity:0,classificationMs:0,samplingMs:0,sensitivityMs:0};
function fixture(){
    const {lobby,tables}=lobbyFixture(),team=parsePvpLobby(JSON.stringify(lobby))[0];
    const versionTable=tables.find(doc=>doc.file==='version.json');
    const version=JSON.parse(versionTable.source);
    const inventory={version:{schema:version.schema,resource:version.resVersion,hash:version.hash},
        tables:[versionTable],characters:team.characters,items:team.items};
    const documents=[{file:'pvp-synthetic-review.battle',source:'(unit probe (skill test-s1 (slot 1)) (skill test-s3 (slot 3)) (skill slotless))'}];
    let sequence=0;
    const capture=()=>new Date(Date.UTC(2026,0,1,0,0,sequence++)).toISOString();
    const actual=outcome=>({outcome,note:'synthetic observation',matchCondition:'same'});
    const unit=(id,team)=>({id,definitionId:'probe',team,hp:100,maxHp:100,isDead:false,gauge:rat(100),
        turnsConsumed:'0',baseStats:{},effectiveStats:{},element:'none',cooldowns:{},statuses:[]});
    const state={units:[unit('ally-z','blue'),unit('ally-a','blue'),unit('enemy2','red'),unit('enemy1','red')],
        turnsConsumed:'0',time:rat(0),nextStatusId:'1',drawCount:'0',extraTurn:null,seed:'1',turnLimit:50};
    const witness=(actorId,skillId,initialState=state)=>({replay:{kind:'seed',seed:'1',initialGaugeBonuses:{}},
        actions:[{actorId,skillId,burstLevel:0,targets:[]}],state,initialState,outcome:{kind:'victory',team:'red'},
        events:[{kind:'automatic',data:{actorId:'enemy1'}}],
        damageCoverage:{resolvedRequests:0,unquantifiedContacts:0,modeledHpLost:'0',totalHpLost:'0'}});
    const allyCoverage=[{position:1,source:'imported',unsupported:[],diagnostics:[],incomplete:false,metadataIncomplete:false}];
    function makeRecord(mode,evidences,outcome,options={}){
        const policies=evidences.map((_,i)=>({id:'ally '+(i+1),firstLegal:true}));
        const slots=Array.from({length:4},(_,i)=>({actorId:'enemy'+(i+1),position:i+1,profiles:[{id:'public'}]}));
        const common={op:'evaluate_opponent_team_specs',teamId:'blue',requireBattleEnd:true,policies,
            teamSpec:{slots,accountProfiles:[{id:'profile'}],firstLegal:true,budget:1},minSuccess:1};
        const goalMode={horizon:{maxDepth:50},goals:[{name:'win',condition:{kind:'victory',teamId:'blue'}}]};
        const input=mode==='stratified'?{...common,mode,seed:'1',maxSamples:2,maxDepth:50,maxNodes:100}
            :{...common,...goalMode,mode,...(mode==='seed'?{seeds:['1','2','3']}:{})};
        const candidate={id:'h1',accountProfileId:'profile',accountUncertainty:[],
            slotProfiles:slots.map(s=>({actorId:s.actorId,profileId:'public'})), status:'evaluated',
            slots:slots.map(s=>({actorId:s.actorId,profileId:'public',effectiveLevel:1,transcendence:1,
                skillLevels:[1,1,1],confirmed:{effectiveLevel:1,transcendence:1,skillLevels:[1,1,1]},
                assumptions:[],diagnostics:[],unsupported:[],stats:{}}))};
        if(options.gap) candidate.slots[0].unsupported=['equipment-passive/999'];
        const emptyAggregate={mean:bound(rat(0)),worst:bound(rat(0)),weighted:null};
        const rows=evidences.map(e=>({verdict:'undetermined',goalObservations:[],evidence:e,
            success:bound(e.successLowerBound??rat(0),e.successUpperBound??rat(1)),observedMass:rat(1),
            victoryRate:null,expectedSurvivors:null,expectedDamage:null}));
        const result={kind:'opponent_team_spec_evaluation',coverage:{total:1,attempted:1,unexplored:0,unassemblable:0},
            candidates:[candidate],evaluation:{kind:'opponent_hypothesis_evaluation',engine:'synthetic-model-v1',teamId:'blue',
                hypotheses:[{id:'h1',weight:null}],policies:policies.map((p,i)=>({id:p.id,information:'public_legal_choices',
                    results:[rows[i]],aggregate:emptyAggregate})),
                completeInformation:{information:'hypothesis_id',aggregate:emptyAggregate,results:[]}}};
        return {slot:1,units:['Delta','Delta','Delta','Delta'],capturedAt:capture(),documents,allyCoverage,inventory,
            runs:[{policy:'opponent first',input,result}],...(outcome===undefined?{}:{actual:actual(outcome)})};
    }
    const mismatch=makeRecord('exact',[exact(0)],'win');
    mismatch.actual.firstActor={side:'ally',position:2};
    mismatch.actual.firstSkill=3;
    mismatch.runs[0].result.evaluation.policies[0].results[0].witnesses={win:null,loss:witness('ally-a','test-s3')};
    const repeated={...structuredClone(mismatch),capturedAt:capture(),actual:actual('loss')};
    const mixed=makeRecord('exact',[exact(0),exact(1)],'win');
    const first=makeRecord('exact',[exact(0)],undefined),second=makeRecord('exact',[exact(1)],undefined);
    first.runs[0].result.evaluation.policies[0].results[0].witnesses={win:null,loss:witness('enemy1','slotless')};
    second.runs[0].result.evaluation.policies[0].results[0].witnesses={win:witness('ally-z','test-s1'),loss:null};
    const packed=({documents:_d,inventory:_i,actual:_a,...fields})=>({...fields,documentRefs:[0],inventoryRef:0});
    const {tables:_tables,...inventoryWithoutTables}=inventory;
    const comparison={comparison:true,capturedAt:capture(),lineups:['선택 편성','비선택 편성'],slots:[1],
        documents:[...documents,versionTable],inventories:[{...inventoryWithoutTables,tableRefs:[1]}],
        cells:[{lineupIndex:0,slot:1,record:packed(first)},{lineupIndex:1,slot:1,record:packed(second)}],
        actual:{...actual('win'),lineupIndex:0,slot:1,firstActor:{side:'opponent',position:2},firstSkill:1}};
    const unavailable={...structuredClone(comparison),capturedAt:capture(),
        cells:[{lineupIndex:0,slot:1,error:'synthetic assembly failure'},comparison.cells[1]]};
    const legacy=makeRecord('exact',[exact(0)],'win');
    delete legacy.actual.matchCondition;
    const unknown=makeRecord('exact',[exact(0)],'win');
    unknown.actual.matchCondition='unknown';
    unknown.actual.firstSkill=1;
    const different=makeRecord('exact',[exact(0)],'win');
    different.actual.matchCondition='different';
    different.actual.firstActor={side:'opponent',position:1};
    different.runs[0].result.evaluation.policies[0].results[0].witnesses={win:null,loss:witness('enemy1','test-s1',null)};
    const cases=[
        ['확정 반대',mismatch,'contradiction'],['동일 내용 복제',structuredClone(mismatch),'contradiction'],
        ['별도 캡처',repeated,'possible'],['부분 Exact',makeRecord('exact',[exact(0,true)],'win'),'unresolved'],
        ['결과 없음',makeRecord('exact',[exact(1)],undefined),'missing_outcome'],
        ['실제 미확인',makeRecord('exact',[exact(1)],'unknown'),'unknown'],
        ['실제 미실행',makeRecord('exact',[exact(1)],'not_played'),'not_played'],
        ['혼합 정책',mixed,'mixed'],['Seed',makeRecord('seed',[seed],'loss'),'unresolved'],
        ['층화',makeRecord('stratified',[strata],'win'),'unresolved'],
        ['선택 조합',comparison,'contradiction'],['조립 불가 선택',unavailable,'missing_prediction'],
        ['지원 공백',makeRecord('exact',[exact(0)],'win',{gap:true}),'unresolved'],
        ['이전 기록',legacy,'condition_unknown'],['조건 미확인',unknown,'condition_unknown'],
        ['조건 상이',different,'condition_different']
    ];
    return cases.map(([title,record,expected],i)=>({expected,archive:{format:'battlelab-local-workspace',version:1,
        info:{id:'f0000000-0000-4000-8000-'+String(i+1).padStart(12,'0'),kind:'pvp',
            name:'review700 '+title,description:'synthetic archive only',updatedAt:capture(),versions:{workspace:1,protocol:1}},
        payload:{kind:'pvp',record}}}));
}
export async function verifyPvpArchiveReview(browser,url,place='local'){
    const page=await browser.newPage({acceptDownloads:true});
    const cases=fixture();
    const errors=[],writes=[],executions=[];
    page.on('pageerror',error=>errors.push(error.message));
    page.on('request',request=>{
        if(request.url().includes('/api/v1/resources')&&request.method()!=='GET') writes.push(request.method());
        if(request.url().includes('/execute/')) executions.push(request.method());
    });
    page.setDefaultTimeout(30000);
    const file=archive=>({name:'pvp-review.json',mimeType:'application/json',buffer:Buffer.from(JSON.stringify(archive))});
    const shelf=page.getByRole('region',{name:'저장 작업공간'});
    const button=(name,scope=page)=>scope.getByRole('button',{name,exact:true});
    const heading=name=>shelf.getByRole('heading',{name,exact:true});
    async function exported(){
        const pending=page.waitForEvent('download');await button('작업 JSON 내보내기',shelf).click();
        return JSON.parse(await readFile(await (await pending).path(),'utf8'));
    }
    try{
        await page.goto(url);
        // Test classification independently from rendering using the production archive decoder.
        const core=await page.evaluate(async values=>{
            const {safePayload}=await import('/src/workspace/model.ts');
            const {reviewEntry,summarizeReview}=await import('/src/workspace/pvpArchiveReviewModel.ts');
            const rows=[];
            for(const {archive} of values) rows.push(await reviewEntry({...archive,payload:safePayload(archive.payload)}));
            return summarizeReview(rows,[],[],values.length);
        },cases);
        assert.deepEqual(core.rows.map(row=>row.status),cases.map(c=>c.expected));
        assert.equal(core.exactCopies,1);
        assert.equal(core.rows[1].duplicateOf,core.rows[0].id);
        assert.equal(core.rows[2].duplicateOf,undefined);
        assert(core.rows[2].sameInputRecords>1);
        assert.equal(core.rows[10].worlds.length,1,'nonselected comparison cell must not contribute');
        assert.equal(core.rows[10].expected,1);
        assert.equal(core.rows[11].worlds.length,0);
        assert.equal(core.rows[12].conditionalMismatch,true,'conditional mismatch shown, not conclusive with model gaps');
        assert.equal(core.rows[13].matchCondition,'unknown','legacy is not assumed same');
        assert.equal(core.rows[13].conditionalMismatch,true);
        assert.equal(core.rows[15].conditionalMismatch,true);
        const matched=core.rows[0].worlds[0].firstActions[0];
        assert.equal(matched.actorMatch,'match');
        assert.equal(matched.skillMatch,'match');
        const comparisonAction=core.rows[10].worlds[0].firstActions;
        assert.equal(comparisonAction.length,1);
        assert.deepEqual(comparisonAction[0].actor,{side:'opponent',position:1},'opponent uses explicit slot, not witness array order');
        assert.equal(comparisonAction[0].actorMatch,'different');
        assert.equal(comparisonAction[0].skillMatch,'unknown','slotless skill is not guessed');
        assert.equal(core.rows[14].worlds[0].firstActions.length,0);
        assert.equal(core.rows[15].worlds[0].firstActions[0].actorMatch,'unknown','missing initial state is not inferred');
        const seedReview=core.rows[8].worlds[0].evidence;
        assert.equal(seedReview.counts.requested,3);
        assert.equal(seedReview.counts.unrun,1);
        assert.equal(seedReview.counts.groups.undetermined,1);
        assert.deepEqual(core.rows[9].worlds[0].evidence.mass.unrun,rat(1,36));

        await button('작업공간').click();
        if(place==='server') await shelf.getByLabel('저장 위치',{exact:true}).selectOption('server');
        for(const {archive} of cases){
            await shelf.locator('input[aria-label="작업 JSON 가져오기"]:enabled').waitFor();
            await shelf.getByLabel('작업 JSON 가져오기',{exact:true}).setInputFiles(file(archive));
            await heading(archive.info.name).waitFor();
            await shelf.getByRole('button',{name:'작업 JSON 내보내기',exact:true}).waitFor();
        }
        await button('review700 확정 반대',shelf).click();
        await heading('review700 확정 반대').waitFor();
        const before=await exported();
        assert(!JSON.stringify(before).includes('synthetic-private-name'));
        // Refresh from the saved repository; the comparison must not depend on transient or rerun state.
        await page.reload();await button('작업공간').click();
        if(place==='server') await shelf.getByLabel('저장 위치',{exact:true}).selectOption('server');
        await shelf.getByLabel('저장 작업 검색',{exact:true}).fill('review700 ');
        await button('review700 확정 반대',shelf).waitFor();
        const panel=shelf.locator('details[aria-label="PvP 저장 예측 대조"]');
        await panel.locator('summary').first().click();
        const beforeReads=[writes.length,executions.length];
        await button('표시된 자료 모두 선택',panel).click();
        await button('선택 기록 대조',panel).click();
        const result=panel.getByRole('region',{name:'PvP 저장 대조 결과'});
        await result.getByText(/선택 기록 16건 · 읽은 PvP 기록 16건 · 실제 승\/패 입력 기록 13건.*동일 내용 복제 1건/).waitFor();
        await result.getByText(/확정 저장 모델과 모순 2건 \(동일 내용 복제 제외\)/).waitFor();
        const mismatchRow=result.locator('details[aria-label="저장 대조 review700 확정 반대"]');
        await mismatchRow.locator('summary').click();
        await mismatchRow.getByText(/Exact 조건부 승률 0%/).waitFor();
        await mismatchRow.getByText(/대표 패배 기보 첫 선택 행동: 아군 2번 · S3 · 행동자 일치 · 스킬 슬롯 일치/).waitFor();
        const seedRow=result.locator('details[aria-label="저장 대조 review700 Seed"]');
        await seedRow.locator('summary').click();
        await seedRow.getByText(/Seed 요청 3개 · 2\/3개 실행.*미확정 1개.*미실행 1개/).waitFor();
        const strataRow=result.locator('details[aria-label="저장 대조 review700 층화"]');
        await strataRow.locator('summary').click();
        await strataRow.getByText(/층화 추정.*미실행.*\(1\/36\).*Exact 보장 아님/).waitFor();
        const comparisonRow=result.locator('details[aria-label="저장 대조 review700 선택 조합"]');
        await comparisonRow.locator('summary').click();
        await comparisonRow.getByText(/요청 정책·가설 조합 1개/).waitFor();
        assert.equal(await comparisonRow.getByRole('heading',{level:5}).count(),1);
        await result.getByLabel('확정 저장 모델과 모순만 표시',{exact:true}).check();
        assert.equal(await result.locator('details[aria-label^="저장 대조 "]').count(),2);
        await result.getByLabel('확정 저장 모델과 모순만 표시',{exact:true}).uncheck();
        if(!await mismatchRow.evaluate(el=>el.open))await mismatchRow.locator('summary').click();
        await button('원본 기록 열기',mismatchRow).click();
        await heading('review700 확정 반대').waitFor();
        const after=await exported();
        assert.deepEqual(after,before,'review must not modify saved metadata or payload');
        assert.deepEqual([writes.length,executions.length],beforeReads,'review must not write or run Runtime');
        // Edit only actual observations, then reload and verify the frozen input did not change.
        await button('review700 이전 기록',shelf).click();
        await heading('review700 이전 기록').waitFor();
        const legacyBefore=(await exported()).payload.record;
        assert.equal(legacyBefore.actual.matchCondition,'unknown');
        await shelf.getByLabel('실제 경기 비교 조건',{exact:true}).selectOption('same');
        await shelf.getByLabel('실제 첫 행동자',{exact:true}).selectOption('ally:2');
        await shelf.getByLabel('실제 첫 선택 스킬',{exact:true}).selectOption('3');
        await button('실제 결과 저장',shelf).click();
        await shelf.getByText('실제 결과를 저장했습니다.',{exact:true}).waitFor();
        const edited=(await exported()).payload.record;
        assert.deepEqual(edited.actual,{...legacyBefore.actual,matchCondition:'same',firstActor:{side:'ally',position:2},firstSkill:3});
        assert.deepEqual({...edited,actual:legacyBefore.actual},legacyBefore,'only actual changes');
        await button('review700 선택 조합',shelf).click();
        await heading('review700 선택 조합').waitFor();
        await shelf.getByLabel('실제 경기 조합',{exact:true}).selectOption('1:1');
        assert.equal(await shelf.getByLabel('실제 경기 비교 조건',{exact:true}).inputValue(),'unknown');
        assert.equal(await shelf.getByLabel('실제 첫 행동자',{exact:true}).inputValue(),'');
        assert.equal(await shelf.getByLabel('실제 첫 선택 스킬',{exact:true}).inputValue(),'');
        await shelf.getByLabel('실제 경기 결과',{exact:true}).selectOption('loss');
        await shelf.getByLabel('실제 경기 비교 조건',{exact:true}).selectOption('different');
        await shelf.getByLabel('실제 첫 선택 스킬',{exact:true}).selectOption('1');
        await button('실제 결과 저장',shelf).click();
        await shelf.getByText('실제 결과를 저장했습니다.',{exact:true}).waitFor();
        await page.reload();await button('작업공간').click();
        if(place==='server')await shelf.getByLabel('저장 위치',{exact:true}).selectOption('server');
        await button('review700 선택 조합',shelf).click();
        await heading('review700 선택 조합').waitFor();
        const savedComparison=(await exported()).payload.record;
        assert.deepEqual(savedComparison.actual,{outcome:'loss',note:'',matchCondition:'different',firstSkill:1,lineupIndex:1,slot:1});
        await button('review700 이전 기록',shelf).click();
        await heading('review700 이전 기록').waitFor();
        assert.deepEqual((await exported()).payload.record,edited,'single observation survives reload');
        assert.deepEqual(errors,[]);
        console.log('PvP archive review',place,'16 records, 13 marked, provenance gating, representative first-action comparison, local/server save-reload, read-only review');
    }catch(error){
        console.error('Workspace review failure',await shelf.getByRole('alert').allTextContents().catch(()=>[]));
        throw error;
    }finally{await page.close();}
}
if(import.meta.url===pathToFileURL(process.argv[1]??'').href){
    const web=fileURLToPath(new URL('../',import.meta.url));
    const place=process.argv.includes('--server')?'server':'local';
    // Standalone local test requires only the Vite application; server uses the existing isolated SQLite host.
    const host=place==='server'?await browserHost(web,true):await createServer({root:web,server:{host:'127.0.0.1',port:0,hmr:false,watch:null}});
    let browser;
    try{
        await host.listen();
        browser=await chromium.launch(process.env.BATTLELAB_CHROMIUM?{executablePath:process.env.BATTLELAB_CHROMIUM}:{});
        await verifyPvpArchiveReview(browser,host.resolvedUrls.local[0],place);
    }finally{await browser?.close();await host.close();}
}
