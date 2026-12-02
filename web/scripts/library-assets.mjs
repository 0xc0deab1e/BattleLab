import { createHash } from 'node:crypto';
import { mkdir, readdir, readFile, realpath, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { createServer } from 'vite';

const web = fileURLToPath(new URL('../', import.meta.url));
export const packRoot = fileURLToPath(new URL('../../content/packs/', import.meta.url));
const sha256 = bytes => createHash('sha256').update(bytes).digest('hex');

export async function withManifest(action) {
    const vite = await createServer({ root: web, configFile: false, optimizeDeps: { noDiscovery: true, include: [] }, server: { middlewareMode: true, hmr: false, watch: null } });
    try { return await action(await vite.ssrLoadModule('/src/content-library/manifest.ts')); }
    finally { await vite.close(); }
}

export async function readInside(root, relative) {
    const base = await realpath(root);
    const location = await realpath(path.resolve(base, relative));
    const difference = path.relative(base, location);
    if (!difference || difference.startsWith('..' + path.sep) || difference === '..' || path.isAbsolute(difference))
        throw new Error('File escapes content pack: ' + relative);
    return readFile(location);
}

export async function loadLibrary(schema, source = packRoot) {
    const folders = (await readdir(source, { withFileTypes: true }))
        .filter(entry => entry.isDirectory()).map(entry => entry.name).sort();
    const packs = [];
    const files = new Map();
    const hashes = {};
    for (const folder of folders) {
        const manifest = schema.manifestSchema.parse(JSON.parse(await readInside(source, folder + '/manifest.json')));
        if (manifest.id !== folder) throw new Error('Manifest ID must match its folder: ' + folder);
        packs.push(manifest);
    }
    const resolver = schema.registry(packs);
    for (const pack of packs) {
        for (const entry of pack.entries) for (const observation of entry.observations ?? []) {
            await readInside(path.join(source, pack.id), observation);
        }
        for (const record of [...pack.entries, ...pack.scenarios]) {
            const asset = schema.assetPath(pack, record.file);
            const bytes = await readInside(path.join(source, pack.id), record.file);
            hashes[asset] = sha256(bytes);
            files.set(asset, bytes);
        }
    }
    return { packs, resolver, files, hashes };
}

export async function stageLibrary(publicDir, boot) {
    await withManifest(async schema => {
        const { packs, files, hashes } = await loadLibrary(schema);
        const destination = path.join(publicDir, 'library');
        await mkdir(destination, { recursive: true });
        const realDestination = await realpath(destination);
        if (path.relative(await realpath(publicDir), realDestination) !== 'library')
            throw new Error('Generated library directory escapes the staging root.');
        for (const [asset, bytes] of files) {
            const file = path.join(destination, hashes[asset], asset);
            await mkdir(path.dirname(file), { recursive: true });
            await writeFile(file, bytes);
        }
        const index = schema.librarySchema.parse({ schemaVersion: 1, packs, hashes, engineDigest: sha256(await readFile(boot)) });
        await writeFile(path.join(destination, 'index.json'), JSON.stringify(index));
    });
}
