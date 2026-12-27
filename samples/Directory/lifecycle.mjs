import assert from 'node:assert/strict';

export async function exerciseLifecycle({ host, page, click, text, logged, wait, finish, check, open }) {
    const events = () => text('#events');
    const twice = line => page.waitForFunction(value =>
        document.querySelector('#events')?.textContent.split(value).length >= 3, line);

    async function start() {
        await page.goto('/lifecycle');
        await twice('ack 1 [42]');
        await wait('#displayed', 'Panel 42');
    }

    async function complete(id, number) {
        await finish(number);
        await wait('section h2', 'User ' + id + ' #' + number);
    }

    async function verifyReplacement(action, id, label) {
        await logged('dispose 1');
        assert.match(await text('#request-1'), /canceled/);
        assert.doesNotMatch(await events(), /ack 1 \[4[34]\]/);
        await check(label, 1, '');
        await click(action);
        await logged('attach 2 ' + id);
        await complete(id, 2);
        await finish(1);
        await logged('released 1');
        await wait('section h2', 'User ' + id + ' #2');
        await check(label + ' recovered', 2, String(id));
        assert.doesNotMatch((await events()).split('dispose 1')[1], /(?:render|attach|ack) 1 /);
    }

    await start();
    await click('Toggle rendering');
    await logged('skipped 42');
    await click('Select 43');
    await logged('skipped 43');
    await wait('#parent', 'Parent 43');
    await finish(1);
    await twice('skipped 43');
    await wait('#displayed', 'Panel 42');
    await wait('section h2', 'Loading');
    assert.doesNotMatch(await events(), /render 1 \[43\]/);
    await check('suppressed render', 1, '42');
    await click('Toggle rendering');
    await wait('#displayed', 'Panel 43');
    await complete(43, 2);
    await check('rendering resumed', 2, '43');

    await start();
    await click('Fail during render');
    await wait('[role=alert]', 'Failed after reading 43');
    await verifyReplacement('Recover', 44, 'error boundary');

    await start();
    await click('Fail on second render');
    await wait('[role=alert]', 'Failed after reading 44');
    await logged('Failed after reading 44');
    assert.match(await events(), /render 1 \[43\] pending 1.*Failed after reading 44/s);
    await verifyReplacement('Recover', 44, 'error in second render');

    await start();
    await click('Render twice');
    await logged('ack 1 [44]');
    assert.match(await events(), /render 1 \[43\] pending 1.*render 1 \[44\] pending 2.*ack 1 \[43\].*ack 1 \[44\]/s);
    assert.doesNotMatch(await events(), /attach 1 43/);
    await complete(44, 2);
    await finish(1);
    await logged('released 1');
    await check('two renders in one batch', 2, '44');
    await click('Select 45');
    await complete(45, 3);
    await check('next render after double render', 3, '45');

    await start();
    await click('Render twice and remove');
    await logged('render 1 [44] pending 2');
    await logged('parent acknowledged removal');
    await verifyReplacement('Remount', 45, 'disposed in same batch');

    if (host !== 'Server') {
        await start();
        await page.context().setOffline(true);
        try {
            await page.waitForFunction(() => !navigator.onLine);
            await complete(42, 1);
            await check('offline local completion', 1, '42');
        } finally {
            await page.context().setOffline(false);
        }
        await page.waitForFunction(() => navigator.onLine);
        await click('Select 45');
        await complete(45, 2);
        await check('online again', 2, '45');
        return;
    }

    let connection;
    let armed = false;
    let hold = false;
    const held = [];
    await page.routeWebSocket(/\/_blazor\?/, socket => {
        const upstream = socket.connectToServer();
        connection = { socket, upstream };
        socket.onMessage(message => {
            if (hold) held.push(() => upstream.send(message));
            else upstream.send(message);
        });
        upstream.onMessage(message => {
            if (armed) hold = true;
            socket.send(message);
        });
    });

    async function reconnect() {
        const previous = connection;
        armed = hold = false;
        held.length = 0;
        await Promise.all([previous.socket.close({ code: 1000 }), previous.upstream.close({ code: 1000 })]);
        await twice('connection up');
        assert.notEqual(connection, previous);
        assert.match(await events(), /connection up.*connection down.*connection up/s);
    }

    function release() {
        armed = hold = false;
        assert(held.length > 0);
        for (const send of held.splice(0)) send();
    }

    await start();
    await click('Release on disconnect');
    await page.getByRole('button', { name: 'Armed' }).waitFor();
    await reconnect();
    await wait('section h2', 'User 42 #1');
    assert.match(await events(), /connection down.*released 1.*connection up/s);
    assert.equal((await events()).match(/^attach /gm)?.length, 1);
    await check('completed during disconnect', 1, '42');
    await click('Select 45');
    await complete(45, 2);
    await check('interactive after reconnect', 2, '45');

    await start();
    armed = true;
    await click('Remove after two updates');
    await logged('dispose 1');
    assert.match(await events(), /render 1 \[44\] pending 2/);
    assert.doesNotMatch(await events(), /parent acknowledged removal/);
    await check('disposed before acknowledgements', 1, '');
    release();
    await logged('parent acknowledged removal');
    await verifyReplacement('Remount', 45, 'disposed across batches');

    for (const disconnect of [false, true]) {
        await open();
        await twice('ack 1 [42]');
        armed = true;
        await click('Select 43 then 44');
        await wait('#selection', 'Selected 44');
        await logged('render 1 [44] pending 2');
        assert.doesNotMatch(await events(), /ack 1 \[4[34]\]/);
        assert(held.length > 0);
        await check('acknowledgements held', 1, '42');
        if (disconnect) await reconnect();
        else release();
        await check(disconnect ? 'replayed on reconnect' : 'released acknowledgements', 2, '44');
        assert.equal((await events()).match(/ack 1 \[43\]/g)?.length, 1);
        await complete(44, 2);
        await finish(1);
        await logged('released 1');
        await wait('section h2', 'User 44 #2');
        await check('final selection', 2, '44');
    }
}
