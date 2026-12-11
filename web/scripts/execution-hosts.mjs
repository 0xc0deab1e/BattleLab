import { once } from 'node:events';
import { createServer as listenForPort } from 'node:net';
import { createServer } from 'vite';
import { startServer } from './http-runtime.mjs';
import { workspaceProxy } from '../workspaceProxy.ts';

export async function browserHost(root, withHttp, configuration = 'Debug') {
    if (!withHttp) return createServer({ root, server: { host: '127.0.0.1', port: 0, hmr: false, watch: null } });
    const probe = listenForPort();
    probe.listen(0, '127.0.0.1');
    await once(probe, 'listening');
    const port = probe.address().port;
    await new Promise((resolve, reject) => probe.close(error => error ? reject(error) : resolve()));
    const http = await startServer({ BrowserOrigin: `http://127.0.0.1:${port}` }, configuration);
    try {
        const vite = await createServer({ root, server: {
            host: '127.0.0.1', port, strictPort: true, hmr: false, watch: null,
            proxy: workspaceProxy(http.address)
        } });
        const close = vite.close.bind(vite);
        vite.close = async () => { try { await close(); } finally { await http.close(); } };
        return vite;
    } catch (error) {
        await http.close();
        throw error;
    }
}
