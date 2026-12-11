import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { fileURLToPath } from 'node:url';

export async function startServer(options = {}, configuration = 'Debug') {
    const dll = fileURLToPath(new URL(`../../src/BattleLab.Server/bin/${configuration}/net11.0/BattleLab.Server.dll`, import.meta.url));
    const args = Object.entries(options).flatMap(([key, value]) => [`--BattleLab:${key}`, String(value)]);
    const child = spawn(process.env.BATTLELAB_DOTNET ?? 'dotnet', [dll, '--BattleLab:Port', '0', ...args],
        { stdio: ['ignore', 'pipe', 'inherit'] });
    const exited = once(child, 'exit');
    exited.catch(() => {});
    try {
        const address = await new Promise((resolve, reject) => {
            let output = '';
            const timeout = setTimeout(() => reject(new Error(`Server startup timed out. ${output}`)), 20000);
            const finish = (callback, value) => { clearTimeout(timeout); callback(value); };
            child.once('error', error => finish(reject, error));
            child.once('exit', code => finish(reject, new Error(`Server exited (${code}). ${output}`)));
            child.stdout.setEncoding('utf8').on('data', chunk => {
                output = (output + chunk).slice(-4096);
                const url = output.match(/Now listening on: (http:\/\/127\.0\.0\.1:\d+)/)?.[1];
                if (url) finish(resolve, url);
            });
        });
        return {
            address,
            fetch: (path, init) => fetch(new URL(path, address), init),
            async request(request, sessionId) {
                const response = await fetch(`${address}/api/v1/${sessionId ? `sessions/${sessionId}/` : ''}execute/${request.op}`, {
                    method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(request)
                });
                assert.equal(response.status, 200, await response.clone().text());
                return response.json();
            },
            async close() { child.kill(); await exited; }
        };
    } catch (error) {
        child.kill();
        throw error;
    }
}
