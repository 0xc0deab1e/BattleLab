#!/usr/bin/env node
import { homedir } from 'node:os';
import { join } from 'node:path';
import { parseArgs } from 'node:util';
import { readSessions, timestamp, tokenFields } from './session-log.mjs';
import { analyzeSessions } from './session-report.mjs';

const help = `Usage: node tools/codex/session-metrics.mjs [options]
  --root PATH        Log directory (default: ~/.codex/sessions)
  --workspace PATH   Match a working directory and its descendants
  --session ID       Select a session and its known descendants (repeatable)
  --from DATE        Inclusive ISO timestamp or UTC date
  --to DATE          Exclusive ISO timestamp or UTC date
  --format FORMAT    summary or json (default: summary)
  --help             Show this message`;

function elapsed(ms) {
    return ms === null ? '?' : `${(ms / 1000).toFixed(1)}s`;
}

function sum(rows, key) {
    const known = rows.map(row => row[key]).filter(value => value !== null && value !== undefined);
    return known.length ? known.reduce((a, b) => a + b, 0) : null;
}

function summary(report) {
    const { sessions, sources, period, rateLimits, outcomes } = report;
    const lines = [
        `Codex session metrics | ${sessions.length} sessions | ${period.from ?? 'start'} to ${period.to ?? 'latest'}`,
        `Source files: ${sources.files} scanned, ${sources.unreadable} unreadable, ${sources.missingSessionId} without a usable session ID`,
        `Tokens observed or derived: ${tokenFields.map(key => `${key}=${sum(sessions.map(row => row.totals.tokens), key) ?? '?'}`).join(', ')}`,
        `Tools: ${sum(sessions.map(row => row.tools), 'calls') ?? 0} calls, ${sum(sessions.map(row => row.tools), 'pollCalls') ?? 0} waits/polls`,
        `Verified in tool records: ${outcomes.pullRequests.length} PRs, ${outcomes.ci.length} CI run attempts (${outcomes.ci.filter(row => row.conclusion === 'success').length} successful)`
    ];
    for (const session of sessions) {
        lines.push(`${session.id} ${session.role}${session.parent ? ` (parent ${session.parent})` : ''} | ${session.totals.calls} usage records | ${session.tools.calls} tools | ${session.context.compactions} compactions`);
        for (const turn of session.requests.filter(row => row.userRequest)) {
            lines.push(`  ${turn.id} ${turn.state} ${turn.model ?? 'unknown'}/${turn.effort ?? 'unknown'} | reported ${elapsed(turn.elapsedMsReported)} | estimated wait ${elapsed(turn.toolWaitMsEstimate)} | active residual ${elapsed(turn.activeResidualMsEstimate)}`);
        }
    }
    for (const window of rateLimits) {
        lines.push(`Quota ${window.minutes === 300 ? '5h' : 'weekly'} | account ${window.account ?? '?'} | reset ${window.resetsAt} | ${window.first.percent}% to ${window.last.percent}% | change ${window.observedChangePercentagePoints ?? '?'} pp`);
    }
    return lines.join('\n');
}

try {
    const { values } = parseArgs({ options: {
        root: { type: 'string' }, workspace: { type: 'string' }, session: { type: 'string', multiple: true },
        from: { type: 'string' }, to: { type: 'string' }, format: { type: 'string', default: 'summary' }, help: { type: 'boolean' }
    } });
    if (values.help) console.log(help);
    else {
        const date = value => {
            if (value === undefined) return undefined;
            if (!/^\d{4}-\d{2}-\d{2}(?:T\d{2}:\d{2}(?::\d{2}(?:\.\d{1,3})?)?(?:Z|[+-]\d{2}:\d{2}))?$/.test(value)) return null;
            return timestamp(value);
        };
        const from = date(values.from), to = date(values.to);
        if (from === null || to === null || (from !== undefined && to !== undefined && from >= to)
            || !['summary', 'json'].includes(values.format) || values.session?.some(value => !/^[a-f\d]{8}(?:-[a-f\d]{4}){3}-[a-f\d]{12}$/i.test(value))) {
            console.error('Invalid period, session ID, or format. See --help.');
            process.exitCode = 2;
        } else {
            const root = values.root ?? join(process.env.USERPROFILE || homedir(), '.codex', 'sessions');
            const report = analyzeSessions(await readSessions(root), { workspace: values.workspace, sessions: values.session, from, to });
            console.log(values.format === 'json' ? JSON.stringify(report, null, 2) : summary(report));
        }
    }
} catch (error) {
    // Paths and unknown CLI arguments can themselves contain private input.
    const code = typeof error.code === 'string' && /^[A-Z_]+$/.test(error.code) ? error.code : 'UNKNOWN';
    console.error(`Session metrics failed (${code}). Check --help and local log access.`);
    process.exitCode = 1;
}
