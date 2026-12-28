import assert from 'node:assert/strict';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import { browserHost } from './execution-hosts.mjs';
import { nativeRuntime } from './native-runtime.mjs';
import { verifyFallbackUi } from './verify-analysis-ui.mjs';
import { verifyBattleModes } from './verify-battle-modes.mjs';
import { verifyDecisionPolicyUi } from './verify-decision-policy-ui.mjs';
import { verifyGrowthBattleUi } from './verify-growth-battle.mjs';
import { verifyTrainingUi } from './verify-training-ui.mjs';
import { verifyWorkbenchUi } from './verify-workbench-ui.mjs';

const host = await browserHost(fileURLToPath(new URL('../', import.meta.url)), true);
let browser, native;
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
    native = nativeRuntime();
    await verifyFallbackUi(browser, url, native.request, 'server');
    await verifyBattleModes(browser, url, native.request, !process.argv.includes('--without-wasm'));
    await verifyDecisionPolicyUi(browser, url, 'server');
    if (!process.argv.includes('--without-wasm')) await verifyDecisionPolicyUi(browser, url, 'wasm');
    await verifyTrainingUi(browser, url, 'server');
    await verifyGrowthBattleUi(browser, url);
    await verifyWorkbenchUi(browser, url, 'server');
    const { verifyPvpLobbyUi } = await import('./verify-pvp-lobby.mjs');
    await verifyPvpLobbyUi(browser, url, native.request, 'server');
    if (!process.argv.includes('--without-wasm')) await verifyPvpLobbyUi(browser, url, native.request, 'wasm');
    const {verifyPvpArchiveReview}=await import('./verify-pvp-archive-review.mjs');
    await verifyPvpArchiveReview(browser,url,'local');
    await verifyPvpArchiveReview(browser,url,'server');
} finally {
    native?.close();
    try { await browser?.close(); }
    finally { await host.close(); }
}
