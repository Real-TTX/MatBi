// The check with the real apps: "Umsatz je Kunde in diesem Jahr" is the same in MatBill, in MatBi and in the answer of MatAi's tool.
// All of them run on this computer with test data; nothing here may point at an app that people use.
//
//   MATBI_URL      MatBi with an EMPTY database (default http://localhost:2450)
//   MATBILL_URL    MatBill, set up with the test account and with its sample data (default http://localhost:2460)
//   MATDRIVE_URL   MatDrive, with an empty database or the test account (default: that part is left out)
//   MATAI_URL      MatAi in its development mode with an empty data folder, bound to MatBi through ai.tools, and MATAI_STUB, the stub provider of its tests (default: that part is left out)
//   PLAYWRIGHT_CORE, HEADLESS_SHELL, MATBI_SHOTS   as in flow.js
'use strict';
const fs = require('fs');
const path = require('path');
const { chromium } = require(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const apps = require('./apps.js');
const drive = require('./drive.js');
const matai = require('./matai.js');
const { idle } = require('./dashboards.js');

const URL_ = process.env.MATBI_URL || 'http://localhost:2450';
const BILL = process.env.MATBILL_URL || 'http://localhost:2460';
const SHOTS = process.env.MATBI_SHOTS;
const ACCOUNT = { name: 'Ada Admin', email: 'admin@example.com', password: 'Start12345' };
const DRIVE = process.env.MATDRIVE_URL, AI = process.env.MATAI_URL, STUB = process.env.MATAI_STUB || 'http://localhost:2481';
for (const url of [URL_, BILL, DRIVE, AI].filter(Boolean)) if (!/^(localhost|127\.0\.0\.1)$/.test(new URL(url).hostname)) throw new Error('only on this computer: ' + url);

let checks = 0, wrong = 0;
const check = (ok, text) => { checks++; if (!ok) wrong++; console.log((ok ? 'ok    ' : 'FAIL  ') + text); };
const submit = page => Promise.all([page.waitForNavigation(), page.click('main form.mat-form button[type=submit].mat-btn--primary, form.mat-form button[type=submit].mat-btn--primary')]);
const amount = text => /-?[\d.]+,\d\d/.exec(text)?.[0];

(async () => {
  if (SHOTS) fs.mkdirSync(SHOTS, { recursive: true });
  const browser = await chromium.launch(process.env.HEADLESS_SHELL ? { executablePath: process.env.HEADLESS_SHELL } : {});
  const options = { locale: 'de-DE', viewport: { width: 1440, height: 900 } };
  const page = await (await browser.newContext(options)).newPage();
  const bill = await (await browser.newContext(options)).newPage();
  const shot = async (on, name, widths = [[1440, 'light']]) => {
    for (const [width, theme] of SHOTS ? widths : []) {
      await on.setViewportSize({ width, height: 900 });
      await on.emulateMedia({ colorScheme: theme, reducedMotion: 'reduce' });
      await on.waitForTimeout(700);
      await on.screenshot({ path: path.join(SHOTS, `${name}-${width}-${theme}.png`), fullPage: true });
    }
    await on.setViewportSize({ width: 1440, height: 900 });
    await on.emulateMedia({ colorScheme: 'light' });
  };
  try {
    await bill.goto(BILL + '/Account/Login');
    await bill.fill('[name="Input.Email"]', ACCOUNT.email);
    await bill.fill('[name="Input.Password"]', ACCOUNT.password);
    await Promise.all([bill.waitForNavigation(), bill.click('button[type=submit]')]);
    await bill.goto(BILL + '/');
    const overview = (await bill.locator('main').innerText()).replace(/\s+/g, ' ');
    const year = new Date().getFullYear();
    const shown = { revenue: amount(overview.split(`Umsatz ${year}`)[1]), open: amount(overview.split('Offen')[1]), expenses: amount(overview.split('Ausgaben')[1]) };

    await page.goto(URL_ + '/register');
    await page.fill('[name=Name]', ACCOUNT.name);
    await page.fill('[name=Email]', ACCOUNT.email);
    await page.fill('input[type=password]', ACCOUNT.password);
    await submit(page);
    await page.goto(URL_ + '/workspaces/new');
    await page.fill('[name=Name]', 'Rechnungen');
    await submit(page);
    await page.goto(URL_ + '/workspaces');
    const open = await page.locator('main a[href^="/w/"]').first().getAttribute('href');
    await apps.allow(page, URL_, submit);

    // approved in MatBill by its administrator, who compares the code
    const { offer } = await apps.connect({ URL_, SHOTS, open, page, submit, address: BILL, approve: async (link, code) => {
      await bill.goto(link);
      const text = await bill.locator('main').innerText();
      check(text.includes(code) && text.includes('nichts ändern') && text.includes('Rechnungen'), 'MatBill asks with the same code and says what may be read');
      await shot(bill, 'matbill-approve', [[1440, 'light'], [390, 'dark']]);
      await Promise.all([bill.waitForNavigation(), bill.click('button[formaction*="Allow"]')]);
    } });
    check((await page.locator('main').innerText()).includes('Rechnungspositionen'), 'MatBi shows the tables of MatBill');
    const board = await apps.adopt({ page, shot: name => shot(page, name) });
    await page.goto(URL_ + offer);
    check(await page.locator('#parts').count() === 0 && await page.locator('main .mat-pill--ok').count() === 6, 'six tables are loaded and everything is taken over');
    await page.goto(URL_ + board);
    await idle(page);
    await shot(page, 'umsatz', [[1440, 'light'], [1440, 'dark'], [820, 'light'], [390, 'light']]);

    const tile = async title => (await page.locator('[data-tile]', { has: page.locator('h2', { hasText: title }) }).first().innerText()).replace(/\s+/g, ' ');
    const mine = { revenue: amount(await tile('Umsatz')), open: amount(await tile('Offene Posten')), expenses: amount(await tile('Kosten')) };
    for (const [key, name] of [['revenue', 'revenue this year, net'], ['open', 'open items, gross'], ['expenses', 'costs this year, net']]) check(shown[key] === mine[key], `${name}: MatBill ${shown[key]} €, MatBi ${mine[key]} €`);

    // each customer: MatBill shows the gross revenue of this year on the page of the customer
    const lines = page.locator('[data-tile]', { has: page.locator('h2', { hasText: 'Kunden im Vergleich' }) }).first().locator('tbody tr');
    const customers = {};
    for (const line of await lines.all()) {
      const cells = (await line.locator('th,td').allInnerTexts()).map(x => x.trim());
      customers[cells[0]] = cells.slice(1).map(amount);
    }
    await bill.goto(BILL + '/Customers');
    const pages = await bill.locator('main a[href^="/Customers/Edit?id="]:not(.mat-btn)').evaluateAll(all => [...new Map(all.map(a => [a.getAttribute('href'), a.innerText.trim().split('\n')[0]]))]);
    const table = [];
    for (const [href, name] of pages.filter(x => x[1])) {
      await bill.goto(BILL + href);
      const there = amount((await bill.locator('main').innerText()).replace(/\s+/g, ' ').split(`Umsatz ${year}`)[1] || '');
      if (!there || there === '0,00') continue;
      const here = customers[name] || [];
      table.push({ name, matbill: there, net: here[0], gross: here.find(x => x === there) });
      check(here.includes(there), `${name}: MatBill ${there} € gross, MatBi ${here.join(' | ')}`);
    }
    check(table.length > 4, `${table.length} customers compared`);

    // the same question in the chat of MatAi: "Umsatz je Kunde in diesem Jahr"
    if (AI) {
      const ai = await (await browser.newContext(options)).newPage();
      try {
        const said = await matai({ AI, STUB, URL_, open, page, ai, submit, check, shot, account: ACCOUNT });
        for (const line of table) {
          const [net, gross] = (said.of(line.name) || []).map(amount);
          Object.assign(line, { chatNet: net, chatGross: gross });
          check(net === line.net && gross === line.matbill, `${line.name}: MatAi ${net} € net and ${gross} € gross, MatBi ${line.net} €, MatBill ${line.matbill} €`);
        }
        check(amount(said.total[0]) === shown.revenue, `${said.calculated}: MatBill ${shown.revenue} €, MatBi ${mine.revenue} €, MatAi ${amount(said.total[0])} €`);
      } catch (e) {
        if (SHOTS) await ai.screenshot({ path: path.join(SHOTS, 'stopped-ai.png') }).catch(() => {});
        throw e;
      }

      await ai.close();
    }

    // the dashboard as Excel file into the real MatDrive, and from there back into a table
    if (DRIVE) {
      const cloud = await (await browser.newContext(options)).newPage();
      await cloud.goto(DRIVE + '/Account/Register');
      if (cloud.url().includes('Register')) await cloud.fill('[name=DisplayName]', ACCOUNT.name);
      await cloud.fill('[name=Email]', ACCOUNT.email);
      await cloud.fill('[name=Password]', ACCOUNT.password);
      await Promise.all([cloud.waitForNavigation(), cloud.click('form.mat-form button[type=submit]')]);
      await drive.connect({ URL_, SHOTS, page, submit, address: DRIVE, from: `${board}/drive`, approve: async (link, code) => {
        await cloud.goto(link);
        check((await cloud.locator('main').innerText()).includes(code), 'MatDrive asks with the same code');
        await shot(cloud, 'matdrive-approve');
        await cloud.click('button[formaction*="Allow"]');
      } });
      await page.locator('label', { hasText: 'Excel' }).first().click();
      await submit(page);
      await cloud.goto(DRIVE + '/');
      const name = /Umsatz - [\d-]+\.xlsx/.exec(await cloud.locator('main').innerText())?.[0];
      check(!!name, `MatDrive has the dashboard: ${name}`);
      await page.goto(`${URL_}${open}/sources/drive`);
      await shot(page, 'matdrive-choose');
      await Promise.all([page.waitForURL(/from=\d+/), page.locator('.bi-drive button', { hasText: name }).click()]);
      await submit(page);
      check((await drive.done(page)).includes('Fertig'), 'and MatBi loads it from there');
      await cloud.close();
    }
    fs.writeFileSync(path.join(SHOTS || '.', 'together.json'), JSON.stringify({ open, board, offer, year, shown, table }, null, 1));
  } catch (e) {
    wrong++;
    console.log('stopped: ' + e.stack);
    if (SHOTS) for (const [i, one] of [page, bill].entries()) await one.screenshot({ path: path.join(SHOTS, `stopped-${i}.png`) }).catch(() => {});
  } finally {
    await browser.close();
  }
  console.log(`\n${checks} checks, ${wrong} problems`);
  process.exit(wrong ? 1 : 0);
})();
