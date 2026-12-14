import assert from 'node:assert/strict';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import { browserHost } from './execution-hosts.mjs';
import { verifyTrainingUi } from './verify-training-ui.mjs';
import { verifyWorkbenchUi } from './verify-workbench-ui.mjs';

const host = await browserHost(fileURLToPath(new URL('../', import.meta.url)), true);
let browser;
try {
    await host.listen();
    browser = await chromium.launch();
    const url = host.resolvedUrls.local[0];
    // A missing asset is expected; the opted-in HTTP execution still has to run
    // the same lineup, import/edit/undo, goal analysis and responsive journeys.
    if (process.argv.includes('--without-wasm')) {
        const boot = await fetch(new URL('/wasm/_framework/dotnet.js', url));
        assert(!(boot.ok && /(?:javascript|ecmascript)/i.test(boot.headers.get('content-type') ?? '')),
            'Native-only smoke must run without a staged WASM host');
    }
    await verifyTrainingUi(browser, url, 'server');
    await verifyWorkbenchUi(browser, url, 'server');
} finally {
    try { await browser?.close(); }
    finally { await host.close(); }
}
