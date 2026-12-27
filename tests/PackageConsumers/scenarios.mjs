import assert from 'node:assert/strict';

export async function exercise(open) {
    const page = await open();
    const click = name => page.getByRole('button', { name, exact: true }).first().click();
    const wait = (selector, text) => page.waitForFunction(([s, value]) =>
        document.querySelector(s)?.textContent.trim() === value, [selector, text]);
    let checks = 0;
    const check = async value => {
        await click('Look up');
        await wait('#cache', ++checks + ' ' + value);
    };
    async function load() {
        checks = 0;
        await page.goto('/exercise/42');
        await wait('#calls', '42');
        assert.deepEqual(await page.locator('article span').allTextContents(), ['loading', 'loading']);
    }

    await load();
    await check('miss');
    await check('miss');
    await click('Detach');
    await click('Render');
    await wait('#tick', '1');
    await click('Finish 42');
    await wait('article span', 'User 42');
    assert.equal(await page.locator('article').count(), 1);
    await check('User 42');
    const other = await open();
    await other.goto('/exercise/42');
    await other.waitForFunction(() => document.querySelector('#calls')?.textContent === '42');
    await other.getByText('Look up').click();
    await other.locator('#cache').filter({ hasText: 'miss' }).waitFor();
    await other.close();
    await check('User 42');
    for (let i = 1; i <= 2; i++) {
        await click('Retry');
        await wait('#calls', Array(i + 1).fill(42).join(','));
        await check('User 42');
        await click('Fail 42');
        await wait('article strong', 'failed');
        await click('Render');
        await wait('#tick', String(i + 1));
        await check('User 42');
        assert.equal(await page.locator('article span').textContent(), 'User 42');
    }
    assert.equal(await page.locator('#calls').textContent(), '42,42,42');

    await load();
    await page.getByRole('link', { name: 'Next' }).click();
    await wait('#calls', '42,43');
    await click('Finish 43');
    await wait('article span', 'User 43');
    await click('Finish 42');
    await click('Render');
    await wait('#tick', '1');
    assert.deepEqual(await page.locator('article span').allTextContents(), ['User 43', 'User 43']);

    await load();
    await click('Invalidate');
    await click('Finish 42');
    await wait('#calls', '42,42');
    await click('Finish 42');
    await wait('article span', 'User 42');
    await click('Save');
    await wait('#writes', '1');
    await click('Save');
    await wait('#duplicate', 'blocked');
    await click('Commit');
    await wait('#calls', '42,42,42');
    await click('Fail 42');
    await wait('#result', 'saved');
    await wait('article strong', 'failed');
    assert.equal(await page.locator('#writes').textContent(), '1');
    assert.equal(await page.locator('#calls').textContent(), '42,42,42');
    await click('Retry');
    await wait('#calls', '42,42,42,42');
    await click('Finish 42');
    await page.locator('article strong').first().waitFor({ state: 'detached' });
    await check('User 42');

    await load();
    await click('Switch');
    await click('Finish 42');
    await check('new account');
    assert.equal(await page.locator('article').count(), 0);

    await page.goto('/profiles');
    const profile = page.getByRole('link', { name: 'User 42' });
    await profile.hover();
    await wait('#warm', '1');
    await profile.focus();
    await wait('#warm', '2');
    await profile.press('Enter');
    await wait('#profile', 'User 42');
    await click('Read once');
    await wait('#once', 'User 42');
    await wait('#reads', '42');
    await click('Read now');
    await wait('#reads', '42,42');
    await click('Rename');
    await wait('#saving', 'pending');
    await page.getByRole('link', { name: 'User 43' }).click();
    await wait('#profile', 'User 43');
    await click('Complete rename');
    await wait('#saving', 'saved');
    await wait('#list', 'refresh failed');
    await wait('#list-reads', '2');
    await wait('#profile', 'User 43');
    await page.getByRole('link', { name: 'User 42' }).click();
    await wait('#profile', 'Renamed 42');
    await wait('#reads', '42,42,43');

    await page.goto('/selection');
    await wait('#team', 'id-1');
    await wait('#rows', 'current one');
    await click('Page');
    await wait('#rows', 'previous one');
    await wait('#cache', 'miss');
    await click('Resolve');
    await wait('#rows', 'current two');
    await click('Change');
    await wait('#team', 'id-2');
    await click('Reverse');
    await wait('.item', 'id-4');
    assert.deepEqual(await page.locator('.item').allTextContents(), ['id-4', 'id-3']);
    await click('Hide');
    await wait('.item', 'id-3');
    await click('Refresh');
    await wait('#completed', '1');
    await wait('#labels', '5');
    await click('Hide');
    await page.locator('.item').first().waitFor({ state: 'detached' });
    await click('Refresh');
    await wait('#completed', '2');
    assert.equal(await page.locator('#labels').textContent(), '5');
    await page.goto('/cache');
    await click('Check');
    await wait('#checks', 'passed');
    await page.close();
}
