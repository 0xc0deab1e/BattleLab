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

async function loadPackManifest(schema, root) {
    const layout = await readdir(root, { withFileTypes: true });
    const hasManifest = layout.some(file => file.name === 'manifest.json');
    const hasHeader = layout.some(file => file.name === 'pack.json');
    const registrations = layout.find(file => file.name === 'registrations');
    const hasRegistrations = Boolean(registrations);
    if (hasManifest && !hasHeader && !hasRegistrations)
        return schema.manifestSchema.parse(JSON.parse(await readInside(root, 'manifest.json')));
    if (hasManifest || !hasHeader || !registrations?.isDirectory())
        throw new Error('Use either manifest.json or pack.json with registrations/: ' + root);

    const header = schema.packHeaderSchema.parse(JSON.parse(await readInside(root, 'pack.json')));
    const fragments = await readdir(path.join(root, 'registrations'), { withFileTypes: true });
    if (!fragments.length) throw new Error('No registration fragments: ' + root);
    const entries = [];
    const scenarios = [];
    for (const file of fragments.sort((a, b) => a.name < b.name ? -1 : a.name > b.name ? 1 : 0)) {
        const { name } = file;
        if (!file.isFile() || !/^[a-z0-9]+(?:-[a-z0-9]+)*\.json$/.test(name))
            throw new Error('Invalid registration filename: ' + name);
        const relative = 'registrations/' + name;
        const registration = schema.registrationSchema.safeParse(JSON.parse(await readInside(root, relative)));
        if (!registration.success)
            throw new Error('Invalid registration: ' + relative, { cause: registration.error });
        entries.push(...(registration.data.entries ?? []));
        scenarios.push(...(registration.data.scenarios ?? []));
    }
    return schema.manifestSchema.parse({ ...header, entries, scenarios });
}

export async function loadLibrary(schema, source = packRoot) {
    const folders = (await readdir(source, { withFileTypes: true }))
        .filter(entry => entry.isDirectory()).map(entry => entry.name).sort();
    const packs = [];
    const files = new Map();
    const hashes = {};
    for (const folder of folders) {
        const manifest = await loadPackManifest(schema, path.join(source, folder));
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
        const index = schema.librarySchema.parse({ schemaVersion: 1, packs, hashes, engineDigest: boot === undefined ? undefined : sha256(await readFile(boot)) });
        await writeFile(path.join(destination, 'index.json'), JSON.stringify(index));
    });
}
