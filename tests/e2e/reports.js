/* The walk through reports by mail: set up from a dashboard, sent to oneself, then to everybody by the plan. Called by flow.js, only with MATBI_SMTP. */
const path = require('path');
const fs = require('fs');
const { idle } = require('./dashboards.js');

module.exports = async function reports({ URL_, SHOTS, open, board, page, check, submit, pick, mails }) {
  if (!mails) { return { maker: [['reports-empty', `${open}/reports`]] }; }
  const shot = async name => { if (SHOTS) await page.screenshot({ path: path.join(SHOTS, `${name}.png`), fullPage: true }); };

  const got = who => mails.to(`${who}@example.com`).filter(x => x.files.length); // an invitation has none

  await page.goto(`${URL_}${open}/reports`);
  check((await page.locator('main').innerText()).includes('Noch kein Bericht'), 'there is no report yet');
  await page.goto(URL_ + board);
  await idle(page);
  await page.click('[data-menu-toggle=bi-pdf]');
  await shot('board-take-de-1440-light');
  await Promise.all([page.waitForNavigation(), page.click('[data-report]')]);
  await page.fill('[name=Name]', 'Wochenbericht');
  await pick(page, 'Who', 'Berta');
  await pick(page, 'Who', 'Cora');
  await page.fill('[name=Addresses]', 'extern@example.com');
  await page.locator('label', { has: page.locator('input[name=Csv][type=checkbox]') }).first().click();
  await shot('report-filled-de-1440-light');
  await submit(page);
  const report = new URL(page.url()).pathname, text = () => page.locator('main').innerText();
  check(/\/reports\/\d+$/.test(report) && (await text()).includes('Montag um 07:00') && (await text()).includes('extern@example.com'), 'a report says when it goes to whom');

  await Promise.all([page.waitForNavigation(), page.click('button[formaction*="handler=Send"]')]);
  await mails.next('admin@example.com');
  const mine = got('admin')[0];
  check(mine?.html.includes('334.408,50') && mine.files[0]?.bytes.subarray(0, 5).toString() === '%PDF-', 'sent to oneself: the key figures in the mail and the dashboard as PDF');
  check(mine.files.length === 2 && mine.files[1].bytes.subarray(0, 2).toString() === 'PK' && mine.html.includes('PDF und CSV'), 'and its tables as CSV');
  check(!got('berta').length, 'nobody else gets that mail');
  if (SHOTS) {
    fs.writeFileSync(path.join(SHOTS, 'report.pdf'), mine.files[0].bytes);
    fs.writeFileSync(path.join(SHOTS, 'mail.html'), mine.html);
    const view = await page.context().newPage();
    await view.setViewportSize({ width: 820, height: 600 });
    await view.setContent(mine.html);
    await view.screenshot({ path: path.join(SHOTS, 'mail-de-820-light.png'), fullPage: true });
    await view.close();
  }

  // By the plan: the next full minute that is at least half a minute away, as the clock in Berlin says.
  await page.goto(`${URL_}${report}/edit`);
  const at = new Intl.DateTimeFormat('de-DE', { timeZone: 'Europe/Berlin', hour: '2-digit', minute: '2-digit' }).format(new Date(Date.now() + 90000));
  await page.selectOption('select[name=Schedule]', 'Daily').catch(() => pick(page, 'Schedule', 'Täglich'));
  await page.locator('[name=TimeOfDay]').evaluate((e, value) => { e.value = value; e.dispatchEvent(new Event('change', { bubbles: true })); }, at);
  await submit(page);
  check((await text()).includes(`Täglich um ${at}`), 'the plan is changed');
  for (let i = 0; i < 1500 && !(got('berta').length && got('extern').length && got('cora').length); i++) { await page.waitForTimeout(100); }
  const [berta, cora, extern] = ['berta', 'cora', 'extern'].map(x => got(x)[0]);
  check(berta?.html.includes('222.498') && !berta.html.includes('334.408'), 'a person with a rule on rows gets their own numbers');
  check(!!cora && !/\d{3}\.\d{3}/.test(cora.html), 'a person who sees no rows gets no numbers');
  check(!!extern && !/\d{3}\.\d{3}/.test(extern.html) && !extern.html.includes('/w/'), 'an address without an account gets no numbers of tables with rights and no way into the app');
  await page.waitForTimeout(1500);
  await page.goto(URL_ + report);
  check(/3 gesendet|4 gesendet/.test(await text()), 'the history says how many were sent');
  const run = await page.locator(`main a[href^="${report}/runs/"]`).first().getAttribute('href');
  await page.goto(URL_ + run);
  check((await text()).includes('Ohne Konto') && (await text()).includes('Berta Beispiel'), 'a run names everybody who got it');
  return {
    report,
    maker: [['reports', `${open}/reports`], ['report', report], ['report-run', run], ['report-edit', `${report}/edit`], ['report-new', `${open}/reports/new/edit`]],
  };
};
