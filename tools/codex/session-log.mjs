import { createHash } from 'node:crypto';
import { createReadStream } from 'node:fs';
import { readdir } from 'node:fs/promises';
import { join } from 'node:path';
import { createInterface } from 'node:readline';

const opaque = /^[a-z0-9][a-z0-9_:.\-]{0,119}$/i;
const sessionId = value => typeof value === 'string' && /^[a-f\d]{8}(?:-[a-f\d]{4}){3}-[a-f\d]{12}$/i.test(value)
    ? value.toLowerCase() : null;
const id = value => typeof value === 'string' && opaque.test(value) ? value : null;
const model = value => typeof value === 'string' && /^(?:gpt[-_.a-z0-9]*|o[1-9](?:[-_.][a-z0-9_.-]+)?|codex[-_.a-z0-9]+)$/i.test(value)
    ? value : null;
const effort = value => ['none', 'minimal', 'low', 'medium', 'high', 'xhigh', 'max', 'ultra'].includes(value) ? value : null;
const nonnegative = value => Number.isSafeInteger(value) && value >= 0 ? value : null;
const normalizePath = path => typeof path === 'string' ? path.replaceAll('\\', '/').replace(/\/+$/, '').toLowerCase() : null;
const fingerprint = value => createHash('sha256').update(value).digest('hex');

export function timestamp(value) {
    if (typeof value === 'number' && Number.isFinite(value)) {
        const time = Math.abs(value) < 1e11 ? value * 1000 : value;
        return Math.abs(time) <= 8.64e15 ? time : null;
    }
    if (typeof value !== 'string') return null;
    if (/^\d{10}(?:\d{3})?$/.test(value)) return timestamp(Number(value));
    const time = Date.parse(value);
    return Number.isFinite(time) ? time : null;
}

export const tokenFields = ['input', 'cachedInput', 'uncachedInput', 'output', 'reasoning', 'total'];
export function usage(value, reasoningIncluded = true) {
    if (!value || typeof value !== 'object') return null;
    const input = nonnegative(value.input_tokens);
    const cachedInput = nonnegative(value.cached_input_tokens ?? value.cache_read_input_tokens);
    const reasoning = nonnegative(value.reasoning_output_tokens ?? value.output_tokens_details?.reasoning_tokens);
    const explicitOutput = nonnegative(value.output_tokens);
    const output = reasoningIncluded === false
        ? explicitOutput === null || reasoning === null ? null : explicitOutput + reasoning
        : explicitOutput;
    const total = nonnegative(value.total_tokens);
    if (input === null && output === null && total === null) return null;
    return { input, cachedInput, uncachedInput: input !== null && cachedInput !== null && input >= cachedInput ? input - cachedInput : null,
        output, reasoning, total };
}

function quota(value) {
    const windows = [];
    for (const [band, window] of Object.entries({ primary: value?.primary, secondary: value?.secondary })) {
        const minutes = nonnegative(window?.window_minutes);
        const percent = window?.used_percent;
        const reset = timestamp(window?.resets_at);
        if ((minutes !== 300 && minutes !== 10080) || !Number.isFinite(percent) || percent < 0 || reset === null) continue;
        windows.push({ band, minutes, percent, reset, limit: id(value.limit_id) ?? 'codex' });
    }
    return windows;
}

// Inspect call text only in memory. Each classifier emits a closed vocabulary.
const commands = [
    ['ciWait', /tools[\\/]ci[\\/]wait\.mjs|\bgh\s+run\s+watch\b/i],
    ['ciQuery', /\bgh\s+(?:run|pr)\s+(?:list|view|checks)\b|github_fetch_(?:workflow|commit_workflow)/i],
    ['build', /\bdotnet(?:\.exe)?\s+(?:build|publish)\b|\bnpm(?:\.cmd)?\s+run\s+(?:build|typecheck)\b/i],
    ['test', /\bdotnet(?:\.exe)?\s+test\b|\bnode\s+--test\b|\bnpm(?:\.cmd)?\s+(?:test|run\s+verify[\w:-]*)\b|\bnode\s+scripts[\\/]verify[\w.-]*\.mjs/i],
    ['fileRead', /\b(?:Get-Content|Get-ChildItem|rg|cat|sed)\b/i],
    ['prCreate', /\bgh\s+pr\s+create\b|github_create_pull_request/i],
    ['git', /\bgit(?:\.exe)?\b[^\r\n]{0,22}\b(?:status|log|diff|fetch|push|worktree|rev-parse)\b/i]
];
function callInfo(payload) {
    const name = String(payload.name ?? '').split(/[._]/).at(-1);
    const original = String(payload.name ?? '');
    const tool = /(?:^|[.])wait$/.test(original) ? 'wait'
        : /(?:^|[.])exec$/.test(original) ? 'exec'
        : /(?:^|[.])exec_command$/.test(original) ? 'command'
        : /(?:^|[.])write_stdin$/.test(original) ? 'poll'
        : /patch/.test(original) ? 'patch'
        : /github/.test(original) ? 'github'
        : /spawn_agent|wait_agent|send_message|list_agents/.test(original) ? 'agent'
        : /(?:^|[._])(?:search|open|run)$/.test(original) && /web/.test(original) ? 'web'
        : 'other';
    const raw = payload.input ?? payload.arguments ?? '';
    const content = typeof raw === 'string' ? raw : JSON.stringify(raw);
    const wrappedCommand = /\btools\.exec_command\s*\(/.test(content);
    const poll = tool === 'poll' || /\btools\.write_stdin\s*\(/.test(content);
    const typedPr = /github_create_pull_request/.test(original) || /tools\.\w*github_create_pull_request\s*\(/.test(content);
    const categories = wrappedCommand || tool === 'command'
        ? commands.filter(([, pattern]) => pattern.test(content)).map(([category]) => category) : [];
    if (typedPr && !categories.includes('prCreate')) categories.push('prCreate');
    const reads = new Set();
    for (const match of content.matchAll(/\bGet-Content\s+(?:(?:-Raw|-Encoding\s+UTF8|-LiteralPath|-Path)\s+)*['"]?([\w.-]+(?:[\\/][\w.-]+)+\.[a-z0-9]{1,12})(?=['"\s;}`]|$)/gi))
        reads.add(fingerprint(normalizePath(match[1])));
    const commandIds = [...content.matchAll(/["']?session_id["']?\s*:\s*(\d{1,10})/g)].map(m => m[1]);
    const cell = content.match(/["']?cell_id["']?\s*:\s*["']([a-z0-9:]{1,30})/i)?.[1] ?? null;
    return { tool, categories, reads: [...reads], commandIds, cell, poll, command: wrappedCommand || tool === 'command',
        typedPr, waiting: tool === 'wait' || name === 'sleep' };
}

function outputInfo(payload) {
    const value = payload.output;
    const text = typeof value === 'string' ? value : Array.isArray(value)
        ? value.filter(x => ['text', 'input_text', 'output_text'].includes(x?.type) && typeof x.text === 'string')
            .map(x => x.text).join('\n') : '';
    const cell = /Script running with cell ID ([a-z0-9:]{1,30})/i.exec(text)?.[1] ?? null;
    const commandIds = [...new Set([...text.matchAll(/"session_id"\s*:\s*(\d{1,10})|(?:session ID|Session ID)\s+(\d{1,10})/g)]
        .map(m => m[1] ?? m[2]))];
    const exitCodes = [...text.matchAll(/"exit_code"\s*:\s*(-?\d+)|Process exited with code\s+(-?\d+)/g)]
        .map(m => Number(m[1] ?? m[2]));
    const wallSeconds = [...text.matchAll(/"wall_time_seconds"\s*:\s*(\d+(?:\.\d+)?)/g)]
        .map(m => Number(m[1]));
    const prs = [...new Set([...text.matchAll(/https:\/\/github\.com\/([a-z0-9_.-]+)\/([a-z0-9_.-]+)\/pull\/(\d+)(?![\d/])/gi)]
        .map(m => `${m[1].toLowerCase()}/${m[2].toLowerCase()}#${m[3]}`))];
    const runs = [...text.replaceAll('\\n', '\n').matchAll(
        /\b(success|failure|cancelled|timed_out) ([a-z0-9_.-]+\/[a-z0-9_.-]+) [\w./-]+ (?:pull_request|push|workflow_dispatch) ([a-f0-9]{40}) run=(\d+) attempt=(\d+)/gi)]
        .map(m => ({ conclusion: m[1].toLowerCase(), repository: m[2].toLowerCase(), sha: m[3].toLowerCase(), run: m[4], attempt: Number(m[5]) }));
    return { cell, commandIds, exitCodes, wallSeconds, prs, runs, outputChars: text.length };
}

export async function readSession(file) {
    const log = { id: null, parent: null, account: null, workspace: null, role: 'primary', events: [], malformed: 0 };
    for await (const line of createInterface({ input: createReadStream(file), crlfDelay: Infinity })) {
        if (!line.trim()) continue;
        let row;
        try { row = JSON.parse(line); } catch { log.malformed++; continue; }
        if (!row || typeof row !== 'object' || Array.isArray(row)) { log.malformed++; continue; }
        const payload = row.payload ?? row.data ?? row;
        if (!payload || typeof payload !== 'object') continue;
        const type = row.type === 'event_msg' || row.type === 'response_item' ? payload.type : row.type;
        const time = timestamp(row.timestamp ?? payload.timestamp);
        const turn = id(payload.turn_id);
        const event = { type, time, turn };
        switch (type) {
            case 'session_meta': {
                log.id ??= sessionId(payload.id ?? payload.thread_id ?? payload.session_id);
                const spawn = payload.source?.subagent?.thread_spawn;
                log.parent ??= sessionId(payload.parent_thread_id ?? spawn?.parent_thread_id);
                log.account ??= typeof payload.creator_account_id === 'string' ? fingerprint(payload.creator_account_id) : null;
                log.workspace ??= normalizePath(payload.cwd);
                if (payload.source?.subagent || log.parent) log.role = 'subagent';
                if (/guardian/i.test(String(spawn?.agent_role ?? payload.source?.subagent?.other ?? ''))) log.role = 'guardian';
                continue;
            }
            case 'turn_context':
                Object.assign(event, { model: model(payload.model), effort: effort(payload.effort ?? payload.reasoning?.effort) });
                break;
            case 'user_message':
                event.messageId = id(payload.client_id);
                break;
            case 'task_started':
            case 'task_complete':
            case 'turn_aborted':
                Object.assign(event, { start: timestamp(payload.started_at), end: timestamp(payload.completed_at),
                    duration: nonnegative(payload.duration_ms), root: id(payload.root_turn_id) });
                break;
            case 'token_usage_record':
                Object.assign(event, { owner: sessionId(payload.thread_id), response: id(payload.response_id),
                    model: model(payload.model), usage: usage(payload.usage), cumulative: usage(payload.thread_token_usage) });
                break;
            case 'raw_response_completed':
                if (!payload.guardian) continue;
                Object.assign(event, { response: id(payload.response_id), turn: id(payload.guardian.parent_turn_id) ?? turn,
                    model: model(payload.guardian.model), usage: usage(payload.token_usage), role: 'guardian' });
                break;
            case 'token_count':
                Object.assign(event, { usage: usage(payload.info?.last_token_usage, payload.info?.last_usage_includes_reasoning),
                    cumulative: usage(payload.info?.total_token_usage), rate: quota(payload.rate_limits) });
                break;
            case 'function_call':
            case 'custom_tool_call':
                Object.assign(event, { call: id(payload.call_id), ...callInfo(payload) });
                break;
            case 'function_call_output':
            case 'custom_tool_call_output':
                Object.assign(event, { call: id(payload.call_id), ...outputInfo(payload) });
                break;
            case 'compacted':
            case 'compaction':
                Object.assign(event, { response: id(payload.compaction_response_id ?? payload.id),
                    reconstructed: Boolean(payload.replacement_history || payload.retained_context || payload.resume_metadata) });
                break;
            default:
                continue;
        }
        log.events.push(event);
    }
    return log;
}

export async function readSessions(root) {
    const logs = [];
    let unreadable = 0;
    async function scan(directory, required) {
        let entries;
        try { entries = await readdir(directory, { withFileTypes: true }); }
        catch (error) {
            if (required) throw error;
            unreadable++;
            return;
        }
        for (const entry of entries) {
            const path = join(directory, entry.name);
            if (entry.isDirectory()) await scan(path, false);
            else if (entry.isFile() && entry.name.toLowerCase().endsWith('.jsonl')) {
                try { logs.push(await readSession(path)); } catch { unreadable++; }
            }
        }
    }
    await scan(root, true);
    return { logs, unreadable };
}

export function workspaceMatches(workspace, candidate) {
    const root = normalizePath(candidate);
    return !root || workspace === root || Boolean(workspace?.startsWith(root + '/'));
}
