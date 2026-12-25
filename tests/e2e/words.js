/* The walk through "in words": a dashboard, an alarm and a report with a summary of the AI. Called by flow.js after the alarms. */
const path = require('path');
const { idle } = require('./dashboards.js');

module.exports = async function words({ URL_, SHOTS, open, board, page, check, submit, ai, mails, report, alarm, importPage }) {
  const shot = async (name, full = true) => { if (SHOTS) await page.screenshot({ path: path.join(SHOTS, `${name}.png`), fullPage: full }); };
  const text = () => page.locator('main').innerText();
  await page.goto(`${URL_}${open}/settings`);
  if (!await page.isChecked('[name=AiSeesValues][type=checkbox]')) {
    await page.locator('.mat-field', { has: page.locator('[name=AiSeesValues]') }).locator('label').first().click();
    await submit(page);
  }

  let sent = null;
  ai(question => { sent = question; return { summary: 'Der Umsatz liegt bei 334.408,50 €.' }; });
  await page.goto(URL_ + board);
  await idle(page);
  await page.click('form[data-summary] button');
  await page.waitForSelector('[data-summary-box]:not([hidden])');
  check((await page.locator('[data-summary-text]').innerText()).startsWith('Der Umsatz liegt bei 334.408,50'), 'a dashboard is put into words');
  check(JSON.stringify(sent).includes('334.408,50'), 'the AI got numbers MatBi has calculated');
  await shot('board-words-de-1440-light', false);
  await page.setViewportSize({ width: 390, height: 844 });
  await page.waitForTimeout(600); // the menu slides away
  await shot('board-words-de-390-light', false);
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.click('[data-summary-close]');
  check(await page.locator('[data-summary-box]').isHidden(), 'and the words go away again');

  ai(() => ({ summary: 'Der Umsatz hat sich verdoppelt.' }));
  page.expectDenied = true; // the refusal is an answer with 400
  await page.click('form[data-summary] button');
  await page.waitForSelector('.mat-toast');
  check((await page.locator('.mat-toast').last().innerText()).includes('passt nicht zu den Zahlen') && await page.locator('[data-summary-box]').isHidden(), 'words with a number that was not given are not shown');
  page.expectDenied = false;

  if (!mails) { return; }
  ai(() => ({ summary: 'Der Umsatz ist bei 334.408,50 € und über der Grenze von 300.000 €.' }));
  await page.goto(URL_ + alarm);
  await Promise.all([page.waitForNavigation(), page.click('button[formaction*="handler=Summary"]')]);
  check((await text()).includes('über der Grenze von 300.000 €.'), 'an alarm is put into words');
  await shot('alarm-words-de-1440-light');

  ai(() => ({ summary: 'Der Umsatz liegt bei 334.408,50 €.' }));
  await page.goto(`${URL_}${report}/edit`);
  for (const name of ['Summary', 'Excel']) {
    await page.locator('.mat-field', { has: page.locator(`[name=${name}]`) }).locator('label').first().click();
  }
  await submit(page);
  check((await text()).includes('Zusammenfassung der KI'), 'a report says that it brings a summary');
  const before = mails.to('admin@example.com').filter(x => x.files.length).length;
  await Promise.all([page.waitForNavigation(), page.click('button[formaction*="handler=Send"]')]);
  let mail = null;
  for (let i = 0; i < 400 && !mail; i++) { mail = mails.to('admin@example.com').filter(x => x.files.length)[before]; if (!mail) { await page.waitForTimeout(100); } }
  check(mail?.html.includes('Der Umsatz liegt bei 334.408,50') ?? false, 'and the mail has it');
  check(mail?.files.length === 3 && mail.files[1].bytes.subarray(0, 2).toString() === 'PK' && mail.html.includes('PDF, Excel und CSV'), 'and an Excel file beside the PDF');
  await page.goto(`${URL_}/admin/system`);
  await Promise.all([page.waitForNavigation(), page.click('button[formaction*="handler=Mail"]')]);
  check((await text()).includes('Testmail') && mails.to('admin@example.com').some(x => x.subject.includes('Testmail')), 'the administrator gets a test mail');
  await page.goto(`${URL_}${importPage}/edit`);
  await page.locator('label', { has: page.locator('[name=Mode][value=OnlyNew]') }).click();
  check(await page.locator('[name=KeyBy]').count() === 1, 'an import of new rows can have a key');
  await shot('import-key-de-1440-light');
  if (SHOTS && mail) {
    require('fs').writeFileSync(path.join(SHOTS, 'report-words.pdf'), mail.files[0].bytes);
    const view = await page.context().newPage();
    await view.setViewportSize({ width: 820, height: 600 });
    await view.setContent(mail.html);
    await view.screenshot({ path: path.join(SHOTS, 'mail-words-de-820-light.png'), fullPage: true });
    await view.close();
  }
};
