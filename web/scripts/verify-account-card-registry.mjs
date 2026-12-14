import assert from 'node:assert/strict';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import { createServer } from 'vite';

const host = await createServer({root: fileURLToPath(new URL('../', import.meta.url)), server:{host:'127.0.0.1', port:0}});
await host.listen();
const browser = await chromium.launch({executablePath:process.env.CHROMIUM_PATH});
try {
    const page = await browser.newPage();
    try {
        await page.route('**/empty-registry-test.html', route => route.fulfill({body:'<title>Account registry test</title>',contentType:'text/html'}));
        await page.goto(new URL('empty-registry-test.html',host.resolvedUrls.local[0]).href);
        const result = await page.evaluate(async () => {
            const card = {
                format:'battlelab-outerplane-assembled-card',version:1,source:'stat-assembly',units:'battlelab-dsl-v1',
                dataVersion:{schema:1,resource:'synthetic',hash:'account-test'},content:{pack:'outerplane',version:'1',definition:'synthetic'},
                identity:{definitionId:100,effectiveDefinitionId:100,fusionDefinitionId:null},
                progress:{earnedLevel:60,effectiveLevel:60,maximumLevel:100,transcendence:3,displayStars:3,plusSteps:0},
                stats:{attack:'140',defense:'100',max_hp:'5000',speed:'198'},skillLevels:[null,null,null],levels:{},effects:[],
                complete:false,diagnosticCount:1
            };
            // Create an existing D45 store without v2 modules or browser defaults.
            await new Promise((resolve,reject) => {
                const open=indexedDB.open('battlelab.assembled-cards',1);
                open.onupgradeneeded=()=>open.result.createObjectStore('cards',{keyPath:'id'}).put({id:'legacy',card});
                open.onerror=()=>reject(open.error);
                open.onsuccess=()=>{open.result.close();resolve();};
            });
            const store=await import('/src/scenario-builder/cardRegistry.ts');
            const withSpeed=(speed)=>({...card, stats:{...card.stats,speed}});
            const first=await store.saveAccountCards([withSpeed('199')]);
            await store.saveCards([withSpeed('199')]); // explicit preservation from an account card
            await store.saveCards([withSpeed('200')]); // unrelated experiment
            const another=await store.saveAccountCards([withSpeed('210')]);
            const refreshed=await store.saveAccountCards([withSpeed('220')],first.id);
            const rejected=[];
            for (const [bad,selected] of [[[],first.id],[[card],'missing-slot'],
                [[{...card,privateAccountId:'synthetic-must-not-persist'}],first.id]]) {
                try {await store.saveAccountCards(bad,selected);rejected.push(false);} catch {rejected.push(true);}
            }
            const rows=await store.listCards();
            const slots=await store.listAccountSlots();
            const removed=rows.find(row=>row.account?.id===another.id);
            await store.removeCard(removed.id);
            await store.removeAccountSlot(another.id);
            return {
                rejected, legacy:rows.find(row=>row.id==='legacy')?.card.stats.speed, sameSlot:first.id===refreshed.id,
                slots:slots.map(x=>[x.label,x.count]),
                manual:rows.filter(row=>!row.account).map(row=>row.card.stats.speed).sort(),
                current:rows.filter(row=>row.account?.id===first.id).map(row=>row.card.stats.speed),
                other:rows.filter(row=>row.account?.id===another.id).map(row=>row.card.stats.speed),
                after:(await store.listAccountSlots()).map(x=>x.id===first.id), raw:JSON.stringify(rows).includes('privateAccountId'),
            };
        });
        assert.deepEqual(result,{
            rejected:[true,true,true],legacy:'198',sameSlot:true,slots:[['계정 목록 1',1],['계정 목록 2',1]],
            manual:['198','199','200'],current:['220'],other:['210'],after:[true],raw:false
        });
        await page.reload();
        const persisted=await page.evaluate(async () => {
            const store=await import('/src/scenario-builder/cardRegistry.ts');
            return (await store.listCards()).map(row=>row.card.stats.speed).sort();
        });
        assert.deepEqual(persisted,['198','199','200','220']);
        console.log('Chromium: migrated D45 cards, independent account slots, explicit refresh, preserved manual copies, refused invalid updates and private fields, and reloaded storage.');
    } finally { await page.close(); }
} finally { await browser.close(); await host.close(); }
