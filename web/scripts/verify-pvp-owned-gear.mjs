import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { chromium } from 'playwright';
import { browserHost } from './execution-hosts.mjs';
import { nativeRuntime } from './native-runtime.mjs';
import { lobbyFixture } from './pvp-lobby-fixture.mjs';
import { lobbyImport, parsePvpLobby } from '../src/scenario-builder/pvpLobby.ts';
import { seedCounts,pairedTransitions } from '../src/scenario-builder/pvpSamples.ts';

const file=(name,data)=>({name,mimeType:'application/json',buffer:Buffer.from(data)});
export async function verifyPvpOwnedGear(browser,url,native,loc){
    const fixture=JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json',import.meta.url),'utf8')).inventory;
    // Synthetic D24 account. No real account or opponent capture. Two unequipped
    // weapons have identical speed, different attack; third stays untested.
    const account=structuredClone(fixture);
    const itemFile=account.files.find(f=>f.file==='user_item.json');
    const data=JSON.parse(itemFile.source), weapon=data.ItemList.find(row=>row.ItemUID===301);
    const fast={...weapon,CharUID:0,ItemUID:308,ItemID:772};
    const weak={...fast,ItemUID:307,ItemID:990001,OptionList:[16]};
    const rejected={...fast,ItemUID:309,ItemID:990002};
    const untested={...fast,ItemUID:310};
    function editTable(name,fn){const file=account.files.find(row=>row.file===name),rows=JSON.parse(file.source);fn(rows);file.source=JSON.stringify(rows);}
    editTable('equipment.json',rows=>{
        rows['772']={...rows['201'],name:'Reliability fixture weapon'};
        rows['990001']={...rows['201'],name:'Opaque fixture weapon'};
        rows['990002']={...rows['201'],name:'Incompatible fixture weapon',classLimit:'CCT_MAGE'};
    });
    editTable('equipment-passives.json',rows=>{rows['772']={textByTier:['supported Reliability fixture']};rows['990001']={textByTier:['unmodeled synthetic passive']};});
    editTable('characters.json',rows=>{rows['2000125'].cls='CCT_ATTACKER';});
    data.ItemList=data.ItemList.filter(row=>row.ItemUID!==306); // omit shared talisman from probe
    weapon.SubOptionList=[{OptionID:12,Level:0,BaseLevel:0}];
    data.ItemList.push(weak,fast,rejected,untested);
    itemFile.source=JSON.stringify(data);
    const run=async input=>{const r=await native(input);assert(r.ok,JSON.stringify(r.error));return r.data;};
    const input={op:'import_outerplane',...account,includeInventory:true};
    const imported=await run(input), base=imported.characters[0];
    const preview=async id=>(await run({...input,includeInventory:false,specPreview:{position:base.position,swapItemId:String(id)}})).specPreview.rows.find(row=>row.kind==='reassignment');
    const fastPreview=await preview(fast.ItemUID),weakPreview=await preview(weak.ItemUID);
    assert.equal(fastPreview.status,'SnapshotInventory');
    assert.equal(weakPreview.status,'SnapshotInventory');
    assert.equal((await preview(309)).status,'RejectedByCheckedRules');
    assert.equal(fastPreview.stats.speed,weakPreview.stats.speed);
    assert(+fastPreview.stats.attack>+weakPreview.stats.attack);
    assert(+fastPreview.stats.speed>+base.stats.speed);
    // Drive only existing Import state, linked by unique snapshot metadata.
    const ally={id:'santa',definition:base.contentId,team:'blue',stats:{...base.stats,growth:String(base.progress.displayStars),hp:'1'},element:'',
        levels:Object.fromEntries(Object.entries(base.levels).map(([k,v])=>[k,String(v)])),
        equipment:base.equipment,equipmentRanks:base.equipmentRanks,sharedEquipment:base.sharedEquipment,
        immunity:[],restrictions:[],imported:{version:imported.version,evidence:base.evidence,progress:base.progress,gear:base.gear,
            definitionId:base.definitionId,effectiveDefinitionId:base.effectiveDefinitionId,complete:base.complete,
            diagnostics:base.diagnostics.map(d=>d.code),assumptions:base.assumptions,unsupported:base.unsupported}};
    const draft={version:1,seed:'17',limit:'250',teams:['blue','red'],participants:[ally],actions:[]};
    const threshold=Number(weakPreview.stats.attack);
    // Same definition id + skill ids as import; controlled combat behavior for
    // this synthetic witness, not a replacement for game character content.
    const probe='(unit santa-sweetheart-luna (stats (speed 1) (max_hp 1)) '+
        '(skill santa-cannon (slot 1) (input_targets none) (effect damage (when (> (stat actor attack) '+threshold+') (targets enemies (damage 1000000))))) '+
        '(skill santas-spree (slot 2) (input_targets none) (effect damage (when (> (stat actor attack) '+threshold+') (targets enemies (damage 1000000))))) '+
        '(skill gifty-holiday (slot 3) (input_targets none) (effect damage (when (> (stat actor attack) '+threshold+') (targets enemies (damage 1000000))))))';
    const {lobby,tables}=lobbyFixture();
    const match=lobby.PVPMatchInfo.MatchList[0];
    const capture={PVPMatchInfo:{ExCharInfo:lobby.PVPMatchInfo.ExCharInfo.filter(c=>match.CharList.includes(c.CharUID)),MatchList:[match]}};
    const [team]=parsePvpLobby(JSON.stringify(capture));
    const normalized=lobbyImport(team,tables);
    const page=await browser.newPage({acceptDownloads:true,viewport:{width:1280,height:900}});
    page.setDefaultTimeout(30000);
    const b=(name,scope=page)=>scope.getByRole('button',{name,exact:true});
    const f=(name,scope=page)=>scope.getByLabel(name,{exact:true});
    const panel=page.locator('details[aria-label="PvP 상대 목록 승률"]');
    const download=async(name,scope)=>{const d=page.waitForEvent('download');await b(name,scope).click();return JSON.parse(await readFile(await (await d).path(),'utf8'));};
    try{
        await page.goto(url);
        if(loc==='server'){await b('설정').click();await f('실행 위치').selectOption('server');await page.getByRole('checkbox',{name:'계정 원본 및 인벤토리를 실행 서버로 보내기 허용',exact:true}).check();}
        console.log('ownership probe initial',base.stats.speed,base.stats.attack,fastPreview.stats.speed,fastPreview.stats.attack,weakPreview.stats.attack);await b('전투 시뮬레이터').click();await b('고급 DSL 편집').click();await b('새 문서 작업').click();
        await page.locator('label[aria-label="DSL 파일 가져오기"] input').setInputFiles(file('owned-probe.battle',probe));
        await b('owned-probe.battle').waitFor();
        await b('시나리오 빌더').click();await f('초안 파일').setInputFiles(file('owned-draft.json',JSON.stringify(draft)));
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();await b('콘텐츠 검증').click();console.log('draft loaded');
        await b('보유에서 추가').click();await page.getByText('OUTERPLANE 계정 가져오기',{exact:true}).click();
        await f('정적 테이블').setInputFiles(account.files.filter(doc=>!/^(user_|synchro)/.test(doc.file)).map(doc=>file(doc.file,doc.source)));
        await f('계정 JSON').setInputFiles(account.files.filter(doc=>/^(user_|synchro)/.test(doc.file)).map(doc=>file(doc.file,doc.source)));
        await f('이 탭에서 장비 인벤토리도 불러오기 (자동 저장하지 않음)').check();
        await b('스탯 조립').click();await f('보유 캐릭터').waitFor();await b('가져오기 닫기').click();console.log('inventory loaded');
        await b('현재 편성 분석').click();await panel.locator('summary').first().click();
        if(loc==='server')await f('계정 원본 및 인벤토리를 실행 서버로 보내기 허용',panel).check();
        await f('PvP 로비 JSON',panel).setInputFiles(file('pvp_info.json',JSON.stringify(capture)));
        await panel.getByText(/상대 1 · 4자리/).waitFor();
        await f('PvP 정적 테이블',panel).setInputFiles(tables.map(doc=>file(doc.file,doc.source)));
        await f('초기 행동 게이지 난수',panel).selectOption('off');await panel.getByText('상대 초기 AG 설정',{exact:true}).click();
        for(let i=1;i<=4;i++)await f('상대 '+i+'번 초기 AG (%)',panel).fill('10');
        await panel.getByText('자리별 성장·계정 후보',{exact:true}).click();
        const skills={first:1,second:1,ultimate:1};
        await f('가설 후보 JSON',panel).fill(JSON.stringify({slots:Array.from({length:4},()=>[{id:'level2',effectiveLevel:2,skills}]),accountProfiles:[{id:'public'}]}));
        await f('상대 정책별 가설 한도',panel).fill('1');
        await f('로비 평가 방식',panel).selectOption('seed');
        await f('로비 Seed 목록',panel).fill('0 1 2 3');
        await f('부분 조립 및 위 정책 가정으로 Seed 표본 평가',panel).check();
        await b('상대 목록 Seed 표본 평가',panel).click();
        const row=panel.getByRole('region',{name:'상대 1',exact:true});
        await row.getByText(/Seed 표본 4\/4개 실행/).waitFor();console.log('lobby evaluated');
        const before=await page.evaluate(()=>sessionStorage.getItem('battlelab.builder.v1'));
        await row.getByText('선택 상대 · 아군 속도 변화 비교',{exact:true}).click();
        await f('속도 후보 (최대 3개)',row).fill(fastPreview.stats.speed);
        await b('동일 Seed 속도 비교 실행',row).click();
        const virtual=row.getByRole('region',{name:'속도 비교 결과'});
        await virtual.getByRole('region',{name:'AG OFF · 속도 '+fastPreview.stats.speed+' · 첫 합법 행동'}).getByText(/승리 4 · 패배 0/).waitFor();
        console.log('virtual evaluated');const gear=row.locator('details[aria-label="실제 보유 장비 속도 비교"]');
        await gear.locator('summary').click();
        await f('실제 장비 교체 슬롯',gear).selectOption('weapon');
        await gear.getByText(/미장착 일반 장비 4개/).waitFor();
        const results=gear.getByRole('region',{name:'실제 보유 장비 비교 결과'});
        const trial=(n)=>results.getByRole('region',{name:new RegExp('장비 '+n+' · weapon · 정의 ')});
        const baseline=results.getByRole('region',{name:'기준 장비',exact:true});
        const indexOf=item=>imported.inventory.items.findIndex(row=>row.itemId===String(item.ItemUID))+1;
        const goodName='장비 '+indexOf(fast)+' · weapon · 정의 '+fast.ItemID;
        const badName='장비 '+indexOf(weak)+' · weapon · 정의 '+weak.ItemID;
        assert(indexOf(weak)<indexOf(fast),'weak gear must be listed first in inventory');
        const goodCheck=gear.getByRole('checkbox',{name:new RegExp('^'+goodName+' ·')});
        const badCheck=gear.getByRole('checkbox',{name:new RegExp('^'+badName+' ·')});
        const previewOrder=gear.getByRole('region',{name:'실제 장비 평가 순서 미리보기'});
        await goodCheck.check();await badCheck.check();
        await f('실제 장비 후보 한도',gear).fill('1');
        await f('실제 장비 목표 속도',gear).fill(String(Number(fastPreview.stats.speed)+1));
        const ordered=previewOrder.getByRole('listitem');
        assert.match(await ordered.nth(0).innerText(),new RegExp(goodName+'.*평가 예정'));
        assert.match(await ordered.nth(1).innerText(),new RegExp(badName+'.*한도 밖 미평가'));
        await gear.getByText(/정의 990001 .*주옵션 .*부옵션 /).waitFor();
        await b('실제 보유 장비 동일 Seed 비교 실행',gear).click();
        await baseline.getByText(/승리 0 · 패배 4/).waitFor();
        await trial(indexOf(fast)).getByText(/승리 4 · 패배 0.*패→승 4/).waitFor();
        await trial(indexOf(fast)).getByText(/목표 미달/).waitFor();
        await results.getByRole('list',{name:'한도 밖 미평가 장비'}).getByText(new RegExp(badName)).waitFor();
        assert.equal(await trial(indexOf(weak)).count(),0);
        // Explicitly move the weak item up; the same limit must now evaluate it.
        await previewOrder.getByRole('button',{name:new RegExp('^'+badName+'.*순서 앞당기기$')}).click();
        assert.match(await ordered.nth(0).innerText(),new RegExp(badName+'.*평가 예정'));
        assert.match(await ordered.nth(1).innerText(),new RegExp(goodName+'.*한도 밖 미평가'));
        await b('실제 보유 장비 동일 Seed 비교 실행',gear).click();
        await baseline.getByText(/승리 0 · 패배 4/).waitFor();
        await trial(indexOf(weak)).getByText(/승리 0 · 패배 4.*패→승 0/).waitFor();
        await results.getByRole('list',{name:'한도 밖 미평가 장비'}).getByText(new RegExp(goodName)).waitFor();
        assert.equal(await trial(indexOf(fast)).count(),0);
        // Bulk selection adds others but does not reset an existing priority.
        await b('선택 해제',gear).click();await goodCheck.check();
        await b('표시 후보 모두 선택',gear).click();
        assert.match(await ordered.nth(0).innerText(),new RegExp(goodName+'.*평가 예정'));
        await f('실제 장비 후보 한도',gear).fill('3');
        await f('실제 장비 목표 속도',gear).fill(String(fastPreview.stats.speed));
        await b('실제 보유 장비 동일 Seed 비교 실행',gear).click();
        await results.getByText(/미평가 1개 \(후보 한도\)/).waitFor();
        await baseline.getByText(/승리 0 · 패배 4/).waitFor();
        const good=trial(indexOf(fast)),bad=trial(indexOf(weak)),invalid=trial(indexOf(rejected));
        await good.getByText(/승리 4 · 패배 0.*패→승 4/).waitFor();
        await bad.getByText(/승리 0 · 패배 4.*패→승 0/).waitFor();
        await bad.getByText(/모델 미지원 효과 · 아군 1자리/).waitFor();
        await invalid.getByText(/교체 조립 또는 평가 불가.*RejectedByCheckedRules/).waitFor();
        assert.equal(await invalid.getByRole('button',{name:'이 실제 장비 편성 적용'}).count(),0);
        for(const candidate of [good,bad])await candidate.getByText('조립 속도 '+fastPreview.stats.speed+' · 목표 충족',{exact:true}).waitFor();
        // The base request is retained without private account inputs; reassemble
        // candidates independently in Native and compare their four Seed verdicts.
        const original=(await download('분석 내보내기',row)).runs[0];
        const request={...original.input,teamSpec:{...original.input.teamSpec,inventory:{...original.input.teamSpec.inventory,files:normalized.files}}};
        const direct=structuredClone(request);delete direct.evidenceDetail;
        const evidence=result=>result.evaluation.policies[0].results[0].evidence;
        const baselineEvidence=evidence(await run(direct));
        assert.equal(seedCounts(baselineEvidence,4).groups.failure,4);
        const catalog=await run({op:'catalog',documents:request.documents.slice(0,-1)});
        for(const [item,win,section] of [[fast,4,good],[weak,0,bad]]){
            const swapped=structuredClone(input);
            const items=swapped.files.find(row=>row.file==='user_item.json'),rows=JSON.parse(items.source);
            for(const row of rows.ItemList){if(row.ItemUID===301)row.CharUID=0;if(row.ItemUID===item.ItemUID)row.CharUID=101;}
            items.source=JSON.stringify(rows);
            const projected=await run(swapped);
            const fighter=await page.evaluate(async ({projected,catalog})=>{
                const {ownedParticipant,generateFighter}=await import('/src/scenario-builder/draft.ts');
                const actor={...ownedParticipant(projected.characters[0],projected.version,'blue',true),id:'santa'};
                actor.stats.hp='1';
                return generateFighter(actor,catalog);
            },{projected,catalog});
            const candidate=structuredClone(direct);
            candidate.documents.at(-1).source=candidate.documents.at(-1).source.replace(/^  \(fighter santa .*$/m,'  '+fighter);
            const observed=evidence(await run(candidate));
            assert.equal(seedCounts(observed,4).groups.success,win);
            assert.equal(pairedTransitions(baselineEvidence,observed).lossToWin.length,win);
            await section.getByText(new RegExp('승리 '+win+' · 패배 '+(4-win))).waitFor();
        }
        assert.deepEqual(await run(input),imported,'private fixture and original assignment unchanged');
        assert.equal(await page.evaluate(()=>sessionStorage.getItem('battlelab.builder.v1')),before);
        await b('이 실제 장비 편성 적용',good).click();
        const applied=JSON.parse(await page.evaluate(()=>sessionStorage.getItem('battlelab.builder.v1')));
        assert.equal(applied.participants[0].stats.speed,fastPreview.stats.speed);
        assert.equal(applied.participants[0].stats.attack,fastPreview.stats.attack);
        assert(applied.participants[0].equipment.includes('outerplane-weapon-772'));
        assert(!applied.participants[0].imported.unsupported.includes('equipment-passive/772'));
        assert(!JSON.stringify(applied).includes('ItemUID'));
        const guards=await page.evaluate(async ({ally,input,imported})=>{
            const {ownedGearContext}=await import('/src/scenario-builder/pvpOwnedGear.ts');
            const session={input,result:imported};
            const blocked=fn=>{try{fn();return false;}catch{return true;}};
            const duplicate={...imported,characters:[...imported.characters, {...imported.characters[0],position:3}]};
            return [blocked(()=>ownedGearContext([{...ally,stats:{...ally.stats,speed:'999'}}],ally.id,session)),
                blocked(()=>ownedGearContext([ally],ally.id,{...session,result:duplicate})),
                blocked(()=>ownedGearContext([ally],ally.id,{...session,input:{...input,overrides:[{position:1,level:2}]}}))];
        },{ally,input,imported});
        assert.deepEqual(guards,[true,true,true],'virtual, ambiguous and projected account inputs must not be owned builds');
        await b('로비 편성 원복',panel).click();
        assert.equal(await page.evaluate(()=>sessionStorage.getItem('battlelab.builder.v1')),before);
        // A 0-slot-only comparison is valid, not an error or optimality claim.
        await b('선택 해제',gear).click();await b('실제 보유 장비 동일 Seed 비교 실행',gear).click();
        await results.getByRole('region',{name:'기준 장비',exact:true}).getByText(/승리 0 · 패배 4/).waitFor();
        assert.equal(await results.getByRole('button',{name:'이 실제 장비 편성 적용'}).count(),0);
        console.log('PvP owned gear',loc,'same speed',fastPreview.stats.speed,'atk',fastPreview.stats.attack,weakPreview.stats.attack,'same Seeds, click/reorder budget 1 contrast, unsupported and class rejection, baseline, candidate cutoff and apply/undo');
    }catch(e){console.log('PvP owned gear failure',await panel.innerText().catch(()=>''));throw e;}
    finally{await page.close();}
}
if(process.argv[1]&&import.meta.url===pathToFileURL(process.argv[1]).href){
    const loc=process.argv.includes('--http')?'server':'wasm',config=process.env.BATTLELAB_CONFIGURATION??'Release';
    const host=await browserHost(fileURLToPath(new URL('../',import.meta.url)),loc==='server',config);
    const native=nativeRuntime(config);let browser;
    try{await host.listen();browser=await chromium.launch(process.env.BATTLELAB_CHROMIUM?{executablePath:process.env.BATTLELAB_CHROMIUM}:{});await verifyPvpOwnedGear(browser,host.resolvedUrls.local[0],native.request,loc);}
    finally{await browser?.close();native.close();await host.close();}
}
