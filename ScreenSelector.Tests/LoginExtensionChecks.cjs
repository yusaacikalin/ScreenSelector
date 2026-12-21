const assert = require('node:assert/strict');
const crypto = require('node:crypto');
const fs = require('node:fs');
const path = require('node:path');
const base = path.resolve(__dirname, '../ScreenSelector');
const manifest = require(path.join(base, 'LoginExtension/manifest.json'));
const id = crypto.createHash('sha256').update(Buffer.from(manifest.key, 'base64')).digest('hex').slice(0, 32)
  .replace(/./g, x => String.fromCharCode(97 + parseInt(x, 16)));
assert.ok(fs.readFileSync(path.join(base, 'LoginExtension.cs'), 'utf8').includes('chrome-extension://' + id + '/'));
assert.deepEqual(manifest.host_permissions, ['https://giris.turkiye.gov.tr/*']);
assert.deepEqual(manifest.permissions, ['nativeMessaging']);
const messages = [];
let update, click;
global.chrome = {
  action: { onClicked: { addListener: fn => click = fn }, setBadgeText() {}, setBadgeBackgroundColor() {} },
  tabs: { onUpdated: { addListener: fn => update = fn } },
  runtime: { sendNativeMessage(name, time) { messages.push([name, time]); return true; } }
};
require(path.join(base, 'LoginExtension/login.js'));
const good = 'https://giris.turkiye.gov.tr/Giris/gir?test=abc';
for (const url of [undefined, 'https://giris.turkiye.gov.tr.fake.org/Giris/', 'https://giris.turkiye.gov.tr/GirisFake',
  'https://example.org/?' + good, 'http://giris.turkiye.gov.tr/Giris/', 'https://user@giris.turkiye.gov.tr/Giris/',
  'https://giris.turkiye.gov.tr:1234/Giris/']) update(1, { status: 'complete' }, { active: true, url });
update(1, { status: 'loading' }, { active: true, url: good });
update(1, { status: 'complete' }, { active: false, url: good });
update(1, { status: 'complete' }, { active: true, incognito: true, url: good });
assert.equal(messages.length, 0);
update(1, { status: 'complete' }, { active: true, url: good });
assert.equal(messages[0][0], 'app.screenselector.login');
assert.ok(Number.isSafeInteger(messages[0][1]) && messages[0][1] > 0);
click();
assert.equal(messages[1][1], 0);
console.log('PASS: exact login page, active tab, permission scope, timestamp-only message and connection test');
