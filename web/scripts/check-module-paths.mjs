import { readdir } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { join, relative, sep } from 'node:path';

const root = fileURLToPath(new URL('..', import.meta.url));
const extensions = /\.(?:[cm]?[jt]s|[jt]sx)$/i;
const modules = new Map();

async function scan(directory) {
    for (const entry of await readdir(directory, { withFileTypes: true })) {
        const path = join(directory, entry.name);
        if (entry.isDirectory()) {
            await scan(path);
        } else if (entry.isFile() && extensions.test(entry.name)) {
            const file = relative(root, path).split(sep).join('/');
            const key = file.replace(extensions, '').toLowerCase();
            const group = modules.get(key) ?? [];
            group.push(file);
            modules.set(key, group);
        }
    }
}

await Promise.all(['src', 'scripts'].map(directory => scan(join(root, directory))));
const collisions = [...modules.values()].filter(files => files.length > 1);
if (collisions.length) {
    for (const files of collisions) {
        console.error('Case-insensitive module path collision: ' + files.sort().join(' / '));
    }
    process.exitCode = 1;
}
