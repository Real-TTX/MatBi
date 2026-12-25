/* The walk through the dashboards: a person makes one in the editor from tables of files, without SQL, publishes it, and a reader with fewer rights uses it. Called by flow.js. */
const path = require('path');

/** Waits until every tile has its answer. */
async function idle(page) {
  for (let i = 0; i < 150 && await page.locator('[aria-busy=true]').count(); i++) await page.waitForTimeout(100);
  await page.waitForTimeout(450); // the charts move into place
}

const tileOf = (page, title) => page.locator('[data-tile]', { has: page.locator('h2', { hasText: title }) }).first();
const textOf = async (page, title) => (await tileOf(page, title).innerText()).replace(/\s+/g, ' ');

/** Clicks a bar or point of a chart by its place in the row, where ECharts drew it. */
async function clickMark(page, title, index, series = 0) {
  const canvas = tileOf(page, title).locator('[data-chart]');
  await canvas.scrollIntoViewIfNeeded();
  const [x, y] = await canvas.evaluate((place, [index, series]) => {
    const chart = window.echarts.getInstanceByDom(place);
    const one = chart.getOption().series[series], value = one.data[index]?.value ?? one.data[index];
    const lying = chart.getOption().yAxis[0].type === 'category', number = Array.isArray(value) ? value[value.length - 1] : value;
    const at = chart.convertToPixel({ seriesIndex: series }, lying ? [number / 2, index] : [index, one.type === 'bar' ? number / 2 : number]);
    const box = chart.getDom().getBoundingClientRect();
    return [box.x + at[0], box.y + at[1]];
  }, [index, series]);
  await page.mouse.click(x, y);
  await idle(page);
}

module.exports = async function dashboards({ URL_, SHOTS, open, page, second, check, submit, ai, measureId, columnId }) {
  const shot = async (who, name, whole) => { if (SHOTS) await who.screenshot({ path: path.join(SHOTS, `${name}.png`), fullPage: !!whole }); };
  const picker = name => page.locator('form:visible .mat-picker').filter({ has: page.locator(`[name="${name}"]`) }).last();
  const choose = async (name, text, under = /./) => {
    await picker(name).locator('.mat-picker__trigger').click();
    await page.locator('[role=option]:visible', { has: page.locator('.mat-picker__name', { hasText: text }) }).filter({ hasText: under }).first().click();
    await page.keyboard.press('Escape');
    await idle(page);
  };
  const saved = () => page.locator('[data-state=saved]').waitFor({ timeout: 10000 });
  const chosen = () => page.locator('.is-chosen').boundingBox();
  const title = async text => { await page.fill('form[data-form=tile] [name=title]', text); await page.waitForTimeout(500); await idle(page); };

  // The way to the first one.
  await page.goto(`${URL_}${open}/dashboards`);
  await page.click(`main a[href="${open}/dashboards/new"]`);
  await page.fill('[name=Name]', 'Verkauf');
  await submit(page);
  await page.locator('[data-ready]').waitFor();
  const edit = new URL(page.url()).pathname, board = edit.replace('/edit', '');
  check(/\/dashboards\/\d+\/edit$/.test(edit), 'a name is enough, then the editor is open');
  await shot(page, 'editor-empty-de-1440-light');

  // Tiles by click and by dragging out of the palette. Each one starts with something useful.
  await page.click('[data-add=Number]');
  await choose('measures', /^Umsatz$/);
  await title('Umsatz gesamt');
  check((await textOf(page, 'Umsatz gesamt')).includes('334.408,50'), 'a key figure shows the real number at once');
  const from = await page.locator('[data-add=Bar]').boundingBox(), stage = await page.locator('[data-canvas]').boundingBox();
  await page.mouse.move(from.x + 30, from.y + 15);
  await page.mouse.down();
  await page.mouse.move(stage.x + 100, stage.y + 180, { steps: 8 });
  await page.mouse.move(stage.x + 60, stage.y + 220, { steps: 5 });
  await page.waitForTimeout(200);
  await shot(page, 'editor-drop-de-1440-light');
  await page.mouse.up();
  await idle(page);
  check(await page.locator('[data-canvas] [data-tile]').count() === 2, 'a tile is dragged from the palette onto the canvas');
  await choose('rows', /^Region/);
  await title('Je Region');
  await page.click('[data-add=Line]');
  await idle(page);
  await title('Verlauf');
  check(await tileOf(page, 'Verlauf').locator('canvas').count() === 1, 'a line starts with a date by itself');
  await page.click('[data-add=Table]');
  await idle(page);
  await choose('rows', /^Ort/);
  await title('Filialen im Vergleich');

  // A measure that nobody made before, from the list of the editor.
  await choose('measures', /Durchschnitt.*Belege/);
  check(/Durchschnitt/.test(await tileOf(page, 'Filialen im Vergleich').locator('thead').innerText()), 'a new measure is made from a column, without a formula');

  // Drag, resize, undo, redo, by mouse and by keyboard.
  await tileOf(page, 'Verlauf').click({ position: { x: 60, y: 20 } });
  await idle(page);
  await page.locator('.bi-ed__stage').evaluate(e => { e.scrollTop = 0; });
  await page.waitForTimeout(300);
  const before = await chosen();
  await page.mouse.move(before.x + 80, before.y + 20);
  await page.mouse.down();
  const goal = await tileOf(page, 'Umsatz gesamt').boundingBox();
  await page.mouse.move(goal.x + 90, goal.y + 30, { steps: 12 });
  await page.waitForTimeout(250);
  await shot(page, 'editor-drag-de-1440-light');
  await page.mouse.up();
  await page.waitForTimeout(400);
  const moved = await chosen();
  check(moved.x < before.x - 100 && (await tileOf(page, 'Umsatz gesamt').boundingBox()).y > goal.y + 100, 'a tile is dragged to another place, the one that was there makes room');
  await page.click('[data-do=undo]');
  await page.waitForTimeout(400);
  check(Math.abs((await chosen()).x - before.x) < 2 && Math.abs((await tileOf(page, 'Umsatz gesamt').boundingBox()).y - goal.y) < 2, 'undo brings both back');
  await page.mouse.move(before.x + before.width - 2, before.y + before.height - 2);
  await page.mouse.down();
  await page.mouse.move(before.x + before.width - 160, before.y + before.height - 80, { steps: 8 });
  await page.mouse.up();
  await page.waitForTimeout(400);
  const smaller = await chosen();
  check(smaller.width < before.width - 50 && smaller.height < before.height - 30, 'its corner changes its size');
  await page.keyboard.press('Control+z');
  await page.waitForTimeout(400);
  const again = await chosen();
  await page.keyboard.press('Control+y');
  await page.waitForTimeout(400);
  check(Math.abs(again.width - before.width) < 2 && Math.abs((await chosen()).width - smaller.width) < 2, 'undo and redo work with the keyboard too');
  await page.keyboard.press('Control+z');
  await page.waitForTimeout(400);
  await page.locator('.is-chosen').focus();
  await page.keyboard.press('Shift+ArrowLeft');
  await page.waitForTimeout(400);
  check((await chosen()).width < before.width && (await page.locator('[data-say]').innerText()).length > 0, 'the arrow keys do the same and say it');
  await page.keyboard.press('Control+z');

  await page.click('[data-add=Number]');
  await choose('measures', /^Belege$/);
  await title('Belege');

  // Filters above the tiles: a period and a list.
  for (const [column, table] of [[/^Datum$/, /Kalender/], [/^Region$/, /Filialen/]]) {
    await page.click('[data-do=filter-add]');
    await choose('newFilter', column, table);
  }
  check(await page.locator('[data-filter-id]').count() === 2, 'the dashboard has two filters');

  // A second page with a tile that will break: the relationship it needs is deleted after publishing.
  await page.click('[data-do=page-add]');
  await page.keyboard.type('Details');
  await page.waitForTimeout(300);
  await page.click('[data-add=Bar]');
  await choose('rows', /^Ort/);
  await title('Je Filiale');
  await page.click('[data-add=Bar]');
  await idle(page);
  await page.locator('[data-well=measures] [data-take]').first().click();
  await choose('measures', /^Summe Ziel/);
  await choose('rows', /^Region/);
  await title('Ziel je Region');
  check(await tileOf(page, 'Ziel je Region').locator('canvas').count() === 1, 'targets typed by hand stand beside the numbers of the file');
  await saved();
  await shot(page, 'editor-second-page-de-1440-light');

  // A third page with the kinds that are used less often.
  await page.click('[data-do=page-add]');
  await page.keyboard.type('Weitere');
  await page.waitForTimeout(300);
  await page.click('[data-add=Pivot]');
  await idle(page);
  await choose('rows', /^Ort/);
  await choose('cols', /^Datum.*Monat/, /Kalender/);
  await title('Pivot je Monat');
  await page.click('[data-add=Heat]');
  await idle(page);
  await title('Heatmap');
  await page.click('[data-add=Scatter]');
  await idle(page);
  await title('Punkte');
  await page.click('[data-add=Combo]');
  await idle(page);
  await title('Säulen mit Linie');
  await page.click('[data-add=Gauge]');
  await idle(page);
  await page.fill('form[data-form=tile] [name=target]', '400000');
  await title('Ziel erreicht');
  await page.click('[data-add=Image]');
  const png = await page.evaluate(() => {
    const canvas = Object.assign(document.createElement('canvas'), { width: 600, height: 240 }), pen = canvas.getContext('2d');
    pen.fillStyle = '#0f766e'; pen.fillRect(0, 0, 600, 240); pen.fillStyle = '#fff'; pen.font = '700 64px sans-serif'; pen.fillText('Musterladen', 90, 145);
    return canvas.toDataURL('image/png').split(',')[1];
  });
  await page.locator('[data-file]').setInputFiles({ name: 'logo.png', mimeType: 'image/png', buffer: Buffer.from(png, 'base64') });
  await page.locator('[data-canvas] [data-tile] img').waitFor();
  await page.fill('form[data-form=tile] [name=alt]', 'Logo Musterladen');
  await idle(page);
  check(await page.locator('[data-canvas] [data-tile]').count() === 6 && await page.locator('.bi-unfinished, [data-canvas] [data-retry]').count() === 0, 'pivot, heat map, scatter, combination, gauge and image are set up with a few clicks');
  const pivot = (await tileOf(page, 'Pivot je Monat').innerText()).replace(/\s+/g, ' ');
  check(/Köln/.test(pivot) && /(Jan|Feb|Mär)/.test(pivot), 'a pivot has the towns down and the months across');
  check((await textOf(page, 'Ziel erreicht')).includes('84') && await tileOf(page, 'Punkte').locator('canvas').count() === 1 && await tileOf(page, 'Säulen mit Linie').locator('canvas').count() === 1, 'the gauge knows how far it is, the charts are drawn');
  await saved();
  await shot(page, 'editor-third-page-de-1440-light');
  await page.locator('[data-page]').first().click();
  await idle(page);
  await page.locator('[data-phone] > summary').click();
  await page.locator('[data-phone-list] li', { hasText: 'Filialen im Vergleich' }).locator('button[data-step="-1"]').click();
  await page.waitForTimeout(300);
  await saved();
  await shot(page, 'editor-de-1440-light');

  // Nobody sees the draft before it is published, then the reader sees only their region.
  await second.goto(`${URL_}${open}/dashboards`);
  check(!(await second.locator('main').innerText()).includes('Verkauf'), 'a reader does not see a draft in the list');
  await Promise.all([page.waitForURL(`**${board}`), page.click('[data-do=publish]')]);
  await idle(page);
  check((await textOf(page, 'Umsatz gesamt')).includes('334.408,50') && await page.locator('[data-retry]').count() === 0, 'publishing leads to the finished dashboard');
  await second.goto(`${URL_}${open}/dashboards`);
  await second.click('main a:has-text("Verkauf")');
  await idle(second);
  const total = await textOf(second, 'Umsatz gesamt'), table = await textOf(second, 'Filialen im Vergleich');
  check(total.includes('222.498') && !total.includes('334.408'), 'the reader sees the number of their region only');
  check(table.includes('Köln') && !table.includes('Aachen') && !table.includes('334.408'), 'the table has no other region, not in its total either');
  check(await second.locator('main a[href$="/edit"]').count() === 0, 'a reader has no way into the editor');
  second.expectDenied = true;
  for (const address of [`${board}?version=draft`, edit, `${board}/settings`, `${board}/versions`]) {
    const answer = await second.goto(URL_ + address);
    check([403, 404].includes(answer.status()), `${address}: refused for the reader (${answer.status()})`);
  }
  second.expectDenied = false;

  // On a phone the tiles stand below each other, in the order the maker chose.
  await second.setViewportSize({ width: 390, height: 844 });
  await second.goto(URL_ + board);
  await idle(second);
  const places = [];
  for (const name of ['Umsatz gesamt', 'Verlauf', 'Filialen im Vergleich', 'Je Region']) places.push((await tileOf(second, name).boundingBox()).y);
  check(places.every((y, i) => !i || y > places[i - 1]), 'on a phone the tiles stand in the chosen order');
  await second.setViewportSize({ width: 1440, height: 900 });

  // A click on a bar filters the others, is shown, and is taken away again.
  await page.goto(URL_ + board);
  await idle(page);
  const names = await tileOf(page, 'Je Region').locator('[data-chart]').evaluate(e => window.echarts.getInstanceByDom(e).getOption().yAxis[0].data);
  await clickMark(page, 'Je Region', names.indexOf('Eifel'));
  const clicked = new URL(page.url()).pathname + new URL(page.url()).search;
  check((await textOf(page, 'Umsatz gesamt')).includes('111.910,50'), 'a click on a bar filters the key figure');
  check(!(await textOf(page, 'Filialen im Vergleich')).includes('Köln') && (await page.locator('[data-chips]').innerText()).includes('Eifel'), 'and the table, and it stands above the tiles');
  await shot(page, 'board-clicked-de-1440-light', true);
  await page.reload();
  await idle(page);
  check((await textOf(page, 'Umsatz gesamt')).includes('111.910,50'), 'the address keeps it');

  // The rows behind the bar, with the pages of the list.
  await clickMark(page, 'Je Region', names.indexOf('Rhein'));
  await page.locator('.bi-act button', { hasText: 'Zeilen' }).click();
  await page.locator('#bi-rows .bi-data tbody tr').first().waitFor();
  const behind = await page.locator('#bi-rows').innerText();
  check(behind.includes('120') && /Köln|Bonn/.test(behind) && !behind.includes('Aachen'), 'the rows behind a bar are those of its region');
  await page.waitForTimeout(400);
  await shot(page, 'board-rows-de-1440-light');
  await page.locator('#bi-rows [data-rows-page="2"]').click();
  await page.locator('#bi-rows [data-rows-page="3"]').waitFor();
  check((await page.locator('#bi-rows .bi-turn').innerText()).includes('2'), 'the list of rows has pages');
  await page.keyboard.press('Escape');
  await page.locator('[data-unclick]').first().click();
  await idle(page);
  check((await textOf(page, 'Umsatz gesamt')).includes('334.408,50'), 'taking it away shows everything again');

  // Deeper along the date, and back with the browser.
  await clickMark(page, 'Verlauf', 1);
  await page.locator('.bi-act button', { hasText: 'Tiefer' }).click();
  await idle(page);
  const path_ = await tileOf(page, 'Verlauf').locator('.bi-path').innerText();
  check(/Februar 2026|Feb/.test(path_), 'a month opens into its days');
  await shot(page, 'board-deeper-de-1440-light');
  const deeper = new URL(page.url()).pathname + new URL(page.url()).search;
  await tileOf(page, 'Verlauf').locator('.bi-path [data-up="0"]').click();
  await idle(page);
  check(await tileOf(page, 'Verlauf').locator('.bi-path').count() === 0, 'and goes back up');

  // The list filter above the tiles, for the reader too: only their own values.
  await second.goto(URL_ + board);
  await idle(second);
  await second.locator('[data-filter][data-kind=List] .mat-picker__trigger').click();
  await second.locator('[role=option]:visible').first().waitFor();
  const offered = await second.locator('[role=option]:visible').allInnerTexts();
  check(offered.join().includes('Rhein') && !offered.join().includes('Eifel'), 'the list of a filter has only the values of the reader');
  await second.locator('[role=option]:visible', { hasText: 'Rhein' }).click();
  await second.keyboard.press('Escape');
  await idle(second);
  check(/222\.498/.test(await textOf(second, 'Umsatz gesamt')) && /[?&]f/.test(second.url()), 'a filter works without a new page and stands in the address');

  // The table of a picture, and the large view.
  await tileOf(page, 'Je Region').locator('.bi-box__menu').click();
  await page.locator('[role=menuitem]:visible', { hasText: 'Als Tabelle' }).click();
  check((await textOf(page, 'Je Region')).includes('222.498'), 'every picture has its table');
  await tileOf(page, 'Verlauf').locator('.bi-box__menu').click();
  await page.locator('[role=menuitem]:visible', { hasText: 'Vergrößern' }).click();
  await page.waitForTimeout(700);
  check(await page.locator('#bi-large[open] canvas').count() === 1, 'a tile opens large');
  await shot(page, 'board-large-de-1440-light');
  await page.keyboard.press('Escape');

  // One tile gets no answer: it says so, and the next try brings it.
  page.expectDenied = true;
  await page.route(/tile=t1\b/, route => route.abort('aborted'));
  await page.goto(URL_ + board);
  await idle(page);
  const lost = page.locator('[data-tile=t1]');
  check(await lost.locator('[data-retry]').count() === 1 && await page.locator('[data-retry]').count() === 1, 'a tile without an answer offers another try, the others stand');
  await shot(page, 'board-lost-de-1440-light');
  await page.unroute(/tile=t1\b/);
  page.expectDenied = false;
  await lost.locator('[data-retry]').click();
  await idle(page);
  check((await lost.innerText()).includes('334.408,50'), 'and the next try brings the number');

  // One relationship is gone: the tile that needs it says so, the others stay.
  await page.goto(`${URL_}${open}/model`);
  await page.goto(URL_ + await page.locator('main a', { hasText: 'Umsatzziele' }).first().getAttribute('href'));
  await page.locator('main button.mat-btn--danger[data-confirm]').click();
  await Promise.all([page.waitForNavigation(), page.locator('dialog[open] .mat-btn--danger, [role=alertdialog] .mat-btn--danger').last().click()]);
  await page.goto(URL_ + board);
  await page.click('[data-to-page=p2], [data-to-page]:nth-child(2)');
  await idle(page);
  const broken = new URL(page.url()).pathname + new URL(page.url()).search;
  const wrong = await textOf(page, 'Ziel je Region');
  check(await tileOf(page, 'Ziel je Region').locator('[data-retry]').count() === 1 && !/\b0\b/.test(wrong) && await tileOf(page, 'Je Filiale').locator('canvas').count() === 1, 'a broken tile says it by itself, the others stand');
  await tileOf(page, 'Ziel je Region').locator('[data-retry]').click();
  await idle(page);
  check(await tileOf(page, 'Ziel je Region').locator('[data-retry]').count() === 1, 'and offers to try again');

  // The third page: the rights of the reader hold in every kind, and the image is only an image.
  await second.goto(URL_ + board);
  await second.click('[data-to-page]:nth-child(3)');
  await idle(second);
  const kinds = new URL(second.url()).pathname + new URL(second.url()).search, seen = await second.locator('main').innerText();
  check(seen.includes('Köln') && !seen.includes('Aachen') && !seen.includes('334.408') && await second.locator('[data-retry]').count() === 0, 'the pivot, the heat map and the gauge of the reader know their region only');
  check(await tileOf(second, 'Punkte').locator('[data-chart]').evaluate(e => !e.dataset.chart.includes('Aachen')) && await second.locator('main img[alt="Logo Musterladen"]').evaluate(e => e.complete && e.naturalWidth === 600), 'nor does the scatter chart carry another name, and the image is shown');

  // The favourite is stored, versions can be opened and taken back.
  await page.goto(URL_ + board);
  await Promise.all([page.waitForNavigation(), page.click('.bi-star')]);
  await page.goto(`${URL_}${open}/dashboards`);
  check(await page.locator('.bi-star.is-on, [aria-pressed=true]').count() > 0, 'a favourite stays');
  await page.goto(URL_ + edit);
  await page.locator('[data-ready]').waitFor();
  await page.click('[data-add=Text]');
  await page.fill('form[data-form=tile] [name=text]', '# Stand\nZahlen aus der Kasse, **jeden Morgen** neu.');
  await page.waitForTimeout(700);
  await saved();
  await page.goto(`${URL_}${board}/versions`);
  check((await page.locator('main').innerText()).includes('Version 1') && await page.locator('main button', { hasText: 'Verwerfen' }).count() === 1, 'the draft and the version stand side by side');
  await page.locator('main button', { hasText: 'Verwerfen' }).click();
  await Promise.all([page.waitForNavigation(), page.locator('dialog[open] .mat-btn--danger, [role=alertdialog] .mat-btn--danger').last().click()]);
  check(await page.locator('main button', { hasText: 'Verwerfen' }).count() === 0, 'the draft is thrown away after a question');

  // Two people in the same draft: the second one is asked, nothing is lost.
  await page.goto(URL_ + edit);
  await page.locator('[data-ready]').waitFor();
  const other = await page.context().newPage();
  await other.goto(URL_ + edit);
  await other.locator('[data-ready]').waitFor();
  await other.click('[data-add=Text]');
  await other.waitForTimeout(300);
  await other.locator('[data-state=saved]').waitFor({ timeout: 10000 });
  await other.close();
  page.expectDenied = true; // the refusal is an answer with 409
  await page.click('[data-add=Number]');
  await page.locator('#bi-conflict[open]').waitFor({ timeout: 10000 });
  await shot(page, 'editor-conflict-de-1440-light');
  await Promise.all([page.waitForURL(u => u.pathname !== edit), page.click('[data-do=conflict-copy]')]);
  await page.locator('[data-ready]').waitFor();
  page.expectDenied = false;
  const copy = new URL(page.url()).pathname.replace('/edit', '');
  check(copy !== board, 'a second person in the same draft: the own work becomes a copy');
  await page.goto(`${URL_}${copy}/settings`);
  await page.locator('main button.mat-btn--danger[data-confirm]').click();
  await Promise.all([page.waitForNavigation(), page.locator('dialog[open] .mat-btn--danger, [role=alertdialog] .mat-btn--danger').last().click()]);
  check((await page.locator('main').innerText()).split('Verkauf').length === 2, 'a dashboard is deleted');

  // The AI drafts one from a sentence. The person looks at it in the editor and publishes it.
  ai(sent => ({ dashboard: { name: 'Umsatz im Blick', new: [{ id: 'n1', kind: 'Count', of: sent.catalog.tables.find(x => x.name === 'Tagesumsatz').id, name: 'Kassentage' }, { id: 'n2', kind: 'Average', of: columnId(sent, 'Tagesumsatz', 'Umsatz'), name: 'Umsatz im Schnitt' }],
    tiles: [{ kind: 'Number', measures: [measureId(sent, 'Umsatz')], compare: 'PreviousPeriod', trend: columnId(sent, 'Kalender', 'Datum') }, { kind: 'Number', measures: [measureId(sent, 'Belege')] }, { kind: 'Number', measures: ['n1'] }, { kind: 'Number', measures: ['n2'] },
      { kind: 'Line', measures: [measureId(sent, 'Umsatz')], rows: [{ column: columnId(sent, 'Kalender', 'Datum'), step: 'Month' }] }, { kind: 'Ring', measures: [measureId(sent, 'Umsatz')], rows: [{ column: columnId(sent, 'Filialen', 'Region') }] },
      { kind: 'Table', title: 'Filialen', measures: [measureId(sent, 'Umsatz'), measureId(sent, 'Belege')], rows: [{ column: columnId(sent, 'Filialen', 'Ort') }] }],
    filters: [columnId(sent, 'Kalender', 'Datum'), columnId(sent, 'Filialen', 'Region')] } }));
  await page.goto(`${URL_}${open}/dashboards`);
  await page.click(`main a[href="${open}/dashboards/draft"]`);
  await page.fill('[name=Wish]', 'Umsatz und Belege je Region');
  await submit(page);
  const plan = await page.locator('main').innerText();
  check(plan.includes('Umsatz im Schnitt') && plan.includes('Durchschnitt: Tagesumsatz › Umsatz') && !plan.includes('Kassentage') && await page.locator('#draft [name=Pick]').count() === 1, 'the AI shows what it would make, nothing is saved yet');
  if (SHOTS) for (const [width, height] of [[1440, 900], [820, 1180], [390, 844]]) { await page.setViewportSize({ width, height }); await page.waitForTimeout(300); await shot(page, `dashboard-proposed-de-${width}-light`, true); }
  await page.setViewportSize({ width: 1440, height: 900 });
  const look = await page.context().newPage();
  await look.goto(`${URL_}${open}/measures`);
  check(!(await look.locator('main').innerText()).includes('Umsatz im Schnitt'), 'nor is the proposed measure');
  await look.close();
  await submit(page);
  await page.locator('[data-ready]').waitFor();
  await idle(page);
  check(/\/edit$/.test(page.url()) && await page.locator('[data-canvas] [data-tile]').count() === 7 && await page.locator('.bi-unfinished').count() === 0, 'the AI drafts a dashboard, it opens in the editor');
  check(/ 180$/.test((await textOf(page, 'Tage')).trim()), 'a count has no decimal places');
  await shot(page, 'editor-drafted-de-1440-light');
  const drafted = new URL(page.url()).pathname.replace('/edit', '');
  await second.goto(`${URL_}${open}/dashboards`);
  check(!(await second.locator('main').innerText()).includes('Umsatz im Blick'), 'a draft of the AI is only a draft');
  await Promise.all([page.waitForURL(`**${drafted}`), page.click('[data-do=publish]')]);
  await idle(page);
  check(await page.locator('[data-retry]').count() === 0, 'and the person publishes it');
  ai(() => ({ dashboard: null }));
  await page.goto(`${URL_}${open}/dashboards/draft`);
  await page.fill('[name=Wish]', 'Das Wetter');
  await submit(page);
  check((await page.locator('main').innerText()).includes('kann ich kein Dashboard machen') && await page.inputValue('[name=Wish]') === 'Das Wetter', 'a wish it cannot fulfil gets a sentence and stays in the field');

  // From a question to a tile.
  await page.goto(`${URL_}${open}/explore`);
  await Promise.all([page.waitForNavigation(), page.locator('.mat-field', { has: page.locator('[name="m"]') }).last().locator('.mat-picker__trigger').click().then(async () => { await page.locator('[role=option]:visible', { hasText: /^Umsatz/ }).first().click(); await page.keyboard.press('Escape'); })]);
  await page.click('main a[href*="/dashboards/add"]');
  const add = new URL(page.url()).pathname + new URL(page.url()).search;
  await submit(page);
  check(/\/edit/.test(page.url()), 'a view of the analysis becomes a tile');

  return {
    board,
    maker: [['dashboards', `${open}/dashboards`], ['dashboard-new', `${open}/dashboards/new`], ['dashboard-draft', `${open}/dashboards/draft`], ['dashboard-add', add], ['dashboard', board], ['dashboard-clicked', clicked], ['dashboard-deeper', deeper], ['dashboard-broken', broken], ['dashboard-kinds', kinds],
      ['dashboard-drafted', drafted], ['dashboard-older', `${board}?version=1`], ['dashboard-settings', `${board}/settings`], ['dashboard-versions', `${board}/versions`], ['editor', edit]],
    reader: [['reader-dashboards', `${open}/dashboards`], ['reader-dashboard', board], ['reader-kinds', kinds], ['reader-editor', edit, 403]],
  };
};
module.exports.idle = idle;
