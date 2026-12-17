# LITE audience relay

Phones vote from a web page (no app). This relay collects the votes and talks to Unity over OSC,
the same protocol the camera tracker and QLab use.

## Quick start

Needs Node 18 or newer.

Run this to start:
npm install
npm start

The console prints three addresses:

**Phones:** `http://(this computer's address):3000/` (what the QR code points to)
**QR page:** `http://localhost:3000/qr` (project this on the LED screen before the show)
**Admin:** `http://localhost:3000/admin?key=lite`

## OSC contract

Unity -> relay, UDP port 9001. Options are numbered from 0.

`/vote/open`: prompt (string), seconds (int), option (string) x 2 to 8
- Open a vote. seconds = 0 means stay open until closed.
`/vote/close`: none
- Close now and decide the winner.
`/vote/cancel`: none
- Abandon the vote with no result.
`/vote/force`: option (int, from 0)
- Close now and call the vote for that option, whatever the count.

Relay -> Unity, UDP port 9000.

`/vote/opened`: voteId (int), prompt (string), seconds (int), option (string)...
- A vote opened, from Unity or the admin page.
`/vote/tally`: count (int) per option
- Live counts, at most 10 per second.
`/vote/result`: winnerIndex (int), winnerLabel (string), totalVotes (int), tie (int 0/1), forced (int 0/1)
- Final result. winnerIndex is -1 if nobody voted. forced is 1 when the game master called it. |
`/vote/cancelled`: none
- The vote was abandoned.
`/audience/count`: connected phones (int)
- At most 2 per second.

Rules: each phone has one vote and can change it until the vote closes. A tie is broken at random
(set `TIE_BREAK=first` to take the lowest option number instead). With zero votes the relay sends
winnerIndex -1 so the show can fall back to a default branch.

## Unity setup

1. Import extOSC. Add an `OSCReceiver` (Local Port 9000; the one the marker tracker uses is fine)
   and an `OSCTransmitter` (Remote Host = the relay's computer, Remote Port 9001).
2. Add `unity/AudienceVotes.cs` to a GameObject and assign both.
3. Console display: add `unity/VoteTallyView.cs` and assign the text fields and bar rows (each bar
   Image set to Type = Filled, Method = Horizontal).
4. Console buttons: add `unity/VoteConsole.cs` to the same canvas.

## Configuration (environment variables)

`HTTP_PORT` (3000), `OSC_LISTEN_PORT` (9001), `UNITY_HOST` (127.0.0.1), `UNITY_PORT` (9000),
`ADMIN_KEY` (lite), `TIE_BREAK` (random or first), `PUBLIC_URL` (auto-detected address).
Example: `UNITY_HOST=192.168.1.20 ADMIN_KEY=hunter2 npm start`
