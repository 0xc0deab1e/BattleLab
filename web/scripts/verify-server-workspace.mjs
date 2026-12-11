import { openAnalysis } from './workbench-nav.mjs';
import assert from 'node:assert/strict';
import { mkdtemp, readFile, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { createServer } from 'vite';
import { startServer } from './http-runtime.mjs';
import { santaDraft } from './verify-analysis-ui.mjs';

const web = fileURLToPath(new URL('../', import.meta.url));
const api = '/api/v1/resources';
const doc = { file: 'server-workspace-synthetic.battle',
    source: '; Synthetic reserve resolves from the content library' };
const file = (name, value) => ({ name, mimeType: 'application/json', buffer: Buffer.from(JSON.stringify(value)) });

export async function verifyServerWorkspace(browser, publicDir, native, setup = async () => {}) {
    const temp = await mkdtemp(path.join(tmpdir(), 'battlelab-d32-'));
    const options = { DatabasePath: path.join(temp, 'workspace.sqlite3'), Workspace: 'browser-test' };
    const previous = process.env.BATTLELAB_WORKSPACE_SERVER;
    const contexts = [];
    let backend, webServer;
    try {
        backend = await startServer(options);
        options.Port = new URL(backend.address).port;
        process.env.BATTLELAB_WORKSPACE_SERVER = backend.address;
        webServer = await createServer({ root: web, publicDir, server: { host: '127.0.0.1', port: 0, hmr: false, watch: null } });
        await webServer.listen();
        const url = webServer.resolvedUrls.local[0];
        const get = (id = '') => backend.fetch(api + id).then(async response => {
            assert.equal(response.status, 200, await response.clone().text());
            return response.json();
        });
        const foreignOrigin = await fetch(new URL(api, url), {
            headers: { Origin: 'https://example.invalid', 'Sec-Fetch-Site': 'cross-site' }
        });
        assert.equal(foreignOrigin.status, 403);
        const errors = [];
        async function page() {
            const context = await browser.newContext({ viewport: { width: 1280, height: 900 } });
            contexts.push(context);
            const page = await context.newPage();
            page.on('pageerror', error => errors.push(error.message));
            page.on('dialog', dialog => void dialog.accept());
            await page.addInitScript(value => {
                if (!sessionStorage.getItem('d32-fixture')) {
                    sessionStorage.setItem('battlelab.workspace.v1', JSON.stringify({ version: 1, fixture: '',
                        documents: [value], active: 0, theme: 'dark', last: null, branches: [] }));
                    sessionStorage.setItem('d32-fixture', 'yes');
                }
            }, doc);
            await setup(page);
            await page.goto(url);
            const button = (name, scope = page) => scope.getByRole('button', { name, exact: true });
            const shelf = page.getByRole('region', { name: '저장 작업공간' });
            const click = name => button(name, shelf).click();
            const heading = name => shelf.getByRole('heading', { name, exact: true });
            const row = name => button(name, shelf);
            const choose = async place => {
                await shelf.getByLabel('저장 위치', { exact: true }).selectOption(place);
                await shelf.locator('button:enabled').filter({ hasText: '목록 새로고침' }).waitFor();
            };
            const open = async title => {
                await row(title).click();
                await heading(title).waitFor();
                await shelf.locator('input[aria-label="저장 이름"]:enabled').waitFor();
            };
            const building = async success => {
                await button('시나리오 빌더').click();
                await page.getByLabel('초안 파일', { exact: true }).setInputFiles(file('d18-synthetic.json', santaDraft(success)));
                await button('콘텐츠 검증').click();
                await button('편성 검증').click();
                await page.getByText(/검증 완료 · 3개 객체/).waitFor();
            };
            const save = async (type, title) => {
                await button('작업공간').click();
                await shelf.getByLabel('저장할 자료').selectOption(type);
                await shelf.getByLabel('새 작업 이름').fill(title);
                await click('현재 작업 저장');
                await heading(title).waitFor();
            };
            const upload = async (title, body) => {
                await shelf.getByLabel('작업 JSON 가져오기').setInputFiles(file(title, body));
                await heading(title).waitFor();
            };
            const download = async () => {
                const pending = page.waitForEvent('download');
                await click('작업 JSON 내보내기');
                return JSON.parse(await readFile(await (await pending).path(), 'utf8'));
            };
            const rename = async title => {
                await shelf.getByLabel('저장 이름').fill(title);
                await click('이름·설명 저장');
            };
            return { page, button, shelf, click, heading, row, choose, open, building, save, upload, download, rename };
        }
        const a = await page(), b = await page();
        await a.building(true);
        await a.save('lineup', '산타·델타 로컬');
        const local = await a.download();
        assert.equal(local.payload.draft.participants[0].stats.ap, '150');
        assert.equal((await get()).items.length, 0, 'local save never uploads');
        await a.click('로컬 서버에 복사');
        await a.shelf.getByRole('status').getByText('로컬 서버에 복사했습니다.').waitFor();
        await a.choose('server');
        await a.open('산타·델타 로컬');
        const saved = await a.download();
        assert.notEqual(saved.info.id, local.info.id);
        assert.deepEqual(saved.payload, local.payload);

        await b.button('작업공간').click();
        await b.choose('server');
        await b.open('산타·델타 로컬');
        await a.rename('브라우저 A 수정');
        await a.heading('브라우저 A 수정').waitFor();
        await b.rename('브라우저 B 편집');
        await b.shelf.getByRole('alert').getByText(/다른 브라우저에서 작업을 변경/).waitFor();
        assert.equal((await get('/' + saved.info.id)).metadata.name, '브라우저 A 수정');
        assert.equal(await b.shelf.getByLabel('저장 이름', { exact: true }).inputValue(), '브라우저 B 편집');
        await b.click('내 편집을 별도 복제로 저장');
        await b.heading('브라우저 B 편집 복제').waitFor();
        assert.equal((await get()).items.length, 2);
        await b.click('이 브라우저에 복사');
        await b.shelf.getByRole('status').getByText('이 브라우저에 복사했습니다.').waitFor();
        await b.choose('local');
        await b.open('브라우저 B 편집 복제');
        assert.deepEqual((await b.download()).payload, saved.payload);
        await b.choose('server');
        await b.open('브라우저 B 편집 복제');
        await b.click('삭제');
        await b.row('브라우저 B 편집 복제').waitFor({state: 'detached'});
        assert.equal((await get()).items.length, 1);

        // Retry uses the latest ETag and only the explicit rename; stale delete is not retried.
        await b.open('브라우저 A 수정');
        await a.rename('새 서버 버전');
        await a.heading('새 서버 버전').waitFor();
        await b.click('삭제');
        await b.shelf.getByRole('alert').getByText(/다른 브라우저에서 작업을 변경/).waitFor();
        await b.click('서버 최신본 열기');
        await b.heading('새 서버 버전').waitFor();
        await a.rename('다시 먼저 수정');
        await a.heading('다시 먼저 수정').waitFor();
        await b.rename('명시적 재시도');
        await b.shelf.getByRole('alert').getByText(/다른 브라우저에서 작업을 변경/).waitFor();
        await b.click('최신본에 이름·설명 다시 저장');
        await b.heading('명시적 재시도').waitFor();
        assert.equal((await get('/' + saved.info.id)).metadata.version, 5);

        await a.click('원본 작업 열기');
        await a.button('콘텐츠 검증').click();
        await a.button('편성 검증').click();
        await a.page.getByText(/검증 완료 · 3개 객체/).waitFor();
        await openAnalysis(a.page);
        const panel = a.page.getByRole('region', { name: '편성 목표 분석' });
        await panel.getByLabel('목표 참가자', { exact: true }).selectOption('santa');
        await panel.getByLabel('목표 스킬', { exact: true }).selectOption('gifty-holiday');
        await panel.getByLabel('기준값', { exact: true }).fill('2');
        await a.button('목표 분석 실행', panel).click();
        await panel.getByText('성공 1 경로', { exact: true }).waitFor();
        await a.save('analysis', '산타 궁극기 두 번');
        const analysis = await a.download();
        const input = structuredClone(analysis.payload.result.input);
        const condition = input.goals[0].condition;
        input.goals[0].condition = { kind: 'and', items: [condition, { kind: 'or', items: [
            condition, { kind: 'not', item: condition }
        ] }] };
        input.constraints = [{ name: '산타 S3 제약', condition }];
        const witness = await native(input);
        assert(witness.ok, JSON.stringify(witness.error));
        assert.equal(witness.data.statistics.successPaths, 1);
        await a.upload('복합 AST.json', input);
        assert.deepEqual((await a.download()).payload.request.goals, input.goals);
        assert.deepEqual((await a.download()).payload.request.constraints, input.constraints);

        const inverseRequest = JSON.parse(await readFile(new URL('../../examples/analysis/inverse-request.json', import.meta.url), 'utf8'));
        const inverse = await native(inverseRequest);
        assert(inverse.ok, JSON.stringify(inverse.error));
        await a.upload('저장 역탐색.json', inverse.data);
        const inverseId = (await get()).items.find(item => item.name === '저장 역탐색.json').id;
        assert.deepEqual((await get('/' + inverseId)).request.variables, inverseRequest.variables);
        await a.click('저장 입력으로 재실행');
        await a.shelf.getByLabel('재실행 결과').waitFor();

        const gear = JSON.parse(await readFile(new URL('../../examples/analysis/gear-result.json', import.meta.url), 'utf8'));
        const privateId = '90071992547409931234';
        gear.baseline.assignment[0].itemId = privateId;
        await a.upload('장비 요약.json', { format: 'battlelab-gear-optimization', version: 1, result: gear,
            request: { inventory: { files: [{file: 'user_item.json', source: 'D32_PRIVATE_SENTINEL'}] } } });
        await a.shelf.getByLabel('자료 분류').selectOption('archive');
        await a.row('장비 요약.json').waitFor();
        await a.shelf.getByLabel('자료 분류').selectOption('');
        const gearStored = (await get()).items.find(item => item.name === '장비 요약.json');
        const raw = await get('/' + gearStored.id);
        assert.equal(raw.metadata.kind, 'content');
        assert.equal(raw.request, null);
        assert.equal(raw.body.payload.result.legalAssignments, gear.legalAssignments);
        for (const sentinel of [privateId, 'user_item.json', 'D32_PRIVATE_SENTINEL'])
            assert(!JSON.stringify(raw).includes(sentinel));

        await a.button('시나리오 빌더').click();
        await a.button('계획 일괄 실행').click();
        await a.page.getByTestId('unit-santa').waitFor();
        await a.save('batch', 'AP 200 실행');
        await a.building(false);
        await a.button('계획 일괄 실행').click();
        await a.page.getByTestId('unit-santa').waitFor();
        await a.save('batch', 'AP 199 실행');
        const rowId = async name => a.shelf.getByLabel('저장 실행 A').locator('option', { hasText: name }).getAttribute('value');
        await a.shelf.getByLabel('저장 실행 A').selectOption(await rowId('AP 200 실행'));
        await a.shelf.getByLabel('저장 실행 B').selectOption(await rowId('AP 199 실행'));
        await a.click('저장된 두 실행 비교');
        const comparison = a.page.getByRole('region', { name: '전투 실행 비교' });
        await comparison.getByText(/최초 행동 내용 차이: 있음/).waitFor();
        await a.save('comparison', '산타 AP 경계 비교');

        await a.button('전투 시뮬레이터').click();
        await a.button('고급 DSL 편집').click();
        await a.page.locator('.cm-content').fill(`
(unit actor (stats (speed 110) (max_hp 100))
  (skill tap (input_targets none) (effect hit (targets enemies (damage 5))))
  (skill wait (input_targets none)))
(scenario (seed 7) (max_turns 2)
  (fighter a actor blue (gauge 100))
  (fighter b actor red (gauge 95))
  (act a tap) (act b wait))
`);
        await a.page.locator('#prepare').click();
        await a.button('다음 단계').click();
        await a.button('이번 행동만 자동 선택').click();
        await a.page.locator('#status').getByText('실행 가능', {exact: true}).waitFor();
        await a.save('kifu', '서버 기보');
        const archived = await a.download();
        const kifu = await get('/' + archived.info.id);
        assert.equal(kifu.body.format, 'battlelab-kifu');
        assert.equal(kifu.request.op, 'batch');
        assert(kifu.request.documents.some(row => row.source.includes('(act a tap)')));

        // A future archive version is visible as metadata but never interpreted or changed.
        const future = await backend.fetch(api, {method: 'POST', headers: {'Content-Type':'application/json'},
            body: JSON.stringify({kind:'content', name:'미지원 버전', body:{format:local.format, version:99, payload:local.payload}})});
        assert.equal(future.status, 201);
        await backend.close();
        backend = undefined;
        await a.shelf.getByLabel('새 작업 이름').fill('응답 없는 저장');
        await a.click('현재 작업 저장');
        await a.shelf.getByRole('alert').getByText(/결과를 확인하지 못했습니다|결과를 알 수 없습니다/).waitFor();
        await a.click('목록 새로고침');
        await a.shelf.getByRole('alert').getByText(/서버 저장에|서버에 연결/).waitFor();
        await a.choose('local');
        await a.open('산타·델타 로컬');
        backend = await startServer(options);
        await a.page.evaluate(() => sessionStorage.clear());
        await a.page.reload();
        await a.button('작업공간').click();
        assert.equal(await a.shelf.getByLabel('저장 위치', {exact:true}).inputValue(), 'local');
        await a.choose('server');
        assert.equal(await a.row('응답 없는 저장').count(), 0);
        await a.row('미지원 버전').click();
        await a.shelf.getByRole('alert').getByText(/지원하지 않는 저장 형식 버전/).waitFor();
        await a.open('복합 AST.json');
        await a.click('저장 입력으로 재실행');
        await a.shelf.getByLabel('재실행 결과').waitFor();
        await a.open('서버 기보');
        await a.click('원본 작업 열기');
        await a.page.getByTestId('unit-a').waitFor();
        await a.button('작업공간').click();
        await a.open('산타 AP 경계 비교');
        await a.click('원본 작업 열기');
        await comparison.getByText(/최초 행동 내용 차이: 있음/).waitFor();
        assert.deepEqual(errors, []);
    } finally {
        if (previous === undefined) delete process.env.BATTLELAB_WORKSPACE_SERVER;
        else process.env.BATTLELAB_WORKSPACE_SERVER = previous;
        await Promise.all(contexts.map(context => context.close()));
        await webServer?.close();
        await backend?.close();
        await rm(temp, { recursive: true, force: true });
    }
}
