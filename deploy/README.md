# Deploying the backend

Phase 5 of [../docs/persistence-plan.md](../docs/persistence-plan.md), and phase 6 of
[../docs/auth-plan.md](../docs/auth-plan.md). This deploys `SudokuLib.Api.Host`, which serves both
web UIs from its own origin, and a `cloudflared` that is how anything reaches it.

## What is in the image

The API host, the `multisudoku` CLI, and the committed corpora. The CLI is there because a store on
a headless machine still has to be filled and rated, and the corpora are there because together they
are about half a megabyte, which makes a fresh container able to seed itself rather than come up
empty. The 670 MB players-forum set is excluded.

The database is **never** in the image. It lives on the `multisudoku_data` volume, and the container
creates it on first start:

1. `Database.Migrate()` brings the schema up.
2. `CatalogueSeed` writes the geometries and puzzle types.
3. If the store holds no puzzles, the bundled corpora are imported — 1883 of them, about two seconds.

All three are idempotent, so a restart re-runs them and changes nothing.

Difficulty is **not** measured on start. Rating the corpus takes hours, so it is a separate,
resumable job — see [Rating](#rating).

## Locally

```bash
docker compose -f deploy/docker-compose.yml up -d --build
curl http://localhost:8081/api/health
```

Down again, keeping the store:

```bash
docker compose -f deploy/docker-compose.yml down
```

Down and discard the store as well:

```bash
docker compose -f deploy/docker-compose.yml down -v
```

## On the Pi

Everything that happens on the other machine goes through [`pi.sh`](../pi.sh), from Git Bash on
Windows or any shell on Linux:

```bash
./pi.sh deploy            # ship the committed tree, build the image there, start it
./pi.sh status            # health, container state, and what the store holds
./pi.sh logs 200
./pi.sh down              # stop the stack; the store is kept
```

`deploy` provisions `/opt/multisudoku` on first run, so there is nothing to set up by hand beyond a
working key-based ssh login and docker on the Pi. It refuses to run against a directory that is
neither empty nor a previous deployment of this project, `--dry-run` runs every check and changes
nothing, and `--no-build` redeploys without rebuilding the image.

**A deploy builds the player's solver on this machine first.** The player solves in the browser, with
the engine compiled to WebAssembly ahead of time — a compile that needs the `wasm-tools` workload
(`dotnet workload install wasm-tools`, elevated) and several minutes of every core, so it is done
here rather than on the shared Pi, and shipped in the archive beside the committed tree. It is
skipped when the engine's sources have not changed since the last such build, and a deploy refuses
while they have uncommitted changes. `--no-engine` ships without it; the player then asks the API for
every hint and answer, which is what it does anyway until the engine has loaded.

**The port is published to loopback only** — `127.0.0.1:8081` — and that is all it needs to be: the
tunnel container reaches the API by service name over the project's own network, and the published
port exists for the health check and `./pi.sh status`. `PI_BIND=0.0.0.0 ./pi.sh deploy` additionally
publishes it to the LAN, which is a way in that the Access application and the edge rate limit are
not in front of. See [Publishing it](#publishing-it).

`PI_HOST`, `PI_USER`, `PI_PATH`, `PI_PORT` and `PI_BIND` are environment variables with the
defaults `./pi.sh --help` prints; they are the only configuration the script has.

### Sharing the machine

AndromedaPI runs other things, and nothing here goes near them. Audited on the machine itself, and
`./pi.sh neighbours` re-runs that audit whenever you want it:

| | SabaiThai | InfluxDB, Pironman | MultiSudoku |
| --- | --- | --- | --- |
| Runs as | 3 containers | host processes | 2 containers |
| Directory | `/opt/sabaithai` | — | `/opt/multisudoku` |
| Compose project | `sabaithai` | — | `multisudoku` |
| Network | `sabaithai_default` | — | `multisudoku_default` |
| Volume | `sabaithai_db-data` | — | `multisudoku_data` |
| Ports | 127.0.0.1:8080, 127.0.0.1:5432 | \*:8086, 127.0.0.1:8088, \*:34001 | 127.0.0.1:8081 |
| Tunnel | its own `cloudflared` | — | its own `cloudflared` |
| Limits | none | none | 3 cores, 4 GB |

The compose project name is pinned in the file rather than taken from the directory, so the
containers, network and volume are named `multisudoku_*` wherever this is deployed, and every
`docker compose` command in `pi.sh` is aimed at that project through its own compose file.

**The rules this deployment keeps to, and why each one matters here:**

- **It refuses a directory that is not ours.** `deploy` classifies the target as empty, ours, or
  foreign before it does anything, and the only `sudo` in the whole script — one `mkdir` and one
  non-recursive `chown` — runs after that verdict. `PI_PATH=/opt/sabaithai ./pi.sh deploy` stops
  with `FOREIGN`. Every other command also checks that the compose file it is about to drive is
  ours, because pointing `docker compose down` at a neighbour's project is exactly how you stop
  somebody else's database by accident.
- **It refuses a port that is not ours.** `deploy --port 8080` stops rather than colliding with
  SabaiThai; a port already held by our own container is the normal redeploy case and passes.
- **It never prunes anything a neighbour could need.** No `docker system prune`, no `volume prune`,
  no `network prune`, no `image prune -a` — those are machine-wide and would take a neighbour's
  unused images and volumes with them. Do not add one. `compose down` is scoped to this project and
  keeps the volume. The two exceptions run after a deploy that built: `docker builder prune
  --filter until=168h`, because this is the only project that builds on the Pi and its cache grew
  unbounded (36 GB by 2026-11), and `docker image prune` without `-a`, which takes only *dangling*
  images — untagged and in no container, like the one each build replaces — so nothing that runs.
- **It leaves the neighbour's tunnel alone.** SabaiThai reaches the internet through a `cloudflared`
  of its own, and editing that tunnel's configuration is the one thing on the Pi that could break it.
  So MultiSudoku runs a second `cloudflared` in its own compose project rather than adding hostnames
  to that one. It costs a container and about 30 MB, and it buys a deployment that starts and stops
  as a unit and cannot take a neighbour down with it. The two tunnels do not know about each other.
- **It checks there is disk to spare.** A full disk is the most plausible way this deployment
  damages its neighbour — postgres does not cope with one — so a deploy wants 6 GB free and a
  `push-db` wants twice the file plus a gigabyte, and both refuse rather than fill the disk.

**And it is capped, which matters more than any of the above.** The three SabaiThai containers and
InfluxDB all run with no CPU or memory limit: they assume the machine is idle. This one must not,
because rating is deliberately parallel and will occupy every core it is offered for hours. So the
container is held to three of the four cores (`cpus`), given a lowered `cpu_shares` so it yields
inside those three when the machine is busy, and given a `mem_limit` — not because it needs 4 GB but
because a cgroup limit is what makes the kernel kill *this* process when something runs away instead
of choosing a victim system-wide, and postgres is a fine candidate. `DOTNET_PROCESSOR_COUNT` is set
to the same number, so a rating run spreads itself over exactly what it is allowed to have rather
than over what `nproc` reports. `MULTISUDOKU_CPUS` and `MULTISUDOKU_MEMORY` move both together.

The image build is the one part that still leans on the machine, for the couple of minutes it takes.
MSBuild is held to two workers in the Dockerfile, and `--no-build` skips it on a redeploy; beyond
that, pick a moment when the neighbours are not busy.

## The database

**The store is two files**, on the same volume, with opposite lifecycles.

| File | Holds | Authored | Shipped |
| --- | --- | --- | :-: |
| `multisudoku.db` | geometries, types, sources, puzzles, ratings, collections | here | up, by `push-db` |
| `multisudoku.user.db` | players, and what each has solved | on the Pi | never |

The corpus on the Pi is the **whole players-forum corpus, 3.1M puzzles**. That is not something the
image carries or the Pi imports: the corpus is 238 MB of text, importing it takes minutes and
rating it takes days of solving. So it is built here — imported, and rated on every core — and
pushed up as a file that *replaces* what is there.

Which is exactly why the second file exists. A record of solves is the one thing in the deployment
that cannot be computed again, and while it lived in the same file, every push of a re-rated corpus
destroyed it. Nothing joins the two in SQL: a result names its puzzle by `Puzzle.PublicId`, the
content hash, which is the only puzzle key that means the same thing in two files — a row id is
handed out in import order and a rebuilt corpus hands the same number to a different puzzle.

```bash
./pi.sh push-db                    # replace the corpus on the Pi with the local one
./pi.sh pull-db                    # fetch the corpus into the local one
./pi.sh pull-db-user               # fetch the user store, to read or debug against locally
./pi.sh push-db some-other.db      # ...or name a file, in any of the three
```

With no file named, each uses the file this machine runs on: `$MULTISUDOKU_DB` or
`$MULTISUDOKU_USER_DB` when set, and otherwise the one in `data/` at the repository root, which is
what the local API and CLI open — both of them, whatever build or target framework they run from.
`./pi.sh help` prints both paths as it would resolve them. Every pull writes beside its target and
moves it into place only once the transfer has arrived whole, so a connection that drops half way
through leaves the local file as it was.

**`pull-db-user` has no opposite, on purpose.** The Pi's user store is the original — it is written
where the puzzles are actually played — so a `push-db-user` would exist only to overwrite the one
thing up there that cannot be made again. Copying it down to read it is free; copying one up is a
data-loss bug waiting for a tired evening. It stops the API for the second or two the copy takes,
for the same reason a corpus pull does.

Both stop the API first, and for the same reason: a SQLite file swapped under a running process is
a corrupt file, and one copied out from under a running process can hold half a transaction. The
stop is kept as short as the work allows —

- **push** streams the file compressed straight into the volume through a throwaway container, so
  nothing is staged twice and no `sudo` is involved. The `-wal` and `-shm` beside the old database
  are deleted in the same breath: they describe the file being replaced, and left behind they would
  be applied to the new one, which is one of the ways a database gets corrupted by a restore.
- **pull** opens and closes the stopped store once, which checkpoints the write-ahead log into the
  database file and removes it, copies the result onto the Pi's own disk, and starts the API again
  *before* the transfer over the network. Downtime is an NVMe-to-NVMe copy — seconds, even at a few
  gigabytes — and the slow part happens with the service up.

Building that store here in the first place:

```bash
multisudoku import --source playersforum     # 3.1M puzzles, minutes
multisudoku rate --limit 100000              # every core; resumable, run it as often as you like
./pi.sh push-db
```

## Rating

An imported puzzle has no rating until something measures it. The work queue is
`NeedingRatingAsync`, so this is resumable — run it as often as you like, in whatever size chunks.

```bash
./pi.sh rate --limit 500       # on the Pi, across all four of its cores
./pi.sh cli db                 # what the store holds
```

A 9x9 takes tens of milliseconds and a 5-cross takes seconds to half a minute, so the 18 of those
are worth a run of their own. The pass uses every core it is given — about 3x one core rather than
4x, because it is GC-bound before it is core-bound; `AGENTS.md` has the measurements.

Rating the 3.1M corpus *on the Pi* is not the plan and never was. It is rated here and pushed up;
see [The database](#the-database).

## Publishing it

The image serves both front ends and the API from one process, and nothing reaches it except through
a Cloudflare tunnel that the Pi dials out to. There is no forwarded port, no inbound firewall rule
and no certificate to renew.

```
sudoku.pascalsimon.cc          → the player app, and the player half of /api
sudoku-builder.pascalsimon.cc  → the builder, and the same /api, behind Access
```

**Both are first-level subdomains, and that is not a style choice.** A Cloudflare Universal SSL
certificate covers the apex and one level of subdomain - `sudoku.pascalsimon.cc` yes,
`builder.sudoku.pascalsimon.cc` no. A deeper name resolves, reaches Cloudflare, and then fails the
TLS handshake with no certificate to present, which looks like a broken tunnel and is not one.
Deeper coverage needs Total TLS or Advanced Certificate Manager, both paid. `sudoku-builder` rather
than `builder.sudoku` costs nothing and works.

**Two hostnames, not two paths.** This is the one place the deployment departs from
[../docs/auth-plan.md](../docs/auth-plan.md), and the reason is that an Access application matches a
path but not a method. `GET /api/collections` is a player reading a list and `POST /api/collections`
is an administrator writing one; no edge rule can tell them apart, so an application over `/builder`
would leave every admin endpoint outside the thing meant to be protecting it. A hostname of its own
puts the builder *and* the calls it makes inside one application, and gives an Access service token
somewhere to work. Which app a request is served is decided by `Ui:BuilderHost`; see
[`FrontEnds.cs`](../src/Api.Host/FrontEnds.cs).

**The first administrator comes from the shell, not the API.** Using the admin surface needs a
player row with your Access address and `IsAdmin`; creating that row is itself an admin endpoint. A
fresh deployment therefore cannot acquire its first administrator over HTTP, and nothing in the HTTP
surface could be the answer without being a hole in it. `multisudoku accounts` is the answer, run on
the machine that holds the store:

```bash
./pi.sh cli accounts add "<your name>" --email you@example.com --admin
./pi.sh cli accounts                      # who is there, and whether anybody can administer
```

It goes through the same `AccountEditor` the account screen uses, so the same rules hold — including
that the last administrator who can still sign in cannot be demoted.

The host never trusts the edge. It fetches the team's signing keys and verifies the assertion — the
signature, the audience, the expiry — and then checks the address against a player row with
`IsAdmin`. An Access policy says who may knock; the store says who is an administrator here. Both,
because a header is a header, and anything on the LAN that can reach the port can set one.

### What to set up in Cloudflare

Four things, all in the dashboard, none of which this repository can do for you:

1. **A tunnel of our own.** Create it in the dashboard (Zero Trust → Networks → Tunnels), take the
   token, and put it in `MULTISUDOKU_TUNNEL_TOKEN`; the compose project runs the `cloudflared`
   itself, behind a `tunnel` profile that `pi.sh` enables exactly when a token is configured.

   Our own rather than the one already running for SabaiThai, for two reasons. Everything this
   project owns then starts and stops together and depends on nobody else's container. And a
   container in another compose project cannot reach this one on `127.0.0.1`, so borrowing that
   tunnel would mean publishing the port to the LAN again — the door this whole branch was about
   closing. Ours reaches the API by service name over the project's own network, so the tunnel needs
   nothing published at all.
2. **DNS.** Both hostnames as public hostnames on that tunnel, service `HTTP` → `api:8080`. The
   tunnel creates the DNS records itself.
3. **An Access application** over `sudoku-builder.pascalsimon.cc` — the whole hostname, not a path.
   Policy: one email, one-time PIN. Note the application's **AUD tag**; it goes in
   `MULTISUDOKU_ACCESS_AUDIENCE`, and the team name in `MULTISUDOKU_ACCESS_TEAM`. Do **not** put an
   application over the player hostname: the player app has its own sign-in.
4. **A rate-limiting rule** over `/api/auth/`. On the Free plan that is one rule with a fixed
   10-second window and a 10-second block, and its expression may only name the **path** — not the
   host — so it covers both hostnames. Ten requests per ten seconds per IP is far above a real
   sign-in, which is two or three.

   What it buys is narrow and worth being clear about: a ten-second window stops a burst and does
   nothing about somebody working through addresses slowly. That half is the host's, which limits
   ten per hour per caller and is the one that holds for anything reaching the container without
   going through Cloudflare at all. The edge rule only saves the Pi from seeing the flood, so
   spending the single free rule elsewhere is a defensible choice rather than a corner cut.

A **service token**, for anything that must reach the admin surface without a browser. `run_builder.ps1`
needs one: its dev server proxies to the builder's hostname, has no Access cookie, and is otherwise
answered with a login page. Three steps, once:

1. Zero Trust → Access → **Service Auth** → create a service token. Keep both halves; the secret is
   shown once.
2. Add it to the **MultiSudoku Builder** application's policy as a rule with action **Service Auth**.
   A token that exists but is on no policy is refused at the edge, and the host never sees it.
3. `MULTISUDOKU_ACCESS_SERVICE_TOKEN=<client id> ./pi.sh deploy` — the **Client ID only**.

The split matters. Cloudflare spends the secret obtaining an assertion and puts the client id in that
assertion's `common_name`; the host verifies the signature and checks the id against its list. So the
secret belongs only on the machine making the calls, and putting it on the Pi would be handing over a
credential nothing there can use.

Then, from the development machine:

```bash
MULTISUDOKU_TUNNEL_TOKEN=eyJ... MULTISUDOKU_ACCESS_TEAM=yourteam \
MULTISUDOKU_ACCESS_AUDIENCE=the-aud-tag \
MULTISUDOKU_BUILDER_HOST=sudoku-builder.pascalsimon.cc \
MULTISUDOKU_MAIL_KEY=... MULTISUDOKU_MAIL_FROM=sudoku@pascalsimon.cc \
./pi.sh deploy
```

They are merged rather than rewritten, so later deploys keep them. `./pi.sh env` shows what is
actually on the Pi, and `./pi.sh deploy` names anything still missing.

### What the container is allowed to do

The compose file drops every capability, forbids privilege escalation and mounts the root filesystem
read-only with a small `noexec` tmpfs for the temporary files .NET and SQLite want. None of it costs
anything — a web server on a high port needs no capabilities, and the only thing this process writes
is the volume — and together they are what turns a bug in the application into an error message
rather than a foothold.

`read_only: true` is the line to suspect if the container ever stops starting after a framework
upgrade. Take it out, find what wanted to write, give that a tmpfs, and put it back. It has already
earned itself once: it turned an unnoticed default that would have put the user store *inside the
container* into a refusal to start.

The one thing not in this repository is the host firewall rule, because it depends on the Pi's own
subnet. The container's network is pinned to `172.31.240.0/24` so that there is something stable to
name:

```bash
# On the Pi. Replace 192.168.1.0/24 with the home LAN.
sudo iptables -I DOCKER-USER -s 172.31.240.0/24 -d 192.168.1.0/24 -j DROP
```

Scoped to the home LAN rather than to all of RFC 1918, deliberately: the neighbouring compose
projects talk to their own databases over `172.16/12`, and a blanket rule would cut SabaiThai off
from its postgres. Make it survive a reboot with `iptables-persistent`. What it buys is that a
compromised application cannot see the machines around it — which is the half of network
segmentation worth having, and the half a consumer router's guest network gets backwards.

## Sending one-time codes

A player signs in with an address and a six-digit code, so mail is on the critical path of being able
to play at all. Two settings turn it on:

| | |
| --- | --- |
| `MULTISUDOKU_MAIL_KEY` | the Brevo API key |
| `MULTISUDOKU_MAIL_FROM` | the address codes are sent from |

With either missing the host writes codes into its own log instead and says so on the way up, which
is right for a development machine and means nobody can sign in anywhere else.

**SPF and DKIM on the sending domain are not optional.** Without them the provider accepts the
message, answers 201, and the recipient's server drops it — which looks exactly like a bug in this
application and is the one failure nothing on the Pi can see. Brevo prints the two DNS records to
add; add them before wondering why a code has not arrived.

### The IP allowlist, which is the trap

Brevo authorises the IP addresses an API key is used from, and this is worth understanding before it
bites: for the first 30 days after a key is created, addresses that use it are authorised
automatically and nothing is blocked. If no new address appears for 30 days, Brevo **turns blocking
on** and every call from an unknown IP is refused, valid key or not.

On a home connection with no static address, that is a failure scheduled for a month from now, on
whichever evening the ISP hands out a different lease.

**What this installation does about it: `188.154.0.0/16` is on the Authorized IPs list.** That is the
Sunrise xDSL pool this connection is leased from — RIPE registers it as one `inetnum` with netname
`SUNRISE-XDSL`, and the announced route is the same `/16`, so there is no narrower block to name. A
tighter guess around the current lease would not be backed by anything and would fail silently weeks
later.

A whole `/16` sounds careless and is not, because of what is on either side of it. The API key is the
actual credential — 89 characters, in a root-owned file inside a container with a read-only
filesystem and no capabilities — and the IP list is a second lock in front of it, so the range means
"somebody who has stolen the key *and* is a customer of the same ISP". What is behind both locks is
the ability to send mail as this address and read the Brevo account: nothing in the corpus, nothing
in the user store, no session.

To do the same on a different connection:

```bash
curl -s https://www.cloudflare.com/cdn-cgi/trace | sed -n 's/^ip=//p'      # the address
curl -s "https://stat.ripe.net/data/network-info/data.json?resource=<it>"  # the prefix it sits in
```

**Only IPv4 matters here, and that is a fact with an expiry date.** `api.brevo.com` has no AAAA
record and the Pi has no global IPv6 address, so every call leaves over IPv4. If Sunrise ever turns
IPv6 on for this line, the Pi may start reaching Brevo from an address that is not on the list —
and the symptom will be the one all of these share, a code that never arrives. `ip -6 addr show
scope global` says whether that day has come.

Two alternatives, if the range ever stops being acceptable. **Use a provider that does not do this**:
`IMailSender` has one implementation and adding a second is a small class, and Postmark and Resend —
both named in [../docs/auth-plan.md](../docs/auth-plan.md) — authorise by key alone. Or **accept the
blocking**, which is a real option rather than a shrug: a refused provider now degrades to somebody
reading a code out over the phone, not to nobody being able to sign in.

### Keeping the key alive

Brevo deactivates an API key after 90 days without a successful call, and deletes a free account
after four months without use. Both happen to an installation that is working perfectly: a session
lasts a year from its last use, so once everybody is signed in nobody asks for a code.

```bash
./pi.sh install-mail-cron --to you@example.com   # --remove takes it out again
```

Sends the `mail-test` message at 09:00 on the 1st of every month, from cron, through the same key
and address the codes use. It is a real message rather than a bare API call because that counts as
use of the account as well as of the key, and because it tests the whole path: **a month without one
means nobody new can sign in**. Its output is in `/opt/multisudoku/mail.log`. It needs no deploy, and
a deploy leaves it alone.

A key that was deactivated anyway can be switched back on in Brevo, under SMTP & API. A deleted one
has to be replaced: set `MULTISUDOKU_MAIL_KEY` and deploy.

### When it does not work

```bash
./pi.sh cli mail-test you@example.com
```

Asks the provider whether it will take a message and prints what it said, which is the only way to
tell the four failures apart: a wrong key is a 401, a blocked address is a 403, a sender the account
may not send from is a 400 naming it, and SPF or DKIM failing is *none of those* — it is a 201
followed by silence.

```bash
./pi.sh cli accounts code you@example.com
```

Makes a code and prints it, sending nothing. This is the way in that involves no third party: read
the digits out, and have them typed into the sign-in screen. It ignores the per-address rate limit,
because anybody who needs it has most likely already spent their three asking for a code that was
never going to arrive.

Two consequences of that command worth being deliberate about. It prints a working credential, so it
is not reachable over HTTP and must not become so — what makes it safe is that running it means
already having a shell on the machine that holds the store. And it means a provider outage is an
inconvenience rather than a locked door, which is the whole reason it exists.

**A provider that refuses never changes what the endpoint says.** Asking for a code answers 204
whether the address plays here or not, and that has to stay true when the send fails — otherwise an
invited address would answer differently from a stranger's, and anyone could learn who plays here by
watching which addresses break. The failure is logged as an error, the caller is told nothing, and
the code that could not be sent stays valid so it can be read out.

## What is not done yet

**The player app has no sign-in screen.** The API is ready for one — the session, the cookie, the
one-time codes and the rate limits are all built and tested — but `ui-app` still picks a player from
a list, which only works against a host started with `Auth:PlayerBypass`, which only a development
machine may be. Until phase 4 of [../docs/auth-plan.md](../docs/auth-plan.md) lands, the player
hostname serves an app that cannot sign in; the builder, which authenticates at the edge, is
complete.

## Backups

The Pi backs itself up. `deploy/backup/backup.sh` runs from cron at 04:30, compresses the store and
uploads it over FTP with explicit TLS to a Hostpoint account dedicated to this project, then prunes
the remote to a retention policy. Nobody has to remember anything.

The two halves of the store go on **different schedules**, which is the whole point rather than an
optimisation. The user store is kilobytes and is the one thing here that cannot be made again, so it
goes every night. The corpus is 1.6 GB that `multisudoku import` and `multisudoku rate` will rebuild
— expensively, over days of this machine's cores, but deterministically — so it goes on Sundays: a
week of lost rating work is worth re-spending far more than a nightly 1.6 GB is worth uploading.
Retention follows the same asymmetry: the user store keeps every copy from the last seven days plus
the newest of each of the last three months, so a mistake nobody noticed for a fortnight is still
recoverable, while the corpus simply keeps the newest four.

```bash
# scripts + FTP settings + nightly cron, in one command. Re-run it to change any of the three.
./pi.sh install-backup-cron --host H --user U --password   # --password prompts, unechoed
./pi.sh backup --dry-run                                   # can the account log in? ship nothing
./pi.sh backup                                             # run tonight's job now
./pi.sh backup-status                                      # scheduled? configured? what did it do?
./pi.sh restore-db multisudoku-user-2026-09-14_043001.db.gz   # put one back
```

This is the same shape as SabaiThai's `infra/backup/` on the same Pi, deliberately: one
`backup.sh` that copies, uploads and verifies, one `prune.sh` that applies the retention policy and
can be run on its own (`prune.sh --dry-run` to look first), the same `BACKUP_*` configuration keys,
the same `curl -K -` credential handling and the same `+DELE` pruning. Two projects on one machine
that back up in two different idioms is one idiom too many to keep in your head at 2 a.m.

Four decisions inside the job are worth knowing about, because each of them is a way this could
have been quietly broken instead:

**The API stops for the copy, and always starts again.** A SQLite file read from under a running
writer can hold half a transaction, so the container comes down, the write-ahead log is checkpointed
into the file, and the copy is taken. Measured: **6 seconds** on a nightly run, **32** on a corpus
night, nearly all of it the 1.6 GB copy. Compressing (78 s for the corpus) and uploading happen
afterwards with the service back up, which is what keeps a two-minute run to half a minute of
downtime. An `EXIT` trap starts the API again, so a failed copy, a full disk or a `kill` cannot
leave the deployment down at 04:31.

**Nothing is deleted until the upload is verified.** curl exiting zero means the transfer ended
without an error, not that the bytes are all there. The job asks the server how big the file it now
holds is and compares, and only then prunes. Pruning on an unverified upload is how a retention
policy turns into a deletion policy.

**The password is never an argument.** curl reads the credentials from a config file on stdin, so
they are not in `ps` on a machine shared with another project, and `--password` prompts for it
without echoing rather than taking it on a command line where a shell history would keep it.

**The configuration is not in `deploy/.env`.** It lives in `$PI_PATH/.backup/backup.env`, mode 0600,
for two reasons that both matter: docker compose reads and interpolates `.env`, so a password
containing `$` would be mangled or repeated back in a warning, and `deploy/` is one of the three
directories `pi.sh deploy` deletes before unpacking the new tree. `.backup/` is neither.
[backup/backup.env.example](backup/backup.env.example) documents every key.

The crontab on this Pi is shared with SabaiThai's own nightly backup at 03:30. `install-backup-cron`
only ever adds or removes the line ending in `# multisudoku-backup`, and then reads the crontab back
to prove every other line survived — refusing loudly if one did not.

### Restoring

An untested restore is a belief, not a backup. Rehearse it on something that does not matter:

```bash
# what is on the remote, and the end of the log
./pi.sh backup-status

# fetch one (curl prompts for the password; the account is the full address)
curl --ssl-reqd -u 'backup@example.com' -O \
     ftp://ftp.example.com:21/multisudoku-user-2026-09-14_043001.db.gz

# look at it locally first — it is an ordinary SQLite file once unzipped
gunzip -c multisudoku-user-2026-09-14_043001.db.gz > restored.db
dotnet run --project src/Cli -- --user-db restored.db accounts

# put it back on the Pi: works out from the name which store it belongs in, and asks first
./pi.sh restore-db multisudoku-user-2026-09-14_043001.db.gz
```

`restore-db` stops the API, streams the file into the volume, deletes the `-wal` and `-shm` that
described the store it replaced, starts the API and waits for the health check. Restoring the user
store is the one irreversible thing in `pi.sh`: what it overwrites — every player, session and solve
since that backup was taken — has no other copy, so it asks before it does it.

What this still is not: a point-in-time recovery story. The recovery point is last night, or last
Sunday for the corpus. Litestream streaming the write-ahead log to object storage continuously would
do far better, and remains the answer if a day's worth of solves ever becomes too much to lose.

Nor is it monitored. A password that expires silently is the likeliest way this stops working, and
nothing would say so until somebody ran `backup-status`. A healthcheck ping at the end of
`backup.sh` would close that, and is the obvious next thing.

## Why this is still SQLite

Re-examined when the store became the 3.1M corpus and the deployment became internet-facing; the
answer did not change. Postgres earns its keep when several processes write concurrently, when the
database has to be reachable over a network by more than one instance, or when its analytic and
point-in-time-recovery tooling is wanted. This is one Pi, one container, one writing process,
read-heavy — the case [../docs/persistence-plan.md](../docs/persistence-plan.md) chose SQLite for,
and none of those premises moved. Corpus size is not what decides it: 3.1M rows is unremarkable for
either engine.

Splitting the store into two files made the case stronger rather than weaker. Replacing the corpus
and keeping the user records is one `cat` into a volume and nothing else — no dump, no restore into
a live server, no schema to reconcile — and the two halves keep their own migration histories
without either knowing the other exists.

The part that surprises people: **Postgres would make the backup harder, not easier.** A store that
is one file can be copied, compressed and shipped by a shell script, which is exactly what `pi.sh`
does. A Postgres store needs a second container on the Pi, `pg_dump` on a schedule or WAL archiving,
and a restore rehearsal. Revisit the decision when a second process starts writing, or when
point-in-time recovery matters more than yesterday's file.

## Configuration

Everything has a working default; copy [.env.example](.env.example) to `.env` to change any of it.

| Variable | Default | Meaning |
| --- | --- | --- |
| `MULTISUDOKU_BIND` | `127.0.0.1` | Address the published port binds to. `cloudflared` dials it on loopback, so this is also what `pi.sh deploy` writes unless `PI_BIND` says otherwise |
| `MULTISUDOKU_PORT` | `8081` | Host port |
| `MULTISUDOKU_IMPORT_WHEN_EMPTY` | `true` | Import the bundled corpora when the corpus is empty |
| `MULTISUDOKU_TUNNEL_TOKEN` | *(empty)* | The tunnel's credential. Empty means no tunnel is started, and the deployment is reachable only on what `MULTISUDOKU_BIND` publishes |
| `MULTISUDOKU_ACCESS_TEAM` | *(empty)* | Cloudflare Zero Trust team. Empty means the admin surface refuses everybody |
| `MULTISUDOKU_ACCESS_AUDIENCE` | *(empty)* | AUD tag of the Access application over the builder's hostname |
| `MULTISUDOKU_ACCESS_SERVICE_TOKEN` | *(empty)* | Client ID of an Access service token that counts as an administrator. The **id**, never the secret |
| `MULTISUDOKU_BUILDER_HOST` | *(empty)* | Hostname served the builder. Every other hostname gets the player app |
| `MULTISUDOKU_MAIL_KEY` | *(empty)* | Brevo API key. Empty means one-time codes go to the log instead of to anybody |
| `MULTISUDOKU_MAIL_FROM` | *(empty)* | Address codes are sent from |

The last seven are merged by `pi.sh deploy` rather than rewritten, so a redeploy does not quietly
turn the deployment off. `./pi.sh env` shows what is on the Pi.

Two more exist and are not in the table, because they must never be set here:
`Auth:AdminBypass` treats every caller as an administrator and `Auth:PlayerBypass` accepts an
`X-Player` header as an identity. Both are development conveniences, both are set by
`run_*_local.ps1`, and **the host refuses to start with either of them outside the `Development`
environment** — which the compose file pins to `Production`. The condition is the environment and
not the binding, because the deployment binds loopback too.

Inside the container, `MULTISUDOKU_DB`, `MULTISUDOKU_USER_DB` and `MULTISUDOKU_RESOURCES` point at
`/data/multisudoku.db`, `/data/multisudoku.user.db` and `/app/Resources`, set in the Dockerfile and
repeated in the compose file; none should need changing.

## Notes

- **The memory limit needs a kernel flag on Raspberry Pi OS.** Memory cgroups are off by default
  there, and docker discards `mem_limit` with a warning nobody reads - so the limit that is supposed
  to make the kernel kill *this* container instead of choosing a victim system-wide simply is not
  there, and postgres next door is a fine candidate. `cgroup_enable=memory cgroup_memory=1` in
  `/boot/firmware/cmdline.txt` plus a reboot fixes it. Check it with
  `docker inspect multisudoku-api-1 --format '{{.HostConfig.Memory}}'`: a `0` means discarded. Note
  that a reboot alone is not enough for containers that already exist - they keep the configuration
  they were created with, so recreate them with `./pi.sh down && ./pi.sh up`. The CPU cap does not
  need any of this and has always been in force.
- The process runs as the image's non-root `app` user. The volume is created with that ownership; a
  bind mount instead of a named volume would need its directory chowned to match.
- SQLite runs with `journal_mode=WAL` and `synchronous=NORMAL`, applied per connection. On this Pi
  the whole root filesystem is on NVMe, so the usual worry about writes wearing out an SD card does
  not apply.
- CORS exists only for the two Vite dev servers now, and it carries `AllowCredentials` so the
  session cookie survives a dev server pointed straight at a host. In the deployment it never comes
  up: both UIs are served from the API's own origin, so no request is cross-origin and no preflight
  happens. CORS was never what keeps anyone out — `curl` ignores it — and what does is in
  [`src/Api.Host/Auth/`](../src/Api.Host/Auth/).
- Every endpoint under `/api` belongs to one of three surfaces, and one that belongs to none is
  refused at runtime rather than served. `tests/Api.Host.Tests` starts the host for real and asserts
  both halves of that: the shape of the routing table, and what a stranger actually gets back.
