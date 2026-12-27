import assert from 'node:assert/strict';

export async function exerciseDirectory({ host, page, click, wait, text, evidence }) {
    const rows = () => page.locator('#matches a').allTextContents();
    const next = page.getByRole('button', { name: 'Next', exact: true });
    async function capture(label) {
        evidence.push({ label, ui: await page.locator('main').innerText() });
        await page.screenshot({ path: 'artifacts/' + host + '-' + label + '.png', fullPage: true });
    }
    async function observed(names) {
        await wait('#observed', names);
        evidence.push({ label: page.url(), observers: names, ui: await page.locator('body').innerText() });
        console.log(host, page.url(), 'observers', await text('#observed'));
    }
    async function profile(requests, action) {
        await wait('#profile-calls', requests);
        await page.getByRole('button', { name: action, exact: true, disabled: false }).waitFor();
        await wait('h1', 'Ada Lovelace');
        await wait('#team', 'Mathematics');
        assert.equal(await text('#profile-calls'), String(requests));
        await observed('teams.by-id,users.by-id');
        console.log(host, 'profile requests', requests, action);
    }

    await page.mouse.move(0, 0);
    const response = await page.goto('/');
    if (host === 'Server') assert.match(await response.text(), /Loading directory/);
    const start = await page.evaluate(() => performance.timeOrigin);
    const ada = page.getByRole('link', { name: 'Ada Lovelace' });
    await ada.waitFor();
    await observed('users.all');
    assert.equal(await text('#profile-calls'), '0');
    await ada.focus();
    await wait('li small', 'Cached');
    await capture('prefetch');
    assert.equal(await text('#profile-calls'), '1');
    await observed('users.all');
    await ada.press('Enter');
    await profile(1, 'Refresh');
    assert.equal(await page.evaluate(() => performance.timeOrigin), start);

    const failures = page.getByLabel('Simulate profile failures');
    await failures.check();
    for (const n of [2, 3]) {
        await click(n === 2 ? 'Refresh' : 'Retry');
        await profile(n, 'Retry');
        await wait('[role=alert]', 'Refresh failed. Showing the last saved profile.');
    }
    await failures.uncheck();
    await capture('failed-refresh');
    await click('Retry');
    await profile(4, 'Refresh');
    assert.equal(await page.getByRole('alert').count(), 0);

    await page.getByRole('link', { name: 'Search directory' }).click();
    await wait('#page-number', 'Page 1');
    await observed('users.search');
    const first = ['Ada Lovelace', 'Alan Turing'];
    assert.deepEqual(await rows(), first);
    await click('Pause searches');
    await click('Next');
    await page.getByText('Showing previous results while page 2 loads…').waitFor();
    assert.deepEqual(await rows(), first);
    assert(await next.isDisabled());
    await capture('placeholder');
    await click('Resume searches');
    await wait('#page-number', 'Page 2');
    assert.deepEqual(await rows(), ['Grace Hopper', 'Katherine Johnson']);
    assert(await next.isDisabled());

    await click('Pause searches');
    await page.getByLabel('Find people').fill('Turing');
    await click('Search');
    await page.getByText('Loading page 1…').waitFor();
    await capture('changed-search');
    assert.deepEqual(await rows(), []);
    await click('Resume searches');
    await wait('#page-number', 'Page 1');
    assert.deepEqual(await rows(), ['Alan Turing']);
    await page.getByLabel('Find people').fill('Nobody');
    await click('Search');
    await page.getByText('No matches.').waitFor();
    await capture('empty');
    assert.deepEqual(await rows(), []);
    await observed('users.search');
}
