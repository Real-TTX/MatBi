// Fills an EMPTY MatBi with an invented coffee roastery and takes the pictures for docs/images and the store. Nothing in it is real.
//
//   MATBI_URL         the running app, with an EMPTY database (default http://localhost:2450)
//   PLAYWRIGHT_CORE   folder of the playwright-core package (default: the one node finds)
//   HEADLESS_SHELL    path of Playwright's own headless shell. Never point it at an installed Edge or Chrome.
//   MATBI_SHOTS       folder for the pictures (default: docs/images)
'use strict';
const path = require('path');
const { chromium } = require(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const { idle } = require('./dashboards.js');

const URL_ = (process.env.MATBI_URL || 'http://localhost:2450').replace(/\/$/, '');
const SHOTS = process.env.MATBI_SHOTS || path.join(__dirname, '..', '..', 'docs', 'images');
const DESKTOP = { width: 1440, height: 900 }, PHONE = { width: 390, height: 844 };

// name, region, area, size, share of the usual cost
const BRANCHES = [['Berlin', 'East', 210, 1.36, 0.94], ['Hamburg', 'North', 185, 1.12, 1.02], ['Munich', 'South', 160, 1.14, 1.09], ['Cologne', 'West', 140, 0.95, 1.12], ['Leipzig', 'East', 120, 0.78, 0.9], ['Bremen', 'North', 95, 0.62, 1.05]];
const GOODS = [['Coffee beans', 410, 0.52, 14.5], ['Drinks', 520, 0.24, 4.6], ['Bakery', 260, 0.41, 5.1], ['Accessories', 130, 0.6, 27]];

/** Two years up to today, the same numbers at every run. */
function sales() {
  let seed = 7;
  const chance = () => { seed = (seed * 48271) % 2147483647; return seed / 2147483647; };
  const lines = ['Date,Branch,Product group,Revenue,Cost,Receipts'], today = new Date();
  for (let day = new Date(Date.UTC(today.getFullYear() - 1, 0, 1)); day <= today; day = new Date(day.getTime() + 864e5)) {
    const month = day.getUTCMonth(), week = day.getUTCDay(), later = day.getUTCFullYear() === today.getFullYear();
    const season = 1 + 0.16 * Math.cos((month - 11.4) / 12 * 2 * Math.PI) + (month === 11 ? 0.14 : 0), weekday = [0.55, 0.86, 0.9, 0.97, 1.05, 1.25, 1.42][week];
    for (const [branch, , , size, dear] of BRANCHES) {
      const growth = later ? { Berlin: 1.14, Hamburg: 1.06, Munich: 1.19, Cologne: 0.94, Leipzig: 1.1, Bremen: 1.02 }[branch] : 1;
      for (const [group, base, cost, price] of GOODS) {
        const revenue = base * size * growth * season * weekday * (0.86 + chance() * 0.28) * (group === 'Accessories' && month > 9 ? 1.5 : 1);
        lines.push([day.toISOString().slice(0, 10), branch, group, revenue.toFixed(2), (revenue * cost * dear * (later ? 0.96 : 1) * (0.96 + chance() * 0.08)).toFixed(2), Math.max(1, Math.round(revenue / price / (later ? 1.04 : 1)))].join(','));
      }
    }
  }
  return lines.join('\n');
}

(async () => {
  const browser = await chromium.launch({ executablePath: process.env.HEADLESS_SHELL });
  const context = await browser.newContext({ locale: 'en-GB', timezoneId: 'Europe/Berlin', viewport: DESKTOP, deviceScaleFactor: 2 });
  const page = await context.newPage();
  page.setDefaultTimeout(20000);
  page.on('pageerror', e => { process.exitCode = 1; console.log('script error', e.message); });
  const submit = () => Promise.all([page.waitForNavigation(), page.click('main form.mat-form button[type=submit].mat-btn--primary, form.mat-form button[type=submit].mat-btn--primary')]);
  const pick = async (name, text) => {
    await page.locator('.mat-field', { has: page.locator(`[name="${name}"]`) }).last().locator('.mat-picker__trigger').click();
    await page.locator('[role=option]:visible', { hasText: text }).first().click();
    await page.keyboard.press('Escape');
  };
  const shot = async (name, who = page) => { await who.mouse.move(0, 0); await who.screenshot({ path: path.join(SHOTS, `${name}.png`) }); console.log('picture', name); };

  await page.goto(URL_ + '/register');
  await page.fill('[name=Name]', 'Ada Admin');
  await page.fill('[name=Email]', 'admin@example.com');
  await page.fill('input[type=password]', 'Start12345');
  await submit();
  for (const [name, text] of [['Finance', 'Invoices, open items and expenses'], ['Roastery', 'Sales of the six branches']]) {
    await page.goto(URL_ + '/workspaces/new');
    await page.fill('[name=Name]', name);
    await page.fill('[name=Description]', text);
    await submit();
  }
  await page.goto(URL_ + '/workspaces');
  const open = URL_ + await page.locator('main a[href^="/w/"]', { hasText: 'Roastery' }).first().getAttribute('href');

  // Two files, a calendar, targets typed by hand, and how they belong together.
  const branches = 'Branch,Region,Area\n' + BRANCHES.map(x => x.slice(0, 3).join(',')).join('\n');
  for (const [name, text] of [['Sales.csv', sales()], ['Branches.csv', branches]]) {
    await page.goto(open + '/tables/file');
    await page.setInputFiles('input[type=file]', { name, mimeType: 'text/csv', buffer: Buffer.from(text) });
    await submit();
    await page.locator('.bi-data tbody tr').first().waitFor({ timeout: 60000 });
  }
  const year = new Date().getFullYear();
  await page.goto(open + '/tables/calendar');
  await page.fill('[name=FromYear]', String(year - 1));
  await page.fill('[name=ToYear]', String(year));
  await submit();
  for (const [from, to] of [['Sales › Branch', 'Branches › Branch'], ['Sales › Date', /Calendar › Date/]]) {
    await page.goto(open + '/model/new');
    await pick('FromColumnId', from);
    await pick('ToColumnId', to);
    await submit();
  }
  for (const [name, kind, column, format] of [['Revenue', /^Sum/, 'Sales › Revenue', /^Currency/], ['Cost', /^Sum/, 'Sales › Cost', /^Currency/], ['Receipts', /^Sum/, 'Sales › Receipts', null],
    ['Gross profit', /^Formula/, '[Revenue] - [Cost]', /^Currency/], ['Margin', /^Formula/, '([Revenue] - [Cost]) / [Revenue]', /^Percent/], ['Average receipt', /^Formula/, '[Revenue] / [Receipts]', /^Currency/]]) {
    await page.goto(open + '/measures/new');
    await page.fill('[name=Name]', name);
    await pick('Kind', kind);
    if (column.startsWith('Sales')) await pick('ColumnId', column); else await page.fill('[name=Formula]', column);
    if (format) await pick('Format', format);
    await submit();
  }

  // The dashboard, stored the way the editor stores it.
  await page.goto(open + '/dashboards/new');
  await page.fill('[name=Name]', 'Sales');
  await submit();
  await page.locator('[data-ready]').waitFor();
  const edit = page.url().split('?')[0], board = edit.replace('/edit', '');
  const data = await page.evaluate(() => JSON.parse(document.querySelector('[data-editor]').dataset.start));
  const m = name => Number(Object.keys(data.measures).find(id => data.measures[id].name === name));
  const c = (name, calendar = false) => Number(Object.keys(data.columns).find(id => data.columns[id].name === name && data.columns[id].calendar === calendar));
  const date = c('Date', true), month = [{ column: date, grain: 'Month' }], by = name => [{ column: c(name), grain: 'None' }];
  const number = (id, name, x) => ({ id, kind: 'Number', title: name, x, y: 0, w: 3, h: 3, measures: [m(name)], compare: 'PreviousYear', trend: month[0], wanted: 'More' });
  const content = {
    filters: [{ id: 'f1', kind: 'Period', column: date, start: ['ThisYear'] }, { id: 'f2', kind: 'List', column: c('Region'), start: [] }, { id: 'f3', kind: 'List', column: c('Product group'), start: [] }],
    pages: [{ id: 'p1', name: 'Overview', phone: [], tiles: [
      number('t1', 'Revenue', 0), number('t2', 'Gross profit', 3), number('t3', 'Margin', 6), number('t4', 'Average receipt', 9),
      { id: 't5', kind: 'Line', title: 'Revenue by month', x: 0, y: 3, w: 8, h: 7, measures: [m('Revenue')], rows: month, compare: 'PreviousYear', area: true },
      { id: 't6', kind: 'Ring', title: 'Product groups', x: 8, y: 3, w: 4, h: 7, measures: [m('Revenue')], rows: by('Product group'), labels: true },
      { id: 't7', kind: 'Bar', title: 'Branches', x: 0, y: 10, w: 5, h: 7, measures: [m('Revenue')], rows: by('Branch'), lying: true, labels: true, sort: { by: `m${m('Revenue')}`, descending: true } },
      { id: 't8', kind: 'Table', title: 'Branches compared', x: 5, y: 10, w: 7, h: 7, measures: [m('Revenue'), m('Gross profit'), m('Margin'), m('Average receipt')], rows: by('Branch'), sort: { by: `m${m('Revenue')}`, descending: true } },
    ] }, { id: 'p2', name: 'Details', phone: [], tiles: [
      { id: 'u1', kind: 'Heat', title: 'Revenue by branch and month', x: 0, y: 0, w: 12, h: 7, measures: [m('Revenue')], rows: by('Branch'), cols: month },
      { id: 'u2', kind: 'Bar', title: 'Product groups by month', x: 0, y: 7, w: 7, h: 7, measures: [m('Revenue')], rows: month, cols: by('Product group'), stacked: true },
      { id: 'u3', kind: 'Combo', title: 'Revenue and margin', x: 7, y: 7, w: 5, h: 7, measures: [m('Revenue')], lines: [m('Margin')], rows: by('Branch') },
    ] }],
  };
  const answer = await page.evaluate(async ([address, content, revision]) => {
    const body = new FormData();
    body.append('__RequestVerificationToken', document.querySelector('[data-editor]').dataset.token);
    body.append('document', JSON.stringify(content));
    body.append('revision', revision);
    const got = await fetch(address + '?handler=Save', { method: 'POST', body });
    return `${got.status} ${await got.text()}`;
  }, [edit, content, data.revision]);
  if (!answer.startsWith('200')) throw new Error('the dashboard is not stored: ' + answer);
  await page.goto(edit);
  await page.locator('[data-ready]').waitFor();
  await idle(page);
  await page.locator('[data-canvas] [data-tile]', { has: page.locator('h2', { hasText: 'Revenue by month' }) }).click({ position: { x: 90, y: 18 } });
  await idle(page);
  await shot('editor');
  await Promise.all([page.waitForURL(board), page.click('[data-do=publish]')]);
  await page.goto(board);
  await idle(page);
  await shot('dashboard');
  await page.goto(board + '?p=p2');
  await idle(page);
  await shot('details');

  // The other places: the model, the free analysis, a table, the tables.
  await page.goto(open + '/model');
  await page.locator('.bi-model rect').first().waitFor();
  await shot('model');
  await page.goto(open + '/explore');
  for (const [name, text] of [['m', /^Gross profit/], ['d', /^Region/], ['pk', /^This year/], ['c', /^Previous year|^The year before|year/i]]) await Promise.all([page.waitForNavigation(), pick(name, text)]);
  await page.locator('.bi-chart canvas').waitFor();
  await idle(page);
  await shot('explore');
  await page.goto(open + '/measures');
  await shot('measures');
  await page.goto(open + '/tables');
  await shot('tables');

  // The same dashboard in the dark and on a phone.
  const state = await context.storageState();
  for (const [name, options] of [['dashboard-dark', { viewport: DESKTOP, colorScheme: 'dark' }], ['phone', { viewport: PHONE, isMobile: true, hasTouch: true }]]) {
    const other = await browser.newContext({ locale: 'en-GB', timezoneId: 'Europe/Berlin', deviceScaleFactor: 2, storageState: state, ...options }), one = await other.newPage();
    await one.goto(board);
    await idle(one);
    await shot(name, one);
    await other.close();
  }
  await browser.close();
})().catch(e => { console.log('STOPPED', e.message.slice(0, 700)); process.exit(1); });
