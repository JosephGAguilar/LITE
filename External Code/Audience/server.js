'use strict';

/**
 * server.js -- LITE audience relay
 *
 *   phones (browser, Socket.IO)  <-->  this relay  <-->  Unity (OSC over UDP)
 *
 * Serves the phone voting page, collects votes, and talks to Unity only through OSC,
 * the same protocol the camera tracker and QLab use. A browser admin page (/admin)
 * can open and close votes by hand, so the show can run even if Unity's side fails.
 *
 * Configure with environment variables (all optional):
 *   HTTP_PORT        3000       phones and the admin page connect here
 *   OSC_LISTEN_PORT  9001       Unity sends /vote/open, /vote/close, /vote/force here
 *   UNITY_HOST       127.0.0.1  where Unity is listening
 *   UNITY_PORT       9000       Unity's OSC receiver port
 *   ADMIN_KEY        lite       needed for /admin actions. CHANGE THIS for a real show.
 *   TIE_BREAK        random     or "first"
 *   PUBLIC_URL       (auto)     the address phones should open, e.g. http://192.168.1.20:3000
 */

const path = require('path');
const os = require('os');
const http = require('http');
const express = require('express');
const { Server: IOServer } = require('socket.io');
const { Client: OscClient, Server: OscServer, Message } = require('node-osc');
const QRCode = require('qrcode');
const { VoteManager } = require('./voteManager');

const cfg = {
  httpPort: parseInt(process.env.HTTP_PORT || '3000', 10),
  oscListenPort: parseInt(process.env.OSC_LISTEN_PORT || '9001', 10),
  unityHost: process.env.UNITY_HOST || '127.0.0.1',
  unityPort: parseInt(process.env.UNITY_PORT || '9000', 10),
  adminKey: process.env.ADMIN_KEY || 'lite',
  tieBreak: process.env.TIE_BREAK === 'first' ? 'first' : 'random',
  publicUrl: process.env.PUBLIC_URL || null,
};

// ---------------------------------------------------------------- helpers

function lanAddress() {
  for (const infos of Object.values(os.networkInterfaces())) {
    for (const info of infos || []) {
      if (info.family === 'IPv4' && !info.internal) return info.address;
    }
  }
  return 'localhost';
}

const joinUrl = () => cfg.publicUrl || `http://${lanAddress()}:${cfg.httpPort}/`;

/** Leading-edge throttle that still delivers the latest change (trailing call). */
function throttle(fn, ms) {
  let timer = null;
  let pending = false;
  const run = () => {
    fn();
    timer = setTimeout(() => {
      timer = null;
      if (pending) { pending = false; run(); }
    }, ms);
  };
  return () => { if (timer) pending = true; else run(); };
}

const int = (value) => ({ type: 'integer', value: Math.trunc(value) });
const str = (value) => ({ type: 'string', value: String(value) });

// ---------------------------------------------------------------- state + OSC out

const votes = new VoteManager({ tieBreak: cfg.tieBreak });
let closeTimer = null;

const oscOut = new OscClient(cfg.unityHost, cfg.unityPort);

function sendOsc(address, args = []) {
  try {
    const msg = new Message(address);
    args.forEach((a) => msg.append(a));
    const maybePromise = oscOut.send(msg);
    if (maybePromise && typeof maybePromise.catch === 'function') {
      maybePromise.catch((err) => console.error('OSC send failed:', err.message));
    }
  } catch (err) {
    console.error('OSC send failed:', err.message);
  }
}

const sendTally = () => sendOsc('/vote/tally', votes.tally().map(int));
const sendTallyThrottled = throttle(sendTally, 100);          // at most 10 per second
const sendCount = () => sendOsc('/audience/count', [int(io.engine.clientsCount)]);
const sendCountThrottled = throttle(sendCount, 500);

// ---------------------------------------------------------------- vote actions

function openVote({ prompt, options, seconds }) {
  clearTimeout(closeTimer);
  const state = votes.open({ prompt, options, seconds: Math.max(0, Math.trunc(seconds) || 0) });
  io.emit('vote:open', state);
  // Full description of the vote, so Unity can mirror it even when the admin page opened it.
  sendOsc('/vote/opened', [
    int(state.voteId), str(state.prompt), int(state.secondsLeft || 0), ...state.options.map(str),
  ]);
  sendTally();
  if (state.secondsLeft) closeTimer = setTimeout(closeVote, state.secondsLeft * 1000);
  console.log(`Vote ${state.voteId} opened: "${state.prompt}" [${state.options.join(' | ')}]`);
}

/** Close the vote. With forcedIndex, the game master calls it for that option whatever the count. */
function closeVote(forcedIndex = null) {
  const result = votes.close(forcedIndex);      // throws on a bad index, before anything changes
  clearTimeout(closeTimer);
  if (!result) return null;
  io.emit('vote:closed', votes.publicState());
  sendTally();
  sendOsc('/vote/result', [
    int(result.winnerIndex), str(result.winnerLabel), int(result.totalVotes), int(result.tie ? 1 : 0),
    int(result.forced ? 1 : 0),
  ]);
  console.log(`Vote ${result.voteId} closed: winner=${result.winnerIndex} "${result.winnerLabel}" ` +
              `counts=[${result.counts.join(',')}]${result.tie ? ' (tie)' : ''}${result.forced ? ' (called by GM)' : ''}`);
  return result;
}

function cancelVote() {
  clearTimeout(closeTimer);
  votes.cancel();
  io.emit('vote:cancelled');
  sendOsc('/vote/cancelled');
  console.log('Vote cancelled');
}

// ---------------------------------------------------------------- HTTP + Socket.IO

const app = express();
const server = http.createServer(app);
const io = new IOServer(server);

app.use(express.json());
app.use(express.static(path.join(__dirname, 'public')));

// Page to project on the LED screen before the show: scan to join.
app.get('/qr', async (req, res) => {
  const url = joinUrl();
  const svg = await QRCode.toString(url, { type: 'svg', margin: 2, errorCorrectionLevel: 'M' });
  res.type('html').send(`<!doctype html><meta charset="utf-8"><title>Join</title>
<body style="margin:0;background:#0b0b0f;color:#ddd;font-family:system-ui,sans-serif;
display:flex;flex-direction:column;align-items:center;justify-content:center;min-height:100vh">
<div style="background:#fff;padding:1.5vmin;border-radius:2vmin;width:60vmin;height:60vmin">${svg}</div>
<p style="font-size:4vmin;margin-top:3vmin">Scan to join, or open <b>${url}</b></p></body>`);
});

// The same code as a PNG, and the address as text, so Unity can show it on the LED screen.
app.get('/qr.png', async (req, res) => {
  try {
    const png = await QRCode.toBuffer(joinUrl(), { type: 'png', margin: 2, width: 512, errorCorrectionLevel: 'M' });
    res.type('png').send(png);
  } catch (err) {
    res.status(500).json({ error: err.message });
  }
});
app.get('/join.json', (req, res) => res.json({ url: joinUrl() }));

const requireKey = (req, res, next) =>
  (req.query.key === cfg.adminKey ? next() : res.status(403).json({ error: 'bad key' }));

app.get('/admin', (req, res) => res.sendFile(path.join(__dirname, 'public', 'admin.html')));

app.get('/admin/state', requireKey, (req, res) => {
  res.json({ ...votes.publicState(), counts: votes.tally(), connected: io.engine.clientsCount });
});

function adminAction(handler) {
  return (req, res) => {
    try { handler(req.body || {}); res.json({ ok: true }); }
    catch (err) { res.status(400).json({ ok: false, error: err.message }); }
  };
}
app.post('/admin/open', requireKey, adminAction((b) => openVote({
  prompt: b.prompt, options: b.options, seconds: Number(b.seconds) || 0,
})));
app.post('/admin/close', requireKey, adminAction(() => closeVote()));
app.post('/admin/force', requireKey, adminAction((b) => closeVote(Number(b.option))));
app.post('/admin/cancel', requireKey, adminAction(() => cancelVote()));

const CLIENT_ID = /^[A-Za-z0-9_-]{8,64}$/;

io.on('connection', (socket) => {
  sendCountThrottled();
  const recentVotes = [];                                      // timestamps, for a simple rate limit

  socket.on('hello', (msg, ack) => {
    const clientId = msg && msg.clientId;
    if (typeof clientId !== 'string' || !CLIENT_ID.test(clientId)) {
      if (typeof ack === 'function') ack({ error: 'bad client id' });
      return;
    }
    socket.data.clientId = clientId;
    if (typeof ack === 'function') ack(votes.snapshot(clientId));
  });

  socket.on('vote', (msg, ack) => {
    const now = Date.now();
    while (recentVotes.length && now - recentVotes[0] > 2000) recentVotes.shift();
    if (recentVotes.length >= 10) {
      if (typeof ack === 'function') ack({ ok: false, reason: 'slow-down' });
      return;
    }
    recentVotes.push(now);

    const result = votes.cast(socket.data.clientId, msg && msg.voteId, msg && msg.option);
    if (result.ok) sendTallyThrottled();
    if (typeof ack === 'function') ack(result);
  });

  socket.on('disconnect', () => sendCountThrottled());
});

// ---------------------------------------------------------------- OSC in (from Unity)

const oscIn = new OscServer(cfg.oscListenPort, '0.0.0.0', () => {
  console.log(`Listening for OSC from Unity on UDP ${cfg.oscListenPort}`);
});

oscIn.on('message', (msg) => {
  const [address, ...args] = msg;
  try {
    switch (address) {
      case '/vote/open': {
        // /vote/open <prompt:string> <seconds:int> <option:string> <option:string> ...
        const [prompt, seconds, ...options] = args;
        openVote({ prompt, seconds: Number(seconds) || 0, options: options.map(String) });
        break;
      }
      case '/vote/close':  closeVote();  break;
      case '/vote/force':  closeVote(Number(args[0])); break;   // /vote/force <option:int>
      case '/vote/cancel': cancelVote(); break;
      default: console.log(`Ignoring OSC message ${address}`);
    }
  } catch (err) {
    console.error(`Bad OSC message ${address}:`, err.message);
  }
});

// ---------------------------------------------------------------- go

server.listen(cfg.httpPort, () => {
  console.log('LITE audience relay running');
  console.log(`  Phones join at:  ${joinUrl()}`);
  console.log(`  QR code page:    http://localhost:${cfg.httpPort}/qr`);
  console.log(`  Admin page:      http://localhost:${cfg.httpPort}/admin?key=${cfg.adminKey}`);
  console.log(`  Unity out:       ${cfg.unityHost}:${cfg.unityPort} (OSC/UDP)`);
  if (cfg.adminKey === 'lite') console.log('  WARNING: ADMIN_KEY is the default. Set your own for a real show.');
});

process.on('SIGINT', () => { console.log('\nShutting down.'); process.exit(0); });
