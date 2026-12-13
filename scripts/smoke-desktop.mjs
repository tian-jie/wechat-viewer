import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { mkdir, mkdtemp, rm, writeFile } from 'node:fs/promises';
import { get as httpGet } from 'node:http';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { createInterface } from 'node:readline';
import { DatabaseSync } from 'node:sqlite';
import { setTimeout } from 'node:timers/promises';

const binary = resolve(process.argv[2]);
const root = await mkdtemp(join(tmpdir(), 'wechat-viewer-desktop-'));
const archive = join(root, 'fixture 归档');
const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jUioAAAAASUVORK5CYII=', 'base64');

function within(promise, seconds, failure) {
  const timer = new AbortController();
  return Promise.race([
    promise,
    setTimeout(seconds * 1000, null, { signal: timer.signal }).then(() => { throw new Error(failure); }),
  ]).finally(() => timer.abort());
}

function start(path) {
  const child = spawn(binary, ['--desktop', path], {
    cwd: root,
    env: { ...process.env, Kestrel__Endpoints__Unexpected__Url: 'http://0.0.0.0:0' },
    stdio: ['pipe', 'pipe', 'inherit'],
    windowsHide: true,
  });
  const exit = once(child, 'close');
  const lines = createInterface({ input: child.stdout });
  const ready = within(new Promise((done, fail) => {
    lines.once('line', done);
    lines.once('close', () => fail(new Error('Sidecar closed stdout before reporting its status.')));
    child.once('error', fail);
  }), 30, 'No startup status from sidecar.');
  return { child, exit, ready };
}

try {
  await mkdir(join(archive, 'media'), { recursive: true });
  await writeFile(join(archive, 'media', 'photo.png'), png);
  const db = new DatabaseSync(join(archive, 'archive.db'));
  try {
    db.exec(`
      CREATE TABLE sessions(talker TEXT, name TEXT, msg_count INTEGER, last_ts INTEGER);
      CREATE TABLE media(id TEXT, status TEXT);
      CREATE TABLE messages(uid TEXT, talker TEXT, talker_name TEXT, sender TEXT, sender_name TEXT,
        is_self INTEGER, ts INTEGER, kind TEXT, text TEXT, url TEXT, quoted TEXT, media_path TEXT);
      CREATE VIRTUAL TABLE msg_fts USING fts5(text, talker_name, uid UNINDEXED, tokenize='trigram');
      INSERT INTO sessions VALUES ('demo', '示例', 1, 1700000000);
      INSERT INTO messages VALUES ('photo', 'demo', '示例', 'demo', '朋友', 0, 1700000000,
        'image', '周末集合点', '', '', 'media/photo.png');
      INSERT INTO media VALUES ('photo', 'ok');
      INSERT INTO msg_fts SELECT text, talker_name, uid FROM messages;
    `);
  } finally {
    db.close();
  }

  const { child, exit, ready } = start(archive);
  try {
    const status = await ready;
    assert.match(status, /^WV_READY http:\/\/127\.0\.0\.1:[1-9]\d*\/_desktop\/[0-9A-Fa-f]{64}$/);
    const bootstrap = new URL(status.slice('WV_READY '.length));
    const get = (path, options = {}) => fetch(new URL(path, bootstrap), {
      ...options, redirect: 'manual', signal: AbortSignal.timeout(5000),
    });
    for (const path of ['/', '/api/sessions', '/api/media/photo.png']) {
      assert.equal((await get(path)).status, 403);
    }

    const login = await get(bootstrap);
    assert.equal(login.status, 302);
    assert.equal(login.headers.get('location'), '/');
    const setCookie = login.headers.get('set-cookie');
    assert.match(setCookie, /httponly/i);
    assert.match(setCookie, /samesite=strict/i);
    const headers = { cookie: setCookie.split(';', 1)[0] };
    const bootstrapAsCookie = headers.cookie.replace(/=.*/, `=${bootstrap.pathname.split('/').at(-1)}`);
    assert.equal((await get('/api/sessions', { headers: { cookie: bootstrapAsCookie } })).status, 403);
    assert.equal((await get(bootstrap)).status, 403, 'Bootstrap must not be reusable.');
    const alternateHost = await new Promise((done, fail) => {
      httpGet(new URL('/api/sessions', bootstrap), {
        headers: { ...headers, host: `localhost:${bootstrap.port}` },
        signal: AbortSignal.timeout(5000),
      }, response => {
        response.resume();
        done(response.statusCode);
      }).on('error', fail);
    });
    assert.equal(alternateHost, 403);

    const page = await get('/', { headers });
    assert.equal(page.status, 200);
    const asset = (await page.text()).match(/src="(\/assets\/[^"]+\.js)"/)?.[1];
    assert.ok(asset, 'Missing bundled Vue entry point.');
    assert.equal((await get(asset, { headers })).status, 200);
    const sessions = await get('/api/sessions', { headers });
    assert.equal((await sessions.json())[0].name, '示例');
    const search = await get(`/api/search?q=${encodeURIComponent('周末集合')}`, { headers });
    assert.equal((await search.json()).items[0].uid, 'photo');
    const media = await get('/api/media/photo.png', { headers: { ...headers, range: 'bytes=0-7' } });
    assert.equal(media.status, 206);
    assert.deepEqual(Buffer.from(await media.arrayBuffer()), png.subarray(0, 8));
    child.stdin.end();
    assert.deepEqual(await within(exit, 8, 'Sidecar did not exit after its parent pipe closed.'), [0, null]);
  } finally {
    child.kill();
    await exit;
  }

  const missing = start(root);
  try {
    assert.match(await missing.ready, /^WV_ERROR .+archive\.db/);
    assert.deepEqual(await within(missing.exit, 8, 'Invalid archive did not exit.'), [1, null]);
  } finally {
    missing.child.kill();
    await missing.exit;
  }
  console.log('Desktop sidecar smoke tests passed.');
} finally {
  await rm(root, { recursive: true, force: true });
}
