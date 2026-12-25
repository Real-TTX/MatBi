// Part of the walk through MatBi (flow.js): key figures on the own start page and for everybody in MatOS. With MATBI_API_KEY it asks like the home screen of MatOS, with MATBI_NOTIFY (a port) it
// is its notification centre too; MatBi needs MAT_API_KEY, MATOS_NOTIFY_URL and MATOS_NOTIFY_TOKEN for that.
'use strict';
const http = require('http');
const path = require('path');

module.exports = async function home({ URL_, SHOTS, page, check, submit, pick, kasse }) {
  const { open, board } = kasse, key = process.env.MATBI_API_KEY, port = Number(process.env.MATBI_NOTIFY || 0);
  const told = [];
  const centre = port ? http.createServer((q, a) => { let text = ''; q.on('data', x => { text += x; }); q.on('end', () => { told.push({ at: q.url, token: q.headers.authorization, ...JSON.parse(text) }); a.writeHead(202, { 'Content-Type': 'application/json' }).end('{"people":1,"created":1,"merged":0}'); }); }).listen(port, '127.0.0.1') : null;
  const ask = async (id, language) => (await (await fetch(`${URL_}/api/widgets/${id}`, { headers: { 'X-Api-Key': key, 'Accept-Language': language } })).json()).items;

  await page.goto(URL_ + board);
  await Promise.all([page.waitForNavigation(), page.click(`a[href="${board}/home"]`)]);
  await pick(page, 'Mine', 'In diesem Jahr');
  await pick(page, 'Mine', 'Das ganze Dashboard');
  await pick(page, 'Everyone', 'In diesem Jahr');
  if (SHOTS) await page.screenshot({ path: path.join(SHOTS, 'home-pin-de-1440-light.png') });
  await submit(page);
  check(new URL(page.url()).pathname === board, 'key figures are put on the start page');
  const number = (await page.locator('.bi-number__value').first().innerText()).trim();
  await page.goto(URL_ + '/');
  const cards = page.locator('.bi-home__one');
  check(await cards.count() === 2 && (await page.locator('.bi-home').innerText()).includes(number) && await cards.first().getAttribute('href') === board, `the start page shows the number of the dashboard (${number})`);
  if (SHOTS) await page.locator('.bi-home').screenshot({ path: path.join(SHOTS, 'home-numbers-de.png') });

  if (key) {
    const lines = await ask('numbers', 'de-DE');
    check(lines.length === 1 && lines[0].subtitle.startsWith(number) && lines[0].url === board && lines[0].level === 'ok', 'the home screen of MatOS gets the released number');
    check((await ask('numbers', 'en'))[0].subtitle !== lines[0].subtitle, 'in the language it asks for');
    check((await ask('mine', 'de-DE')).length === 0, 'and never the own numbers of a person');
  }

  if (centre) {
    await page.goto(`${URL_}${open}/measures`);
    const measure = /measures\/(\d+)/.exec(await page.locator('main a[href*="/measures/"]', { hasText: 'Einnahmen' }).first().getAttribute('href'))[1];
    await page.goto(`${URL_}${open}/alarms/new/edit?m=${measure}`);
    await page.fill('[name=Name]', 'Kasse klingelt');
    await page.fill('[name=Limit]', '1');
    await submit(page);
    const rang = () => told.find(x => x.title === 'Alarm: Kasse klingelt'), over = () => told.find(x => x.at === '/api/notify/resolve' && x.key === rang()?.key); // alarms of the parts before ring there too
    for (let i = 0; i < 60 && !rang(); i++) await page.waitForTimeout(500);
    check(rang()?.audience === 'person' && rang().to === 'admin@example.com' && rang().at === '/api/notify' && rang().severity === 'warning', 'an alarm goes to the notification centre of MatOS');
    await page.goto(`${URL_}${new URL(page.url()).pathname}/edit`);
    await page.fill('[name=Limit]', '900000000');
    await submit(page);
    for (let i = 0; i < 60 && !over(); i++) await page.waitForTimeout(500);
    check(!!over(), 'and is over there when it is over here');
  }

  return { maker: [['home-pin', `${board}/home`], ['home', '/']], withdraw: () => centre?.close() };
};
