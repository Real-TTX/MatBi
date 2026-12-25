/* The walk through alarms: made from a view in "Explore", it goes off for two people with their own numbers and ends for one of them. Called by flow.js, only with MATBI_SMTP. */
const path = require('path');

module.exports = async function alarms({ URL_, SHOTS, open, number, page, check, submit, pick, mails }) {
  if (!mails) { return { maker: [['alarms-empty', `${open}/alarms`]], reader: [] }; }
  const shot = async name => { if (SHOTS) await page.screenshot({ path: path.join(SHOTS, `${name}.png`), fullPage: true }); };
  const text = () => page.locator('main').innerText();
  const got = who => mails.to(`${who}@example.com`).filter(x => x.subject.startsWith('Alarm'));
  const wait = async (who, count) => { for (let i = 0; i < 400 && got(who).length < count; i++) { await page.waitForTimeout(100); } return got(who)[count - 1]; };

  await page.goto(`${URL_}${open}/alarms`);
  check((await text()).includes('Noch keine Alarme'), 'there is no alarm yet');
  await page.goto(URL_ + number);
  await Promise.all([page.waitForNavigation(), page.click('main a[href*="/alarms/new/edit"]')]);
  await page.fill('[name=Name]', 'Umsatz im Blick');
  await page.click('form.mat-form button[type=submit].mat-btn--primary');
  await page.waitForTimeout(300);
  check(page.url().includes('/alarms/new/edit') && await page.locator('[name=Limit]:invalid').count() === 1, 'an alarm needs a limit');
  await page.fill('[name=Limit]', '200000');
  await pick(page, 'Who', 'Berta');
  await shot('alarm-filled-de-1440-light');
  await submit(page);
  const alarm = new URL(page.url()).pathname;
  check(/\/alarms\/\d+$/.test(alarm) && (await text()).includes('über 200.000'), 'an alarm says what it waits for');
  const [mine, berta] = [await wait('admin', 1), await wait('berta', 1)];
  check(mine?.html.includes('334.408,50') && mine.subject === 'Alarm: Umsatz im Blick', 'it goes off by mail');
  check(berta?.html.includes('222.498') && !berta.html.includes('334.408'), 'a person with a rule on rows hears their own number');
  await page.goto(URL_ + alarm);
  check((await text()).includes('Ausgelöst') && (await text()).includes('334.408,50') && !(await text()).includes('222.498'), 'the page shows the own number and nobody else’s');
  await page.goto(URL_ + '/');
  check((await text()).includes('Umsatz im Blick'), 'the start page shows what has gone off');

  await page.goto(`${URL_}${alarm}/edit`);
  check(await page.inputValue('[name=Limit]') === '200000', 'the form shows the limit');
  await page.fill('[name=Limit]', '300000');
  await submit(page);
  const over = await wait('berta', 2);
  check(over?.subject === 'Alarm vorbei: Umsatz im Blick', 'it is over for the one below the new limit');
  await page.waitForTimeout(1500);
  check(got('admin').length === 1, 'and says nothing new to the other');
  return {
    alarm,
    maker: [['alarms', `${open}/alarms`], ['alarm', alarm], ['alarm-edit', `${alarm}/edit`], ['alarm-new', `${open}/alarms/new/edit`]],
    reader: [['reader-alarms', `${open}/alarms`], ['reader-alarm', alarm]],
  };
};
