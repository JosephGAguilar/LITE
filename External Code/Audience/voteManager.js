'use strict';

/**
 * voteManager.js
 *
 * Pure vote logic with no network code, so it can be unit tested on its own.
 * server.js wires it to Socket.IO (phones) and OSC (Unity).
 *
 * Lifecycle:  idle --open()--> open --close()--> closed --open()--> open ...
 *                                  \--cancel()--> idle
 * Options are numbered from 0. A phone is identified by a clientId it generates
 * and keeps in localStorage, so a reconnecting phone keeps its vote, and each
 * phone gets one vote that it may change until the vote closes.
 */
class VoteManager {
  /**
   * @param {object} [opts]
   * @param {'random'|'first'} [opts.tieBreak='random']  how to pick among tied options
   * @param {() => number} [opts.rng=Math.random]        injectable for tests
   * @param {() => number} [opts.now=Date.now]           injectable for tests
   */
  constructor({ tieBreak = 'random', rng = Math.random, now = Date.now } = {}) {
    this.tieBreak = tieBreak;
    this.rng = rng;
    this.now = now;

    this.status = 'idle';
    this.voteId = 0;
    this.prompt = '';
    this.options = [];
    this.votes = new Map();   // clientId -> option index
    this.endsAt = null;       // ms timestamp, or null for "no time limit"
    this.result = null;
  }

  /** Start a new vote. seconds = 0 means no automatic close. Returns the public state. */
  open({ prompt, options, seconds = 0 }) {
    if (!Array.isArray(options) || options.length < 2) {
      throw new Error('A vote needs at least two options.');
    }
    if (options.length > 8) {
      throw new Error('A vote can have at most eight options.');
    }
    this.voteId += 1;
    this.status = 'open';
    this.prompt = String(prompt || '');
    this.options = options.map(String);
    this.votes = new Map();
    this.endsAt = seconds > 0 ? this.now() + seconds * 1000 : null;
    this.result = null;
    return this.publicState();
  }

  /** Record (or change) one phone's vote. Never throws; returns { ok, ... }. */
  cast(clientId, voteId, option) {
    if (this.status !== 'open') return { ok: false, reason: 'closed' };
    if (voteId !== this.voteId) return { ok: false, reason: 'stale' };
    if (!clientId) return { ok: false, reason: 'no-client' };
    if (!Number.isInteger(option) || option < 0 || option >= this.options.length) {
      return { ok: false, reason: 'invalid' };
    }
    this.votes.set(clientId, option);
    return { ok: true, myVote: option };
  }

  /** Vote counts per option, in option order. */
  tally() {
    const counts = new Array(this.options.length).fill(0);
    for (const option of this.votes.values()) counts[option] += 1;
    return counts;
  }

  /**
   * Close the vote and decide the winner. Returns the result, or null if no vote was open.
   * With zero votes, winnerIndex is -1 so the show can fall back to a default branch.
   *
   * Pass forcedIndex to let the game master call the vote for one option regardless of the
   * count. The real counts are still reported; the result is marked forced.
   */
  close(forcedIndex = null) {
    if (this.status !== 'open') return null;
    const forced = forcedIndex !== null && forcedIndex !== undefined;
    if (forced && (!Number.isInteger(forcedIndex) || forcedIndex < 0 || forcedIndex >= this.options.length)) {
      throw new Error(`No option ${forcedIndex}; this vote has ${this.options.length} options.`);
    }

    const counts = this.tally();
    const totalVotes = counts.reduce((a, b) => a + b, 0);
    let winnerIndex = -1;
    let tie = false;

    if (forced) {
      winnerIndex = forcedIndex;
    } else if (totalVotes > 0) {
      const max = Math.max(...counts);
      const leaders = [];
      counts.forEach((c, i) => { if (c === max) leaders.push(i); });
      tie = leaders.length > 1;
      winnerIndex = (tie && this.tieBreak === 'random')
        ? leaders[Math.floor(this.rng() * leaders.length)]
        : leaders[0];
    }

    this.status = 'closed';
    this.endsAt = null;
    this.result = {
      voteId: this.voteId,
      winnerIndex,
      winnerLabel: winnerIndex >= 0 ? this.options[winnerIndex] : '',
      totalVotes,
      tie,
      forced,
      counts,
    };
    return this.result;
  }

  /** Abandon the current vote without a result. */
  cancel() {
    this.status = 'idle';
    this.endsAt = null;
    this.result = null;
  }

  /** State that is safe to broadcast to every phone (no per-client data). */
  publicState() {
    return {
      status: this.status,
      voteId: this.voteId,
      prompt: this.prompt,
      options: this.options,
      secondsLeft: this.endsAt === null
        ? null
        : Math.max(0, Math.ceil((this.endsAt - this.now()) / 1000)),
      result: this.result,
    };
  }

  /** Public state plus this phone's own vote, for (re)connecting phones. */
  snapshot(clientId) {
    const myVote = this.votes.has(clientId) ? this.votes.get(clientId) : null;
    return { ...this.publicState(), myVote };
  }
}

module.exports = { VoteManager };
