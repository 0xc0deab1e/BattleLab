import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtemp, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { readSessions } from './session-log.mjs';
import { analyzeSessions } from './session-report.mjs';

const main = '11111111-1111-1111-1111-111111111111';
const child = '22222222-2222-2222-2222-222222222222';
const other = '33333333-3333-3333-3333-333333333333';
const turn = 'turn-1';
const base = Date.UTC(2026, 0, 1);
const secret = 'FIXTURE_PRIVATE_COMMAND_OR_MESSAGE';
const time = seconds => new Date(base + seconds * 1000).toISOString();
const row = (seconds, type, payload) => ({ timestamp: time(seconds), type, payload });
const event = (seconds, type, fields = {}) => row(seconds, 'event_msg', { type, ...fields });
const item = (seconds, type, fields = {}) => row(seconds, 'response_item', { type, ...fields });
const meta = (id, extra = {}) => row(0, 'session_meta', { id, cwd: 'C:/fixture/work', creator_account_id: secret, ...extra });
const token = (input, cache, output, reasoning) => ({
    input_tokens: input, cached_input_tokens: cache, output_tokens: output, reasoning_output_tokens: reasoning,
    total_tokens: input + output
});
const record = (seconds, who, response, usage, cumulative) => row(seconds, 'token_usage_record', {
    thread_id: who, turn_id: turn, response_id: response, usage, thread_token_usage: cumulative
});
const call = (seconds, id, name, input) => item(seconds, 'custom_tool_call', { call_id: id, name, input });
const result = (seconds, id, output) => item(seconds, 'custom_tool_call_output', { call_id: id, output });

async function fixture(t, files) {
    const directory = await mkdtemp(join(tmpdir(), 'battlelab-synthetic-session-'));
    t.after(() => rm(directory, { recursive: true, force: true }));
    for (const [name, rows] of Object.entries(files)) {
        await writeFile(join(directory, name), rows.map(entry => typeof entry === 'string' ? entry : JSON.stringify(entry)).join('\n'));
    }
    return directory;
}

test('structured token records survive resume, copied parent records and Guardian overlap', async t => {
    const first = record(3, main, 'r1', token(10, 4, 8, 3), token(10, 4, 8, 3));
    const second = record(4, main, 'r2', token(12, 2, 6, 1), token(22, 6, 14, 4));
    const afterReset = record(9, main, 'r3', token(3, 1, 2, 1), token(3, 1, 2, 1));
    const root = await fixture(t, {
        'first.jsonl': [meta(main), event(1, 'task_started', { turn_id: turn }),
            event(1.1, 'user_message', { message: secret }), row(2, 'turn_context', { turn_id: turn, model: 'gpt-6.2-sol', effort: 'medium' }),
            first, second, event(5, 'token_count', { info: { last_token_usage: token(12, 2, 6, 1) } }), '{partial'],
        'resumed.jsonl': [meta(main), second, afterReset, event(11, 'task_complete', { turn_id: turn, duration_ms: 10000 }),
            event(4.1, 'raw_response_completed', { response_id: 'r2', guardian: { model: 'codex-auto-review', parent_turn_id: turn },
                token_usage: token(12, 2, 6, 1) })],
        'child.jsonl': [meta(child, { parent_thread_id: main, cwd: 'C:/different/work' }), first,
            event(6, 'task_started', { turn_id: 'child-turn' }), record(7, child, 'r4', token(5, 2, 2, 0), token(5, 2, 2, 0))],
        'other.jsonl': [meta(other)]
    });
    const report = analyzeSessions(await readSessions(root), { sessions: [main] });
    const parent = report.sessions.find(session => session.id === main);
    assert.equal(parent.logFiles, 2);
    assert.equal(parent.malformed, 1);
    assert.ok(parent.duplicateRecords >= 1);
    assert.deepEqual(parent.totals.tokens, { input: 25, cachedInput: 7, uncachedInput: 18, output: 16, reasoning: 5, total: 41 });
    assert.equal(parent.integrity.comparableCumulative, 1);
    assert.equal(parent.integrity.cumulativeResets, 1);
    assert.equal(parent.integrity.mismatchedCumulative, 0);
    assert.equal(parent.byRole.guardian.calls, 1);
    assert.equal(parent.byModel['gpt-6.2-sol/medium'].calls, 2);
    assert.equal(parent.requests[0].elapsedMsReported, 10000);
    assert.equal(parent.requests[0].userRequest, true);
    assert.equal(report.sessions.find(session => session.id === child).totals.calls, 1);
    assert.equal(report.sessions.length, 2);
    assert.ok(!JSON.stringify(report).includes(secret));
});

test('normalizes legacy output once, derives continuous counters and separates quota reset windows', async t => {
    const reset = Date.parse(time(9000)) / 1000;
    const count = (s, percent, window = reset, info = null) => event(s, 'token_count', {
        info, rate_limits: { limit_id: 'codex', primary: { used_percent: percent, window_minutes: 300, resets_at: window },
            secondary: { used_percent: 7, window_minutes: 10080, resets_at: reset } }
    });
    const reports = await fixture(t, {
        'main.jsonl': [meta(main), count(2, 10, reset, { last_usage_includes_reasoning: false,
            last_token_usage: { ...token(10, 2, 4, 3), total_tokens: 17 }, total_token_usage: token(10, 2, 7, 3) }),
        count(4, 12, reset, { total_token_usage: token(15, 3, 8, 3) }),
        count(5, 1, reset + 18000)],
        'other.jsonl': [meta(other), count(3, 10), count(4, 12)]
    });
    const report = analyzeSessions(await readSessions(reports));
    assert.deepEqual(report.sessions[0].tokenSources, { counterFallback: 1, cumulativeDeltaEstimate: 1 });
    assert.equal(report.sessions[0].totals.tokens.output, 8);
    assert.equal(report.sessions[0].totals.tokens.total, 23);
    const windows = report.rateLimits.filter(x => x.minutes === 300);
    assert.deepEqual(windows.map(x => [x.samples, x.observedChangePercentagePoints]), [[2, 2], [1, null]]);
    const filtered = analyzeSessions(await readSessions(reports), { from: base + 3000, to: base + 5000 });
    assert.equal(filtered.sessions[0].totals.tokens.output, 1);
    assert.equal(filtered.rateLimits.filter(x => x.minutes === 300).length, 1);
});

test('connects yielded tools to waits and reports only evidenced delivery outcomes', async t => {
    const root = await fixture(t, { 'tools.jsonl': [meta(main), event(1, 'task_started', { turn_id: turn }),
        event(1.5, 'user_message', { message: secret }),
        call(2, 'start', 'exec', `tools.exec_command({cmd: "dotnet test ${secret}"})`),
        result(3, 'start', 'Script running with cell ID g:2'),
        call(4, 'wait', 'wait', '{"cell_id":"g:2"}'),
        result(5, 'wait', [{ type: 'input_text', text: '{"session_id":1234,"wall_time_seconds":0.8}' }]),
        call(6, 'poll', 'exec', 'tools.write_stdin({session_id:1234,chars:""})'),
        result(8, 'poll', '{"exit_code":0,"wall_time_seconds":2}'),
        call(9, 'pr', 'exec', 'tools.mcp__codex_apps__github_create_pull_request({})'),
        result(10, 'pr', '["https://github.com/example/project/pull/43"]'),
        call(11, 'ci', 'exec', 'tools.exec_command({cmd:"node tools/ci/wait.mjs"})'),
        result(15, 'ci', `{"exit_code":0,"output":"success example/project ci.yml pull_request ${'f'.repeat(40)} run=840 attempt=1"}`),
        call(16, 'read1', 'exec', 'Get-Content docs/EXAMPLE.md'), result(17, 'read1', secret),
        call(18, 'read2', 'exec', 'Get-Content docs/EXAMPLE.md'), result(19, 'read2', secret),
        row(20, 'compacted', { replacement_history: [secret], compaction_response_id: 'r-compaction' }),
        event(21, 'task_complete', { turn_id: turn, duration_ms: 20000 })
    ] });
    const report = analyzeSessions(await readSessions(root));
    const session = report.sessions[0];
    assert.deepEqual(session.tools.jobs.test, { startsObserved: 1, linkedCompletions: 1, elapsedMsEstimate: 6000 });
    assert.equal(session.tools.linkedPollCalls, 2);
    assert.equal(session.tools.repeatedDirectReadCalls, 1);
    assert.equal(session.requests[0].toolWaitMsEstimate, 8000);
    assert.equal(session.requests[0].activeResidualMsEstimate, 12000);
    assert.deepEqual(report.outcomes.pullRequests, ['example/project#43']);
    assert.equal(report.outcomes.ci[0].conclusion, 'success');
    assert.deepEqual(session.context, { compactions: 1, responseMarkers: 0, withReconstruction: 1 });
    const cli = fileURLToPath(new URL('./session-metrics.mjs', import.meta.url));
    const json = execFileSync(process.execPath, [cli, '--root', root, '--workspace', 'C:/fixture', '--format', 'json'], { encoding: 'utf8' });
    assert.deepEqual(JSON.parse(json), report);
    assert.ok(!json.includes(secret));
    assert.ok(!json.includes('EXAMPLE.md'));
    assert.match(execFileSync(process.execPath, [cli, '--root', root], { encoding: 'utf8' }), /Tools: 7 calls/);
});
