// A small Mat app on this computer that offers its data (docs/DATA-CONTRACT.md): shops and tills, an approval page, pages of rows, changes.
// It only plays the other side for the walk through the browser; the rules are tested in .NET (AppSourceTests).
'use strict';
const http = require('http');

const ROOT = '/api/provides/data.tables';

module.exports = async function matapp() {
  const place = { clock: 1, token: null, code: null, approved: false, said: null };
  const shops = [[1, 'Köln'], [2, 'Bonn'], [3, 'Aachen']];
  const year = new Date().getFullYear();
  const receipts = new Map();
  place.set = (id, shop, date, net, valid) => receipts.set(id, { moment: ++place.clock, row: [id, shop, date, net.toFixed(2), valid] });
  for (let i = 0; i < 700; i++) {
    const day = new Date(Date.UTC(year - 1, 0, 1 + i));
    if (day.getTime() <= Date.now()) place.set(i + 1, i % 3 + 1, day.toISOString().slice(0, 10), 100 + (i * 37 % 400) / 4, i % 50 !== 0);
  }

  const words = german => ({
    version: 1, app: { id: 'tills', name: 'Mat-Kasse', version: '1.0' }, account: 'Ada Admin',
    tables: [
      { name: 'shops', label: german ? 'Läden' : 'Shops', description: german ? 'Eine Zeile je Laden' : 'One row per shop', key: 'id', columns: [{ name: 'id', label: 'Id', type: 'whole', hidden: true }, { name: 'name', label: german ? 'Laden' : 'Shop', type: 'text' }] },
      { name: 'receipts', label: german ? 'Bons' : 'Receipts', description: german ? 'Eine Zeile je Bon' : 'One row per receipt', key: 'id', columns: [{ name: 'id', label: 'Id', type: 'whole', hidden: true }, { name: 'shopId', label: 'Shop Id', type: 'whole', hidden: true },
        { name: 'date', label: german ? 'Tag' : 'Day', type: 'date' }, { name: 'net', label: german ? 'Netto' : 'Net', type: 'decimal' }, { name: 'valid', label: german ? 'Gültig' : 'Valid', type: 'yesno' }] },
    ],
    relationships: [{ from: 'receipts.shopId', to: 'shops.id' }],
    measures: [
      { id: 'takings', name: german ? 'Einnahmen' : 'Takings', description: german ? 'Netto aller gültigen Bons' : 'Net of all valid receipts', kind: 'sum', table: 'receipts', column: 'net', only: { column: 'valid', values: ['true'] }, format: 'money', currency: 'EUR' },
      { id: 'count', name: german ? 'Zahl der Bons' : 'Number of receipts', kind: 'count', table: 'receipts' }],
    dashboards: [{ id: 'takings', name: german ? 'Einnahmen' : 'Takings', filters: ['receipts.date', 'shops.name'], tiles: [
      { kind: 'number', title: german ? 'In diesem Jahr' : 'This year', measures: ['takings'], period: 'thisYear', periodColumn: 'receipts.date', compare: 'previousYear', trend: 'receipts.date', wanted: 'more' },
      { kind: 'bar', title: german ? 'Je Monat' : 'By month', measures: ['takings'], rows: [{ column: 'receipts.date', step: 'month' }] },
      { kind: 'table', title: german ? 'Je Laden' : 'By shop', measures: ['takings', 'count'], rows: [{ column: 'shops.name' }] }] }],
  });

  const server = http.createServer((request, response) => {
    let body = '';
    request.on('data', part => { body += part; });
    request.on('end', () => {
      const url = new URL(request.url, 'http://localhost');
      const say = (status, answer) => { response.statusCode = status; response.setHeader('Content-Type', 'application/json'); response.end(JSON.stringify(answer)); };
      if (url.pathname === '/link') {
        place.approved = url.searchParams.get('code') === place.code;
        response.setHeader('Content-Type', 'text/html; charset=utf-8');
        response.end('<!doctype html><title>Mat-Kasse</title><h1>Erlaubt</h1>');
        return;
      }
      const path = url.pathname.startsWith(ROOT) ? url.pathname.slice(ROOT.length) : '';
      if (path === '/info') return say(200, { contract: 'data.tables', versions: [1], app: { id: 'tills', name: 'Mat-Kasse', version: '1.0' } });
      if (path === '/device/start') {
        Object.assign(place, { code: 'KASS-2468', approved: false, said: JSON.parse(body) });
        return say(200, { deviceCode: 'device', userCode: place.code, verificationUrl: `http://localhost:${server.address().port}/link?code=${place.code}`, interval: 1, expiresIn: 600 });
      }
      if (path === '/device/poll') return place.approved ? say(200, { token: place.token = 'till-' + ++place.clock, accountName: 'Ada Admin' }) : say(428, { error: 'authorization_pending' });
      if (!place.token || request.headers.authorization !== 'Bearer ' + place.token) return say(401, { error: 'invalid_key' });
      if (path === '/v1/access') { place.token = null; return say(200, {}); }
      if (path === '/v1/schema') return say(200, words((request.headers['accept-language'] || '').startsWith('de')));
      if (path === '/v1/tables/shops/rows') return say(200, { columns: ['id', 'name'], rows: shops, state: '1', total: shops.length });
      if (path !== '/v1/tables/receipts/rows') return say(404, { error: 'not_found' });
      const since = Number(url.searchParams.get('since') || 0), after = Number(url.searchParams.get('cursor') || 0);
      const rows = [...receipts.values()].filter(x => x.moment > since && x.row[0] > after).map(x => x.row).sort((a, b) => a[0] - b[0]);
      const page = rows.slice(0, 300);
      return say(200, { columns: ['id', 'shopId', 'date', 'net', 'valid'], rows: page, gone: [], state: String(place.clock), ...(rows.length > page.length ? { next: String(page.at(-1)[0]) } : { total: receipts.size }) });
    });
  });
  await new Promise(done => server.listen(0, '127.0.0.1', done));
  return Object.assign(place, { address: `http://localhost:${server.address().port}`, year, close: () => server.close() });
};
