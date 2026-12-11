import type { ProxyOptions } from 'vite';

export function workspaceProxy(target = process.env.BATTLELAB_WORKSPACE_SERVER): Record<string, ProxyOptions> | undefined {
    if (!target) return undefined;
    const address = new URL(target);
    if (address.origin !== target || address.protocol !== 'http:' || address.hostname !== '127.0.0.1' || !address.port)
        throw new Error('BATTLELAB_WORKSPACE_SERVER must be an exact HTTP origin on 127.0.0.1 with a port.');
    return {
        '^(?:/api/v1/(?:resources(?:/[0-9a-fA-F-]{36}(?:/rerun)?)?|execute/[a-z_]+|sessions(?:/[0-9a-fA-F-]{36}(?:/execute/[a-z_]+)?)?)|/openapi/v1\\.json)(?:[?]|$)': {
            target, changeOrigin: false,
            // Do not accidentally expose the unauthenticated SQLite host via Vite --host or a reverse proxy.
            // Preserve Host, Origin and Fetch Metadata so S2 also enforces its own origin boundary.
            bypass(req, res) {
                const address = req.socket.remoteAddress;
                if ((address === '127.0.0.1' || address === '::1' || address === '::ffff:127.0.0.1') &&
                    /^(?:localhost|127\.0\.0\.1)(?::\d+)?$/i.test(req.headers.host ?? '') &&
                    req.headers['sec-fetch-site'] !== 'cross-site') return;
                if (res) { res.writeHead(403).end(); return req.url ?? "/"; }
                return false;
            }
        }
    };
}
