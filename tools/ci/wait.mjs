import { execFile } from 'node:child_process';
import { performance } from 'node:perf_hooks';
import { setTimeout as delay } from 'node:timers/promises';
import { parseArgs, promisify } from 'node:util';

const usage = 'Usage: node tools/ci/wait.mjs --repo OWNER/REPO --sha FULL_SHA --workflow FILE_OR_ID --event EVENT [--timeout-seconds 2700]';
const run = promisify(execFile);
const fields = 'databaseId,headSha,event,status,conclusion,attempt,url';

class WaitTimeout extends Error {}

async function main() {
    const { values } = parseArgs({ options: {
        repo: { type: 'string' }, sha: { type: 'string' }, workflow: { type: 'string' },
        event: { type: 'string' }, 'timeout-seconds': { type: 'string', default: '2700' },
        help: { type: 'boolean' },
    } });
    if (values.help) {
        console.log(usage);
        return 0;
    }

    const { repo, sha, workflow, event } = values;
    const seconds = Number(values['timeout-seconds']);
    if (!/^[\w.-]+\/[\w.-]+$/.test(repo ?? '') || !/^[a-f0-9]{40}$/i.test(sha ?? '') ||
        !/^[\w.-]+$/.test(workflow ?? '') || !/^[a-z][a-z0-9_]*$/.test(event ?? '') ||
        !Number.isInteger(seconds) || seconds < 1 || seconds > 3600) {
        throw new Error(usage);
    }

    const target = `${repo} ${workflow} ${event} ${sha.toLowerCase()}`;
    const startedAt = performance.now();
    const deadline = startedAt + seconds * 1000;
    const registrationDeadline = Math.min(deadline, startedAt + 180_000);
    const env = { ...process.env, GH_PROMPT_DISABLED: '1', GH_NO_UPDATE_NOTIFIER: '1' };

    async function gh(args, end, phase) {
        const remaining = Math.ceil(end - performance.now());
        if (remaining <= 0) throw new WaitTimeout(`${phase} timed out: ${target}`);
        try {
            const { stdout } = await run('gh', [...args, '--repo', repo], {
                env, timeout: remaining, maxBuffer: 4 * 1024 * 1024,
            });
            return stdout;
        } catch (error) {
            if (error.killed && performance.now() >= end) {
                throw new WaitTimeout(`${phase} timed out: ${target}`);
            }
            throw error;
        }
    }

    let selected;
    // GitHub may register a run after the push or PR operation returns.
    while (!selected) {
        const rows = JSON.parse(await gh(['run', 'list', `--workflow=${workflow}`, `--event=${event}`,
            `--commit=${sha.toLowerCase()}`, '--limit=1', '--json', fields], registrationDeadline, 'Run registration'));
        [selected] = rows;
        if (!selected) await delay(Math.max(0, Math.min(15_000, registrationDeadline - performance.now())));
    }
    const matchesTarget = row => row.headSha?.toLowerCase() === sha.toLowerCase() && row.event === event;
    if (!matchesTarget(selected)) throw new Error(`Unexpected run returned for ${target}`);

    if (selected.status !== 'completed') {
        const id = String(selected.databaseId);
        let watchError;
        try {
            await gh(['run', 'watch', id, '--interval', '30', '--exit-status', '--compact'], deadline, `Run ${id}`);
        } catch (error) {
            // gh uses exit 1 both for a failed run and for some operational errors.
            if (error.code !== 1) throw error;
            watchError = error.stderr?.trim();
        }
        selected = JSON.parse(await gh(['run', 'view', id, '--json', fields], deadline, `Run ${id} result`));
        if (String(selected.databaseId) !== id || !matchesTarget(selected) || selected.status !== 'completed') {
            throw new Error(watchError || `No completed result for run ${id} and ${target}`);
        }
    }

    const exitCodes = new Map([['success', 0], ['failure', 1], ['cancelled', 2], ['timed_out', 3]]);
    console.log(`${selected.conclusion || 'unknown'} ${target} run=${selected.databaseId} attempt=${selected.attempt} ${selected.url}`);
    return exitCodes.get(selected.conclusion) ?? 4;
}

try {
    process.exitCode = await main();
} catch (error) {
    console.error(error.stderr?.trim() || error.message);
    process.exitCode = error instanceof WaitTimeout ? 124 : 4;
}
