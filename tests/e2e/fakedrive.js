// A small MatDrive on this computer: the approval page, folders, files, a place to store (MatDrive docs, /api/v1/drive).
// It only plays the other side for the walk through the browser; the rules are tested in .NET (DriveTests).
'use strict';
const http = require('http');

const ROOT = '/api/v1/drive';

module.exports = async function fakedrive() {
  const drive = { password: null, code: null, approved: false, said: null, items: new Map(), next: 1 };
  const add = (name, bytes, parentId = null) => { const id = drive.next++; drive.items.set(id, { id, parentId, name, bytes, version: 1, at: new Date().toISOString() }); return id; };
  drive.folder = (name, parent) => add(name, null, parent);
  drive.file = (name, text, parent) => add(name, Buffer.from(text), parent);
  drive.change = (id, text) => { const item = drive.items.get(id); item.bytes = Buffer.from(text); item.version++; };
  drive.names = parent => [...drive.items.values()].filter(x => x.parentId === parent).map(x => x.name);
  const way = id => { const all = []; for (let at = drive.items.get(id); at; at = drive.items.get(at.parentId)) all.unshift(at); return all; };
  const show = x => ({ id: x.id, ...(x.parentId ? { parentId: x.parentId } : {}), kind: x.bytes ? 'File' : 'Folder', name: x.name, size: x.bytes?.length ?? 0, ...(x.bytes ? { eTag: `"${x.id}-${x.version}"` } : {}),
    modifiedAt: x.at, location: '/' + way(x.parentId).map(y => y.name).join('/'), isTrashed: false, ancestors: way(x.parentId).map(y => ({ id: y.id, name: y.name })) });

  const server = http.createServer((request, response) => {
    const parts = [];
    request.on('data', part => parts.push(part));
    request.on('end', () => {
      const body = Buffer.concat(parts), url = new URL(request.url, 'http://localhost');
      const say = (status, answer) => { response.statusCode = status; response.setHeader('Content-Type', 'application/json'); response.end(JSON.stringify(answer)); };
      if (url.pathname === '/link') {
        drive.approved = url.searchParams.get('code') === drive.code;
        response.setHeader('Content-Type', 'text/html; charset=utf-8');
        response.end('<!doctype html><title>MatDrive</title><h1>Erlaubt</h1>');
        return;
      }
      const at = url.pathname.startsWith(ROOT) ? url.pathname.slice(ROOT.length) : '';
      if (at === '/info') return say(200, { product: 'MatDrive', version: '1.0', deviceSignIn: true });
      if (at === '/device/start') {
        Object.assign(drive, { code: 'DRIV-1357', approved: false, said: JSON.parse(body) });
        return say(200, { deviceCode: 'device', userCode: drive.code, verificationUrl: `http://localhost:${server.address().port}/link?code=${drive.code}`, interval: 1, expiresIn: 600 });
      }
      if (at === '/device/poll') return drive.approved ? say(200, { status: 'done', email: 'ada@example.com', name: 'Ada Admin', appPassword: drive.password = 'drive-' + ++drive.next }) : say(202, { status: 'pending' });
      if (!drive.password || request.headers.authorization !== 'Basic ' + Buffer.from('ada@example.com:' + drive.password).toString('base64')) return say(401, { message: 'Sign in.' });
      const parent = Number(url.searchParams.get('parentId')) || null;
      if (parent && !drive.items.has(parent)) return say(404, { message: 'Not found.' });
      if (at === '/items') {
        const items = [...drive.items.values()].filter(x => x.parentId === parent).sort((a, b) => !!a.bytes - !!b.bytes || a.name.localeCompare(b.name));
        return say(200, { ...(parent ? { folder: show(drive.items.get(parent)) } : {}), ancestors: parent ? way(drive.items.get(parent).parentId).map(x => ({ id: x.id, name: x.name })) : [], items: items.map(show), total: items.length, offset: 0, limit: 500 });
      }
      if (at === '/files') return say(201, show(drive.items.get(add(url.searchParams.get('name'), body, parent))));
      const [, id, content] = /^\/items\/(\d+)(\/content)?$/.exec(at) || [];
      const item = drive.items.get(Number(id));
      if (!item || content && !item.bytes) return say(404, { message: 'Not found.' });
      if (!content) return say(200, show(item));
      response.end(item.bytes);
    });
  });
  await new Promise(done => server.listen(0, '127.0.0.1', done));
  return Object.assign(drive, { address: `http://localhost:${server.address().port}`, close: () => server.close() });
};
