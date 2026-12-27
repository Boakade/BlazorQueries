import assert from 'node:assert/strict';

export async function exerciseMutations({ host, page, click, wait, evidence }) {
    const link = name => page.getByRole('link', { name, exact: true });
    const button = (name, disabled = false) => page.getByRole('button', { name, exact: true, disabled });
    const name = page.getByLabel('Name', { exact: true });
    await page.goto('/directory/42');
    await wait('h1', 'Ada Lovelace');
    await wait('#team', 'Mathematics');
    const demo = await page.locator('aside').getAttribute('data-demo');
    let previous = {};
    async function check(label, expected) {
        const response = await page.request.get('http://127.0.0.1:5218/api/calls', {
            headers: { 'X-Directory': demo }
        });
        assert.equal(response.status(), 200);
        const calls = await response.json();
        const delta = {};
        for (const [key, total] of Object.entries(calls)) {
            if (total !== previous[key]) delta[key] = total - (previous[key] ?? 0);
        }
        console.log(host, label, delta);
        assert.deepEqual(delta, expected);
        previous = calls;
        evidence.push({ label, calls, delta, ui: await page.locator('main').innerText() });
        await page.screenshot({ path: 'artifacts/' + host + '-' + label + '.png', fullPage: true });
    }

    await click('Pause writes');
    await button('Resume writes').waitFor();
    await name.fill('Ada Byron');
    await page.locator('form').evaluate(form => {
        form.requestSubmit();
        form.requestSubmit();
    });
    await button('Saving…', true).waitFor();
    assert(await name.isDisabled());
    await check('rename-pending', { profile: 1, team: 1 });

    await link('Search directory').click();
    await wait('#observed', 'users.search');
    await wait('#matches a', 'Ada Lovelace');
    await check('rename-away', { search: 1 });
    await click('Resume writes');
    await wait('#matches a', 'Ada Byron');
    await check('rename-overlap', { rename: 1, search: 1 });

    await click('Pause searches');
    await button('Resume searches').waitFor();
    await click('Refresh search results');
    await button('Refresh search results', true).waitFor();
    await click('Resume searches');
    await button('Refresh search results').waitFor();
    await check('toolbar-refresh', { search: 1 });

    await link('Ada Byron').click();
    await wait('h1', 'Ada Byron');
    await button('Refresh').waitFor();
    assert.equal(await name.inputValue(), 'Ada Byron');
    await check('rename-reopened', {});

    await click('Pause writes');
    await button('Resume writes').waitFor();
    await name.fill('Temporary draft');
    await click('Save');
    await click('Cancel wait');
    await page.getByText('Stopped waiting.', { exact: false }).waitFor();
    await wait('#profile-calls', 2);
    await button('Refresh').waitFor();
    assert(await name.isEnabled());
    assert.equal(await name.inputValue(), 'Temporary draft');
    await click('Resume writes');
    await button('Pause writes').waitFor();
    await check('rename-canceled', { profile: 1 });

    await name.fill('A');
    await click('Save');
    await page.getByText('Save failed.', { exact: false }).waitFor();
    await button('Save').waitFor();
    assert.equal(await name.inputValue(), 'A');
    assert(await name.isEnabled());
    await wait('h1', 'Ada Byron');
    await check('rename-rejected', { rename: 1 });

    const failures = page.getByLabel('Simulate profile failures');
    await failures.check();
    await name.fill('Ada King');
    await click('Save');
    await page.getByText('Saved as Ada King.').waitFor();
    await wait('h1', 'Ada King');
    await check('rename-from-response', { rename: 1 });
    await click('Refresh');
    await wait('[role=alert]', 'Refresh failed. Showing the last saved profile.');
    await wait('h1', 'Ada King');
    assert.equal(await name.inputValue(), 'Ada King');
    await button('Save', true).waitFor();
    await check('rename-refresh-failed', { profile: 1 });
    await page.locator('form').evaluate(form => form.requestSubmit());

    await click('Pause writes');
    await button('Resume writes').waitFor();
    await name.fill('Ada Augusta');
    await click('Save');
    await button('Saving…', true).waitFor();
    await failures.uncheck();
    await click('Retry');
    await button('Refresh').waitFor();
    await wait('h1', 'Ada King');
    assert.equal(await name.inputValue(), 'Ada Augusta');
    assert.equal(await page.getByRole('alert').count(), 0);
    await check('rename-retried-read', { profile: 1 });

    await failures.check();
    await click('Resume writes');
    await page.getByText('Saved as Ada Augusta.').waitFor();
    await wait('h1', 'Ada Augusta');
    assert.equal(await name.inputValue(), 'Ada Augusta');
    await button('Save', true).waitFor();
    await check('rename-after-intervening-refresh', { rename: 1 });
    await click('Refresh');
    await wait('[role=alert]', 'Refresh failed. Showing the last saved profile.');
    await check('rename-manual-refresh-failed', { profile: 1 });

    await name.fill('Newer draft');
    await failures.uncheck();
    await click('Retry');
    await button('Refresh').waitFor();
    await wait('h1', 'Ada Augusta');
    assert.equal(await name.inputValue(), 'Newer draft');
    await button('Save').waitFor();
    await check('rename-draft-preserved', { profile: 1 });

    await link('Favorites').click();
    await link('Ada Augusta').waitFor();
    await click('Pause writes');
    await button('Resume writes').waitFor();
    await click('Remove');
    await button('Remove', true).waitFor();
    assert(await link('Ada Augusta').isVisible());
    await check('remove-pending', { favorites: 1 });
    await click('Resume writes');
    await page.getByText('No favorites.').waitFor();
    assert.equal(await link('Ada Augusta').count(), 0);
    await check('remove-favorite', { remove: 1, favorites: 1 });

    await page.reload();
    await link('Ada Lovelace').waitFor();
    assert.notEqual(await page.locator('aside').getAttribute('data-demo'), demo);
}
