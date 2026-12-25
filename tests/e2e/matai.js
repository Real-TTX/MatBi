// Part of together.js: a real MatAi on this computer (its model is the stub of its own repository, which calls the tool a message names). Its administrator gives an agent the tools of MatBi, a person
// connects their account through the chat and asks "Umsatz je Kunde in diesem Jahr" there, and an automation asks the same as its owner.
'use strict';
const { release, values } = require('./tools.js');

module.exports = async function matai({ AI, STUB, URL_, open, page, ai, submit, check, shot, account }) {
  const save = () => Promise.all([ai.waitForNavigation(), ai.click('.mat-btn-row button.mat-btn--primary')]);
  const idOf = async (list, text) => {
    await ai.goto(`${AI}/${list}?q=${encodeURIComponent(text)}`);
    return Number(new URL(await ai.locator(`a[href*="/${list}/Edit?id="]`).first().getAttribute('href'), AI).searchParams.get('id'));
  };

  // MatAi: a provider, a virtual model and an agent that may use MatBi
  await ai.goto(AI + '/Account/Login?local=1');
  await ai.fill('[name="Input.Username"]', account.email);
  await ai.fill('[name="Input.Password"]', account.password);
  await Promise.all([ai.waitForNavigation(), ai.click('button[type=submit]')]);
  await ai.goto(AI + '/Profiles/Edit');
  await ai.fill('[name="Input.Name"]', 'Stub');
  await ai.selectOption('[name="Input.Kind"]', 'OpenAiCompatible');
  await ai.fill('[name="Input.BaseUrl"]', STUB + '/v1');
  await save();
  const profile = await idOf('Profiles', 'Stub');
  await ai.goto(AI + '/Models/Edit');
  await ai.fill('[name="Input.Name"]', 'zahlen');
  if (await ai.locator('.ai-routes .ai-route').count() === 0) await ai.click('[data-route-add]');
  const row = ai.locator('.ai-routes .ai-route').first();
  await row.locator('select[name$=".ProfileId"]').selectOption(String(profile));
  await row.locator('[data-model-pick] option[value="qwen2.5:7b"]').waitFor({ state: 'attached' });
  await row.locator('[data-model-pick]').selectOption('qwen2.5:7b');
  await save();
  await ai.goto(AI + '/Agents/Edit');
  await ai.fill('[name="Input.Name"]', 'auswerter');
  await ai.fill('[name="Input.Description"]', 'Beantwortet Fragen nach Kennzahlen');
  await ai.selectOption('[name="Input.VirtualModel"]', 'zahlen');
  await ai.locator('label.mat-check', { hasText: 'matbi' }).locator('input').check();
  await save();
  const agent = await idOf('Agents', 'auswerter');

  /** Says something in a new conversation; the answer is what the tool has answered. */
  const say = async (text, approve) => {
    await ai.goto(`${AI}/Chat?agent=${agent}`);
    await ai.fill('.ai-composer textarea', text);
    await ai.click('[data-send]');
    if (approve) {
      await ai.locator('.ai-approval [data-decide="approve"]').waitFor({ timeout: 20000 });
      await ai.click('.ai-approval [data-decide="approve"]');
    }

    const body = ai.locator('.ai-msg--assistant .ai-msg__body', { hasText: 'The tool answered' }).last();
    await body.waitFor({ timeout: 30000 });
    await ai.waitForLoadState('networkidle');
    return (await body.innerText()).replace(/^[\s\S]*?The tool answered: /, '').trim();
  };

  // MatBi: released measures, and an account MatAi does not know yet
  const measures = {};
  await page.goto(`${URL_}${open}/measures`);
  for (const link of await page.locator('main td a[href*="/measures/"]').all()) measures[(await link.innerText()).trim()] = await link.getAttribute('href');
  await values({ URL_, open, page, submit });
  for (const name of ['Umsatz', 'Umsatz brutto']) await release({ URL_, page, submit, measure: measures[name] });
  const workspace = Number(/\/w\/(\d+)/.exec(open)[1]);
  const stranger = await say(`tool: matbi__list_measures {"workspace":${workspace}}`);
  check(stranger.includes('/account/matai') && !stranger.includes('Umsatz'), 'MatAi gets no answer for a person MatBi does not know');
  await page.goto(URL_ + '/account/matai');
  await Promise.all([page.waitForNavigation(), page.click('main form button[type=submit].mat-btn--primary')]);
  const code = (await page.locator('#code').innerText()).trim();
  check((await say(`tool: matbi__connect_account {"code":"${code}"}`, true)).includes('Ada Admin'), 'the code connects the account, after the person has approved it in the chat');

  const list = JSON.parse(await say(`tool: matbi__list_measures {"workspace":${workspace}}`)).workspaces[0];
  check(list.measures.map(x => x.name).sort().join() === 'Umsatz,Umsatz brutto', 'the chat sees exactly the two released measures');
  const id = name => list.measures.find(x => x.name === name).id;
  const customer = list.tables.find(x => x.name === 'Kunden').columns.find(x => x.name === 'Kunde').id;
  const ask = { workspace, measures: [id('Umsatz'), id('Umsatz brutto')], by: [{ column: customer }], period: { kind: 'thisYear', column: list.tables.find(x => x.name === 'Rechnungen').columns.find(x => x.name === 'Datum').id }, limit: 200 };
  const question = `tool: matbi__query_measures ${JSON.stringify(ask)}`;
  const answer = JSON.parse(await say(question));
  await shot(ai, 'matai-chat');

  // the same as an automation: it runs as its owner
  await ai.goto(AI + '/Automations/Edit');
  await ai.fill('[name="Input.Name"]', 'umsatz');
  await ai.selectOption('[name="Input.AgentId"]', String(agent));
  await ai.fill('[name="Input.Task"]', question);
  await save();
  await ai.goto(AI + '/Automations?q=umsatz');
  await Promise.all([ai.waitForURL(/\/Automations\/Run\?id=/), ai.click('button[formaction*="handler=Run"]')]);
  for (let i = 0; i < 30 && !/^(Done|Failed)/.test((await ai.locator('.mat-card__head .mat-pill').first().innerText()).trim()); i++) { await ai.waitForTimeout(1000); await ai.reload({ waitUntil: 'networkidle' }); }
  const report = await ai.locator('main').innerText();
  const of = name => answer.rows.find(x => x.by[0] === name)?.shown;
  check(answer.rows.every(x => report.includes(x.shown[0])), 'an automation gets the same numbers, as its owner');

  await page.goto(`${URL_}/admin/ai/log`);
  const log = await page.locator('main').innerText();
  check(log.includes('Frage aus MatAi') && log.includes('Unbekannt'), 'the log of MatBi has the questions, also the one of nobody');
  await shot(page, 'matai-log');
  return { calculated: answer.calculated, total: answer.total.shown, of, link: answer.link };
};
