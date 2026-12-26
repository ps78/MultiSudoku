# Authentication plan: from a household to the open internet

**Branch:** `feature/player-authentication`
**Status:** **done.** All six phases, plus account management out of order. The player app is live at
`sudoku.pascalsimon.cc` and the builder at `sudoku-builder.pascalsimon.cc` behind Cloudflare Access.
Signing in works end to end over the internet: a code arrives by mail, and the session comes back as
a `Secure; HttpOnly; SameSite=Lax` cookie.

Every endpoint belongs to one of three surfaces and one that belongs to none is refused rather than
served. The admin half needs a verified Access assertion *and* an administrator row, and a solve can
only be recorded by the person who did it. Both front ends are served from the host's own origin,
behind a tunnel that dials out — so no port is forwarded, and the ISP router has nothing to
configure and nothing to get wrong.

What is left is not a phase. The edge rate-limiting rule is optional and deliberately so — on a free
plan it is one rule with a ten-second window, which stops a burst and does nothing about patient
enumeration, and the half that matters is the host's ten-per-hour-per-caller. See
[deploy/README.md](../deploy/README.md). Open question 6 (rotating a session token on use) is
unchanged and still worth its own day. The backup this paragraph used to list as missing is built: a
nightly job on the Pi ships the user store offsite, see
[deploy/README.md](../deploy/README.md#backups).

**What this was written to fix.** The backend ran on the Pi in a container with no authentication of
any kind in front of it: `Program.cs` mapped every endpoint onto one `/api` group, and CORS named the
two Vite dev origins — which is a browser convention, not an access control. Anyone who could reach
the port could `DELETE /api/puzzles/{id}`, clear every label in a collection, or start a generation
run that took three of the Pi's four cores for as long as it liked.

That was acceptable on a home network and was the blocking item before the host could be published at
`sudoku.pascalsimon.cc`. It was open question 6 of [persistence-plan.md](persistence-plan.md), and it
is now answered and built.

The thing being added is smaller than "accounts". A player is already a row with a stable id and a
record of solves; what is missing is a way for that row to prove it is being used by the person it
belongs to, and a way for the destructive half of the API to refuse everybody else.

---

## Table of contents

- [Decisions](#decisions)
- [Three surfaces, not one](#three-surfaces-not-one)
- [Why not Cloudflare Access for players](#why-not-cloudflare-access-for-players)
- [Schema](#schema)
- [The flows](#the-flows)
- [Staying signed in](#staying-signed-in)
- [Admin: Cloudflare Access and a service token](#admin-cloudflare-access-and-a-service-token)
- [Getting there from outside](#getting-there-from-outside)
- [API consequences](#api-consequences)
- [Phases](#phases)
- [Risks and open questions](#risks-and-open-questions)

---

## Decisions

| Decision | Choice | Why |
| --- | --- | --- |
| Player identity | **Email address** | The one identifier a player already has, already types correctly, and can use to reach the same account from a phone and a laptop. It is the login key; `Player.Id` stays the slug and stays what `PlayerResult` points at. |
| Player credential | **One-time code by email** | No password to store, reset, or have reused from somewhere else. Receiving mail at the address *is* the proof, which is what the address is being used to identify. |
| Player session | **Opaque token, one row per device, sliding one-year expiry** | "Remember me" is the requirement, and a row is what makes it revocable per device. A signed self-contained token would be neither revocable nor countable. |
| Client | **PWA** | `ui-app` is already a React app; a manifest and a service worker make it installable from the home screen with no store, no second codebase and no review. The token path is built anyway, so a native shell later needs no server change. |
| Mail | **Transactional API** (Resend / Postmark / Brevo) | An HTTP call with an API key. No SMTP credentials on the Pi, and deliverability handled by somebody whose business it is — a code in a spam folder is an outage. |
| Who may sign up | **Invited emails only** | The endpoint is publicly reachable; an allowlist is the smallest abuse surface, and it matches what the store was designed for. A new player is one admin call, not a signup funnel. |
| Admin credential | **Cloudflare Access** | One user, a desktop, and the endpoints where a mistake is expensive. Access gates them at the edge before a request reaches the host at all, and issues service tokens for the CLI. The host verifies the assertion itself regardless. |
| Hostname | **`sudoku.pascalsimon.cc`**, and **`sudoku-builder.pascalsimon.cc`** | A subdomain rather than `/multisudoku` on the apex: an isolated cookie scope, an isolated origin for the service worker, no base path to teach the SPA, and an Access application defined per host. *Two* of them, which this table originally did not say — an Access application can match a path but not a method, and the two apps share `/api`, so the builder needs a hostname of its own or the application covers its HTML and none of its requests. See phase 6. |

---

## Three surfaces, not one

The API has two halves with opposite requirements, and the mistake to avoid is protecting them the
same way. The player half must be frictionless for people who are not the author. The admin half has
exactly one user, needs no friendliness at all, and is where a bug is expensive.

| Surface | Who | Endpoints | Protection |
| --- | --- | --- | --- |
| Public | anybody | `/api/health` | none |
| Player | the invited | geometries, techniques, strategies, puzzle reads, `/puzzles/hint`, `/puzzles/solve`, own results, leaderboards | session token |
| Admin | the author | every write to the corpus: puzzle, collection, geometry and label writes and deletes, `/rating/run`, `/generation/run`, `/puzzles/build`, `/analysis`, player administration | Access assertion **and** an admin check in the host |

`/puzzles` (describe) and `/puzzles/solve` sit on the player side because the player app needs them
to render candidates, but they are compute and belong behind the rate limiter. `/puzzles/build` does
not: it is unbounded work started by a stranger, which is the definition of the thing to keep out.

---

## Why not Cloudflare Access for players

Access would give email one-time codes with no code at all, which makes it the obvious candidate and
the wrong answer. Three reasons:

1. **Its session tops out at a month.** "The app should remember the user" means a year and a
   sliding expiry, not a monthly re-verification on a phone.
2. **Its login is a browser redirect.** Tolerable in a browser tab, awkward inside an installed PWA,
   and something a native shell would have to host in a webview.
3. **It is a per-seat allowlist for employees.** Adding a friend means adding a seat in a Zero Trust
   dashboard rather than a row in the store, and nothing the API does can see who they are without
   parsing the assertion anyway.

The last point is the deciding one: the session has to resolve to a `Player` row either way, because
that is what a `PlayerResult` is keyed by. Given that the host must understand identity regardless,
owning the flow costs one service and two tables more than borrowing it, and buys every property
above. For the admin surface none of the three objections apply, which is exactly why Access is the
right answer there.

---

## Schema

Two new tables in `UserDbContext` and three new columns on `Player`. Nothing moves. Both tables
belong in the user store rather than the corpus for the reason that store exists: `./pi.sh push-db`
replaces the corpus file wholesale, and a session destroyed by a re-rating is not a session.

### `Player`, extended

| Column | Type | Notes |
| --- | --- | --- |
| `Email` | `string?`, unique index | Stored lowercased and trimmed; the normalised form is what is unique and what is looked up. Nullable so the seeded household players survive the migration un-adopted. |
| `IsAdmin` | `bool` | Whether this player may also use the admin surface when the Access assertion agrees. Belt and braces: neither alone is enough. |
| `InvitedAt` | `DateTimeOffset?` | Non-null is the allowlist. A code is only ever sent to an email that has a row with this set. |

`Id` does not change and does not become the email. It is in URLs, it is in every `PlayerResult`,
and it is what a leaderboard shows; an address is a login, not a display name.

### `PlayerSession`

One row per signed-in device.

| Column | Notes |
| --- | --- |
| `Id` | Surrogate. |
| `PlayerId` | FK to `Player`, cascade delete. |
| `TokenHash` | SHA-256 of the 256-bit random token. The token itself is never stored — a leaked store must not be a set of working sessions. |
| `CreatedAt`, `LastSeenAt`, `ExpiresAt` | `ExpiresAt` is pushed out a year on every authenticated request, so an active player never signs in again and an abandoned device expires on its own. |
| `Label` | "iPhone, Safari" or similar, from the user agent. Purely so that revoking the right one is possible. |
| `RevokedAt` | Nullable. Signing out sets it rather than deleting, so a token that reappears is distinguishable from one that never existed. |

Unique index on `TokenHash`; index on `(PlayerId, ExpiresAt)` for listing a player's devices.

### `LoginCode`

A code in flight. Short-lived by construction.

| Column | Notes |
| --- | --- |
| `Id` | Surrogate. |
| `Email` | Normalised. Not a foreign key — a code is requested before anything knows which player it is, and the lookup by address is the point. |
| `CodeHash` | SHA-256 of the six digits plus a per-row salt. Hashed for the same reason the session token is, and because six digits is a small space. |
| `CreatedAt`, `ExpiresAt` | Ten minutes. |
| `Attempts` | Five, then the row is spent whatever is typed next. |
| `ConsumedAt` | Nullable; set on success, so a code works exactly once. |

Rows are deleted on the next request for the same email, so a second **Send code** invalidates the
first — the behaviour a user expects when the first mail is slow.

---

## The flows

```
POST   /api/auth/request       { email }         → 204, always
POST   /api/auth/verify        { email, code }   → { token, player }  or 400
POST   /api/auth/logout                          → 204, revokes this session
GET    /api/auth/me                              → the player this session is
GET    /api/auth/sessions                        → this player's devices
DELETE /api/auth/sessions/{id}                   → revoke one of them
```

**Request** answers `204` whether or not the address is invited, and whether or not it exists. An
endpoint that distinguishes the two is a membership oracle for anyone who can guess an address. The
mail is only actually sent when `InvitedAt` is non-null.

**Verify** finds the unconsumed, unexpired code for that email, checks the hash in constant time,
consumes it, and issues a session. There is no separate registration: an invited email verifying for
the first time gets its `Player` row created from the local part of the address, de-duplicated
against the existing slugs the way `CreatePlayerAsync` already does it.

**Rate limits**, both because the endpoint is public and because mail costs money: per email (3
requests an hour), per IP (10 an hour), and a global ceiling that makes a surprising bill impossible.
`AddRateLimiter` in net8 covers this in the host; a Cloudflare rate-limiting rule in front of
`/api/auth/*` covers what never reaches the host. Both, because the edge one is what saves the Pi's
cores and the host one is what still holds when the tunnel is bypassed on the LAN.

Failed verifies are logged with the address and the IP. Nothing else about auth is logged — never
the code, never the token.

---

## Staying signed in

The token from **verify** is presented two ways, and the middleware accepts either:

- **Web and PWA:** a cookie, `HttpOnly; Secure; SameSite=Lax; Max-Age=31536000`, scoped to the host.
  `Lax` rather than `Strict` so that following a link to a puzzle from a message arrives signed in;
  the API is same-origin with the app, so nothing needs `None`.
- **Anything else:** `Authorization: Bearer <token>`, held in the platform keystore. Built now
  though nothing uses it yet, because it is three lines in the middleware and it is what makes a
  native shell later a client change rather than a server one.

A request carrying a valid, unrevoked, unexpired session gets its `Player` on the context and an
`ExpiresAt` pushed forward. The push is throttled to once a day per session, so that a session row is
not written on every request.

`player.ts` loses its role as the identity: `chosenPlayer()` currently *is* the login. It stays as
the local-development path — a host flag that accepts a player id header and skips the session
entirely, on by default when bound to loopback and impossible to turn on otherwise. That is what
keeps `run_player_local.ps1` something you can run without a mail provider.

---

## Admin: Cloudflare Access and a service token

An Access application over the admin routes, policy: one email, one-time PIN. Cloudflare then puts a
`Cf-Access-Jwt-Assertion` header on every request that gets through, signed by the team's key.

The host verifies it rather than trusting it — JWKS from
`https://<team>.cloudflareaccess.com/cdn-cgi/access/certs`, cached; check the signature, the audience
against the configured application AUD, the expiry, and the `email` claim against a player with
`IsAdmin`. Trusting the header without verifying would mean anyone who reaches the container directly
can set it themselves, which on a LAN is everyone.

For the CLI and for scripted work, Access issues **service tokens**: a `CF-Access-Client-Id` /
`CF-Access-Client-Secret` header pair with no browser in the flow. That is how `pi.sh` and
`multisudoku` reach the admin surface, and it is what a rating run started from the development
machine uses.

**Locally there is no Cloudflare**, so there is a bypass, and the bypass is the dangerous part: an
`Auth:AdminBypass` flag, refused at startup unless the binding is loopback only. A misconfiguration
should fail to start rather than come up open.

---

## Getting there from outside

`cloudflared` on the Pi to `http://localhost:8081`, alongside the tunnel already running there for
SabaiThai. No open port, no forwarding rule, no certificate to renew — and the compose file's
`127.0.0.1` default bind is already exactly right for it, so nothing in `docker-compose.yml` changes.

```
sudoku.pascalsimon.cc/             → the player PWA, and the player half of /api
sudoku-builder.pascalsimon.cc/     → the builder, and the same /api, behind Access
```

**Built, and one line of that sketch turned out to be wrong.** The builder is a hostname rather than
`sudoku.pascalsimon.cc/builder/*`, because an Access application matches a path and not a method:
over `/builder` it would have covered the builder's HTML and none of the `/api` calls the builder
makes, which is every admin endpoint there is. Phase 6 has the full reasoning.

Both apps are served by the host itself — `UseStaticFiles` over the built output, which the
Dockerfile's node stage produces — so each is same-origin with the API, which is what makes the
session cookie same-site, CORS irrelevant in the deployment, and a service worker's scope the whole
app. [persistence-plan.md](persistence-plan.md) left the choice between this and a separate nginx
container open; this is the answer. Which app a request gets is decided by the `Host` header against
`Ui:BuilderHost`, so a request to the player's hostname for `/builder/anything` finds nothing at all
rather than the other app. See [`FrontEnds.cs`](../src/Api.Host/FrontEnds.cs).

---

## API consequences

**`/api/players/{id}/results` must stop trusting the route.** It is the concrete hole: today anyone
can record a solve as anyone, and after this the player comes from the session and a route id that
disagrees is a `403`. Reading another player's results stays allowed — that is what a leaderboard is
— but writes are first-person only.

**`POST /api/players` becomes an invitation**, on the admin surface, taking an email. That is the
whole of the allowlist: no self-service, no pending state, no approval screen.

**CORS changes shape.** The production origin is same-origin, so the policy exists only for the dev
servers, and it needs `AllowCredentials` with explicit origins — `AllowAnyOrigin` and credentials are
mutually exclusive, which is the framework enforcing something true.

**Endpoint groups replace the single `api` group.** Three `MapGroup`s with their own filters, so the
protection is a property of the group rather than a thing each endpoint remembers to ask for. A new
endpoint is then protected by which group it is added to, and adding one to no group is a visible
mistake rather than an open door.

---

## Phases

Each leaves the build and all three test suites green, and the first three are testable end to end on
localhost with no Cloudflare and no mail provider in the picture.

**Phase 1 — Schema. Done.** `Email`, `IsAdmin`, `InvitedAt` on `Player`; `PlayerSession` and
`LoginCode`; the `PlayerAuthentication` migration in `Migrations/User`. 24 tests in
`tests/Data.Tests` against a real SQLite file, as the others are. All three suites green — 421 Core,
605 Api, 180 Data.

The migration is **additive only**: three `AddColumn`s, two `CreateTable`s, four indexes, and no
table rebuilt. That is the property worth having, because SQLite adds a column by rebuilding the
table whenever it cannot do it in place, and the table it would be rebuilding holds the one thing in
this installation that cannot be computed again.

Four things the design above did not name:

- **`EmailAddresses`**, beside `ValueStrings` and for the same reason it exists: a normal form the
  store and every write path agree on. Lowercasing the whole address rather than just the domain is
  a deliberate departure from the standard, and `ToLowerInvariant` rather than `ToLower` so that a
  Turkish locale cannot decide that an address no longer matches itself.
- **`LoginCode.Salt`.** The schema above listed only a hash, which is right for a session token and
  wrong for six digits: a million possibilities is a rainbow table anybody can build once. A per-row
  salt makes it a million per code instead.
- **`PlayerSession.IsUsable` and `LoginCode.IsOpen`** live on the entities. The *ceiling* on attempts
  does not — it is passed in, because it is a policy the service owns and not a fact about the row.
- **The test harness can stop at a named migration.** `SqliteUserTestDatabase(targetMigration:)` is
  what lets the upgrade be tested as an upgrade: build the old schema, play on it, migrate, and
  assert the solves are still there. A migration test that starts from nothing only ever proves the
  schema, which is the half that was never at risk.

**Phase 2 — `AuthService` and the endpoints. Done.** `AuthService`, `Secrets`, `IMailSender` with
both a logging and a Brevo implementation, `SessionCookie` in the host, and the six `/api/auth`
endpoints. 35 tests in `tests/Api.Tests`, and the flow walked end to end over HTTP: invite, request,
wrong code refused, right code accepted, `/me` by bearer token and by cookie, devices listed, sign
out, `/me` 401. All three suites green — 421 Core, 640 Api, 180 Data.

Four things the design above did not name, two of them corrections:

- **An invitation creates the player** — the phases above said a first verification did. That cannot
  be right: `InvitedAt` is a column *on* `Player`, so the row has to exist before anybody can be
  invited. `InviteAsync` writes it and verifying only attaches a session.
- **Instants on the new columns are stored as integers, not text.** SQLite cannot compare or order a
  `DateTimeOffset`, which `PlayerLibrary.GetResultsAsync` already works around by sorting in memory.
  In memory is the wrong answer for a rate limit — "how many codes in the last hour" must not read
  every row it counts — so the columns added for signing in carry a value converter to Unix
  milliseconds. The phase 1 migration was regenerated rather than a second one added, because none
  of it had shipped. `Player.CreatedAt` and the dates on `PlayerResult` were deliberately left
  alone: converting them means rewriting every row of the one table that cannot be reproduced.
- **A spent code keeps its row until it is swept.** The schema section says a new request deletes the
  previous code; it expires it instead. Deleting would make asking again the way to clear the limit
  that exists to stop somebody asking again, so a used code goes on counting for its hour.
- **`Secrets` is its own class.** Token and code generation, the two hashing rules, and a fixed-time
  comparison. Separate because it is the part where a mistake is silent, and it is worth being able
  to read on its own.

Brevo is wired but not switched on: with no `Mail:ApiKey` the host falls back to the logging sender
and **says so in a warning on the way up**, so an installation that can mail nobody is visible on the
first line rather than at the first attempt to sign in.

**Accounts — built out of order.** Not a phase above, because it was asked for once signing in
worked: `AccountEditor`, the three `/api/accounts` endpoints, and an **Accounts…** screen in the
builder beside **Shapes…**. Adding somebody, changing their name, address and admin flag, and the
switch that decides whether they can sign in at all. 18 tests in `tests/Api.Tests`, and the screen
walked in a browser: add, rename, disable, re-enable, and the guard below refusing.

What it changed in what was already built:

- **`Player.Enabled` is the gate; `InvitedAt` became a record.** Two columns cannot both be the
  answer to "may this person sign in". The switch is `Enabled`, and `InvitedAt` is kept because
  suspending somebody should not erase the date they joined. `PlayerEnabled` is a second migration
  — this one *had* shipped in the sense that phase 2 was finished against it — and is additive with
  a default of `true`, so every row it finds comes out able to sign in.
- **Disabling revokes every device at once**, and `ResolveAsync` checks `Enabled` as well. Either
  alone leaves somebody disabled only in principle: without the revoke they keep working for a year,
  and without the check a request already in flight still lands.
- **`POST /api/players/invite` is gone**, replaced by `POST /api/accounts`, which also covers the
  household player with no address. `AuthService.InviteAsync` moved to `AccountEditor` with it —
  signing in reads the switch and never writes it.
- **The last enabled administrator cannot be disabled or demoted.** An installation nobody can
  administer is repairable only by hand on the Pi. The rule is about what a change would leave
  behind, not about who is asking, so it works before phase 3 knows who that is.

**Nothing here is protected yet.** The account screen can be reached by anyone who can reach the
port, and it is strictly worse than the endpoints that worried the top of this document: it can make
an administrator. It raises the urgency of the next phase rather than changing it.

**Phase 3 — Lock the endpoints down. Done.** The three groups, the gate, the rate limiter, the
first-person rule on results, and `/api/accounts` behind the admin gate. `Auth/` in the host holds
all of it: `AuthOptions`, `AccessVerifier`, `Surfaces` and `CurrentPlayer`.

A new test project, `tests/Api.Host.Tests`, and it had to be new: everything this phase added is
wiring, and a test that calls a service cannot see which group an endpoint was mapped onto. It
starts the host for real over HTTP. 31 tests — the shape of the routing table, what a stranger gets
back, both bypasses refusing to start outside development, signing in end to end, the rate limits and
the first-person rule. All four suites green — 424 Core, 708 Api, 181 Data, 31 Api.Host.

Five things the design above did not name, three of them corrections:

- **The bypass condition is the environment, not the binding.** The plan said a bypass would be
  refused unless the host was bound to loopback. That cannot work: `cloudflared` dials the
  deployment on `127.0.0.1`, so "bound to loopback" is *true in production*, and the test would have
  admitted both bypasses in the one place they must never be. Inside the container Kestrel binds
  `0.0.0.0` regardless, so it could not even see the published address. The condition is
  `ASPNETCORE_ENVIRONMENT`, which the compose file pins to `Production`.
- **The gate is middleware, not an endpoint filter.** A filter runs *after* the framework has bound
  the handler's arguments, so a filter cannot be what a `CurrentPlayer` parameter is bound from — it
  would always be null, which is exactly how this was found. Middleware after `UseRouting` runs
  before binding and before the body is read. It also made the marker load-bearing rather than
  decorative: an endpoint under `/api` carrying no surface is *refused at runtime*, so forgetting to
  choose a group is an outage instead of an open door.
- **`Auth:PlayerBypass` lets a request with no header through as nobody.** The plan had it accept a
  player id header and refuse everything else, which deadlocks the local player app: the first thing
  it does is ask who plays here so that somebody can be chosen, and a roster that needs an identity
  to read is a roster nobody can reach. Being nobody reads and does not record a solve, which is the
  same rule the rest of the surface follows.
- **The player surface accepts an Access assertion too.** The builder is served from behind Access
  and has no session, but it lists puzzles and shapes like any other client. An administrator is a
  player.
- **The per-caller rate limit keys on `CF-Connecting-IP`.** Behind a tunnel every request arrives
  from `cloudflared` on the same machine, so the socket address is one value for the whole internet
  and a limit counted on it would be a limit the first caller uses up for everybody.

**Phase 4 — The player app. Done.** `SignIn.tsx` is the two screens, the session is the cookie the
verify response sets, and `chosenPlayer()` is demoted to the household path. The app is installable:
manifest, icons and a service worker. 6 new tests in `App.test.tsx` and the whole flow walked in a
browser against a published-shape host — asked for a code, read it out of the log, signed in,
reloaded to prove the cookie, signed out.

Four things the design above did not name:

- **The app asks `/api/health` which way in this installation has**, rather than inferring it from a
  401. A 401 is also what an expired session looks like, and the two want opposite screens: a
  sign-in form against a household machine is a door that does not open, and a list of names against
  a published host is a control that cannot work. Health answers `signIn: "code"` or `"choose"`, it
  is public, and on a published host the answer never varies.
- **The service worker does not cache `/api`, and that is the whole of its design.** Every
  interesting response there is about one signed-in person, and a cache is shared by everyone who
  uses the browser: a phone handed to somebody else would be served the previous person's answers
  out of storage, after the session behind them was revoked. A revoked session that still answers is
  not revoked. Navigations are network-first so a deploy is visible on the next load, and only the
  fingerprinted `/assets` are cache-first.
- **`ui-app` still sends `X-Player` on a household machine.** `chosenPlayer()` did not go away; it
  sets a header that only a host started with `Auth:PlayerBypass` accepts, and a request carrying
  none is let through as nobody so the roster can be read at all. That is what keeps
  `run_player_local.ps1` something you can run with no mail provider.
- **The `.webmanifest` type was worth checking.** ASP.NET refuses to serve a file extension it does
  not recognise, and a 404 there is an app that is silently not installable with nothing in any log
  to say so. It is recognised — `application/manifest+json` — and the published host was asked
  rather than assumed.

**Phase 5 — Mail. The code is done; the DNS is yours.** `BrevoMailSender` was written early and the
host selects it as soon as `Mail:ApiKey` and `Mail:From` are configured. What this phase turned out
to be about was not sending — it was what happens when sending stops.

- **A provider that refuses was a membership oracle.** `RequestCodeAsync` ended with an unguarded
  `await mail.SendAsync(...)`, and `IMailSender` is documented as throwing when it cannot send. So a
  blocked key or a blocked IP would have answered 500 for an address that plays here and 204 for one
  that does not — the exact question the endpoint's single answer exists to refuse, reintroduced by
  an error path nobody had looked at. It is caught, logged as an error, and reported as
  `CodeRequest.NotSent`; the caller is told what it is always told.
- **`multisudoku accounts code <id-or-email>`** makes a code and prints it, sending nothing. This is
  risk 1's stated mitigation, which had never been built: it is the way in that involves no third
  party. It skips the per-address limit, because whoever needs it has usually already spent their
  three on codes that were never going to arrive. It is not reachable over HTTP and must not become
  so — what makes it safe is that running it means already having a shell on the Pi.
- **`multisudoku mail-test <address>`** asks the provider whether it will take a message and prints
  the answer, which is the only way to tell a wrong key from a blocked IP from an unverified sender.
  None of them can be distinguished from the symptom, which is always "the code never came".
- **Brevo authorises by IP, and does it on a delay.** Addresses used in a key's first 30 days are
  authorised automatically; after 30 days with no new ones, blocking turns on. On a home connection
  with no static address that is a failure scheduled for next month rather than one you can see
  today. [deploy/README.md](../deploy/README.md) has the three ways out.

The key and the DNS are done: Brevo accepts from the Pi, SPF and DKIM check out, and a test message
arrived. `188.154.0.0/16` is on Brevo's authorised list — the registered Sunrise xDSL block this
connection is leased from, added while the key's 30-day learning phase was still open, so the day
blocking turns itself on is a day nothing happens.

**One thing publishing turned up that nothing before it could have.** `SessionCookie.Write` decided
`Secure` from `Request.IsHttps`, and behind a tunnel that is the wrong connection to ask about:
cloudflared terminates TLS at the edge and speaks plain http to the container, so a request the
player made over https arrived looking like one that did not, and the cookie went out without the
attribute. It still worked — a browser takes a cookie with no `Secure` over https quite happily —
which is exactly why it would have gone unnoticed. The scheme comes from `X-Forwarded-Proto` now, and
only the scheme: `X-Forwarded-For` is left alone, because the rate limiter keys on `CF-Connecting-IP`
and a second spoofable source of the same fact would only add a way to be somebody else.

The `multisudoku invite` verb this phase asked for exists as `multisudoku accounts`, built early with
the admin bootstrap — it had to be, because a published installation cannot make its first
administrator over an API that requires one.

**Phase 6 — Publish. Done, and live.** `sudoku-builder.pascalsimon.cc` serves the builder behind an
Access application; the tunnel holds four outbound connections and no port is forwarded. Verified end
to end: an unauthenticated request is redirected to the team's one-time-PIN page, a signed-in
administrator reaches the account screen, and the player and admin surfaces answer 401 to everybody
else. The player already there was adopted rather than duplicated — `multisudoku accounts set <id> --email … --admin`
attached the address to the seeded row, which answers open question 5 below.

Four things the plan did not foresee, three of them mistakes made while doing it:

- **A second-level subdomain does not work.** `builder.sudoku.pascalsimon.cc` resolved, reached
  Cloudflare and then failed the TLS handshake: Universal SSL covers the apex and *one* level of
  subdomain, and anything deeper needs Total TLS or Advanced Certificate Manager, both paid. The
  symptom looks exactly like a broken tunnel. `sudoku-builder` is free and works.
- **The host must verify the assertion itself, and this proved why.** For a while the Access
  application still pointed at the old hostname, so the builder was served to the internet with no
  edge check at all. Nothing was reachable: every endpoint answered 401, because the admin gate wants
  a verified assertion and there was none to mint. Had the host trusted the header, that
  misconfiguration would have been a complete compromise of the corpus. It is the single strongest
  argument in this document and it was made by accident.
- **A deploy must carry `.env` across the tree replacement.** The merge added in phase 3 read the old
  file *after* `rm -rf` had taken the directory it lives in, so the first real deploy wiped the tunnel
  token and the Access configuration it was written to preserve.
- **`mem_limit` had never been enforced.** Memory cgroups are off by default on Raspberry Pi OS and
  docker discards the limit with a warning in the middle of a build log. The compose file and the
  deployment notes both claimed it was what kept a runaway container from becoming an OOM kill
  somewhere else on a machine shared with postgres. It is real now; see deploy/README.md.

The **edge rate-limiting rule is deliberately not done**. It belongs over the player sign-in
endpoints, and the player hostname is not published until phase 4 — there is nothing at the edge to
limit yet, and the builder's hostname is behind Access, so an unauthenticated request never reaches
the host at all.

**What is in the repository:** `FrontEnds.cs` serves both apps from the host's own origin, the
Dockerfile builds them, `AccessVerifier` does the JWKS verification, the compose file carries the
configuration and runs this project's own `cloudflared`, and `pi.sh` merges the configuration across
deploys rather than rewriting it. What no repository can hold — the tunnel, its DNS route, the Access
application and its policy — is written down step by step in
[deploy/README.md](../deploy/README.md), because it will have to be done again on the day the Pi is
rebuilt.

**Two hostnames, not a `/builder` path.** This is the one decision this plan got wrong, and it was
only visible once the Access application had to be described concretely. An Access application
matches a path but not a method, and the builder and the player share `/api` — `GET /api/collections`
is a player reading a list and `POST /api/collections` is an administrator writing one. An
application over `/builder` would therefore have covered the builder's HTML and none of the requests
it makes, leaving every admin endpoint outside the thing meant to be protecting it. Giving the
builder its own hostname puts the UI and its API calls inside one application, and gives a service
token somewhere to work. The apps are still built with a base of `/` and know nothing about it; the
host rewrites by `Host` header. The alternative — moving every admin route under an `/api/admin`
prefix — would have worked too and cost a rewrite of the whole client.

**The service token is built and unused.** `Auth:Access:ServiceTokens` accepts a verified token's
client id as an administrator, but nothing needs it: `pi.sh` reaches the Pi over ssh and
`multisudoku` opens the database directly rather than talking HTTP. It is there because it is ten
lines given that the verification exists, and because the first script that wants the admin surface
without a browser should not have to invent it.

---

## Risks and open questions

1. **Mail is now on the critical path of being able to play at all.** A provider outage, an expired
   key or a DKIM record that stops validating is a total loss of new sign-ins, silently — existing
   sessions keep working for a year, which is exactly what hides it. **Answered in phase 5**, though
   not the way this predicted: the way in is `multisudoku accounts code`, which makes a code on the
   command line for somebody to read out, rather than an admin endpoint that mints a session. A
   command needs a shell on the Pi and hands over something that expires in ten minutes and works
   once; an endpoint would be a session-minting hole in the HTTP surface, guarded only by the admin
   gate. Same property, smaller blast radius.
2. **Six digits is a small space.** Five attempts and ten minutes make it a 1-in-20,000 shot per
   code, which is fine, but only because the per-email rate limit stops an attacker requesting codes
   in a loop. The limiter is load-bearing rather than a nicety, and wants a test that says so.
3. **The local bypasses are the most dangerous lines in this plan.** ~~Refusing to start when one is
   set alongside a non-loopback binding is the mitigation.~~ **Corrected and done:** the binding
   cannot tell the cases apart, because the deployment binds loopback too — see phase 3. The
   condition is `ASPNETCORE_ENVIRONMENT`, the host refuses to start rather than warning, and
   `TestABypassRefusesToStartOutsideDevelopment` covers both of them as a startup failure, which is
   what this asked for.
4. **Nothing here encrypts the store.** The user database holds every player's email address in
   plaintext on the Pi, and so does its nightly backup: gzipped and sent over FTP with explicit TLS,
   so encrypted in transit, but stored as it is on a hosting account dedicated to this project. The
   addresses are a handful of friends rather than a list worth stealing, and that is the reasoning
   rather than an oversight; worth re-reading if the allowlist ever stops being a household.
5. ~~**What happens to the seeded players.**~~ **Settled by removing the seed.** The one seeded
   player that mattered was adopted in phase 6 (`multisudoku accounts set <id> --email … --admin`),
   and `PlayerSeed` is gone: a new user store starts with no players, and one is a `multisudoku
   accounts` call or a row in the builder's Accounts screen, which is how anybody new arrives anyway.
   Existing stores keep the rows they have.
6. **Open: rotating a session token on use.** A sliding expiry without rotation means a token stolen
   once is a year of access. Rotation costs a round trip's worth of complexity in the client and a
   race when two requests overlap. Not done, deliberately, at this scale — revisit if the allowlist
   grows past people who are known personally.
