import assert from 'node:assert/strict';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { chromium } from 'playwright';
import { browserHost } from './execution-hosts.mjs';
import { nativeRuntime } from './native-runtime.mjs';
import { jointExample } from './verify-joint.mjs';
import { openAnalysis } from './workbench-nav.mjs';

const web = fileURLToPath(new URL('../',import.meta.url));
const file = (name, value) => ({name,mimeType:'application/json',buffer:Buffer.from(value)});
const actor = (id,definition,team,stats) => ({id,definition,team,stats,element:'',equipment:[],immunity:[],restrictions:[],levels:{}});
const draft = (hp, boss) => ({ version:1,seed:'77',limit:'1',teams:['blue','red'],
    ...(boss ? {mode:'pve-observed'} : {}),
    libraryRoots:['outerplane/santa-sweetheart-luna',boss ? 'outerplane/unidentified-chimera-13' : 'synthetic/reserve','outerplane/talisman-mages-charm'],
    participants:[actor('santa','santa-sweetheart-luna','blue',{gauge:'90',ap:'120'}),
        actor('foe',boss ? 'unidentified-chimera-13' : 'reserve','red',{speed:'1',gauge:'0',max_hp:hp})],
    actions:[{actor:'santa',skill:'santas-spree',targets:'',burst:'0'}] });
const responseWithoutEngine = ({engine,...rest}) => rest;
async function verify(browser,url,location,native) {
    const page = await browser.newPage({acceptDownloads:true});
    page.setDefaultTimeout(45000);
    page.on('dialog', dialog => void dialog.accept());
    const button = (name,root=page) => root.getByRole('button',{name,exact:true});
    const label = (name,root=page) => root.getByLabel(name,{exact:true});
    const joint = page.locator('details').filter({has:page.getByText('파티·장비 통합 최적화',{exact:true})});
    const workbench = page.getByRole('region',{name:'복수 전투 공동 배정'});
    const result = page.getByRole('region',{name:'공동 배정 결과'});
    const requests = [];
    if (location === 'wasm') {
        await page.exposeFunction('captureMultiParty',value => { requests.push(value); });
        await page.addInitScript(() => {
            const Worker = globalThis.Worker;
            globalThis.Worker = class extends Worker {
                constructor(...args) {
                    super(...args);
                    const original = this.postMessage.bind(this);
                    const sent = new Map();
                    this.postMessage = (data,...args) => {
                        if (data.request?.op === 'optimize_multi_party') sent.set(data.requestId,data.request);
                        original(data,...args);
                    };
                    this.addEventListener('message',({data})=>{
                        if (sent.has(data.requestId)) {
                            void globalThis.captureMultiParty([sent.get(data.requestId),data.response]);
                            sent.delete(data.requestId);
                        }
                    });
                }
            };
        });
    } else {
        page.on('response', async row => {
            if (new URL(row.url()).pathname === '/api/v1/execute/optimize_multi_party' && row.request().method()==='POST')
                requests.push([row.request().postDataJSON(),await row.json()]);
        });
    }
    async function openDraft(hp,boss=false) {
        await button('시나리오 빌더').click();
        await label('초안 파일').setInputFiles(file('synthetic-multi.json',JSON.stringify(draft(hp,boss))));
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        await button('콘텐츠 검증').click();
        await button('편성 검증').click();
        await page.getByText(/검증 완료 · 2개 객체/).waitFor();
        await openAnalysis(page,'장비 최적화');
    }
    async function openAccount(data) {
        await button('내 계정 자료 열기',page.getByRole('navigation',{name:'분석 도구'})).click();
        const summary = page.locator('summary').filter({hasText:/^OUTERPLANE 계정 가져오기/});
        if (!await summary.evaluate(el=>el.parentElement.open)) await summary.click();
        if(location==='server') await page.getByRole('dialog',{name:'내 계정'}).getByRole('checkbox',{
            name:'계정 원본 및 인벤토리를 실행 서버로 보내기 허용'
        }).check();
        await label('정적 테이블').setInputFiles(data.filter(row=>! /^(user_|synchro)/.test(row.file)).map(row=>file(row.file,row.source)));
        await label('계정 JSON').setInputFiles(data.filter(row=>/^(user_|synchro)/.test(row.file)).map(row=>file(row.file,row.source)));
        await label('이 탭에서 장비 인벤토리도 불러오기 (자동 저장하지 않음)').check();
        await button('스탯 조립').click();
        await label('보유 캐릭터').waitFor();
        await button('가져오기 닫기').click();
    }
    async function ensureDetails(summaryName) {
        const summary = page.getByText(summaryName,{exact:true});
        if (!await summary.evaluate(el=>el.parentElement.open)) await summary.click();
    }
    async function capture() {
        await button('현재 시나리오를 공동 배정에 추가',joint).click();
        await ensureDetails('복수 전투 공동 편성·장비 배정');
    }
    async function evaluate() {
        const before = requests.length;
        await button('공동 배정 실행',workbench).click();
        await result.waitFor();
        for(let i=0;i<100 && requests.length===before;i++) await new Promise(resolve=>setTimeout(resolve,25));
        assert.equal(requests.length,before+1);
        const [request,actual] = requests.at(-1);
        assert(actual?.ok,JSON.stringify(actual?.error));
        const expected = await native(request);
        assert(expected.ok,JSON.stringify(expected.error));
        assert.deepEqual(responseWithoutEngine(actual.data),responseWithoutEngine(expected.data));
        return actual.data;
    }
    try {
        await page.goto(url);
        if (location==='server') {
            await button('설정').click();
            await label('실행 위치').selectOption('server');
        }
        await openDraft('20000');
        const example = await jointExample();
        await openAccount(example.inventory.files);
        await ensureDetails('파티·장비 통합 최적화');
        const goal = page.getByRole('region',{name:'편성 목표 분석',exact:true});
        await label('분석 목표',goal).selectOption('count');
        await label('목표 참가자',goal).selectOption('santa');
        await label('목표 스킬',goal).selectOption('santas-spree');
        await label('비교 조건',goal).selectOption('gte');
        await label('기준값',goal).fill('1');
        await label('직접 행동 깊이',goal).fill('1');
        await button('현재 양식을 목표로 추가',goal).click();
        await label('santa 기준 보유 인스턴스',joint).selectOption('101');
        for(const name of await joint.locator('option[value="101"],option[value="111"]').allTextContents())
            await joint.getByRole('checkbox',{name,exact:true}).check();
        await label('행동 정책',joint).selectOption('priorities');
        await label('목적함수',joint).selectOption('attack');
        await button('장비 교체 슬롯 추가',joint).click();
        const gearSlot = joint.locator('fieldset').filter({has:button('슬롯 고정')}).last();
        await gearSlot.getByLabel('비우기',{exact:true}).uncheck();
        for (const n of [1,2]) await gearSlot.getByRole('checkbox',{name:new RegExp('^장비 '+n+' ·')}).check();
        await capture();
        await openDraft('14000',true);
        // Save, leave, and reopen the second lineup through the real workspace.
        const workspace = page.getByRole('region',{name:'저장 작업공간'});
        await button('작업공간').click();
        await label('저장할 자료',workspace).selectOption('lineup');
        await label('새 작업 이름',workspace).fill('공동 배정 두 번째 전투');
        await button('현재 작업 저장',workspace).click();
        await button('공동 배정 두 번째 전투',workspace).click();
        await button('원본 작업 열기',workspace).click();
        await button('콘텐츠 검증').click();
        await openAnalysis(page,'장비 최적화');
        await label('평가 방식',joint).selectOption('exact');
        await capture();
        await label('공동 목표',workbench).selectOption('sum');
        if(location==='server') {
            const consent = workbench.getByRole('checkbox',{name:'계정 원본 및 인벤토리를 실행 서버로 보내기 허용'});
            await consent.uncheck();
            await button('공동 배정 실행',workbench).click();
            await page.getByText('계정 전송 허용 필요',{exact:true}).waitFor();
            assert.equal(requests.length,0);
            await consent.check();
        }
        const jointPlan = await evaluate();
        assert.equal(jointPlan.candidateAssignments,16);
        assert.equal(jointPlan.independentBest.status,'character_reuse');
        assert(jointPlan.assignments.some(row=>row.status==='equipment_reuse'));
        assert.notEqual(jointPlan.bestIndex,null);
        const comparison = button('원래 편성과 기록 행동 비교',result);
        await comparison.first().click();
        await page.getByRole('region',{name:'전투 실행 비교'}).waitFor();
        await openAnalysis(page,'장비 최적화');
        await label('확인할 배정',result).selectOption('-1');
        await result.getByText(/전투 1 \/ 전투 2/).first().waitFor();
        await label('전투 간 캐릭터 재사용',workbench).selectOption('allow');
        const sharedRoster = await evaluate();
        assert(sharedRoster.visitedAssignments > jointPlan.visitedAssignments);
        await label('전투 간 캐릭터 재사용',workbench).selectOption('forbid');
        await label('전투 간 장비 재사용',workbench).selectOption('allow');
        const allowed = await evaluate();
        assert(allowed.visitedAssignments > jointPlan.visitedAssignments);
        await label('공동 조합 평가 예산',workbench).fill('1');
        const capped = await evaluate();
        assert.equal(capped.visitedAssignments,1);
        assert(!capped.isProvenOptimal);
        assert(capped.assignments.some(row=>row.status==='unexplored_assignment'));
        const downloadPending = page.waitForEvent('download');
        await button('공동 배정 계획 저장',workbench).click();
        const download = await downloadPending;
        const stream = await download.createReadStream();
        let saved = '';
        for await (const chunk of stream) saved += chunk.toString();
        assert(!saved.includes('user_item.json'));
        const safe = JSON.parse(saved);
        assert(safe.battles.every(row=>Object.values(row.request.party.baselineInstances).every(id=> !['101','111'].includes(id))));
        await button('제거',workbench).last().click();
        await button('제거',workbench).last().click();
        await label('공동 배정 계획 복원',workbench).setInputFiles(file('multi-plan.json',saved));
        await label('전투 2 이름',workbench).waitFor();
        const restored = await evaluate();
        assert.deepEqual(responseWithoutEngine(restored),responseWithoutEngine(capped));
        const untested = structuredClone(safe);
        untested.maxAssignments=256;
        untested.battles[0].request.budget.maxCombinations=1;
        await label('공동 배정 계획 복원',workbench).setInputFiles(file('multi-untested.json',JSON.stringify(untested)));
        await workbench.getByText(/전투별 조합 예산 1$/).waitFor();
        const locallyLimited = await evaluate();
        assert(locallyLimited.assignments.some(row=>row.status==='unexplored_battle'));
        assert(!locallyLimited.isProvenOptimal);
        const impossible = structuredClone(safe);
        impossible.goal='all_success';
        impossible.maxAssignments=256;
        impossible.battles[1].request.goals[0].condition.value=999;
        await label('공동 배정 계획 복원',workbench).setInputFiles(file('multi-impossible.json',JSON.stringify(impossible)));
        await label('공동 목표',workbench).locator('option[value=all_success]:checked').waitFor({state:'attached'});
        const failed = await evaluate();
        assert.equal(failed.bestIndex,null);
        assert(failed.assignments.some(row=>row.status==='goal_failed'));
        console.log(location,'coordinated allocation UI: 16 assignments; collision, budget, consent, workspace and save/restore, A/B, Chimera opening, impossible and Console parity');
    } catch(error) {
        console.error(await page.locator('body').innerText());
        throw error;
    } finally { await page.close(); }
}

if (process.argv[1] && pathToFileURL(process.argv[1]).href===import.meta.url) {
    const http = process.argv.includes('--http');
    const server = await browserHost(web,http,'Release');
    const native = nativeRuntime('Release');
    const browser = await chromium.launch(process.env.BATTLELAB_CHROMIUM ? {executablePath:process.env.BATTLELAB_CHROMIUM} : {});
    try { await server.listen(); await verify(browser,server.resolvedUrls.local[0],http?'server':'wasm',native.request); }
    finally { native.close(); await browser.close(); await server.close(); }
}
