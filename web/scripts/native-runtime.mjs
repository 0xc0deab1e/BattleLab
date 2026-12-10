import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { createInterface } from 'node:readline';
import { fileURLToPath } from 'node:url';

export function nativeRuntime(configuration = 'Debug') {
    const dll = fileURLToPath(new URL(`../../src/BattleLab.Console/bin/${configuration}/net11.0/BattleLab.Console.dll`, import.meta.url));
    const processHandle = spawn(process.env.BATTLELAB_DOTNET ?? 'dotnet', [dll, '--runtime-jsonl'],
        { stdio: ['pipe', 'pipe', 'inherit'] });
    const failures = new Promise((_, reject) => processHandle.once('error', reject));
    failures.catch(() => {});
    const lines = createInterface({ input: processHandle.stdout })[Symbol.asyncIterator]();
    return {
        async request(request) {
            processHandle.stdin.write(JSON.stringify(request) + '\n');
            const line = await Promise.race([lines.next(), failures]);
            assert(!line.done, 'Native host closed without a response');
            return JSON.parse(line.value);
        },
        close() { processHandle.kill(); }
    };
}
