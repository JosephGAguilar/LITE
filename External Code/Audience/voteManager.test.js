'use strict';
const test = require('node:test');
const assert = require('node:assert');
const { VoteManager } = require('./voteManager');

const opts = ['Hide in the diner', 'Run for the car', 'Fight'];
const newOpenVote = (extra = {}) => {
  const vm = new VoteManager(extra);
  vm.open({ prompt: 'What do you do?', options: opts, seconds: 20 });
  return vm;
};

test('open() needs 2-8 options', () => {
  const vm = new VoteManager();
  assert.throws(() => vm.open({ prompt: 'x', options: ['only one'] }));
  assert.throws(() => vm.open({ prompt: 'x', options: Array(9).fill('a') }));
  assert.doesNotThrow(() => vm.open({ prompt: 'x', options: ['a', 'b'] }));
});

test('votes are tallied per option', () => {
  const vm = newOpenVote();
  vm.cast('a', 1, 0); vm.cast('b', 1, 0); vm.cast('c', 1, 2);
  assert.deepStrictEqual(vm.tally(), [2, 0, 1]);
});

test('a phone has one vote and can change it', () => {
  const vm = newOpenVote();
  vm.cast('a', 1, 0);
  vm.cast('a', 1, 2);
  assert.deepStrictEqual(vm.tally(), [0, 0, 1]);
});

test('invalid, stale, and anonymous votes are rejected', () => {
  const vm = newOpenVote();
  assert.strictEqual(vm.cast('a', 1, 3).reason, 'invalid');
  assert.strictEqual(vm.cast('a', 1, -1).reason, 'invalid');
  assert.strictEqual(vm.cast('a', 1, '1').reason, 'invalid');
  assert.strictEqual(vm.cast('a', 99, 0).reason, 'stale');
  assert.strictEqual(vm.cast('', 1, 0).reason, 'no-client');
  assert.deepStrictEqual(vm.tally(), [0, 0, 0]);
});

test('voting is rejected before open and after close', () => {
  const vm = new VoteManager();
  assert.strictEqual(vm.cast('a', 0, 0).reason, 'closed');
  vm.open({ prompt: 'x', options: ['a', 'b'] });
  vm.cast('a', 1, 0);
  vm.close();
  assert.strictEqual(vm.cast('b', 1, 1).reason, 'closed');
});

test('close() picks the plurality winner', () => {
  const vm = newOpenVote();
  vm.cast('a', 1, 1); vm.cast('b', 1, 1); vm.cast('c', 1, 0);
  const r = vm.close();
  assert.strictEqual(r.winnerIndex, 1);
  assert.strictEqual(r.winnerLabel, 'Run for the car');
  assert.strictEqual(r.totalVotes, 3);
  assert.strictEqual(r.tie, false);
  assert.deepStrictEqual(r.counts, [1, 2, 0]);
  assert.strictEqual(vm.status, 'closed');
});

test('ties: random tie-break uses the rng among leaders only', () => {
  const vm = newOpenVote({ rng: () => 0.99 });           // picks the last leader
  vm.cast('a', 1, 0); vm.cast('b', 1, 2);                // 0 and 2 tied, 1 has none
  const r = vm.close();
  assert.strictEqual(r.tie, true);
  assert.strictEqual(r.winnerIndex, 2);
});

test('ties: "first" tie-break picks the lowest index', () => {
  const vm = newOpenVote({ tieBreak: 'first', rng: () => 0.99 });
  vm.cast('a', 1, 0); vm.cast('b', 1, 2);
  assert.strictEqual(vm.close().winnerIndex, 0);
});

test('zero votes gives winnerIndex -1 so the show can use a default', () => {
  const vm = newOpenVote();
  const r = vm.close();
  assert.strictEqual(r.winnerIndex, -1);
  assert.strictEqual(r.winnerLabel, '');
  assert.strictEqual(r.totalVotes, 0);
});

test('close() twice returns null the second time', () => {
  const vm = newOpenVote();
  assert.ok(vm.close());
  assert.strictEqual(vm.close(), null);
});

test('a new open() clears old votes and bumps the vote id', () => {
  const vm = newOpenVote();
  vm.cast('a', 1, 0);
  vm.close();
  vm.open({ prompt: 'next', options: ['x', 'y'] });
  assert.strictEqual(vm.voteId, 2);
  assert.deepStrictEqual(vm.tally(), [0, 0]);
  assert.strictEqual(vm.snapshot('a').myVote, null);
  assert.strictEqual(vm.cast('a', 1, 0).reason, 'stale');   // old vote id
});

test('snapshot() gives a reconnecting phone its own vote and the result', () => {
  const vm = newOpenVote();
  vm.cast('a', 1, 2);
  assert.strictEqual(vm.snapshot('a').myVote, 2);
  assert.strictEqual(vm.snapshot('stranger').myVote, null);
  vm.close();
  assert.strictEqual(vm.snapshot('a').myVote, 2);
  assert.strictEqual(vm.snapshot('a').result.winnerIndex, 2);
});

test('secondsLeft counts down and stops at 0; null when untimed', () => {
  let t = 1000;
  const vm = new VoteManager({ now: () => t });
  vm.open({ prompt: 'x', options: ['a', 'b'], seconds: 20 });
  assert.strictEqual(vm.publicState().secondsLeft, 20);
  t += 5500;
  assert.strictEqual(vm.publicState().secondsLeft, 15);
  t += 60000;
  assert.strictEqual(vm.publicState().secondsLeft, 0);
  vm.open({ prompt: 'y', options: ['a', 'b'], seconds: 0 });
  assert.strictEqual(vm.publicState().secondsLeft, null);
});

test('cancel() returns to idle with no result', () => {
  const vm = newOpenVote();
  vm.cast('a', 1, 0);
  vm.cancel();
  assert.strictEqual(vm.status, 'idle');
  assert.strictEqual(vm.result, null);
  assert.strictEqual(vm.cast('b', 1, 0).reason, 'closed');
});

test('close(forcedIndex) calls the vote for that option whatever the count', () => {
  const vm = newOpenVote();
  vm.cast('a', 1, 0); vm.cast('b', 1, 0); vm.cast('c', 1, 1);
  const r = vm.close(2);
  assert.strictEqual(r.winnerIndex, 2);
  assert.strictEqual(r.winnerLabel, 'Fight');
  assert.strictEqual(r.forced, true);
  assert.strictEqual(r.tie, false);
  assert.deepStrictEqual(r.counts, [2, 1, 0]);          // real counts are still reported
  assert.strictEqual(r.totalVotes, 3);
});

test('close(forcedIndex) works with zero votes', () => {
  const vm = newOpenVote();
  const r = vm.close(1);
  assert.strictEqual(r.winnerIndex, 1);
  assert.strictEqual(r.forced, true);
});

test('close(forcedIndex) rejects a bad index and leaves the vote open', () => {
  const vm = newOpenVote();
  vm.cast('a', 1, 0);
  assert.throws(() => vm.close(3));
  assert.throws(() => vm.close(-1));
  assert.throws(() => vm.close(NaN));
  assert.strictEqual(vm.status, 'open');
  assert.strictEqual(vm.cast('b', 1, 1).ok, true);
});

test('a normal close is not marked forced', () => {
  const vm = newOpenVote();
  vm.cast('a', 1, 0);
  assert.strictEqual(vm.close().forced, false);
});
