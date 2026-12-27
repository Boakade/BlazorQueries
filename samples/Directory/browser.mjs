import assert from 'node:assert/strict';
import { spawn, execFileSync } from 'node:child_process';
import { mkdir, readFile, writeFile } from 'node:fs/promises';
import { createServer } from 'node:http';
import { extname } from 'node:path';
import { once } from 'node:events';
import { chromium } from 'playwright-core';
import { exerciseLifecycle } from './lifecycle.mjs';
import { exerciseDirectory } from './directory.mjs';
import { exerciseMutations } from './mutations.mjs';
import { exercisePrefetch } from './prefetch.mjs';

const browser = await chromium.launch({ channel: process.env.BROWSER_CHANNEL ?? 'chrome' });
const servers = [];
try {
    await mkdir('artifacts', { recursive: true });
    const trimmed = process.argv.includes('--trimmed');
    const useDefaultFreshness = process.argv.includes('--default-freshness');
    const hosts = ['Server', trimmed ? 'Trimmed' : 'Wasm'];
    for (const host of hosts) {
        const port = host === 'Server' ? 5218 : 5219;
        const url = 'http://127.0.0.1:' + port;
        if (host === 'Trimmed') {
            const published = createServer(servePublished);
            published.listen(port, '127.0.0.1');
            try {
                await once(published, 'listening');
                await exercise(host, url);
            } finally {
                published.close();
            }
            continue;
        }
        const args = host === 'Server' ? ['bin/Release/net10.0/Server.dll'] :
            execFileSync('dotnet', ['msbuild', 'Wasm', '-p:Configuration=Release', '-getProperty:RunArguments'],
                { encoding: 'utf8' }).match(/"[^"]+"|\S+/g).map(arg => arg.replaceAll('"', ''));
        const server = spawn('dotnet', [...args, '--urls', url], {
            cwd: host, windowsHide: true,
            env: {
                ...process.env,
                ASPNETCORE_ENVIRONMENT: 'Development',
                Directory__UseDefaultFreshness: String(useDefaultFreshness)
            }
        });
        servers.push(server);
        await new Promise((resolve, reject) => {
            const timeout = setTimeout(() => reject(Error(host + ' failed to start')), 30000);
            server.stderr.pipe(process.stderr);
            server.stdout.on('data', chunk => {
                if (chunk.includes('Now listening')) {
                    clearTimeout(timeout);
                    resolve();
                }
                if (chunk.includes('fail:')) console.error(chunk.toString());
            });
            server.on('exit', code => {
                clearTimeout(timeout);
                reject(Error(host + ' exited ' + code));
            });
            server.on('error', reject);
        });
        if (!trimmed) await exercise(host, url, useDefaultFreshness);
    }
} finally {
    for (const server of servers) server.kill();
    await browser.close();
}

async function servePublished(request, response) {
    const path = new URL(request.url, 'http://127.0.0.1').pathname;
    const asset = path.startsWith('/_framework/') || path.startsWith('/_content/');
    const file = asset ? path : '/index.html';
    const types = { '.html': 'text/html', '.js': 'text/javascript', '.wasm': 'application/wasm',
        '.json': 'application/json', '.css': 'text/css' };
    try {
        const bytes = await readFile('artifacts/wasm/wwwroot' + file);
        response.writeHead(200, { 'Content-Type': types[extname(file)] ?? 'application/octet-stream' });
        response.end(bytes);
    } catch {
        response.writeHead(404).end();
    }
}

async function exercise(host, url, useDefaultFreshness = false) {
    const context = await browser.newContext({ baseURL: url });
    const page = await context.newPage();
    page.setDefaultTimeout(15000);
    const errors = [];
    const fault = 'http://127.0.0.1:5218/api/users/42?fail=true';
    const rename = 'http://127.0.0.1:5218/api/users/42';
    const requests = [];
    page.on('response', r => {
        if (r.url().includes('/api/')) requests.push([r.status(), r.url()]);
        if (r.url() === fault && r.status() === 503) return;
        if (r.url() === rename && r.request().method() === 'PUT' && r.status() === 400) return;
        if (r.status() >= 400) errors.push(r.status() + ' ' + r.url());
    });
    page.on('pageerror', e => errors.push(e.message));
    page.on('console', msg => {
        if (msg.type() === 'error') {
            if (msg.location().url === fault && msg.text().includes('503')) return;
            if (msg.location().url === rename && msg.text().includes('400')) return;
            errors.push(msg.text());
            console.error(msg.text());
        }
    });
    const text = selector => page.locator(selector).textContent();
    const click = name => page.getByRole('button', { name, exact: true }).click();
    const wait = (selector, value) => page.waitForFunction(([s, v]) =>
        document.querySelector(s)?.textContent.trim() === v, [selector, String(value)]);
    const finish = (number, action = 'Release') =>
        page.locator('#request-' + number).getByRole('button', { name: action, exact: true }).click();
    const logged = line => page.waitForFunction(value =>
        document.querySelector('#events').textContent.includes(value), line);
    const evidence = [];
    async function open() {
        const response = await page.goto('/users/42');
        if (host === 'Server') {
            const html = await response.text();
            assert.match(html, /Loading profile/);
            assert.match(html, /id="requests">0</);
            assert.match(html, /id="observers">0</);
        }
        await wait('#requests', 1);
        await check('interactive', 1, '42');
    }
    async function ticks(prefix) {
        await click('Render 100 times');
        await wait('#tick', 100);
        await logged(prefix + ' 42 tick 100');
        const log = (await text('#events')).split('\n');
        for (let i = 1; i <= 100; i++) assert(log.includes(prefix + ' 42 tick ' + i));
    }
    async function check(label, requests, keys) {
        await wait('#keys', keys);
        assert.equal(await text('#requests'), String(requests));
        assert.equal(await text('#observers'), String(keys ? keys.split(',').length : 0));
        assert.deepEqual(errors, []);
        const ui = await page.locator('section').allInnerTexts();
        console.log(host, label, ui, { requests, keys });
        evidence.push({ label, ui, requests, keys, events: (await text('#events')).split('\n') });
    }

    try {
        if (host === 'Wasm' && useDefaultFreshness) {
            await page.route(url => url.pathname.startsWith('/prefetch/'), async route => {
                const response = await route.fetch();
                const html = await response.text();
                const boot = '<script src="_framework/blazor.webassembly.js"';
                assert(html.includes(boot));
                const body = html.replace(boot + '></script>', boot + ' autostart="false"></script>\n'
                    + '<script>Blazor.start({ environment: "DefaultFreshness" });</script>');
                assert.notEqual(body, html);
                await route.fulfill({ response, body });
            });
        }
        await exercisePrefetch({ host, page, wait, text, logged, evidence, useDefaultFreshness });
        assert.deepEqual(errors, []);
        if (useDefaultFreshness) {
            await writeFile('artifacts/' + host + '-default-freshness.json', JSON.stringify(evidence, null, 2));
            return;
        }
        await exerciseDirectory({ host, page, click, wait, text, evidence });
        if (host !== 'Server') {
            assert.deepEqual(requests.filter(([, url]) => url.includes('/api/users/42')).map(([status]) => status),
                [200, 503, 503, 200]);
            evidence.push({ label: 'directory HTTP responses', requests: requests.splice(0) });
        }
        await exerciseMutations({ host, page, click, wait, evidence });
        if (host !== 'Server') {
            assert.deepEqual(requests.filter(([, url]) => url.includes('/api/users/42')).map(([status]) => status),
                [200, 200, 200, 200, 400, 200, 503, 200, 200, 503, 200]);
            assert.deepEqual(requests.filter(([, url]) => url.includes('/api/favorites')).map(([status]) => status),
                [200, 204, 200, 200]);
            evidence.push({ label: 'mutation HTTP responses', requests });
        }
        assert.deepEqual(errors, []);
        await page.goto('/control');
        await finish(1);
        await wait('section h2', 'User 42 #1');
        await ticks('plain');
        await check('plain after 100', 1, '');

        await open();
        await finish(1);
        await wait('section h2', 'User 42 #1');
        await ticks('profile');
        await check('property after 100', 1, '42');
        assert.equal((await text('#events')).match(/^attach /gm)?.length, 1);
        if (host === 'Server') {
            const other = await page.context().newPage();
            try {
                await other.goto(url + '/users/42');
                await other.locator('#request-1').waitFor();
                assert.equal(await other.locator('section h2').count(), 0);
                await other.getByRole('button', { name: 'Reject' }).click();
                await other.getByRole('button', { name: 'Retry' }).waitFor();
                await wait('section h2', 'User 42 #1');
                assert.equal(await page.getByRole('alert').count(), 0);
                await check('isolated circuits', 1, '42');
            } finally {
                await other.close();
            }
        }
        for (const n of [2, 3]) {
            await click(n === 2 ? 'Refresh' : 'Retry');
            await finish(n, 'Reject');
            await page.getByRole('button', { name: 'Retry' }).waitFor();
            await wait('section h2', 'User 42 #1');
            await check('failed refresh', n, '42');
        }
        await click('Toggle mount');
        await check('disposed', 3, '');

        await open();
        await click('Toggle second');
        await check('shared', 1, '42,42');
        await click('Toggle mount');
        await check('one left', 1, '42');
        assert.doesNotMatch(await text('#request-1'), /canceled/);
        await finish(1);
        await wait('section h2', 'User 42 #1');
        await check('survivor', 1, '42');

        await open();
        await page.evaluate(() => {
            window.names = [];
            new MutationObserver(() => {
                const name = document.querySelector('section h2')?.textContent;
                if (name) window.names.push(name);
            }).observe(document.querySelector('article'), { subtree: true, childList: true, characterData: true });
        });
        await page.getByRole('link', { name: 'User 43' }).click();
        await check('new route', 2, '43');
        assert.match(await text('#events'), /render 1 \[43\]/);
        assert.match(await text('#request-1'), /canceled/);
        await finish(2);
        await wait('section h2', 'User 43 #2');
        await check('route 43 loaded', 2, '43');
        await click('Toggle profile');
        await check('hidden', 2, '');
        await click('Read hidden profile');
        await logged('handler read 43');
        await check('getter in handler', 2, '');
        await click('Toggle profile');
        await check('reattached', 3, '43');
        await finish(3, 'Reject');
        await click('Retry');
        await logged('request 4 for 43');
        await finish(4);
        await wait('section h2', 'User 43 #4');
        await finish(1);
        await logged('released 1');
        await click('Render 100 times');
        await logged('profile 43 tick 100');
        await wait('section h2', 'User 43 #4');
        await check('late 42', 4, '43');
        const names = await page.evaluate(() => window.names);
        assert(names.length && names.every(name => name.startsWith('User 43 #')));
        evidence.at(-1).displayedNames = [...new Set(names)];

        await open();
        await click('Toggle mount');
        await check('pending disposal', 1, '');
        await logged('dispose 1');
        await finish(1);
        await logged('released 1');
        await click('Toggle branches');
        await check('locals', 3, '42,44');
        await finish(2);
        await finish(3);
        await wait('#branches p:first-of-type', 'User 42 #2');
        await click('Reverse');
        await wait('#branches p:first-of-type', 'User 44 #3');
        await check('reordered', 3, '42,44');
        await click('Hide 42');
        await check('one branch', 3, '44');
        await click('Hide 44');
        await check('no branches', 3, '');
        const before = (await text('#events')).split('ack 2 []').length;
        await click('Retry hidden result');
        await page.waitForFunction(count =>
            document.querySelector('#events').textContent.split('ack 2 []').length > count, before);
        await check('obsolete callback', 3, '');
        assert.doesNotMatch((await text('#events')).split('dispose 1')[1], /render 1 /);

        await exerciseLifecycle({ host, page, click, text, logged, wait, finish, check, open });

        await writeFile('artifacts/' + host + '.json', JSON.stringify(evidence, null, 2));
    } catch (error) {
        console.error((await text('body')).slice(-1400));
        throw error;
    } finally {
        await context.close();
    }
}
