/* The walk through sharing: a third person gets one dashboard and nothing else. Called by flow.js after the dashboards are there. */
const http = require('http');
const path = require('path');
const { idle } = require('./dashboards.js');

const THIRD = { name: 'Cora Kundin', email: 'cora@example.com', password: 'Start12345' };

module.exports = async function sharing({ URL_, SHOTS, browser, open, board, page, listen, check, submit, pick, tour, invited: linkOf }) {
  const shot = async (who, name) => { if (SHOTS) await who.screenshot({ path: path.join(SHOTS, `${name}.png`), fullPage: true }); };
  const german = { locale: 'de-DE', viewport: { width: 1440, height: 900 } };

  // The third person comes in by an invitation and has nothing yet.
  await page.goto(URL_ + '/admin/people/invite');
  await page.fill('[name=Name]', THIRD.name);
  await page.fill('[name=Email]', THIRD.email);
  await submit(page);
  const invited = new URL(await linkOf(page, THIRD.email)).pathname;
  const cora = await browser.newContext(german);
  const third = await cora.newPage();
  listen(third, 'third');
  await third.goto(URL_ + invited);
  await third.fill('input[type=password]', THIRD.password);
  await submit(third);
  await tour(cora, 'third', 'de', [['shared-empty', '/shared']]);

  // One dashboard for one person.
  await page.goto(URL_ + board);
  await page.click(`main a[href="${board}/share"], header a[href="${board}/share"], a[href="${board}/share"]`);
  await page.click(`main a[href="${board}/share/new"]`);
  await pick(page, 'Who', THIRD.name);
  await submit(page);
  check((await page.locator('main').innerText()).includes(THIRD.name), 'a dashboard is given to a person without the workspace');
  const line = await page.locator(`main a[href^="${board}/share/"]:not([href$="/new"])`).first().getAttribute('href');

  await third.goto(URL_ + '/');
  const start = await third.locator('body').innerText();
  check(start.includes('Verkauf') && !start.includes('Umsatz 2026'), 'the start page shows the dashboard and not the name of the workspace');
  await third.click('main a[href="/shared"]');
  await third.click(`main a[href="${board}"]`);
  await idle(third);
  const seen = await third.locator('main').innerText();
  check(seen.includes('Umsatz gesamt') && await third.locator('[data-retry]').count() === 0, 'the person looks at the dashboard');
  check(await third.locator('.mat-nav a[href^="/w/"], .mat-sidebar a[href^="/w/"]').count() === 0, 'nothing of the workspace is in the menu');
  third.expectDenied = true;
  for (const address of [open, `${open}/dashboards`, `${open}/explore`, `${open}/tables`, `${open}/measures`, `${open}/model`, `${open}/rights`, `${board}/edit`, `${board}/settings`, `${board}/versions`, `${board}/share`]) {
    const answer = await third.goto(URL_ + address);
    check([403, 404].includes(answer.status()), `${address}: refused for the third person (${answer.status()})`);
  }
  third.expectDenied = false;

  // May edit: the editor opens with what the dashboard holds.
  await page.goto(URL_ + line);
  await page.locator('label', { has: page.locator('input[name=Level][value=Edit]') }).click();
  await submit(page);
  await third.goto(`${URL_}${board}/edit`);
  await third.locator('[data-ready]').waitFor();
  await idle(third);
  check(!/Tagesumsatz|Filialen(?! im Vergleich)|Umsatzziele|Kalender/.test(await third.content()), 'the editor says no name of a table');
  await shot(third, 'editor-third-de-1440-light');

  // Files: the numbers of the maker, in German.
  await page.goto(URL_ + board);
  await idle(page);
  const take = async (press, name) => {
    const [file] = await Promise.all([page.waitForEvent('download'), press()]);
    const to = path.join(SHOTS || require('os').tmpdir(), name);
    await file.saveAs(to);
    return { name: file.suggestedFilename(), bytes: require('fs').readFileSync(to) };
  };
  const bars = page.locator('.bi-box', { hasText: 'Je Region' });
  await bars.locator('.bi-box__menu').click();
  const csv = await take(() => page.click('.mat-menu:not([hidden]) [data-file=Csv]'), 'je-region.csv');
  check(/^Verkauf - Je Region - \d{4}-\d\d-\d\d\.csv$/.test(csv.name) && csv.bytes.toString('utf8').includes('Rhein;222498'), 'a tile as CSV, with comma and umlauts as German table programs read them');
  await bars.locator('.bi-box__menu').click();
  await shot(page, 'board-files-de-1440-light');
  const excel = await take(() => page.click('.mat-menu:not([hidden]) [data-file=Excel]'), 'je-region.xlsx');
  check(excel.bytes.subarray(0, 2).toString() === 'PK', 'a tile as an Excel file');
  await page.click('[data-menu-toggle=bi-pdf]');
  await shot(page, 'board-take-de-1440-light');
  const book = await take(() => page.click('[data-book]'), 'verkauf.xlsx');
  check(book.bytes.subarray(0, 2).toString() === 'PK' && /^Verkauf - \d{4}[\d-]+\.xlsx$/.test(book.name), 'the whole dashboard as an Excel file');
  await page.click('[data-menu-toggle=bi-pdf]');
  const pdf = await take(() => page.click('[data-pdf=all]'), 'verkauf.pdf');
  check(pdf.bytes.subarray(0, 5).toString() === '%PDF-' && /^Verkauf - \d{4}/.test(pdf.name), 'the whole dashboard as PDF');

  // Links without signing in: off at first, then the administrator allows them.
  await page.goto(`${URL_}${board}/share`);
  check((await page.locator('main').innerText()).includes('ausgeschaltet') && await page.locator('a[href$="/share/links/new"]').count() === 0, 'links are off until the administrator allows them');
  await page.click('main a[href="/admin/system"]');
  await page.locator('label', { has: page.locator('[name=AllowLinks]') }).first().click();
  await submit(page);
  await page.goto(`${URL_}${board}/share`);
  await page.click('main a[href$="/share/links/new"]');
  const sentence = () => page.locator('[data-shows-text]').innerText();
  check(/keine Zahlen|nichts aus/.test(await sentence()), 'a link says in one sentence that it shows nothing of a table with rights');
  await page.fill('[name=Name]', 'Vorstand');
  await pick(page, 'Open[' + (await page.locator('[name^="Open["]').first().getAttribute('name')).match(/\d+/)[0] + ']', 'Rhein');
  await page.waitForFunction(() => /Rhein/.test(document.querySelector('[data-shows-text]').textContent));
  check(/nur Zeilen mit Region: Rhein/.test(await sentence()), 'the sentence follows what is opened');
  const site = http.createServer((request, response) => { response.setHeader('Content-Type', 'text/html'); response.end(site.page); });
  await new Promise(done => site.listen(0, '127.0.0.1', done));
  const home = `http://127.0.0.1:${site.address().port}`;
  await page.fill('[name=Sites]', home);
  await shot(page, 'share-link-filled-de-1440-light');
  await submit(page);
  const address = new URL((await page.locator('#link').innerText()).trim()), code = await page.locator('#embed').innerText();
  check(/^\/s\/[\w-]{40,}$/.test(address.pathname) && code.includes('<iframe'), 'the address is shown once, with the code to embed it');
  await shot(page, 'share-link-made-de-1440-light');

  // Somebody without an account.
  const guest = await browser.newContext(german);
  const visitor = await guest.newPage();
  listen(visitor, 'link');
  await visitor.goto(URL_ + address.pathname);
  await idle(visitor);
  const open1 = await visitor.locator('main').innerText();
  check(open1.includes('222.498') && !open1.includes('334.408') && !open1.includes('Eifel'), 'without an account only the opened region is there');
  check(await visitor.locator('a[href^="/w/"], a[href="/"]').count() === 0, 'no way from the link into the app');
  await visitor.locator('.bi-pick, [data-chart]').first().waitFor();
  await visitor.locator('.bi-box__menu').first().click();
  check(await visitor.locator('[data-all-rows]').count() === 0, 'the rows behind the numbers are closed');
  await visitor.keyboard.press('Escape');

  // In a frame: only on the site that was entered.
  site.page = `<!DOCTYPE html><html lang="de"><title>Startseite</title><body style="font-family:sans-serif;margin:24px"><h1>Unsere Zahlen</h1>${code}</body>`;
  await visitor.goto(home);
  const frame = await (await visitor.waitForSelector('iframe')).contentFrame();
  await frame.waitForSelector('[data-tile]');
  for (let i = 0; i < 100 && await frame.locator('[aria-busy=true]').count(); i++) await visitor.waitForTimeout(100);
  await visitor.waitForTimeout(500);
  check((await frame.locator('main').innerText()).includes('222.498'), 'the entered site shows the dashboard in a frame');
  await shot(visitor, 'link-embedded-de-1440-light');
  visitor.expectDenied = true;
  await visitor.goto(home.replace('127.0.0.1', 'localhost'));
  await visitor.waitForTimeout(1500);
  const refused = visitor.frames()[1];
  check(await refused.locator('[data-tile]').count().catch(() => 0) === 0, 'any other site does not');
  site.close();

  // With a password.
  await page.goto(`${URL_}${board}/share/links/new`);
  await page.fill('[name=Name]', 'Steuerberater');
  await page.locator('label', { has: page.locator('[name=Protected]') }).first().click();
  await page.fill('input[name=Password]', 'Sommer-2026-x');
  await submit(page);
  const secret = new URL((await page.locator('#link').innerText()).trim()).pathname;
  visitor.expectDenied = false;
  await visitor.goto(URL_ + secret);
  check(!(await visitor.locator('body').innerText()).includes('Verkauf'), 'before the password not even the name is there');
  await visitor.fill('input[type=password]', 'falsch');
  await submit(visitor);
  check((await visitor.locator('main').innerText()).includes('stimmt nicht'), 'a wrong password opens nothing');
  await shot(visitor, 'link-wrong-de-1440-light');
  await visitor.fill('input[type=password]', 'Sommer-2026-x');
  await submit(visitor);
  await idle(visitor);
  check((await visitor.locator('body').innerText()).includes('Verkauf'), 'the password opens it');
  await page.goto(`${URL_}${board}/share`);
  const links = page.locator(`main a[href^="${board}/share/links/"]:not([href$="/new"])`), madeLink = await links.last().getAttribute('href'), closedLink = await links.first().getAttribute('href');
  check(!(await page.locator('main').innerText()).includes('Noch nie'), 'the list says when a link was last used');

  return {
    cora,
    guests: { context: guest, pages: [['link', address.pathname], ['link-dead', '/s/' + 'x'.repeat(43), 404]] },
    locked: [['link-locked', secret]],
    page: third,
    maker: [['share-link', madeLink], ['share-link-closed', closedLink], ['share-link-new', `${board}/share/links/new`], ['share', `${board}/share`], ['share-new', `${board}/share/new`], ['share-person', line]],
    third: [['third-start', '/'], ['third-shared', '/shared'], ['third-dashboard', board], ['third-editor', `${board}/edit`], ['third-denied', open, 404]],
    end: async () => {
      // Taken away: gone at once.
      await page.goto(URL_ + line);
      await page.locator('main button.mat-btn--danger[data-confirm]').click();
      await Promise.all([page.waitForNavigation(), page.locator('dialog[open] .mat-btn--danger, .mat-modal .mat-btn--danger, [role=alertdialog] .mat-btn--danger').last().click()]);
      third.expectDenied = true;
      check((await third.goto(URL_ + board)).status() === 404, 'access taken away counts at once');

      // The administrator turns links off: gone at once, whoever has one.
      visitor.expectDenied = true;
      await page.goto(URL_ + '/admin/system');
      await page.locator('label', { has: page.locator('[name=AllowLinks]') }).first().click();
      await submit(page);
      check((await visitor.goto(URL_ + address.pathname)).status() === 404, 'switched off by the administrator every link stops');
    },
  };
};
