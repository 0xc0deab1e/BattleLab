import { access, cp, mkdir, readdir, readFile, writeFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import { stageLibrary } from './library-assets.mjs';

const root = fileURLToPath(new URL('../../', import.meta.url));
const publicDir = process.env.BATTLELAB_WEB_PUBLIC ?? path.join(root, 'web/public');
const wasmDir = path.join(publicDir, 'wasm');
const nativeOnly = process.argv[2] === '--native-test-fixtures';
const bundle = process.argv[2] ?? path.join(root, 'src/BattleLab.Wasm/bin/Release/net11.0/publish/wwwroot');
const boot = nativeOnly ? undefined : path.join(bundle, '_framework/dotnet.js');

if (nativeOnly) {
    // Never overwrite a staged product bundle with test-only metadata.
    await mkdir(publicDir, { recursive: true });
    if ((await readdir(publicDir)).includes('wasm'))
        throw new Error('Native-only fixtures require a staging directory without a WASM bundle.');
} else {
    await access(boot);
    await mkdir(wasmDir, { recursive: true });
    await cp(path.join(bundle, '_framework'), path.join(wasmDir, '_framework'), { recursive: true });
}
const examples = path.join(root, 'examples');
const cases = {};
for (const name of (await readdir(path.join(examples, 'scenarios'))).filter(name => name.endsWith('.battle'))) {
    const documents = [];
    for (const dir of ['scenarios', 'content']) {
        const file = dir + '/' + name;
        try {
            documents.push({ file, source: await readFile(path.join(examples, file), 'utf8') });
        } catch (error) {
            if (dir !== 'content' || error.code !== 'ENOENT') throw error;
        }
    }
    cases[name] = documents;
}
await writeFile(path.join(publicDir, 'fixtures.json'), JSON.stringify(cases));
await stageLibrary(publicDir, boot);
