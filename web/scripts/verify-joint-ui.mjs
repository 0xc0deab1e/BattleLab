import assert from 'node:assert/strict';
import { chromium } from 'playwright';
import { createServer } from 'vite';
import { fileURLToPath, pathToFileURL } from 'node:url';
import path from 'node:path';
import { openAnalysis } from './workbench-nav.mjs';
import { nativeRuntime } from './native-runtime.mjs';
import { jointExample } from './verify-joint.mjs';

const web = fileURLToPath(new URL('../',import.meta.url));
const file = row => ({name:row.file,mimeType:'application/json',buffer:Buffer.from(row.source)});
const fighter = (id, definition, team, stats) => ({id,definition,team,stats,element:'',levels:{},equipment:[],immunity:[],restrictions:[]});
const draft = {version:1, seed:'77',limit:'1', teams:['blue','red'],
    libraryRoots:['outerplane/santa-sweetheart-luna','outerplane/delta','synthetic/reserve','outerplane/talisman-mages-charm'],
    participants:[fighter('santa','santa-sweetheart-luna','blue',{speed:'200',gauge:'90',ap:'120',growth:'5'}),
        fighter('delta','delta','blue',{gauge:'90'}), fighter('foe','reserve','red',{speed:'224',max_hp:'20000',gauge:'90'})],
    actions:[{actor:'santa',skill:'santas-spree',burst:'0',targets:''}]};

export async function verifyJointUi(browser,url,setup=async()=>{}) {
    const page = await browser.newPage();
    await setup(page);
    const button = (name,root=page) => root.getByRole('button',{name,exact:true});
    const field = (name,root=page) => root.getByLabel(name,{exact:true});
    const example = await jointExample();
    const source = example.inventory.files;
    const data = structuredClone(source);
    const equipment = data.find(row=>row.file==='user_item.json');
    const inventory = JSON.parse(equipment.source);
    // Invalid synthetic fixed slot on one of the two roster entries, as in verifyLoadouts.
    inventory.ItemList.push({...inventory.ItemList.find(row=>row.ItemUID===303),ItemUID:399});
    equipment.source=JSON.stringify(inventory);
    const panel = page.locator('details').filter({has:page.getByText('파티·장비 통합 최적화',{exact:true})});
    const results = page.getByRole('region',{name:'통합 최적화 결과',exact:true});
    async function loadAccount(rows) {
        await button('내 계정 자료 열기',page.getByRole('navigation',{name:'분석 도구'})).click();
        const summary = page.getByText('OUTERPLANE 계정 가져오기',{exact:true});
        if (!await summary.evaluate(el=>el.parentElement.open)) await summary.click();
        await field('정적 테이블').setInputFiles(rows.filter(row=>! /^(user_|synchro)/.test(row.file)).map(file));
        await field('계정 JSON').setInputFiles(rows.filter(row=>/^(user_|synchro)/.test(row.file)).map(file));
        await field('이 탭에서 장비 인벤토리도 불러오기 (자동 저장하지 않음)').check();
        await button('스탯 조립').click();
        await field('보유 캐릭터').waitFor();
        await button('가져오기 닫기').click();
        await openAnalysis(page,'장비 최적화');
        if (!await panel.evaluate(el=>el.open)) await panel.locator('summary').first().click();
        await field('santa 기준 보유 인스턴스',panel).selectOption('101');
        await field('delta 기준 보유 인스턴스',panel).selectOption('102');
        const santa = field('santa 기준 보유 인스턴스',panel).locator('..').locator('..');
        for (const option of await field('santa 기준 보유 인스턴스',panel).locator('option[value="101"],option[value="111"]').allTextContents())
            await santa.getByLabel(option,{exact:true}).check();
        await field('행동 정책',panel).selectOption('priorities');
        await field('목적함수',panel).selectOption('attack');
    }
    async function addSlot(actor,slot,numbers){
        await field('장비 참가자',panel).selectOption(actor);
        await field('장비 슬롯',panel).selectOption(slot);
        await button('장비 교체 슬롯 추가',panel).click();
        const group = panel.locator('fieldset').filter({has:page.locator('legend', {hasText:slot==='weapon'?'무기':'탈리스만'})})
            .filter({has:button('슬롯 고정')}).last();
        if (slot==='weapon') await group.getByLabel('비우기',{exact:true}).uncheck();
        for (const n of numbers) await group.getByRole('checkbox',{name:new RegExp('^장비 '+n+' ·')}).check();
    }
    try {
        await page.goto(url);
        await button('시나리오 빌더').click();
        await field('초안 파일').setInputFiles(file({file:'d20-draft.json',source:JSON.stringify(draft)}));
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        await button('콘텐츠 검증').click();
        await button('편성 검증').click();
        await page.getByText(/검증 완료 · 3개 객체/).waitFor();
        await openAnalysis(page,'장비 최적화');
        await panel.locator('summary').first().click();
        const goal = page.getByRole('region',{name:'편성 목표 분석',exact:true});
        await field('분석 목표',goal).selectOption('count');
        await field('목표 참가자',goal).selectOption('santa');
        await field('목표 스킬',goal).selectOption('santas-spree');
        await field('비교 조건',goal).selectOption('gte');
        await field('기준값',goal).fill('1');
        await field('직접 행동 깊이',goal).fill('1');
        await button('현재 양식을 목표로 추가',goal).click();
        await field('분석 목표',goal).selectOption('checkpoint');
        await field('비교 참가자',goal).selectOption('santa');
        await field('비교 수치',goal).selectOption('ap');
        await field('기준값',goal).fill('200');
        await button('현재 양식을 목표로 추가',goal).click();
        await loadAccount(source);
        await addSlot('santa','weapon',[1,2]);
        await addSlot('delta','weapon',[1,2]);
        await addSlot('santa','talisman',[6]);
        await addSlot('delta','talisman',[6]);
        await field('최대 후보 평가',panel).fill('12');
        await button('통합 최적화 실행',panel).click();
        await results.getByText(/전체 12 · 평가 12 · 미평가 0 · 최적성 미증명/).waitFor();
        await results.getByText(/최선 .*목적값 141.*잠정 결과/).waitFor();
        await results.getByText('위반 또는 미확인 조합은 적용하지 않습니다.').waitFor();
        await field('최대 후보 평가',panel).fill('3');
        await button('통합 최적화 실행',panel).click();
        await results.getByText(/전체 12 · 평가 3 · 미평가 9 · 예산 소진/).waitFor();
        await loadAccount(data);
        const updatedGoal=page.getByRole('region',{name:'편성 목표 분석',exact:true});
        // For the rejection case only the execution/gear classification matters.
        const hidden = await updatedGoal.getByText('고급: 경로 제외 제약 및 분석 텍스트',{exact:true}).evaluate(el=>!el.parentElement.open);
        if(hidden) await updatedGoal.getByText('고급: 경로 제외 제약 및 분석 텍스트',{exact:true}).click();
        await addSlot('santa','weapon',[1]);
        await button('통합 최적화 실행',panel).click();
        const option = results.locator('option').filter({hasText:'장착 위반'}).first();
        await option.waitFor({state:'attached'});
        await field('평가 후보',results).selectOption(await option.getAttribute('value'));
        await results.getByText('검증 근거',{exact:true}).click();
        await results.getByText(/spec-repeated-equipment-slot/).waitFor();
        assert.equal(await results.getByRole('button',{name:'후보를 빌더 편성에 적용'}).count(),0);
        console.log('Joint UI displayed unconfirmed optimum, budget exhaustion and rejected fixed loadout.');
    } catch (error) {
        console.error(await page.locator('body').innerText());
        throw error;
    } finally {await page.close();}
}
if (process.argv[1] && pathToFileURL(process.argv[1]).href===import.meta.url) {
    const publicDir=process.env.BATTLELAB_WEB_PUBLIC ?? path.join(web,'public');
    const server=await createServer({root:web,publicDir,server:{host:'127.0.0.1',port:0,hmr:false,watch:null}});
    const browser=await chromium.launch(process.env.BATTLELAB_CHROMIUM ? {executablePath:process.env.BATTLELAB_CHROMIUM} : {});
    // Optional UI harness: Use the real Native Console to test the component while
    // keeping the WASM smoke the default. No HTTP Runtime endpoint is started.
    const native = process.argv.includes('--native-fixture') ? nativeRuntime('Release') : undefined;
    const setup = native && (async page => {
        await page.exposeFunction('jointNativeFixture',request=>native.request(request));
        await page.addInitScript(() => {
            globalThis.Worker = class {
                stopped=false;
                postMessage({requestId,request}) {
                    globalThis.jointNativeFixture(request).then(response => {
                        if (!this.stopped) this.onmessage?.({data:{requestId,response,bytes:0,interopMs:0,decodeMs:0}});
                    }).catch(error=>{
                        if (!this.stopped) this.onmessage?.({data:{requestId,transportError:String(error)}});
                    });
                }
                terminate(){this.stopped=true;}
            };
        });
    });
    try {await server.listen(); await verifyJointUi(browser,server.resolvedUrls.local[0],setup);}
    finally {native?.close();await browser.close();await server.close();}
}
