/* A mail server that lives in the walk and passes nothing on. The app is started with MATSMTP_HOST=127.0.0.1, MATSMTP_PORT=<MATBI_SMTP>, MATSMTP_TLS=none and MATSMTP_FROM=matbi@example.com. */
const net = require('net');

/** The text of a mail: its parts, decoded, without the attachments. */
function read(raw) {
  const [head, ...rest] = raw.split('\r\n\r\n');
  const body = rest.join('\r\n\r\n'), at = name => new RegExp(`^${name}:\\s*([\\s\\S]*?)(?=\\r\\n\\S|$)`, 'im').exec(head + '\r\n')?.[1] ?? '';
  const type = at('Content-Type'), border = /boundary="?([^";\r\n]+)/i.exec(type)?.[1];
  if (border) { return body.split(`--${border}`).slice(1, -1).flatMap(x => read(x.replace(/^\r\n/, ''))); }
  const code = at('Content-Transfer-Encoding').toLowerCase();
  const bytes = code === 'base64' ? Buffer.from(body, 'base64')
    : code === 'quoted-printable' ? Buffer.from(body.replace(/=\r\n/g, '').replace(/=([0-9A-F]{2})/g, (_, x) => String.fromCharCode(parseInt(x, 16))), 'latin1') : Buffer.from(body, 'latin1');
  return [{ type: type.split(';')[0].trim(), name: /filename\*?=(?:utf-8'')?"?([^";\r\n]+)/i.exec(at('Content-Disposition'))?.[1], bytes }];
}

module.exports = async function smtp(port) {
  const mails = [];
  const server = net.createServer(socket => {
    let left = '', data = null, to = '';
    const say = line => socket.write(line + '\r\n');
    socket.on('error', () => {});
    socket.on('data', part => {
      left += part.toString('latin1');
      for (let end; (end = left.indexOf('\r\n')) >= 0;) {
        const line = left.slice(0, end);
        left = left.slice(end + 2);
        if (data) {
          if (line !== '.') { data.push(line.startsWith('.') ? line.slice(1) : line); continue; }
          const parts = read(data.join('\r\n'));
          mails.push({ to, subject: /^Subject: (.*(?:\r?\n[ \t].*)*)/mi.exec(data.join('\n'))[1].replace(/\r?\n[ \t]/g, ' '), raw: data.join('\r\n'), html: parts.find(x => x.type === 'text/html')?.bytes.toString('utf8') ?? '', text: parts.find(x => x.type === 'text/plain')?.bytes.toString('utf8') ?? '', files: parts.filter(x => x.name) });
          data = null;
          say('250 ok');
        } else if (/^RCPT/i.test(line)) { to = /<([^>]+)>/.exec(line)[1]; say('250 ok'); } else if (/^DATA/i.test(line)) { data = []; say('354 go on'); } else if (/^QUIT/i.test(line)) { say('221 bye'); socket.end(); } else { say('250 ok'); }
      }
    });
    say('220 test');
  });
  await new Promise(done => server.listen(port, '127.0.0.1', done));
  return {
    to: address => mails.filter(x => x.to === address),
    /** Waits for the next mail to somebody. */
    async next(address, count = 1) {
      for (let i = 0; i < 300 && mails.filter(x => x.to === address).length < count; i++) { await new Promise(done => setTimeout(done, 100)); }
      return mails.filter(x => x.to === address)[count - 1];
    },
    close: () => server.close(),
  };
};
