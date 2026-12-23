import assert from 'node:assert/strict';
import {readFile,readdir} from 'node:fs/promises';
import {chromium} from 'playwright';
import {fileURLToPath} from 'node:url';
import {browserHost} from './execution-hosts.mjs';
import {lobbyStaticTables,parsePvpLobby} from '../src/scenario-builder/pvpLobby.ts';
// Manual read-only verification. The source capture is never sent to the
// browser or server; only the parser's allowlisted combat projection is used.
const root=fileURLToPath(new URL('../',import.meta.url));
const [privateCapture,publicTables]=process.argv.slice(2);
if(!privateCapture||!publicTables)throw new Error('Usage: node scripts/verify-pvp-dogfood.mjs <local pvp_info.json> <public static tables directory>');
const original=parsePvpLobby(await readFile(privateCapture,'utf8'));
const match={MatchList:[],ExCharInfo:[]};
let uid=1,item=1;
for(const t of original){
    if(t.problem)throw new Error('로비 자료의 상대 조립 전 참조 검수가 필요합니다.');
    const refs=[],groups=[];
    for(const c of t.characters){
        const id=String(uid++);refs.push(id);match.ExCharInfo.push({...c,CharUID:id});
        groups.push(t.items.filter(v=>v.CharUID===c.CharUID).map(v=>({...v,CharUID:id,ItemUID:String(item++)})));
    }
    match.MatchList.push({CharList:refs,ItemList:groups,BlindDeck:[0,0,0,0]});
}
const lobby=JSON.stringify({PVPMatchInfo:match});
assert.equal(parsePvpLobby(lobby).length,original.length);
const docs=lobbyStaticTables(await Promise.all((await readdir(publicTables)).filter(x=>x.endsWith('.json')).map(async file=>({file,source:await readFile(publicTables+'/'+file,'utf8')}))));
const roster=['mystic-sage-ame','demiurge-luna','delta','santa-sweetheart-luna'];
const draft={version:1,seed:'12',limit:'250',mode:'pvp',teams:['blue','red'],libraryRoots:roster.map(id=>'outerplane/'+id),participants:roster.map((definition,i)=>({
 id:'ally-'+(i+1),definition,team:'blue',stats:{growth:'6'},element:'',levels:{},equipment:[],immunity:[],restrictions:[]
})),actions:[]};
const file=(name,source)=>({name,mimeType:'application/json',buffer:Buffer.from(source)});
const host=await browserHost(root,true,'Release');let browser;
const started=Date.now(),steps=[];
try{
 await host.listen();browser=await chromium.launch(process.env.BATTLELAB_CHROMIUM?{executablePath:process.env.BATTLELAB_CHROMIUM}:{});
 const page=await browser.newPage({acceptDownloads:true,viewport:{width:1280,height:900}});
 page.setDefaultTimeout(60000);
 const b=(name,scope=page)=>scope.getByRole('button',{name,exact:true});
 const f=(name,scope=page)=>scope.getByLabel(name,{exact:true});
 const download=async(name,scope)=>{const pending=page.waitForEvent('download');await b(name,scope).click();return JSON.parse(await readFile(await (await pending).path(),'utf8'));};
 await page.goto(host.resolvedUrls.local[0]);
 await b('설정').click();await f('실행 위치').selectOption('server');await b('전투 시뮬레이터').click();await b('시나리오 빌더').click();
 await f('초안 파일').setInputFiles(file('public-ally-example.json',JSON.stringify(draft)));
 await page.getByText(/초안을 열었습니다. 참가자/).waitFor();await b('콘텐츠 검증').click();
 await b('현재 편성 분석').click();steps.push('4 public ally definitions setup');
 const panel=page.locator('details[aria-label="PvP 상대 목록 승률"]');
 await panel.locator('summary').first().click();
 await f('계정 원본 및 인벤토리를 실행 서버로 보내기 허용',panel).check();
 await f('PvP 로비 JSON',panel).setInputFiles(file('anonymized-lobby.json',lobby));
 await panel.getByText(new RegExp('상대 '+original.length+' · 4자리')).waitFor();
 await f('PvP 정적 테이블',panel).setInputFiles(docs.map(d=>file(d.file,d.source)));
 await f('PvP 상대 스킬 가정',panel).selectOption('5');
 await f('로비 평가 방식',panel).selectOption('seed');await f('로비 Seed 목록',panel).fill('0 1 2 3 4 5 6 7');
 await f('부분 조립 및 위 정책 가정으로 Seed 표본 평가',panel).check();
 await f('상대 정책별 가설 한도',panel).fill('1');
 const before=await page.evaluate(()=>sessionStorage.getItem('battlelab.builder.v1'));
 steps.push('anonymized lobby; Seed 0–7, ON, Lv5 assumption, first legal');
 await b('상대 목록 Seed 표본 평가',panel).click();
 const results=panel.getByRole('region',{name:'PvP Seed 표본 결과'});
 const row=slot=>results.getByRole('region',{name:'상대 '+slot,exact:true});
 await row(original.length).waitFor({timeout:180000});
 const summaries=[];
 let selected=0;
 for(let slot=1;slot<=original.length;slot++){
   const payload=await download('분석 내보내기',row(slot));
   const run=payload.runs[0];
   if(!run?.result?.evaluation){
     summaries.push({slot,assemblyUnavailable:true,attempted:run?.result?.coverage?.attempted??0});
     continue;
   }
   const evidence=run.result.evaluation.policies[0].results[0].evidence;
   assert.equal(run.input.mode,'seed');assert.equal(await row(slot).getByText(/조건부 승률/).count(),0);
   summaries.push({slot,executed:evidence.sampleCount??null,unrun:evidence.unrunSeedCount??null,groups:evidence.groups?.map(({status,count})=>[status,count]),coverage:run.result.coverage});
   if(!selected)selected=slot;
 }
 console.log(JSON.stringify({steps,summaries,selected,elapsedMs:Date.now()-started}));
 if(!selected){console.log('No assemblable result: real flow cannot archive prediction');process.exitCode=2;}
 else{
   assert.equal(before,await page.evaluate(()=>sessionStorage.getItem('battlelab.builder.v1')));
   await b('작업공간에 보관',row(selected)).click();
   const workspace=page.getByRole('region',{name:'저장 작업공간'});await f('저장 위치',workspace).selectOption('server');
   await f('새 작업 이름',workspace).fill('Dogfood private trial');await b('현재 작업 저장',workspace).click();
   const saved=workspace.getByRole('region',{name:'저장한 PvP 평가'});await saved.getByText(new RegExp('로비 상대 '+selected+'번')).waitFor();
   assert.equal(await f('실제 경기 결과',saved).inputValue(),'unknown');
   const original=await download('작업 JSON 내보내기',workspace);
   assert.deepEqual(original.payload.record.runs[0].input.seeds,['0','1','2','3','4','5','6','7']);
   assert(!JSON.stringify(original).includes('PVPMatchInfo'));
   await page.reload();await b('설정').click();await f('실행 위치').selectOption('server');await b('작업공간').click();await f('저장 위치',workspace).selectOption('server');await b('Dogfood private trial',workspace).click();
   await saved.getByText(new RegExp('로비 상대 '+selected+'번')).waitFor();
   await f('정제된 PvP 입력을 실행 서버로 보내기 허용',saved).check();
   await b('저장 입력으로 재실행',saved).click();
   const replay=saved.getByRole('region',{name:'PvP 재실행 결과'});await replay.waitFor({timeout:180000});
   assert.equal(await replay.getByText(/Seed 표본 8\/8개 실행/).count(),1);
   assert.equal(before,await page.evaluate(()=>sessionStorage.getItem('battlelab.builder.v1')));
   console.log('private real-lobby flow archive reload/replay passed; actual game outcome unknown; synthetic own lineup only',Date.now()-started);
 }
}catch(e){
 // Never echo raw forms, actor identifiers, account values, or the capture.
 console.log('dogfood blocked at stage',steps.length, 'error type',e?.name??'unknown');process.exitCode=1;
}finally{await browser?.close();await host.close();}
