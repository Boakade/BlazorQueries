import assert from 'node:assert/strict';

const scenarios = [
    { useDefaultFreshness: true, profile: 'inherited', afterFocus: 2, afterNavigation: 3 },
    { useDefaultFreshness: true, profile: 'minute', afterFocus: 2, afterNavigation: 2 },
    { useDefaultFreshness: false, profile: 'inherited', afterFocus: 1, afterNavigation: 1 },
    { useDefaultFreshness: false, profile: 'zero', afterFocus: 1, afterNavigation: 2 }
];

export async function exercisePrefetch({ page, wait, text, logged, host, evidence, useDefaultFreshness }) {
    const link = page.getByRole('link', { name: 'User 42', exact: true });
    const release = number => page.locator('#request-' + number)
        .getByRole('button', { name: 'Release', exact: true }).evaluate(button => button.click());
    for (const scenario of scenarios.filter(row => row.useDefaultFreshness === useDefaultFreshness)) {
        for (const overlap of [false, true]) {
            await page.mouse.move(0, 0);
            await page.goto('/prefetch/' + scenario.profile);
            await link.waitFor();
            assert.equal(await text('#requests'), '0');
            const start = await page.evaluate(() => performance.timeOrigin);
            const interactionStart = performance.now();

            await link.hover();
            await logged('request 1 for 42');
            if (!overlap) {
                await release(1);
                await logged('hover completed');
            }

            await link.focus();
            await logged('focus started');
            const afterFocus = overlap ? 1 : scenario.afterFocus;
            if (!overlap) {
                if (afterFocus === 2) await release(2);
                await logged('focus completed');
            }
            assert.equal(await text('#requests'), String(afterFocus));

            assert(await link.evaluate(element => element === document.activeElement));
            await page.keyboard.press('Enter');
            await wait('#keys', '42');
            const expected = overlap ? 1 : scenario.afterNavigation;
            if (overlap) {
                await wait('#prefetch-profile', 'Loading profile…');
                await wait('#prefetch-status', 'Fetching');
                assert.doesNotMatch(await text('#events'), /completed|released/);
                assert.equal(await text('#requests'), '1');
                await release(1);
                await logged('hover completed');
                await logged('focus completed');
            } else if (expected > afterFocus) {
                await release(expected);
            }
            await wait('#prefetch-profile', 'User 42 #' + expected);
            await wait('#prefetch-status', 'Idle');
            assert.equal(await text('#requests'), String(expected));
            assert.equal(await text('#observers'), '1');
            assert.equal(await page.evaluate(() => performance.timeOrigin), start);
            const elapsedMs = Math.round(performance.now() - interactionStart);
            assert(elapsedMs < 60_000);
            const events = (await text('#events')).split('\n');
            assert.deepEqual(events.filter(line => /^(hover|focus) started$/.test(line)),
                ['hover started', 'focus started']);
            assert.deepEqual(events.filter(line => /^(hover|focus) completed$/.test(line)).sort(),
                ['focus completed', 'hover completed']);
            assert.deepEqual(events.filter(line => /^request /.test(line)),
                Array.from({ length: expected }, (_, index) => 'request ' + (index + 1) + ' for 42'));
            const label = 'prefetch ' + (useDefaultFreshness ? 'zero' : 'minute') + '/' + scenario.profile
                + ' ' + (overlap ? 'overlap' : 'sequential');
            console.log(host, label, { requests: expected, elapsedMs });
            evidence.push({ label, requests: expected, elapsedMs, profile: await text('#prefetch-profile'), events });
        }
    }
}
