import { tokenFields, workspaceMatches } from './session-log.mjs';

const iso = t => t === null || t === undefined ? null : new Date(t).toISOString();
const increment = (table, key, by = 1) => { table[key] = (table[key] ?? 0) + by; };
const accum = () => ({ calls: 0, tokens: Object.fromEntries(tokenFields.map(key => [key, null])), missing: {} });
function addUsage(target, usage) {
    target.calls++;
    for (const key of tokenFields) {
        if (usage[key] === null) increment(target.missing, key);
        else target.tokens[key] = (target.tokens[key] ?? 0) + usage[key];
    }
}

function ordered(values) {
    return values.sort((a, b) => (a.time ?? Infinity) - (b.time ?? Infinity));
}

function consolidate(logs) {
    const sessions = new Map();
    for (const log of logs) {
        if (!log.id) continue;
        const previous = sessions.get(log.id);
        if (!previous) sessions.set(log.id, { ...log, files: 1, events: [...log.events] });
        else {
            previous.files++;
            previous.malformed += log.malformed;
            previous.events.push(...log.events);
            previous.account ??= log.account;
            previous.workspace ??= log.workspace;
            previous.parent ??= log.parent;
            if (previous.role === 'primary') previous.role = log.role;
        }
    }
    for (const session of sessions.values()) {
        const seen = new Set();
        session.duplicateRecords = 0;
        session.events = ordered(session.events.filter(event => {
            const key = JSON.stringify(event);
            if (seen.has(key)) {
                session.duplicateRecords++;
                return false;
            }
            seen.add(key);
            return true;
        }));
    }
    return [...sessions.values()];
}

function intervalsMs(ranges) {
    let total = 0, end = -Infinity;
    for (const [first, last] of ranges.sort((a, b) => a[0] - b[0])) {
        total += Math.max(0, last - Math.max(first, end));
        end = Math.max(end, last);
    }
    return total;
}

const workKinds = ['build', 'test', 'ciWait'];
function toolMetrics(session, selected, window) {
    const total = { calls: 0, types: {}, categories: {}, pollCalls: 0, linkedPollCalls: 0, unlinkedPollCalls: 0,
        outputChars: 0, repeatedDirectReadCalls: 0, jobs: {}, wallSecondsReported: {},
        asynchronousCommands: 0, linkedCommandCompletions: 0, unfinishedCommands: 0 };
    const calls = new Map(), cells = new Map(), jobs = new Map(), seenReads = new Set();
    const intervals = [], pullRequests = new Set(), completedCi = new Map();
    const pending = new Set();
    const startedInWindow = new Set();
    for (const event of session.events) {
        if (event.type.endsWith('_call') && event.call) {
            const origin = event.cell ? cells.get(event.cell) : null;
            const pollCall = event.poll || event.waiting;
            const jobOrigins = event.commandIds.map(key => jobs.get(key)).filter(Boolean);
            const call = { ...event, pollCall, origin: origin ?? jobOrigins[0] };
            calls.set(event.call, call);
            if (!selected(event.time)) continue;
            total.calls++;
            increment(total.types, event.tool);
            for (const category of event.categories) increment(total.categories, category);
            if (pollCall) {
                total.pollCalls++;
                if (call.origin) total.linkedPollCalls++;
                else total.unlinkedPollCalls++;
            }
            if (event.reads.some(key => seenReads.has(key))) total.repeatedDirectReadCalls++;
            for (const key of event.reads) seenReads.add(key);
            for (const category of workKinds.filter(kind => event.categories.includes(kind))) {
                total.jobs[category] ??= { startsObserved: 0, linkedCompletions: 0, elapsedMsEstimate: 0 };
                total.jobs[category].startsObserved++;
            }
        } else if (event.type.endsWith('_call_output') && event.call) {
            const call = calls.get(event.call);
            if (!call) continue;
            const origin = call.origin ?? call;
            if (event.cell) cells.set(event.cell, origin);
            if (origin.command && !call.poll) {
                for (const key of event.commandIds) {
                    if (!jobs.has(key)) {
                        jobs.set(key, origin);
                        if (selected(origin.time)) startedInWindow.add(key);
                        pending.add(key);
                    }
                }
            }
            const categories = workKinds.filter(kind => origin.categories.includes(kind));
            if (call.time !== null && event.time !== null && (call.pollCall || categories.length)) {
                const first = Math.max(call.time, window.from), last = Math.min(event.time, window.to);
                if (last >= first) intervals.push([first, last]);
            }
            if (selected(event.time)) {
                total.outputChars += event.outputChars;
                if (event.wallSeconds.length === 1 && categories.length === 1)
                    increment(total.wallSecondsReported, categories[0], event.wallSeconds[0]);
                if (origin.typedPr || (origin.categories.includes('prCreate') && event.exitCodes.length === 1 && event.exitCodes[0] === 0)) {
                    for (const pr of event.prs) pullRequests.add(pr);
                }
                if (origin.categories.includes('ciWait') || call.pollCall) for (const row of event.runs) {
                    completedCi.set(`${row.repository}:${row.run}:${row.attempt}`, row);
                }
            }
            const completed = (call.commandIds.length ? call.commandIds : origin.commandIds).filter(key => jobs.has(key));
            if (completed.length === 1 && event.exitCodes.length === 1 && !event.cell) {
                const key = completed[0];
                if (!pending.delete(key)) continue;
                const job = jobs.get(key);
                if (selected(job.time) && selected(event.time)) {
                    total.linkedCommandCompletions++;
                    const kinds = workKinds.filter(kind => job.categories.includes(kind));
                    if (kinds.length === 1) {
                        const metrics = total.jobs[kinds[0]];
                        metrics.linkedCompletions++;
                        metrics.elapsedMsEstimate += Math.max(0, event.time - job.time);
                    }
                }
            } else if (call === origin && !call.pollCall && !event.cell && event.commandIds.length === 0
                && event.exitCodes.length === 1 && categories.length === 1 && selected(call.time) && selected(event.time)) {
                const metrics = total.jobs[categories[0]];
                metrics.linkedCompletions++;
                metrics.elapsedMsEstimate += Math.max(0, event.time - call.time);
            }
        }
    }
    total.asynchronousCommands = startedInWindow.size;
    total.unfinishedCommands = [...startedInWindow].filter(key => pending.has(key)).length;
    return { total, intervals, pullRequests, completedCi };
}

function requestsAndTokens(session, options, selected, recordedResponses, guardianResponses, seenResponses) {
    const totals = accum(), byModel = {}, byRole = {}, sources = {};
    const integrity = { comparableCumulative: 0, mismatchedCumulative: 0, cumulativeResets: 0,
        missingCumulative: 0, reportedTotalMismatch: 0, invalidTokenBreakdown: 0, duplicateResponses: 0 };
    const turns = new Map();
    const durable = session.events.some(event => event.type === 'token_usage_record'
        && (!event.owner || event.owner === session.id) && event.usage);
    const firstOwnTurn = session.events.find(event => event.type === 'task_started' && event.time !== null)?.time;
    let current = null, currentModel = null, currentEffort = null, cumulative = null;
    const periodTouchesTurn = turn => selected(turn.start) || selected(turn.end) ||
        (turn.start !== null && turn.start < options.to && (turn.end ?? Infinity) >= options.from);
    for (const event of session.events) {
        if (session.parent && firstOwnTurn !== undefined && event.time !== null && event.time < firstOwnTurn
            && !['token_usage_record', 'raw_response_completed'].includes(event.type)) continue;
        if (event.type === 'task_started' && event.turn) {
            current = event.turn;
            if (!turns.has(current)) turns.set(current, {
                id: current, rootTurn: event.root, start: event.time ?? event.start, end: null,
                elapsedMsReported: null, state: 'open', userRequest: false, model: null, effort: null, usage: accum()
            });
        }
        const turn = turns.get(event.turn ?? current);
        if (event.type === 'turn_context') {
            currentModel = event.model ?? currentModel;
            currentEffort = event.effort ?? currentEffort;
            if (turn) {
                turn.model = currentModel;
                turn.effort = currentEffort;
            }
        } else if (event.type === 'user_message' && turn) turn.userRequest = true;
        else if ((event.type === 'task_complete' || event.type === 'turn_aborted') && turn) {
            turn.end = event.time ?? event.end;
            turn.elapsedMsReported = event.duration;
            turn.state = event.type === 'turn_aborted' ? 'aborted' : 'completed';
        }

        let source;
        if (event.type === 'token_usage_record' && (!event.owner || event.owner === session.id)) source = 'responseRecord';
        else if (event.type === 'raw_response_completed' && !recordedResponses.has(event.response)) source = 'guardianRecord';
        else if (event.type === 'token_count' && !durable && (!session.parent || firstOwnTurn !== undefined)) source = 'counterFallback';
        if (!source) continue;
        if (event.response && event.usage) {
            if (seenResponses.has(event.response)) {
                if (selected(event.time)) integrity.duplicateResponses++;
                continue;
            }
            seenResponses.add(event.response);
        }
        const before = cumulative;
        if (source !== 'guardianRecord' && event.cumulative) cumulative = event.cumulative;
        let usage = event.usage;
        if (!usage && source === 'counterFallback' && before && event.cumulative) {
            const shared = tokenFields.filter(key => before[key] !== null && event.cumulative[key] !== null);
            if (shared.some(key => event.cumulative[key] < before[key])) {
                if (selected(event.time)) integrity.cumulativeResets++;
                continue;
            }
            if (shared.some(key => event.cumulative[key] > before[key])) {
                usage = Object.fromEntries(tokenFields.map(key => [key,
                    shared.includes(key) ? event.cumulative[key] - before[key] : null]));
                source = 'cumulativeDeltaEstimate';
            }
        }
        if (!usage) continue;
        const comparable = source !== 'guardianRecord' && source !== 'cumulativeDeltaEstimate' && before && event.cumulative
            && tokenFields.filter(key => before[key] !== null && event.cumulative[key] !== null && usage[key] !== null);
        const reset = comparable && comparable.some(key => event.cumulative[key] < before[key]);
        const unchanged = comparable && comparable.length > 0 && comparable.every(key => event.cumulative[key] === before[key]);
        if (source === 'counterFallback' && unchanged) continue;
        if (!selected(event.time) && !(event.time === null && !options.filteredTime)) continue;
        if (reset) integrity.cumulativeResets++;
        else if (comparable?.length) {
            integrity.comparableCumulative++;
            if (comparable.some(key => event.cumulative[key] - before[key] !== usage[key])) integrity.mismatchedCumulative++;
        } else if (source !== 'guardianRecord' && source !== 'cumulativeDeltaEstimate') integrity.missingCumulative++;
        const { input, cachedInput, output, reasoning, total } = usage;
        if (input !== null && output !== null && total !== null && input + output !== total) integrity.reportedTotalMismatch++;
        if ((input !== null && cachedInput !== null && cachedInput > input)
            || (reasoning !== null && output !== null && reasoning > output)) integrity.invalidTokenBreakdown++;
        const guardian = guardianResponses.get(event.response);
        const role = guardian || event.role === 'guardian' ? 'guardian' : session.role;
        const by = guardian?.model ?? event.model ?? (role === 'guardian' ? null : turn?.model ?? currentModel) ?? 'unknown';
        const level = (role === 'guardian' ? null : turn?.effort ?? currentEffort) ?? 'unknown';
        addUsage(totals, usage);
        addUsage(byModel[`${by}/${level}`] ??= accum(), usage);
        addUsage(byRole[role] ??= accum(), usage);
        increment(sources, source);
        if (turn) addUsage(turn.usage, usage);
    }
    return { totals, byModel, byRole, sources, integrity, turns: [...turns.values()].filter(periodTouchesTurn) };
}

function quotaSummary(snapshots) {
    const byAccount = new Map();
    for (const reading of ordered(snapshots)) {
        const key = JSON.stringify([reading.account, reading.limit, reading.minutes, reading.reset]);
        const window = byAccount.get(key) ?? { ...reading, readings: [], previous: null, decreases: 0 };
        if (window.previous === null || window.previous !== reading.percent) {
            if (window.previous !== null && reading.percent < window.previous) window.decreases++;
            window.previous = reading.percent;
            window.readings.push({ at: iso(reading.time), percent: reading.percent });
        }
        byAccount.set(key, window);
    }
    const accountLabels = new Map();
    return [...byAccount.values()].map(window => {
        if (window.account && !accountLabels.has(window.account)) accountLabels.set(window.account, accountLabels.size + 1);
        const first = window.readings[0], last = window.readings.at(-1);
        return { account: window.account ? accountLabels.get(window.account) : null,
            minutes: window.minutes, resetsAt: iso(window.reset), samples: window.readings.length, first, last,
            observedChangePercentagePoints: window.readings.length > 1 && window.decreases === 0
                ? Number((last.percent - first.percent).toFixed(6)) : null,
            decreasesWithinWindow: window.decreases };
    });
}

export function analyzeSessions({ logs, unreadable = 0 }, filter = {}) {
    const options = { from: filter.from ?? -Infinity, to: filter.to ?? Infinity,
        filteredTime: filter.from !== undefined || filter.to !== undefined };
    const selected = time => time !== null && time >= options.from && time < options.to;
    const all = consolidate(logs);
    const byId = new Map(all.map(session => [session.id, session]));
    const wanted = new Set((filter.sessions ?? []).map(value => value.toLowerCase()));
    function matches(session) {
        const visited = new Set();
        const workspace = session.workspace;
        let current = session, hasId = wanted.size === 0, matchesWorkspace = !filter.workspace;
        while (current && !visited.has(current.id)) {
            visited.add(current.id);
            hasId ||= wanted.has(current.id);
            matchesWorkspace ||= workspaceMatches(current.workspace ?? workspace, filter.workspace);
            current = byId.get(current.parent);
        }
        return hasId && matchesWorkspace;
    }
    const sessions = all.filter(matches).filter(session => !options.filteredTime
        || session.events.some(event => selected(event.time))
        || session.events.some(event => event.type === 'task_started' && event.time !== null && event.time < options.from
            && !session.events.some(end => end.turn === event.turn && (end.type === 'task_complete' || end.type === 'turn_aborted')
                && end.time < options.from)));
    const recordedResponses = new Set(all.flatMap(session => session.events.filter(event => event.type === 'token_usage_record'
        && event.response && event.usage && (!event.owner || event.owner === session.id)).map(event => event.response)));
    const guardianResponses = new Map(all.flatMap(session => session.events.filter(event => event.type === 'raw_response_completed'
        && event.response).map(event => [event.response, event])));
    const seenResponses = new Set();
    const snapshots = [], pullRequests = new Set(), ci = new Map();
    const report = sessions.map(session => {
        const events = session.events.filter(event => selected(event.time));
        const metrics = requestsAndTokens(session, options, selected, recordedResponses, guardianResponses, seenResponses);
        const tools = toolMetrics(session, selected, options);
        for (const pr of tools.pullRequests) pullRequests.add(pr);
        for (const [key, run] of tools.completedCi) ci.set(key, run);
        for (const event of events) for (const window of event.rate ?? []) {
            snapshots.push({ ...window, account: session.account, time: event.time });
        }
        const requests = metrics.turns.map(turn => {
            const first = turn.start === null ? null : Math.max(turn.start, options.from);
            const last = turn.end === null ? null : Math.min(turn.end, options.to);
            const elapsed = first !== null && last !== null ? Math.max(0, last - first) : null;
            const waited = elapsed === null ? null : intervalsMs(tools.intervals.map(([a, b]) =>
                [Math.max(a, first), Math.min(b, last)]).filter(([a, b]) => a <= b));
            return { ...turn, start: iso(turn.start), end: iso(turn.end), elapsedMsEstimate: elapsed,
                toolWaitMsEstimate: waited, activeResidualMsEstimate: elapsed === null ? null : elapsed - waited };
        });
        const compactions = events.filter(event => event.type === 'compacted');
        return { id: session.id, parent: session.parent, role: session.role, logFiles: session.files,
            first: iso(events[0]?.time), last: iso(events.at(-1)?.time), malformed: session.malformed,
            duplicateRecords: session.duplicateRecords,
            totals: metrics.totals, byModel: metrics.byModel, byRole: metrics.byRole, tokenSources: metrics.sources,
            integrity: metrics.integrity, tools: tools.total, requests,
            context: { compactions: compactions.length,
                responseMarkers: events.filter(event => event.type === 'compaction').length,
                withReconstruction: compactions.filter(event => event.reconstructed).length } };
    });
    return { version: 1, period: { from: iso(filter.from), to: iso(filter.to) },
        sources: { files: logs.length, missingSessionId: logs.filter(log => !log.id).length, unreadable },
        sessions: report, rateLimits: quotaSummary(snapshots),
        outcomes: { pullRequests: [...pullRequests].sort(), ci: [...ci.values()] } };
}
