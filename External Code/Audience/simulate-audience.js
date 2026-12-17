'use strict';

/**
 * simulate-audience.js -- load test with fake phones.
 *
 *   npm install            (installs socket.io-client as a dev dependency)
 *   npm start              (in another terminal)
 *   node simulate-audience.js [url] [phones]
 *   node simulate-audience.js http://localhost:3000 150
 *
 * Connects N fake phones. Whenever a vote opens (use the /admin page), each phone votes for a
 * random option after a random delay, and some change their mind. Watch the admin page and
 * Unity's console to see how the system behaves with a full house.
 */
const { io } = require('socket.io-client');

const url = process.argv[2] || 'http://localhost:3000';
const count = parseInt(process.argv[3] || '100', 10);

const randomId = () => Array.from({ length: 24 }, () => Math.floor(Math.random() * 16).toString(16)).join('');
let connected = 0;
let votesSent = 0;

function startPhone() {
  const clientId = randomId();
  const socket = io(url, { reconnectionDelayMax: 2000 });
  let voteId = 0;
  let optionCount = 0;

  const castLater = (delayMs) => setTimeout(() => {
    if (!socket.connected || optionCount === 0) return;
    socket.emit('vote', { voteId, option: Math.floor(Math.random() * optionCount) }, () => { votesSent += 1; });
  }, delayMs);

  socket.on('connect', () => { connected += 1; socket.emit('hello', { clientId }, () => {}); });
  socket.on('disconnect', () => { connected -= 1; });
  socket.on('vote:open', (state) => {
    voteId = state.voteId;
    optionCount = state.options.length;
    castLater(200 + Math.random() * 6000);
    if (Math.random() < 0.2) castLater(7000 + Math.random() * 4000);     // some change their mind
  });
}

for (let i = 0; i < count; i++) setTimeout(startPhone, i * 20);          // stagger the connections

setInterval(() => console.log(`${connected}/${count} phones connected, ${votesSent} votes sent`), 2000);
console.log(`Simulating ${count} phones against ${url}. Open a vote from the /admin page.`);
