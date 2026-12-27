import assert from 'node:assert/strict';
import { writeFile } from 'node:fs/promises';
import { chromium } from 'playwright-core';
import { startHost } from './hosts.mjs';
import { exercise } from './scenarios.mjs';

const run = process.argv[2];
const browser = await chromium.launch({ channel: process.env.BROWSER_CHANNEL ?? 'chrome' });
const evidence = { browser: browser.version() };
const hosts = [];
try {
    for (const target of ['Server', 'Wasm']) {
        const [plain, query, scenarios] = await launch(target);
        const pairs = [];
        for (let i = 0; i < 5; i++) {
            const control = await coldLoad(plain, target);
            const candidate = await coldLoad(query, target);
            assert.deepEqual(candidate.scripts, control.scripts, 'Extra or changed JavaScript requests');
            pairs.push({ control, candidate, delta: candidate.bytes - control.bytes });
        }
        const deltas = pairs.map(pair => pair.delta).sort((a, b) => a - b);
        console.log(target, 'encoded byte deltas', deltas, 'scripts', pairs[0].candidate.scripts);
        evidence[target] = { median: deltas[2], pairs };
        await writeFile(run + '/network.json', JSON.stringify(evidence, null, 2));
        await exercise(() => open(scenarios));
        for (const host of hosts) assert.deepEqual(host.errors, []);
        console.log(target, 'passed consumer scenarios');
    }
} catch (error) {
    for (const host of hosts) {
        for (const message of host.errors) console.error(host.url, message);
    }
    throw error;
} finally {
    await browser.close();
    for (const host of hosts) host.close();
}

async function launch(target) {
    const apps = [];
    for (const variant of ['Plain', 'Query', 'Scenarios']) {
        const host = await startHost(run, target, variant);
        hosts.push(host);
        apps.push(host);
    }
    return apps;
}

async function open(host) {
    const page = await browser.newPage({ baseURL: host.url });
    page.setDefaultTimeout(20000);
    page.on('pageerror', error => host.errors.push(error.message));
    page.on('console', message => {
        if (message.type() === 'error') host.errors.push(message.text());
    });
    page.on('requestfailed', request => {
        if (request.failure()?.errorText !== 'net::ERR_ABORTED') {
            host.errors.push(request.url() + ' ' + request.failure()?.errorText);
        }
    });
    page.on('response', r => {
        if (r.status() >= 400) host.errors.push(r.status() + ' ' + r.url());
    });
    return page;
}

async function coldLoad(host, target) {
    const page = await open(host);
    const scripts = [];
    page.on('request', request => {
        const path = new URL(request.url()).pathname;
        if (request.resourceType() === 'script' || /\.m?js$/.test(path)) scripts.push(path);
    });
    const before = host.calls;
    const response = await page.goto('/');
    if (target === 'Server') {
        const html = await response.text();
        assert.match(html, /<h1>Loading<\/h1>/);
        assert.match(html, /id="calls">0</);
    }
    await page.locator('main h1').filter({ hasText: /^Ada$/ }).waitFor();
    assert.equal(await page.locator('#calls').textContent(), '1');
    const resources = await page.evaluate(() => performance.getEntriesByType('resource')
        .filter(e => e.name.includes('/_framework/'))
        .map(e => ({ path: new URL(e.name).pathname, encoded: e.encodedBodySize, decoded: e.decodedBodySize })));
    assert.ok(resources.length && resources.every(r => r.encoded > 0), 'Incomplete static transfer');
    if (target === 'Wasm') {
        assert.ok(resources.some(r => r.path.endsWith('.wasm') && r.encoded < r.decoded));
    }
    assert.ok(scripts.length);
    await page.close();
    assert.deepEqual(host.errors, []);
    const calls = host.calls - before;
    assert.equal(calls, 1, 'Cold profile request count');
    return { calls, scripts: scripts.sort(), bytes: resources.reduce((sum, r) => sum + r.encoded, 0), resources };
}
