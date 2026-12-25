// Part of the walk through MatBi (flow.js) and of together.js: another Mat app is connected with an approval, its tables, measures and dashboard are taken over.
'use strict';
const path = require('path');
const dashboards = require('./dashboards.js');
const matapp = require('./matapp.js');

/** Sources on this computer are off until an administrator allows them. */
async function allow(page, URL_, submit) {
  await page.goto(URL_ + '/admin/system');
  await page.locator('label', { has: page.locator('[name=AllowLocal]') }).first().click();
  await submit(page);
}

/** Connects the app at an address. approve gets the address of its page. */
async function connect({ URL_, SHOTS, open, page, submit, address, approve }) {
  await page.goto(`${URL_}${open}/sources/new`);
  await page.click(`main a[href="${open}/sources/app"]`);
  await page.fill('[name=Url]', address);
  await submit(page);
  const code = (await page.locator('#code').innerText()).trim();
  const link = await page.locator('main a[target=_blank]').getAttribute('href');
  if (SHOTS) {
    for (const [width, theme] of [[1440, 'light'], [390, 'dark']]) {
      await page.setViewportSize({ width, height: 844 });
      await page.emulateMedia({ colorScheme: theme });
      await page.screenshot({ path: path.join(SHOTS, `app-approve-de-${width}-${theme}.png`) });
    }
    await page.emulateMedia({ colorScheme: 'light' });
    await page.setViewportSize({ width: 1440, height: 900 });
  }
  const connected = page.waitForURL(/\/sources\/\d+\/app$/, { timeout: 60000 }); // by itself, once it is approved over there
  await approve(link, code);
  await connected;
  return { offer: new URL(page.url()).pathname, code, link };
}

/** Takes over everything it offers and gives the address of its dashboard. */
async function adopt({ page, shot }) {
  await shot?.('app-tables');
  await Promise.all([page.waitForNavigation(), page.click('#tables button[type=submit]')]);
  await page.locator('#parts').waitFor({ timeout: 60000 });
  await shot?.('app-parts');
  await Promise.all([page.waitForURL(/\/dashboards\/\d+$/), page.click('#parts button[type=submit]')]);
  await dashboards.idle(page);
  return new URL(page.url()).pathname;
}

module.exports = async function apps({ URL_, SHOTS, page, check, submit }) {
  const app = await matapp();
  await page.goto(URL_ + '/workspaces/new');
  await page.fill('[name=Name]', 'Kasse');
  await submit(page);
  await page.goto(URL_ + '/workspaces');
  const open = await page.locator('main a[href^="/w/"]', { hasText: 'Kasse' }).last().getAttribute('href');

  await page.goto(`${URL_}${open}/sources/app`);
  await page.fill('[name=Url]', app.address);
  await submit(page);
  check((await page.locator('main').innerText()).includes('nicht erlaubt'), 'an app on this computer needs an administrator');
  await allow(page, URL_, submit);
  const { offer, code } = await connect({ URL_, SHOTS, open, page, submit, address: app.address, approve: link => fetch(link) });
  check(code === app.code && app.said.client === 'matbi' && /#\d+ · Kasse$/.test(app.said.deviceName), 'the code is the one of the app, and the app knows who asks');
  check((await page.locator('main').innerText()).includes('Läden') && !(await page.content()).includes(app.token), 'an approval over there connects, and shows what the app offers');
  const shot = name => SHOTS && page.screenshot({ path: path.join(SHOTS, `${name}-de-1440-light.png`), fullPage: true });
  const board = await adopt({ page, shot });
  const first = await page.locator('.bi-number__value').first().innerText();
  check(/^[\d.]+,\d\d\s€$/.test(first), `the dashboard of the app is there with its numbers (${first})`);

  // one receipt more: only that one comes
  app.set(9999, 1, `${app.year}-01-01`, 1000, true);
  await page.goto(URL_ + offer);
  const run = await page.locator(`main a[href^="${open}/imports/"]`, { hasText: 'Bons' }).getAttribute('href');
  await page.goto(URL_ + run);
  await Promise.all([page.waitForNavigation(), page.click('button[formaction*="handler=Start"]')]);
  for (let i = 0; i < 30 && await page.locator('[data-refresh="3"]').count(); i++) await page.waitForTimeout(500);
  await page.goto(URL_ + board);
  await dashboards.idle(page);
  const number = text => Number(text.replace(/[^\d,]/g, '').replace(',', '.'));
  const second = await page.locator('.bi-number__value').first().innerText();
  check(Math.abs(number(second) - number(first) - 1000) < 0.001, `a new receipt is in the number after the next run (${second})`);

  return { open, offer, app, share: { kasse: { open, board } }, maker: [['app-connect', `${open}/sources/app`], ['app-offer', offer], ['app-board', board], ['app-sources', `${open}/sources`], ['app-import', run], ['app-import-edit', `${run}/edit`]],
    /** The approval is withdrawn over there. */
    withdraw: async () => {
      app.token = null;
      await page.goto(URL_ + offer);
      check((await page.locator('main').innerText()).includes('Mat-Kasse') && await page.locator('main a[href*="renew="]').count() === 1, 'a withdrawn approval is said, with the way to connect again');
      app.close();
    } };
};
Object.assign(module.exports, { allow, connect, adopt });
