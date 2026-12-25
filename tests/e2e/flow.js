// Walks through MatBi in a real browser: set-up, a group, an invitation, two workspaces, access, and what the second person
// must not see. Then it opens every page in German and English, at three widths, light and dark, and reports what is wrong.
//
//   MATBI_URL         the running app, with an EMPTY database (default http://localhost:2450)
//   PLAYWRIGHT_CORE   folder of the playwright-core package (default: the one node finds)
//   HEADLESS_SHELL    path of Playwright's own headless shell. Never point it at an installed Edge or Chrome.
//   MATBI_DB          a PostgreSQL to load from, as host|port|database|user|password (default: that part is left out)
//   MATBI_SMTP        a free port: the walk opens a mail server there, and the app was started with it (see smtp.js). Without it the mails are left out.
//   MATBI_SHOTS       folder for the pictures (default: none are taken)
//   MATBI_ONLY        opens only the pages whose name fits this expression at the end, for example report|link (default: all)
'use strict';
const crypto = require('crypto');
const fs = require('fs');
const http = require('http');
const path = require('path');
const { chromium } = require(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const dashboards = require('./dashboards.js');
const sharing = require('./sharing.js');
const reports = require('./reports.js');
const alarms = require('./alarms.js');
const apps = require('./apps.js');
const drive = require('./drive.js');
const home = require('./home.js');
const tools = require('./tools.js');
const words = require('./words.js');
const smtp = require('./smtp.js');

const URL_ = (process.env.MATBI_URL || 'http://localhost:2450').replace(/\/$/, '');
const SHOTS = process.env.MATBI_SHOTS;
const ADMIN = { name: 'Ada Admin', email: 'admin@example.com', password: 'Start12345' };
const SECOND = { name: 'Berta Beispiel', email: 'berta@example.com', password: 'Start12345' };
const SOURCE_DB = process.env.MATBI_DB?.split('|');
const WIDTHS = [[1440, 900], [820, 1180], [390, 844]];

const problems = [];
let checks = 0;
function check(ok, text) {
  checks++;
  console.log((ok ? 'ok    ' : 'FAIL  ') + text);
  if (!ok) problems.push(text);
}

function listen(page, who) {
  page.on('console', m => {
    if ((m.type() === 'error' || m.type() === 'warning') && !page.expectDenied) problems.push(`${who} console ${page.url()}: ${m.text()}`);
  });
  page.on('pageerror', e => problems.push(`${who} script error ${page.url()}: ${e.message}`));
  page.on('requestfailed', r => {
    if (!/ERR_ABORTED/.test(r.failure()?.errorText || '') && !(page.expectDenied && /BLOCKED_BY_RESPONSE/.test(r.failure()?.errorText || ''))) problems.push(`${who} request failed: ${r.url()} ${r.failure()?.errorText}`);
  });
  page.on('response', r => {
    if (r.status() >= 400 && !page.expectDenied) problems.push(`${who} answer ${r.status()}: ${r.url()}`);
  });
}

async function submit(page) {
  await Promise.all([page.waitForNavigation(), page.click('main form.mat-form button[type=submit].mat-btn--primary, form.mat-form button[type=submit].mat-btn--primary')]);
}

/** Chooses an entry of a toolkit picker by its text, the way a person does. */
async function pick(page, name, text) {
  const field = page.locator('.mat-field', { has: page.locator(`[name="${name}"]`) }).last();
  await field.locator('.mat-picker__trigger').click();
  await page.locator('[role=option]:visible', { hasText: text }).first().click();
  await page.keyboard.press('Escape');
}

/** The link of an invitation: on the page, or in the mail when there is a mail server. */
let mails = null;
async function invited(page, email) {
  return mails ? /https?:\/\/\S+\/invitation\/\S+/.exec((await mails.next(email)).text)[0] : (await page.locator('#link').innerText()).trim();
}

/** Deletes what the page shows, with its question. */
async function remove(page) {
  await page.locator('main button.mat-btn--danger[data-confirm]').click();
  const yes = page.locator('dialog[open] .mat-btn--danger, .mat-modal .mat-btn--danger, [role=alertdialog] .mat-btn--danger').last();
  await Promise.all([page.waitForNavigation(), yes.click()]);
}

/** The code an authenticator app shows for a key. */
function code(key) {
  const bits = [...key.replace(/\s/g, '')].map(c => 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'.indexOf(c).toString(2).padStart(5, '0')).join('');
  const bytes = Buffer.from(bits.match(/.{8}/g).map(b => parseInt(b, 2)));
  const time = Buffer.alloc(8);
  time.writeBigUInt64BE(BigInt(Math.floor(Date.now() / 30000)));
  const hash = crypto.createHmac('sha1', bytes).update(time).digest();
  return String((hash.readUInt32BE(hash[19] & 15) & 0x7fffffff) % 1000000).padStart(6, '0');
}

/** An AI that always gives the same answer, so that the log has a line. The app has to run on this computer. */
let reply = () => ({ message: 'Hallo' }); // what the AI answers to the names it was sent
const ai = http.createServer((request, response) => {
  let body = '';
  request.on('data', part => { body += part; });
  request.on('end', () => {
    let sent = {};
    try { sent = JSON.parse(JSON.parse(body).messages.at(-1).content.split('\n\n(Answer')[0]); } catch { /* the test of the connection */ }
    response.setHeader('Content-Type', 'application/json');
    response.end(JSON.stringify({ model: 'test', choices: [{ message: { content: JSON.stringify(reply(sent)) }, finish_reason: 'stop' }], usage: { prompt_tokens: 20, completion_tokens: 10 } }));
  });
});
const measureId = (sent, name) => sent.catalog.measures.find(x => x.name === name).id;
const columnId = (sent, table, name) => sent.catalog.tables.find(x => x.name === table).columns.find(x => x.name === name).id;

/** What a person would notice: content wider than the window, cut-off or overlapping text, text keys, the wrong language, weak contrast. */
function inspect(lang) {
  const found = [];
  const seen = e => { const r = e.getBoundingClientRect(); const s = getComputedStyle(e); return r.width > 2 && r.height > 2 && s.visibility !== 'hidden' && s.opacity !== '0'; };
  const label = e => `${e.tagName.toLowerCase()}.${String(e.className?.baseVal ?? e.className).split(' ')[0]} "${(e.textContent || '').trim().slice(0, 40)}"`;
  const root = document.documentElement;
  if (root.scrollWidth > innerWidth + 1) found.push(`page is ${root.scrollWidth} px wide in a window of ${innerWidth}`);

  const colour = value => {
    const m = value.match(/[\d.]+%?/g);
    if (!m) return null;
    const srgb = value.startsWith('color(');
    const n = m.map(parseFloat);
    return srgb ? [n[0] * 255, n[1] * 255, n[2] * 255, n[3] ?? 1] : value.startsWith('rgb') ? [n[0], n[1], n[2], n[3] ?? 1] : null;
  };
  const over = (a, b) => [0, 1, 2].map(i => a[i] * a[3] + b[i] * (1 - a[3])).concat(1);
  const light = c => { const [r, g, b] = c.map(v => { v /= 255; return v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; }); return 0.2126 * r + 0.7152 * g + 0.0722 * b; };
  const behind = e => {
    const layers = [];
    for (let at = e; at; at = at.parentElement) {
      const s = getComputedStyle(at);
      if (s.backgroundImage !== 'none') return null; // a gradient or picture: looked at by eye
      const c = colour(s.backgroundColor);
      if (!c) return null;
      if (c[3] > 0) layers.push(c);
      if (c[3] === 1) break;
    }
    if (!layers.length || layers[layers.length - 1][3] !== 1) return null;
    return layers.reverse().reduce((under, top) => over(top, under));
  };

  const walk = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  const done = new Set();
  for (let node; (node = walk.nextNode());) {
    const e = node.parentElement;
    const text = node.textContent.trim();
    if (!text || done.has(e) || e.closest('script,style,svg,noscript,[hidden],[aria-hidden=true],.mat-skip,.mat-sr-only,.mat-picker__value.is-placeholder,option') || !seen(e)) continue;
    done.add(e);
    const s = getComputedStyle(e);
    // the name in the menu may end in dots: the whole one stands in the menu behind it; so may several choices, which the open list shows
    if (e.scrollWidth > e.clientWidth + 1 && s.overflowX === 'hidden' && s.display !== 'inline' && !e.matches('.mat-user__name, [data-multiple] .mat-picker__value')) found.push(`cut off: ${label(e)}`);
    const box = e.getBoundingClientRect();
    if (box.right > innerWidth + 1 && box.left < innerWidth && !e.closest('.mat-table-wrap,.bi-scroll,.mat-tabs,[role=tablist]')) found.push(`runs out of the window: ${label(e)}`);
    if (/^[A-Z][A-Za-z]+\.[A-Z][A-Za-z.]+$/.test(text)) found.push(`text key: ${text}`);
    const back = behind(e);
    const front = colour(s.color);
    if (back && front && !e.closest(':disabled,[aria-disabled=true]')) {
      const [a, b] = [light(over(front, back)), light(back)].sort((x, y) => y - x);
      const ratio = (a + 0.05) / (b + 0.05);
      const large = parseFloat(s.fontSize) >= 24 || (parseFloat(s.fontSize) >= 18.6 && +s.fontWeight >= 700);
      if (ratio < (large ? 3 : 4.5)) found.push(`contrast ${ratio.toFixed(2)}: ${label(e)}`);
    }
  }

  // Values and column names of a table are data and keep their language, a text somebody wrote too.
  const data = [...document.querySelectorAll('.bi-data,.bi-text')].map(e => e.innerText);
  const words = data.reduce((text, part) => text.replace(part, ''), document.body.innerText) + ' ' + document.title + ' ' + [...document.querySelectorAll('[aria-label],[placeholder],[title],[data-tip]')].map(e => ['aria-label', 'placeholder', 'title', 'data-tip'].map(a => e.getAttribute(a) || '').join(' ')).join(' ');
  const foreign = lang === 'en' ? /\b(und|oder|nicht|der|die|das|wird|Speichern|Zurück|Verbindungen|Personen|Gruppen|Suchen|Einstellungen|Arbeitsbereiche?|Bitte)\b/g
    : /\b(the|and|or|not|with|your|Save|Back|Settings|Connections|People|Groups|Search|Workspaces?|Please)\b/g;
  const wrong = [...new Set(words.match(foreign) || [])];
  if (wrong.length) found.push(`${lang} page has: ${wrong.join(', ')}`);
  if (root.lang !== lang) found.push(`lang is ${root.lang}, not ${lang}`);
  return [...new Set(found)];
}

async function language(page, lang) {
  await page.goto(URL_ + '/account');
  await page.evaluate(async lang => {
    const body = new URLSearchParams({ language: lang, __RequestVerificationToken: document.querySelector('[name=__RequestVerificationToken]').value });
    await fetch('/language', { method: 'POST', body, redirect: 'manual' });
  }, lang);
}

/** Opens each page once per width and theme. */
async function tour(context, who, lang, pages) {
  const page = await context.newPage();
  listen(page, who);
  for (const [name, address, status] of pages.filter(x => new RegExp(process.env.MATBI_ONLY || '').test(x[0]))) {
    page.expectDenied = status >= 400;
    for (const [width, height] of WIDTHS) {
      await page.setViewportSize({ width, height });
      for (const theme of ['light', 'dark']) {
        await page.emulateMedia({ colorScheme: theme, reducedMotion: 'reduce' });
        const answer = await page.goto(URL_ + address, { waitUntil: 'load' });
        if (answer.status() !== (status || 200)) problems.push(`${address}: ${answer.status()}`);
        await page.evaluate(() => document.fonts.ready);
        if (await page.locator('[data-tile]').count()) await dashboards.idle(page);
        for (const text of await page.evaluate(inspect, lang)) problems.push(`${name} ${lang} ${width} ${theme}: ${text}`);
        if (SHOTS) await page.screenshot({ path: path.join(SHOTS, `${name}-${lang}-${width}-${theme}.png`), fullPage: true });
      }
    }
  }
  await page.close();
}

(async () => {
  if (SHOTS) fs.mkdirSync(SHOTS, { recursive: true });
  const browser = await chromium.launch(process.env.HEADLESS_SHELL ? { executablePath: process.env.HEADLESS_SHELL } : {});
  const german = { locale: 'de-DE', viewport: { width: 1440, height: 900 } };
  const guest = await browser.newContext(german);
  const guestEn = await browser.newContext({ ...german, locale: 'en-GB' });
  const ada = await browser.newContext(german);
  const berta = await browser.newContext(german);

  if (process.env.MATBI_SMTP) mails = await smtp(Number(process.env.MATBI_SMTP));
  try {
    await tour(guest, 'guest', 'de', [['register', '/register']]);
    await tour(guestEn, 'guest', 'en', [['register', '/register']]);

    const page = await ada.newPage();
    listen(page, 'admin');
    await page.goto(URL_ + '/');
    await page.goto(URL_ + '/register');
    await page.fill('[name=Name]', ADMIN.name);
    await page.fill('[name=Email]', ADMIN.email);
    await page.fill('input[type=password]', ADMIN.password);
    await submit(page);
    check(new URL(page.url()).pathname === '/', 'the first person registers and stands on the start page');
    await tour(ada, 'admin', 'de', [['start-empty', '/'], ['workspaces-empty', '/workspaces'], ['groups-empty', '/admin/groups']]);

    await page.goto(URL_ + '/admin/people/invite');
    await page.fill('[name=Name]', SECOND.name);
    await page.fill('[name=Email]', SECOND.email);
    await submit(page);
    const link = await invited(page, SECOND.email);
    check(/\/invitation\//.test(link), 'an invitation gives a link');
    if (SHOTS) await page.screenshot({ path: path.join(SHOTS, 'invited-de-1440-light.png'), fullPage: true });

    const invitation = new URL(link).pathname;
    await tour(guest, 'guest', 'de', [['invitation', invitation], ['invitation-wrong', '/invitation/wrong']]);
    await tour(guestEn, 'guest', 'en', [['invitation', invitation]]);
    const second = await berta.newPage();
    listen(second, 'second');
    await second.goto(URL_ + invitation);
    await second.fill('input[type=password]', SECOND.password);
    await submit(second);
    check(new URL(second.url()).pathname === '/', 'the second person accepts the invitation');

    await page.goto(URL_ + '/admin/groups/new');
    await page.fill('[name=Name]', 'Vertrieb');
    await pick(page, 'Members', SECOND.name);
    await submit(page);
    await page.goto(URL_ + '/admin/groups');
    check((await page.locator('main').innerText()).includes('Vertrieb'), 'the group is in the list');

    const spaces = {};
    for (const [name, text] of [['Umsatz 2026', 'Kasse, Verkauf, Retouren'], ['Personal', 'Stunden, Urlaub']]) {
      await page.goto(URL_ + '/workspaces/new');
      await page.fill('[name=Name]', name);
      await page.fill('[name=Description]', text);
      await submit(page);
      await page.goto(URL_ + '/workspaces');
      spaces[name] = await page.locator('main a[href^="/w/"]', { hasText: name }).first().getAttribute('href');
      check(!!spaces[name], `workspace "${name}" is in the list`);
    }
    const open = spaces['Umsatz 2026'];
    const closed = spaces.Personal;
    await page.goto(`${URL_}${open}/access/new`);
    await pick(page, 'Who', 'Vertrieb');
    await submit(page);
    await page.goto(`${URL_}${open}/access`);
    check((await page.locator('main').innerText()).includes('Vertrieb'), 'the group has access to one workspace');

    // The short way: choose a file, press the button, and the rows are there.
    const days = Array.from({ length: 180 }, (_, i) => new Date(Date.UTC(2026, 0, 1 + i)));
    const csv = 'Datum;Filiale;Umsatz;Bons;Kartennummer;Aktion\n' + days.map((d, i) =>
      `${String(d.getUTCDate()).padStart(2, '0')}.${String(d.getUTCMonth() + 1).padStart(2, '0')}.2026;${['Köln', 'Bonn', 'Aachen'][i % 3]};${(1200 + i * 7.35).toLocaleString('de-DE', { minimumFractionDigits: 2 })};${80 + i % 40};00${i};${i % 5 ? 'nein' : 'ja'}`).join('\n');
    const upload = name => ({ name, mimeType: 'text/csv', buffer: Buffer.from(csv) });
    await page.goto(`${URL_}${open}/tables`);
    await tour(ada, 'admin', 'de', [['tables-empty', `${open}/tables`], ['sources-empty', `${open}/sources`], ['imports-empty', `${open}/imports`], ['import-new-empty', `${open}/imports/new/edit`]]);
    await page.click(`main a[href="${open}/tables/file"]`);
    await page.setInputFiles('input[type=file]', upload('Tagesumsatz.csv'));
    await submit(page);
    await page.locator('.bi-data tbody tr').first().waitFor();
    const table = new URL(page.url()).pathname;
    const rows = await page.locator('.bi-data').innerText();
    check(rows.includes('1.200') && rows.includes('01.01.2026') && rows.includes('000') && rows.includes('Ja'), 'an uploaded file is a table with numbers, dates and yes/no');
    await page.click('.bi-data th:nth-child(3) a');
    await page.click('.bi-data th:nth-child(3) a');
    check((await page.locator('.bi-data tbody tr td:nth-child(3)').first().innerText()).startsWith('2.515'), 'a click on a column sorts it, a second one turns it round');

    // A column gets a name and a type by hand, and keeps them when the import runs again.
    await page.goto(`${URL_}${table}/columns`);
    const column = await page.locator('main a', { hasText: 'Bons' }).getAttribute('href');
    await page.goto(URL_ + column);
    await page.fill('[name=Name]', 'Belege');
    await pick(page, 'Type', 'Kommazahl');
    await submit(page);
    await page.goto(URL_ + table);
    const importPage = await page.locator(`main a[href^="${open}/imports/"]`).first().getAttribute('href');
    await page.goto(URL_ + importPage);
    await Promise.all([page.waitForNavigation(), page.click('button[formaction*="handler=Start"]')]);
    for (let i = 0; i < 30 && await page.locator('[data-refresh="3"]').count(); i++) await page.waitForTimeout(500);
    await page.goto(`${URL_}${table}/columns`);
    const columns = await page.locator('main').innerText();
    check(columns.includes('Belege') && columns.includes('Kommazahl') && columns.includes('Von Hand gewählt'), 'a second run keeps name and type of a column');

    // An import with a time of day.
    await page.goto(`${URL_}${importPage}/edit`);
    await pick(page, 'Schedule', 'Täglich');
    await page.waitForTimeout(200);
    if (SHOTS) await page.screenshot({ path: path.join(SHOTS, 'import-daily-de-1440-light.png'), fullPage: true });
    await submit(page);
    check((await page.locator('main').innerText()).includes('Täglich um 06:00'), 'the import runs daily at six');
    await page.goto(`${URL_}${importPage}/edit`);
    await Promise.all([page.waitForNavigation(), page.click('button[formaction*="handler=Preview"]')]);
    check(await page.locator('#preview tbody tr').count() === 20, 'the preview shows twenty rows');
    if (SHOTS) await page.screenshot({ path: path.join(SHOTS, 'import-preview-de-1440-light.png'), fullPage: true });

    // A source that cannot be reached says so, and nothing is lost.
    await page.goto(`${URL_}${open}/sources/new`);
    await pick(page, 'Kind', 'JSON');
    await page.fill('[name=Name]', 'Wetter');
    await page.fill('[name=Url]', 'http://127.0.0.1:1/');
    await Promise.all([page.waitForNavigation(), page.click('button[formaction*="handler=Test"]')]);
    check((await page.locator('main').innerText()).includes('nicht erlaubt'), 'an address of this computer is refused');
    await submit(page);
    check(/from=\d+/.test(page.url()), 'the source is saved and leads to its import');
    await page.goto(`${URL_}${open}/sources`);
    const source = await page.locator('main a', { hasText: 'Wetter' }).getAttribute('href');
    let database = source;
    if (SOURCE_DB) {
      await page.goto(`${URL_}${open}/sources/new`);
      await page.fill('[name=Name]', 'Warenwirtschaft');
      for (const [i, field] of ['Host', 'Port', 'Database', 'User', 'Secret'].entries()) await page.fill(`[name=${field}]`, SOURCE_DB[i]);
      if (await page.locator('#Encrypt').isChecked()) await page.locator('label[for=Encrypt], label:has(#Encrypt)').first().click();
      await page.fill('[name=Secret]', SOURCE_DB[4]);
      await Promise.all([page.waitForNavigation(), page.click('button[formaction*="handler=Test"]')]);
      check((await page.locator('main').innerText()).includes('klappt'), 'the connection to the database works');
      if (SHOTS) await page.screenshot({ path: path.join(SHOTS, 'source-works-de-1440-light.png'), fullPage: true });
      await submit(page); // without typing the password again
      await pick(page, 'Table', 'public.Workspace');
      await Promise.all([page.waitForNavigation(), page.click('button[formaction*="handler=Preview"]')]);
      check(await page.locator('#preview tbody tr').count() === 2, 'the preview shows the rows of the database');
      await submit(page);
      for (let i = 0; i < 30 && await page.locator('[data-refresh="3"]').count(); i++) await page.waitForTimeout(500);
      check((await page.locator('main').innerText()).includes('Fertig'), 'a table of the database is loaded');
      await page.goto(`${URL_}${open}/sources`);
      database = await page.locator('main a', { hasText: 'Warenwirtschaft' }).getAttribute('href');
    }

    // An own table: columns first, then rows on their own page.
    await page.goto(`${URL_}${open}/tables`);
    await page.click(`main a[href="${open}/tables/new"]`);
    await page.fill('[name=Name]', 'Umsatzziele');
    await submit(page);
    const own = new URL(page.url()).pathname.replace('/columns/new', '');
    for (const [name, type] of [['Filiale', 'Text'], ['Ziel', 'Kommazahl'], ['Gilt ab', 'Datum'], ['Aktiv', 'Ja/Nein']]) {
      await page.goto(`${URL_}${own}/columns/new`);
      await page.fill('[name=Name]', name);
      await pick(page, 'Type', type);
      await submit(page);
    }
    await page.goto(`${URL_}${own}/rows/new`);
    const field = name => page.locator('.mat-field', { hasText: name }).locator('input:not([type=hidden]), textarea').first();
    await field('Filiale').fill('Köln');
    await field('Ziel').fill('zwölf');
    await submit(page);
    check((await page.locator('main').innerText()).includes('Gib eine Zahl ein') && await field('Filiale').inputValue() === 'Köln', 'a wrong number is named at its field and nothing typed is lost');
    if (SHOTS) await page.screenshot({ path: path.join(SHOTS, 'row-wrong-de-1440-light.png'), fullPage: true });
    await field('Ziel').fill('1.250,5');
    await Promise.all([page.waitForNavigation(), page.click('button[name=Next]')]);
    check(page.url().endsWith('/rows/new') && await field('Filiale').inputValue() === '', 'save and next opens an empty row');
    await field('Filiale').fill('Bonn');
    await field('Ziel').fill('900');
    await submit(page);
    const goals = await page.locator('.bi-data').innerText();
    check(goals.includes('1.250,50') && goals.includes('Bonn'), 'the rows typed by hand are in the table');
    const pencil = await page.locator('.bi-data tbody a svg').first().boundingBox();
    check(pencil?.width >= 14 && await page.locator('.bi-data tbody a').first().evaluate(e => e.closest('td').clientWidth) >= 40, 'every row has a visible way to edit it');
    const row = await page.locator('.bi-data tbody a').first().getAttribute('href');
    await page.goto(URL_ + row);
    check(await field('Ziel').inputValue() === '1250,5', 'a row opens with its values');
    await field('Ziel').fill('1300');
    await submit(page);
    check((await page.locator('.bi-data').innerText()).includes('1.300'), 'a changed row is in the table');

    // A calendar with the holidays of a state.
    await page.goto(`${URL_}${open}/tables/calendar`);
    await page.fill('[name=FromYear]', '2026');
    await page.fill('[name=ToYear]', '2027');
    await pick(page, 'State', 'Nordrhein');
    await submit(page);
    const calendar = new URL(page.url()).pathname;
    await page.goto(`${URL_}${calendar}/settings`);
    await pick(page, 'More', 'Bayern');
    await submit(page);
    await page.goto(`${URL_}${calendar}/columns`);
    check((await page.locator('main').innerText()).includes('Arbeitstag (BY)'), 'a second state gets columns of its own');
    await page.goto(URL_ + calendar);
    const january = await page.locator('main').innerText();
    check(january.includes('730') && january.includes('Neujahr') && january.includes('Donnerstag'), 'the calendar has every day of two years with its holidays');

    // The model: a second table, relationships, measures, a calculated column, and a right on rows for the group of Berta.
    await page.goto(`${URL_}${open}/tables/file`);
    await page.setInputFiles('input[type=file]', { name: 'Filialen.csv', mimeType: 'text/csv', buffer: Buffer.from('Ort;Region\nKöln;Rhein\nBonn;Rhein\nAachen;Eifel\n') });
    await submit(page);
    await page.locator('.bi-data tbody tr').first().waitFor();
    for (const [from, to] of [['Tagesumsatz › Filiale', 'Filialen › Ort'], ['Tagesumsatz › Datum', /Kalender › Datum/]]) {
      await page.goto(`${URL_}${open}/model/new`);
      await pick(page, 'FromColumnId', from);
      await pick(page, 'ToColumnId', to);
      await submit(page);
    }
    check(await page.locator('.bi-model rect').count() === 3 && await page.locator('.bi-model path').count() === 2, 'the drawing shows three tables and two relationships');
    const relationship = await page.locator(`main a[href^="${open}/model/"]:not([href$="/new"])`).first().getAttribute('href');
    await page.goto(`${URL_}${open}/model/new`);
    await pick(page, 'FromColumnId', 'Filialen › Ort');
    await pick(page, 'ToColumnId', 'Tagesumsatz › Filiale');
    await submit(page);
    check(await page.locator('.mat-form [aria-invalid=true], .mat-field__error, .mat-alert--danger').count() > 0, 'a key that is there twice is refused');
    if (SHOTS) await page.screenshot({ path: path.join(SHOTS, 'relationship-wrong-de-1440-light.png'), fullPage: true });
    await page.goto(`${URL_}${table}/columns/formula/new`);
    await page.fill('[name=Name]', 'Je Beleg');
    await page.fill('[name=Formula]', '[Umsatz] / [Belege');
    await submit(page);
    check((await page.locator('main').innerText()).includes('eckige Klammer'), 'a wrong formula says what is wrong');
    await page.fill('[name=Formula]', 'round([Umsatz] / [Belege], 2)');
    await submit(page);
    check((await page.locator('.bi-data').innerText()).includes('Je Beleg'), 'the calculated column is in the table');
    await page.goto(`${URL_}${table}/columns`);
    const calculatedColumn = await page.locator('main a', { hasText: 'Je Beleg' }).getAttribute('href');
    for (const [name, kind, chosen] of [['Umsatz', /^Summe/, ['ColumnId', 'Tagesumsatz › Umsatz']], ['Tage', /^Anzahl/, ['CountId', 'Tagesumsatz']], ['Umsatz je Tag', /^Formel/, null]]) {
      await page.goto(`${URL_}${open}/measures/new`);
      await page.fill('[name=Name]', name);
      await pick(page, 'Kind', kind);
      if (chosen) await pick(page, chosen[0], chosen[1]); else await page.fill('[name=Formula]', '[Umsatz] / [Tage]');
      if (name !== 'Tage') await pick(page, 'Format', /^Währung/);
      await submit(page);
    }
    check(await page.locator(`main a[href^="${open}/measures/"]:not([href$="/new"])`).count() === 3, 'three measures are in the list');
    const measure = await page.locator('main a', { hasText: 'Umsatz je Tag' }).getAttribute('href');

    await page.goto(`${URL_}${open}/explore`);
    await Promise.all([page.waitForNavigation(), pick(page, 'm', /^Umsatz/)]);
    check((await page.locator('.mat-stat__value').innerText()).startsWith('334.408,50'), 'one measure is one number, the same as added up by hand');
    await Promise.all([page.waitForNavigation(), pick(page, 'd', /^Datum \(Monat\)/)]);
    await page.locator('.bi-chart canvas').waitFor();
    check(await page.locator('.bi-data tbody tr').count() >= 6, 'the months stand in the table and in the picture');
    const months = page.url().slice(URL_.length);
    await Promise.all([page.waitForNavigation(), pick(page, 'pk', /^Dieses Jahr/)]);
    await Promise.all([page.waitForNavigation(), pick(page, 'c', /^Vorperiode/)]);
    const compared = page.url().slice(URL_.length);
    check((await page.locator('.bi-data thead').innerText()).includes('Vorperiode'), 'the comparison has its own column');
    await page.goto(`${URL_}${open}/explore`);
    await Promise.all([page.waitForNavigation(), pick(page, 'm', /^Umsatz/)]);
    await Promise.all([page.waitForNavigation(), pick(page, 'd', /^Region/)]);
    const regions = page.url().slice(URL_.length);
    check((await page.locator('.bi-data').innerText()).includes('222.498,00'), 'a region has the numbers of its shops');
    await page.locator('.bi-data th a').last().click();
    await page.waitForURL(/o=1d/);
    check((await page.locator('.bi-data tbody tr').first().innerText()).includes('Rhein'), 'a click on a column sorts the largest first');
    await page.locator('.mat-collapse .mat-collapse > summary').first().click();
    await pick(page, 'f', /^Region/);
    await page.locator('[name=fv]').first().fill('Eifel');
    await Promise.all([page.waitForNavigation(), page.locator('[name=fv]').first().press('Enter')]);
    check(await page.locator('.bi-data tbody tr').count() === 1, 'a filter leaves one region');
    const filtered = page.url().slice(URL_.length);
    await page.goto(URL_ + regions);
    await page.click(`main a[href*="/tables/calculated/new"]`);
    await page.fill('[name=Name]', 'Umsatz je Region');
    await submit(page);
    check((await page.locator('.bi-data').innerText()).includes('222.498'), 'the calculated table has the result of the query');
    const calculated = new URL(page.url()).pathname;
    const calculatedEdit = `${open}/tables/calculated/${calculated.split('/').pop()}`;

    await page.goto(`${URL_}${open}/rights/new`);
    await pick(page, 'Who', 'Vertrieb');
    await pick(page, 'ColumnId', 'Filialen › Region');
    await page.fill('[name=Values]', 'Rhein');
    await submit(page);
    check((await page.locator('main').innerText()).includes('Tagesumsatz'), 'the right says which other tables it reaches');
    const right = await page.locator(`main a[href^="${open}/rights/"]:not([href$="/new"])`).first().getAttribute('href');

    // Several measures: the page waits until the list is closed, then it loads once.
    await page.goto(`${URL_}${open}/explore`);
    const several = page.locator('.mat-field', { has: page.locator('[name="m"]') }).last();
    await several.locator('.mat-picker__trigger').click();
    await page.locator('[role=option]:visible', { hasText: /^Umsatz je Tag/ }).click();
    await page.locator('[role=option]:visible', { hasText: /^Tage/ }).click();
    await page.waitForTimeout(700);
    check(page.url().endsWith('/explore') && await page.locator('[role=option]:visible').count() > 0, 'the list of measures stays open while several are chosen');
    await Promise.all([page.waitForNavigation(), page.keyboard.press('Escape')]);
    check(await page.locator('.mat-stat').count() === 2, 'closing the list shows both measures');
    await Promise.all([page.waitForNavigation(), pick(page, 'd', /^Region/)]);
    check(await page.locator('.bi-data thead th').count() === 3 && await page.locator('.bi-chart canvas').count() === 1, 'two measures stand side by side in the table and in the picture');
    const two = page.url().slice(URL_.length);

    // Everything of the model can be changed and deleted.
    const text = async address => { await page.goto(URL_ + address); return page.locator('main').innerText(); };
    const fresh = async (address, link) => { await page.goto(URL_ + address); return page.locator('main a', { hasText: link }).first().getAttribute('href'); };
    await page.goto(URL_ + measure);
    await page.fill('[name=Name]', 'Umsatz pro Tag');
    await page.fill('[name=Formula]', 'round([Umsatz] / [Tage], 1)');
    await submit(page);
    check((await text(`${open}/measures`)).includes('Umsatz pro Tag'), 'a measure is changed');
    await page.goto(URL_ + measure);
    check(await page.inputValue('[name=Formula]') === 'round([Umsatz] / [Tage], 1)', 'its formula comes back as it was typed');
    await page.goto(URL_ + calculatedColumn);
    await page.fill('[name=Name]', 'Umsatz je Beleg');
    await page.locator('label', { hasText: 'Ausgeblendet' }).first().click();
    await submit(page);
    await page.goto(URL_ + calculatedColumn);
    check(await page.inputValue('[name=Name]') === 'Umsatz je Beleg' && await page.locator('#Hidden').isChecked(), 'a calculated column is renamed and hidden');
    await page.fill('[name=Formula]', 'round([Umsatz] / [Belege], 1)');
    await submit(page);
    await page.goto(URL_ + calculatedColumn);
    check(await page.locator('#Hidden').isChecked(), 'saving a hidden calculated column keeps it hidden');
    await page.goto(URL_ + table + '/columns');
    const card = await page.locator('main a', { hasText: 'Kartennummer' }).getAttribute('href');
    await page.goto(URL_ + card);
    await page.locator('label', { hasText: 'Ausgeblendet' }).first().click();
    await submit(page);
    await page.goto(URL_ + card);
    await page.fill('[name=Name]', 'Karte');
    await submit(page);
    await page.goto(URL_ + card);
    check(await page.locator('#Hidden').isChecked() && await page.inputValue('[name=Name]') === 'Karte', 'saving a hidden column keeps it hidden');
    await page.goto(URL_ + calculatedEdit);
    await pick(page, 'd', /^Ort/);
    await submit(page);
    check(/Bonn/.test(await text(calculated)), 'a changed calculated table has the new rows');
    await page.goto(URL_ + calculatedEdit);
    await pick(page, 'd', /^Region/);
    await submit(page);
    await page.goto(URL_ + right);
    await page.fill('[name=Values]', 'Rhein\nMosel');
    await submit(page);
    check((await text(`${open}/rights`)).includes('Mosel'), 'a right on rows is changed');
    await page.goto(URL_ + right);
    await page.fill('[name=Values]', 'Rhein');
    await submit(page);
    await page.goto(`${URL_}${open}/model/new`);
    await pick(page, 'FromColumnId', 'Umsatzziele › Filiale');
    await pick(page, 'ToColumnId', 'Filialen › Ort');
    await submit(page);
    const third = await fresh(`${open}/model`, 'Umsatzziele');
    await page.goto(URL_ + third);
    await pick(page, 'FromColumnId', 'Umsatzziele › Gilt ab');
    await pick(page, 'ToColumnId', 'Kalender › Datum');
    await submit(page);
    check(/Gilt ab/.test(await text(`${open}/model`)), 'a relationship is changed');
    await page.goto(URL_ + third);
    await remove(page);
    check(!/Umsatzziele/.test(await page.locator('.mat-table, table').first().innerText()), 'a relationship is deleted');
    await page.goto(`${URL_}${open}/measures/new`);
    await page.fill('[name=Name]', 'Weg damit');
    await pick(page, 'Kind', /^Anzahl/);
    await pick(page, 'CountId', 'Tagesumsatz');
    await submit(page);
    await page.goto(URL_ + await fresh(`${open}/measures`, 'Weg damit'));
    await remove(page);
    check(!(await text(`${open}/measures`)).includes('Weg damit'), 'a measure is deleted');
    await page.goto(`${URL_}${table}/columns/formula/new`);
    await page.fill('[name=Name]', 'Weg damit');
    await page.fill('[name=Formula]', '[Umsatz] * 2');
    await submit(page);
    await page.goto(URL_ + await fresh(`${table}/columns`, 'Weg damit'));
    await remove(page);
    check(!(await text(`${table}/columns`)).includes('Weg damit'), 'a calculated column is deleted');
    await page.goto(URL_ + regions);
    await page.click('main a[href*="/tables/calculated/new"]');
    await page.fill('[name=Name]', 'Weg damit');
    await submit(page);
    await page.goto(`${URL_}${open}/tables/calculated/${new URL(page.url()).pathname.split('/').pop()}`);
    await remove(page);
    check(!(await text(`${open}/tables`)).includes('Weg damit'), 'a calculated table is deleted');
    await page.goto(`${URL_}${open}/rights/new`);
    await pick(page, 'Who', 'Vertrieb');
    await pick(page, 'ColumnId', 'Umsatzziele › Filiale');
    await page.fill('[name=Values]', 'Bonn');
    await submit(page);
    await page.goto(URL_ + await page.locator('main tr, main li', { hasText: 'Umsatzziele' }).locator(`a[href^="${open}/rights/"]`).first().getAttribute('href'));
    await remove(page);
    check(!(await text(`${open}/rights`)).includes('Umsatzziele'), 'a right on rows is deleted');

    // Signs out and in again, so that the sign-in page is part of the way.
    await berta.clearCookies();
    await second.goto(URL_ + '/login');
    await second.fill('[name=Email]', SECOND.email);
    await second.fill('input[type=password]', 'wrong-password');
    await submit(second);
    check(/\/login/.test(second.url()), 'a wrong password does not sign in');
    if (SHOTS) await second.screenshot({ path: path.join(SHOTS, 'login-wrong-de-1440-light.png') });
    await second.fill('input[type=password]', SECOND.password);
    await submit(second);
    for (const address of ['/', '/workspaces']) {
      await second.goto(URL_ + address);
      const text = await second.locator('body').innerText();
      check(text.includes('Umsatz 2026') && !text.includes('Personal'), `${address}: the second person sees only their workspace`);
    }
    check(await second.locator('a[href^="/admin"]').count() === 0, 'the second person has no link to the administration');
    second.expectDenied = true;
    const admin = ['/admin/people', '/admin/people/invite', '/admin/people/1', '/admin/groups', '/admin/groups/new', '/admin/connections', '/admin/ai', '/admin/ai/log', '/admin/ai/provider', '/admin/system'];
    for (const address of [...admin, closed, `${closed}/access`, `${closed}/settings`, `${closed}/tables`, `${open}/sources`, `${open}/imports`, `${open}/tables/file`, `${open}/tables/new`, `${open}/tables/calendar`, row, `${own}/columns/new`, importPage, `${table}/settings`, column]) {
      const answer = await second.goto(URL_ + address);
      check([403, 404].includes(answer.status()), `${address}: refused for the second person (${answer.status()})`);
    }
    const before = await second.goto(`${URL_}${open}/access/new`);
    check([403, 404].includes(before.status()), `a reader cannot give access (${before.status()})`);

    second.expectDenied = false;
    await second.goto(URL_ + months.replace(/&d=[^&]*/, ''));
    check((await second.locator('.mat-stat__value').innerText()).startsWith('222.498,00'), 'the shared address gives the second person only the numbers of their region');
    await second.goto(URL_ + regions);
    const own1 = await second.locator('.bi-data').innerText();
    check(own1.includes('Rhein') && !own1.includes('Eifel') && !own1.includes('334.408'), 'no other region, not in the total either');
    await second.goto(URL_ + table);
    const seen = await second.locator('main').innerText();
    check(seen.includes('Köln') && !seen.includes('Aachen'), 'the rows of the table are limited too');
    check(!/Karte|je Beleg/.test(seen), 'hidden columns are not there for a reader');
    second.expectDenied = true;
    for (const address of [calculated, `${open}/model`, `${open}/measures`, `${open}/rights`, calculatedEdit, right]) {
      const answer = await second.goto(URL_ + address);
      check([403, 404].includes(answer.status()), `${address}: refused for the second person (${answer.status()})`);
    }

    await page.goto(URL_ + '/admin/groups');
    const group = await page.locator('main a[href^="/admin/groups/"]:not([href$="/new"])').first().getAttribute('href');
    await page.goto(`${URL_}${open}/access`);
    const line = await page.locator(`main a[href^="${open}/access/"]:not([href$="/new"])`).first().getAttribute('href');
    await new Promise(done => ai.listen(0, '127.0.0.1', done));
    await page.goto(URL_ + '/admin/ai/provider');
    await pick(page, 'Preset', /Eigen|Ander/);
    await page.fill('[name=Address]', `http://127.0.0.1:${ai.address().port}/v1`);
    await page.fill('[name=Model]', 'test');
    await submit(page);
    await page.goto(URL_ + '/admin/ai');
    await Promise.all([page.waitForNavigation(), page.click('form[action="/admin/ai?handler=Test"] button')]);
    await page.goto(URL_ + '/admin/ai/log');
    const run = await page.locator('main a[href^="/admin/ai/log/"]').first().getAttribute('href');
    check(!!run, 'a call of the AI stands in the log');

    // The AI: a question becomes a view, one it does not understand a sentence.
    const say = async (question, answer) => {
      reply = answer;
      await page.goto(`${URL_}${open}/explore`);
      await page.fill('[name=Question]', question);
      await Promise.all([page.waitForNavigation(), page.click('form[action*="handler=Ask"] button')]);
      return page.locator('main').innerText();
    };
    const understood = await say('Wie viel Umsatz macht die Region Rhein in diesem Jahr?', sent => ({ query: { measures: [measureId(sent, 'Umsatz')], dimensions: [{ column: columnId(sent, 'Filialen', 'Ort') }],
      filters: [{ column: columnId(sent, 'Filialen', 'Region'), kind: 'In', values: ['Rhein'] }], period: { column: columnId(sent, 'Kalender', 'Datum'), kind: 'ThisYear' }, sort: { by: measureId(sent, 'Umsatz'), descending: true }, chart: 'bar' } }));
    check(/Verstanden: Umsatz je Ort · Dieses Jahr · Region ist Rhein/.test(understood), 'a question says in one line what was understood');
    check(await page.locator('.bi-data tbody tr').count() === 2 && await page.locator('.bi-chart canvas').count() === 1, 'a question becomes a picture and a table');
    const asked = page.url().slice(URL_.length);
    check((await say('Wie wird das Wetter?', () => ({ query: null }))).includes('nicht verstanden') && await page.inputValue('[name=Question]') === 'Wie wird das Wetter?', 'a question without an answer says so and stays in the field');
    if (SHOTS) await page.screenshot({ path: path.join(SHOTS, 'explore-unclear-de-1440-light.png') });
    check((await say('Umsatz je Mond', sent => ({ query: { measures: [measureId(sent, 'Umsatz')], dimensions: [{ column: 'c999' }] } }))).includes('passt nicht zu deinen Daten'), 'a made-up field is refused');

    // A formula from words stands in the form and is saved by the person; proposals are ticked first.
    reply = () => ({ formula: 'sum([Tagesumsatz].[Umsatz]) / sum([Tagesumsatz].[Belege])', name: 'Umsatz je Beleg' });
    await page.goto(`${URL_}${open}/measures/new`);
    await page.fill('[name=Wish]', 'Umsatz geteilt durch Belege');
    await Promise.all([page.waitForNavigation(), page.press('[name=Wish]', 'Enter')]);
    check(await page.inputValue('[name=Formula]') === 'sum([Tagesumsatz].[Umsatz]) / sum([Tagesumsatz].[Belege])' && await page.inputValue('[name=Name]') === 'Umsatz je Beleg', 'a wish becomes a formula in the form');
    if (SHOTS) await page.screenshot({ path: path.join(SHOTS, 'measure-written-de-1440-light.png'), fullPage: true });
    await submit(page);
    check((await page.locator('main').innerText()).includes('Umsatz je Beleg') && page.url().endsWith('/measures'), 'the person saves it');
    reply = sent => ({ measures: [{ name: 'Belege', kind: 'Sum', of: columnId(sent, 'Tagesumsatz', 'Belege') }, { name: 'Durchschnittsumsatz', kind: 'Average', of: columnId(sent, 'Tagesumsatz', 'Umsatz') }, { name: 'Erfunden', kind: 'Sum', of: 'c999' }] });
    await Promise.all([page.waitForNavigation(), page.click('form[action*="handler=Suggest"] button')]);
    const proposed = await page.locator('#suggestions').innerText();
    check(proposed.includes('Belege') && proposed.includes('Durchschnittsumsatz') && !proposed.includes('Erfunden'), 'proposals for measures are shown, a made-up one is not');
    if (SHOTS) for (const [width, height] of WIDTHS) { await page.setViewportSize({ width, height }); await page.waitForTimeout(500); await page.screenshot({ path: path.join(SHOTS, `measures-proposed-de-${width}-light.png`) }); }
    await page.setViewportSize({ width: 1440, height: 900 });
    await page.locator('#suggestions label', { hasText: 'Durchschnittsumsatz' }).click();
    await Promise.all([page.waitForNavigation(), page.click('#suggestions button')]);
    const applied = await page.locator('main').innerText();
    check(applied.includes('Belege') && !applied.includes('Durchschnittsumsatz'), 'only the ticked one is saved');
    reply = sent => ({ relationships: [{ from: columnId(sent, 'Umsatzziele', 'Filiale'), to: columnId(sent, 'Filialen', 'Ort') }, { from: 'c999', to: columnId(sent, 'Filialen', 'Ort') }] });
    await page.goto(`${URL_}${open}/model`);
    await Promise.all([page.waitForNavigation(), page.click('form[action*="handler=Suggest"] button')]);
    if (SHOTS) await page.screenshot({ path: path.join(SHOTS, 'model-proposed-de-1440-light.png') });
    check(/Umsatzziele → Filialen/.test(await page.locator('#suggestions').innerText()) && await page.locator('#suggestions input[name=Pick]').count() === 1, 'a proposed relationship is shown, a made-up one is not');
    await Promise.all([page.waitForNavigation(), page.click('#suggestions button')]);
    check(await page.locator('.bi-model path').count() === 3 && await page.locator('.bi-model rect').count() === 4, 'the proposed relationship is in the model');
    reply = () => ({ relationships: [] });
    await Promise.all([page.waitForNavigation(), page.click('form[action*="handler=Suggest"] button')]);
    check((await page.locator('main').innerText()).includes('nichts gefunden'), 'no proposal says so');

    // The types of the columns after an import: shown first, changed only when somebody says so.
    reply = sent => ({ columns: [{ column: sent.catalog.find(x => x.name === 'Belege').id, type: 'Text', notation: 'Automatic' }, { column: sent.catalog.find(x => x.name === 'Filiale').id, type: 'Date' }] });
    await page.goto(URL_ + importPage);
    await page.click('main a[href$="/columns"]');
    await Promise.all([page.waitForNavigation(), page.click('form[action*="handler=Suggest"] button')]);
    const types = await page.locator('#suggestions').innerText();
    check(types.includes('Belege') && !types.includes('Filiale'), 'a better type is proposed for a column, one that does not fit its values is not');
    if (SHOTS) await page.screenshot({ path: path.join(SHOTS, 'columns-proposed-de-1440-light.png') });
    await page.click('#suggestions a');
    check(await page.locator('#suggestions').count() === 0 && /Belege\s+Kommazahl/.test(await page.locator('main').innerText()), 'thrown away means nothing has changed');

    const boards = await dashboards({ URL_, SHOTS, open, page, second, check, submit, ai: answer => { reply = answer; }, measureId, columnId });

    const shared = await sharing({ URL_, SHOTS, browser, open, board: boards.board, page, listen, check, submit, pick, tour, invited });

    const reported = await reports({ URL_, SHOTS, open, board: boards.board, page, check, submit, pick, mails });
    const alarmed = await alarms({ URL_, SHOTS, open, number: months.replace(/&d=[^&]*/, ''), page, check, submit, pick, mails });
    await words({ URL_, SHOTS, open, board: boards.board, page, check, submit, ai: answer => { reply = answer; }, mails, report: reported.report, alarm: alarmed.alarm, importPage });

    const connected = await apps({ URL_, SHOTS, page, check, submit });
    const stored = await drive({ URL_, SHOTS, page, check, submit, ...connected.share });
    const pinned = await home({ URL_, SHOTS, page, check, submit, pick, ...connected.share });
    const asking = await tools({ URL_, SHOTS, page, check, submit, ...connected.share });

    const all = [...boards.maker, ...shared.maker, ...reported.maker, ...alarmed.maker, ...connected.maker, ...stored.maker, ...pinned.maker, ...asking.maker, ['explore-asked', asked], ['explore-empty', `${open}/explore`], ['explore-number', months.replace(/&d=[^&]*/, '')], ['explore-months', months], ['explore-compared', compared], ['explore-regions', regions], ['explore-filtered', filtered], ['explore-two', two], ['explore-pie', `${regions}&g=pie`], ['explore-wrong', `${open}/explore?m=999`],
      ['model', `${open}/model`], ['relationship', relationship], ['relationship-new', `${open}/model/new`], ['measures', `${open}/measures`], ['measure', measure], ['measure-new', `${open}/measures/new`], ['rights', `${open}/rights`], ['right', right], ['right-new', `${open}/rights/new`],
      ['calculated', calculated], ['calculated-edit', calculatedEdit], ['calculated-new', `${open}/tables/calculated/new`], ['formula-column', calculatedColumn],
      ['own', own], ['own-columns', `${own}/columns`], ['own-column-new', `${own}/columns/new`], ['row', row], ['row-new', `${own}/rows/new`], ['calendar', calendar], ['calendar-settings', `${calendar}/settings`],
      ['own-new', `${open}/tables/new`], ['calendar-new', `${open}/tables/calendar`], ['tables', `${open}/tables`], ['table', table], ['table-columns', `${table}/columns`], ['column', column], ['table-settings', `${table}/settings`], ['table-file', `${open}/tables/file`],
      ['imports', `${open}/imports`], ['import', importPage], ['import-edit', `${importPage}/edit`], ['import-new', `${open}/imports/new/edit`], ['import-database', `${open}/imports/new/edit?from=${database.split('/').pop()}`],
      ['sources', `${open}/sources`], ['source-new', `${open}/sources/new`], ['source', database], ['start', '/'], ['workspaces', '/workspaces'], ['workspace-new', '/workspaces/new'], ['workspace', open], ['workspace-settings', `${open}/settings`],
      ['access', `${open}/access`], ['access-new', `${open}/access/new`], ['access-edit', line], ['people', '/admin/people'], ['person', '/admin/people/2'], ['person-self', '/admin/people/1'], ['invite', '/admin/people/invite'],
      ['groups', '/admin/groups'], ['group', group], ['connections', '/admin/connections'], ['ai', '/admin/ai'], ['ai-provider', '/admin/ai/provider'], ['ai-log', '/admin/ai/log'], ['ai-run', run], ['system', '/admin/system'],
      ['account', '/account'], ['password', '/account/password'], ['two-factor', '/account/two-factor'], ['sessions', '/account/sessions'], ['about', '/about'], ['not-found', '/gibt-es-nicht', 404]];
    for (const lang of ['de', 'en']) {
      await language(page, lang);
      await tour(ada, 'admin', lang, all);
      await language(second, lang);
      await tour(berta, 'second', lang, [...boards.reader, ...alarmed.reader, ['reader-start', '/'], ['reader-workspace', open], ['reader-explore', regions], ['reader-asked', asked], ['reader-tables', `${open}/tables`], ['reader-table', table], ['reader-own', own], ['reader-columns', `${table}/columns`], ['reader-denied', '/admin/people', 403]]);
      await language(shared.page, lang);
      await tour(shared.cora, 'third', lang, shared.third);
      await tour(shared.guests.context, 'link', 'de', lang === 'de' ? shared.guests.pages : []);
      await tour(lang === 'de' ? guest : guestEn, 'link', lang, shared.locked);
      await tour(lang === 'de' ? guest : guestEn, 'guest', lang, [['login', '/login']]);
    }
    await shared.end();
    await language(page, 'de');
    await connected.withdraw();
    await stored.withdraw();
    pinned.withdraw();

    // The second factor: set it up, sign in with it.
    await language(second, 'de');
    await second.setViewportSize({ width: 1440, height: 900 });
    await second.goto(URL_ + '/account/two-factor?setup=true');
    if (SHOTS) await second.screenshot({ path: path.join(SHOTS, 'two-factor-setup-de-1440-light.png'), fullPage: true });
    const key = await second.locator('.mat-mono.bi-link').innerText();
    await second.fill('input[type=password]', SECOND.password);
    await second.click('.mat-otp__boxes input');
    await second.keyboard.type(code(key), { delay: 20 });
    if (await second.locator('#codes').count() === 0) await submit(second);
    check(await second.locator('#codes').count() === 1, 'the second factor is set up and gives recovery codes');
    const recovery = (await second.locator('#codes').innerText()).trim().split(/\s+/)[0];
    if (SHOTS) await second.screenshot({ path: path.join(SHOTS, 'two-factor-codes-de-1440-light.png'), fullPage: true });
    await berta.clearCookies();
    await second.goto(URL_ + '/login');
    await second.fill('[name=Email]', SECOND.email);
    await second.fill('input[type=password]', SECOND.password);
    await submit(second);
    check(new URL(second.url()).pathname === '/login/code', 'the sign-in asks for the code');
    await tour(berta, 'second', 'de', [['login-code', '/login/code'], ['login-recovery', '/login/code?recovery=true']]);
    await second.goto(URL_ + '/login/code?recovery=true');
    await second.fill('[name=Code]', recovery);
    await submit(second);
    check(new URL(second.url()).pathname === '/', 'a recovery code signs in');

    // The group page shows who is in it, and the way to the own account is in the menu of the name.
    await page.goto(URL_ + group);
    check((await page.locator('.mat-picker__value').innerText()).includes(SECOND.name), 'the group shows its person');
    check(await page.locator('#user-menu a[href="/account"]').count() === 1, 'the menu leads to the own account');

    // The menu on a phone.
    await language(page, 'de');
    await page.setViewportSize({ width: 390, height: 844 });
    await page.goto(URL_ + open);
    await page.click('[data-nav-toggle]');
    await page.waitForTimeout(400);
    check(await page.locator('.mat-nav__item').first().isVisible(), 'the menu opens on a phone');
    if (SHOTS) await page.screenshot({ path: path.join(SHOTS, 'menu-de-390-light.png') });
  } catch (e) {
    problems.push('stopped: ' + e.stack);
    if (SHOTS) for (const [i, open] of [...ada.pages(), ...berta.pages()].entries()) await open.screenshot({ path: path.join(SHOTS, `stopped-${i}.png`) }).catch(() => {}); // what went wrong before counts
  } finally {
    await browser.close();
    mails?.close();
    ai.close();
  }

  const lines = [...new Set(problems)];
  console.log(`\n${checks} checks, ${lines.length} problems`);
  for (const text of lines) console.log(' - ' + text);
  process.exit(lines.length ? 1 : 0);
})();
