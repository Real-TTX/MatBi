// Part of the walk through MatBi (flow.js): the tools for MatAi. The walk plays MatAi: it signs in with the key of the connection (MATBI_TOOLS_KEY, MatBi needs the same one as
// MAT_AI_TOOLS_KEY) and says for whom it asks.
'use strict';
const path = require('path');

/** Calls a tool as MatAi does and gives back whether it worked and the text of the answer. */
async function call(url, key, name, args = {}, person = null) {
  const answer = await fetch(url + '/mcp', {
    method: 'POST', body: JSON.stringify({ jsonrpc: '2.0', id: 1, method: 'tools/call', params: { name, arguments: args } }),
    headers: { 'Content-Type': 'application/json', Accept: 'application/json, text/event-stream', Authorization: 'Bearer ' + key, ...(person ? { 'X-Mat-Person': person } : {}) },
  });
  const text = await answer.text();
  if (!answer.ok) return { ok: false, status: answer.status, text };
  const { result, error } = JSON.parse(/^data: (.*)$/m.exec(text)?.[1] || text);
  return { ok: !!result && !result.isError, status: answer.status, text: error ? error.message : result.content.map(x => x.text).join('') };
}

/** Releases a measure on its page. */
async function release({ URL_, page, submit, measure, shot }) {
  await page.goto(URL_ + measure);
  await page.locator('label', { has: page.locator('input[name=ForAi][type=checkbox]') }).first().click();
  if (shot) await shot('tools-measure');
  await submit(page);
}

/** Lets the AI of a workspace see values. */
async function values({ URL_, open, page, submit }) {
  await page.goto(`${URL_}${open}/settings`);
  const field = page.locator('input[name=AiSeesValues][type=checkbox]');
  if (!await field.isChecked()) { await page.locator('label', { has: field }).first().click(); await submit(page); }
}

module.exports = async function tools({ URL_, SHOTS, page, check, submit, kasse }) {
  const { open } = kasse, key = process.env.MATBI_TOOLS_KEY;
  if (!key) return { maker: [['matai', '/account/matai']] };
  const shot = async name => { if (SHOTS) await page.screenshot({ path: path.join(SHOTS, `${name}-de-1440-light.png`), fullPage: true }); };
  const workspace = Number(/\/w\/(\d+)/.exec(open)[1]);
  await page.goto(`${URL_}${open}/measures`);
  const measure = await page.locator('main a[href*="/measures/"]', { hasText: 'Einnahmen' }).first().getAttribute('href');
  const id = Number(/measures\/(\d+)/.exec(measure)[1]);
  check((await call(URL_, key + 'x', 'list_measures')).status === 401, 'without the right key MatAi gets no tools');
  check(!(await call(URL_, key, 'list_measures', {}, '7')).ok, 'and no answer for somebody MatBi does not know');

  await page.goto(URL_ + '/account/matai');
  await Promise.all([page.waitForNavigation(), page.click('main form button[type=submit].mat-btn--primary')]);
  const code = (await page.locator('#code').innerText()).trim();
  await shot('tools-code');
  check((await call(URL_, key, 'connect_account', { code }, '7')).ok, 'the code connects the account');
  check(!(await call(URL_, key, 'query_measures', { workspace, measures: [id] }, '7')).ok, 'a measure is not released by itself');
  await values({ URL_, open, page, submit });
  await release({ URL_, page, submit, measure, shot });
  const list = JSON.parse((await call(URL_, key, 'list_measures', { workspace }, '7')).text).workspaces[0];
  check(list.measures.length === 1 && list.measures[0].id === id, 'then MatAi sees exactly that one');
  const answer = JSON.parse((await call(URL_, key, 'query_measures', { workspace, measures: [id] }, '7')).text);
  check(answer.rows.length === 1 && answer.rows[0].shown[0].length > 0 && answer.calculated.startsWith('Einnahmen'), `and gets the number with what was calculated (${answer.calculated}: ${answer.rows[0].shown[0]})`);
  if (answer.link) { // only an instance that knows its own address gives one
    await page.goto(URL_ + answer.link.replace(/^https?:\/\/[^/]+/, ''), { waitUntil: 'networkidle' });
    check((await page.locator('main').innerText()).includes(answer.rows[0].shown[0].trim()), 'the link of the answer opens the same number');
  }

  await page.goto(`${URL_}${open}/measures`);
  await shot('tools-measures');
  return { maker: [['matai', '/account/matai']] };
};
module.exports.call = call;
module.exports.release = release;
module.exports.values = values;
