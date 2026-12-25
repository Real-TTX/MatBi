// Part of the walk through MatBi (flow.js): MatDrive is connected with an approval, a file and a folder of it are loaded, a dashboard and a report are stored there.
'use strict';
const path = require('path');
const fakedrive = require('./fakedrive.js');

/** Connects the drive of the person. approve gets the address of its page. Afterwards the page is the one it came from. */
async function connect({ URL_, SHOTS, page, submit, address, approve, from }) {
  await page.goto(URL_ + from);
  await page.locator('main a[href^="/account/drive"]').first().click();
  await page.fill('[name=Url]', address);
  await submit(page);
  const code = (await page.locator('#code').innerText()).trim();
  const link = await page.locator('main a[target=_blank]').getAttribute('href');
  if (SHOTS) await page.screenshot({ path: path.join(SHOTS, 'drive-approve-de-1440-light.png') });
  const back = page.waitForURL(url => url.pathname === from, { timeout: 60000 }); // by itself, once it is approved over there
  await approve(link, code);
  await back;
  return code;
}

/** Waits for the end of a run and gives the text of the page. */
async function done(page) {
  for (let i = 0; i < 60 && await page.locator('[data-refresh="3"]').count(); i++) await page.waitForTimeout(500);
  return page.locator('main').innerText();
}

module.exports = async function drive({ URL_, SHOTS, page, check, submit, kasse }) {
  const { open, board } = kasse;
  const there = await fakedrive();
  const months = there.folder('Kassenbuch'), reports = there.folder('Berichte');
  const csv = rows => 'Tag;Laden;Betrag\n' + rows.map(x => x.join(';')).join('\n') + '\n';
  const january = there.file('2026-01.csv', csv([['01.01.2026', 'Köln', '10,50'], ['02.01.2026', 'Bonn', '20,00']]), months);
  there.file('2026-02.csv', csv([['01.02.2026', 'Köln', '30,00']]), months);
  there.file('Notiz.md', 'Nichts zum Laden', months);

  await page.goto(`${URL_}${open}/sources/new`);
  await page.click(`main a[href="${open}/sources/drive"]`);
  const code = await connect({ URL_, SHOTS, page, submit, address: there.address, approve: link => fetch(link), from: `${open}/sources/drive` });
  check(code === there.code && there.said.app === 'matbi', 'MatDrive is connected with an approval, and the way leads back to the choice');
  await page.locator('.bi-drive a', { hasText: 'Kassenbuch' }).click();
  await page.locator('.bi-drive li').nth(2).waitFor();
  check(await page.locator('.bi-drive button').count() === 2, 'a folder shows what it holds, and only CSV and Excel can be chosen');
  const folder = new URL(page.url());
  await Promise.all([page.waitForURL(/from=\d+/), page.locator('.bi-drive button', { hasText: '2026-01.csv' }).click()]);
  check(await page.locator('[name=Schedule]').inputValue() === 'Minutes' && (await page.locator('main').innerText()).includes('nur, wenn sie sich geändert hat'), 'a file leads to its import, which looks every few minutes');
  if (SHOTS) await page.screenshot({ path: path.join(SHOTS, 'drive-import-de-1440-light.png'), fullPage: true });
  await submit(page);
  check((await done(page)).includes('Fertig'), 'the file is loaded');
  const one = new URL(page.url()).pathname;
  const source = await page.locator(`main a[href^="${open}/sources/"]`).first().getAttribute('href');

  await page.goto(folder.href);
  await Promise.all([page.waitForURL(/from=\d+/), page.click('main form .bi-done button')]);
  await submit(page);
  await done(page);
  const all = new URL(page.url()).pathname;
  await page.locator(`main a[href^="${open}/tables/"]`).first().click();
  await page.locator('.bi-data tbody tr').first().waitFor();
  const rows = await page.locator('.bi-data').innerText();
  check(await page.locator('.bi-data tbody tr').count() === 3 && rows.includes('2026-02.csv') && rows.includes('30'), 'all files of a folder are one table that names the file of each row');

  // changed over there, loaded here
  there.change(january, csv([['01.01.2026', 'Köln', '777,00']]));
  await page.goto(URL_ + all);
  await Promise.all([page.waitForNavigation(), page.click('button[formaction*="handler=Start"]')]);
  await done(page);
  await page.locator(`main a[href^="${open}/tables/"]`).first().click();
  check((await page.locator('.bi-data').innerText()).includes('777'), 'a changed file is in the table after the next run');

  // what is on the screen goes into a folder, by the menu of the dashboard
  await page.goto(URL_ + board);
  const store = await page.locator(`a[href^="${board}/drive"]`).first().getAttribute('href');
  await page.goto(`${URL_}${store}${store.includes('?') ? '&' : '?'}folder=${reports}`);
  await submit(page);
  check(new URL(page.url()).pathname === board && (await page.locator('.mat-alert, .mat-toast').first().innerText()).includes('/Berichte/') && there.names(reports).filter(x => x.endsWith('.pdf')).length === 1, 'a dashboard is stored as PDF in MatDrive');

  // a report that is stored there as well
  await page.goto(`${URL_}${open}/reports/new/edit?dashboard=${board.split('/').at(-1)}`);
  await page.fill('[name=Name]', 'Kassenbericht');
  await submit(page);
  const report = /.*\/reports\/\d+/.exec(new URL(page.url()).pathname)[0];
  await page.goto(`${URL_}${report}/drive?folder=${reports}`);
  await submit(page);
  await Promise.all([page.waitForNavigation(), page.click('button[formaction*="handler=Store"]')]);
  const said = await done(page);
  check(said.includes('/Berichte') && said.includes('Mit den Zahlen von Ada Admin') && there.names(reports).filter(x => x.endsWith('.pdf')).length === 2, 'a report is stored in MatDrive with the numbers of the one whose drive it is');

  return { maker: [['account-drive', '/account/drive'], ['drive-renew', '/account/drive?renew=true'], ['drive-choose', folder.pathname + folder.search], ['drive-source', source], ['drive-import', one], ['drive-store', `${board}/drive?folder=${reports}`], ['drive-report', report], ['drive-report-folder', `${report}/drive`]],
    withdraw: async () => {
      there.password = null;
      await page.goto(URL_ + '/account/drive');
      check((await page.locator('main').innerText()).includes('Kein Zugriff'), 'an app password that is gone over there is said');
      await page.click('main button[data-confirm]');
      await Promise.all([page.waitForNavigation(), page.locator('dialog[open] .mat-btn--danger, .mat-modal .mat-btn--danger, [role=alertdialog] .mat-btn--danger').last().click()]);
      check(await page.locator('[name=Url]').count() === 1, 'MatDrive is disconnected');
      there.close();
    } };
};
Object.assign(module.exports, { connect, done });
