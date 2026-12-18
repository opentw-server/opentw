# OpenTW Single-Process Operations

This runbook covers the supported self-contained, single-process JSON
deployment. The server is the only process that may hold the state file while
it is online. `OpenTW.Admin` commands are offline operations unless explicitly
described otherwise.

## Package

Build and verify the host-native package:

```bash
OPENTW_BUILD_ID=local tools/publish-release.sh osx-arm64
OPENTW_BUILD_ID=local tools/smoke-release.sh osx-arm64
```

The package and archive are written under `artifacts/release/`. Each package
contains separate self-contained server and admin executables, this runbook, a
launchd template, version metadata, runtime license/notice files, and `SHA256SUMS`.
Packaging requires Python 3 to collect notices unchanged from restored runtime
packs; missing notices fail packaging. `VERSION` fixes the product
release at `1.0.0`; `BUILD_ID` identifies the build separately. Use the same
`OPENTW_BUILD_ID` for publishing and testing a package. Changing build identifiers
does not change the release name. Building the solution requires the .NET SDK
selected by `global.json`; framework-dependent executables target .NET 10.

## Layout

Use versioned application directories and a stable `current` symlink:

```text
/usr/local/lib/opentw/releases/<version>/
/usr/local/lib/opentw/current -> releases/<version>
/usr/local/var/opentw/state.json
/usr/local/var/opentw/backups/
/usr/local/var/log/opentw/
```

Do not store mutable state inside a release directory.

## Initial Install

1. Verify `SHA256SUMS` from inside the unpacked package.
2. Install the package under a new versioned release directory.
3. Create the state, backup, and log directories with access limited to the
   service account.
4. Create at least one game while the service is stopped:

```bash
/usr/local/lib/opentw/current/admin/OpenTW.Admin create \
  --state-file /usr/local/var/opentw/state.json \
  --key A --name "OpenTW" --sectors 1000 --seed 42
```

5. Customize and install the packaged launchd template. Its health and admin
   listeners are loopback-only and must use ports different from gameplay and
   each other. Set `OPENTW_ADMIN_TOKEN` when local users are not equally trusted.
   `OPENTW_DAILY_LOG_LINE_LIMIT` may set the server-wide retained message and
   Daily Journal limit from 1 through 65,535; the default is 20,000.
6. Start the service and verify `/healthz`, `/metrics`, the admin UI, and a
   telnet login.

## Lifecycle

Start and stop the system launchd job:

```bash
sudo launchctl bootstrap system /Library/LaunchDaemons/com.opentw.server.plist
sudo launchctl kill SIGTERM system/com.opentw.server
sudo launchctl bootout system/com.opentw.server
```

Inspect status and health:

```bash
sudo launchctl print system/com.opentw.server
curl --fail http://127.0.0.1:2003/healthz
curl --fail http://127.0.0.1:2003/metrics
open http://127.0.0.1:2004/
```

The loopback health listener accepts at most 32 simultaneous requests. Request
headers are limited to 8 KiB and 64 fields, and each request has a five-second
deadline. Excess connections are closed; oversized headers receive HTTP 431.
Keep probes small and avoid holding idle connections open.

Use `SIGTERM`, not `SIGKILL`, for normal stops. A graceful stop drains client
handlers and flushes pending state. `SIGKILL` recovery is tested, but is a
failure path.

Normal stops announce shutdown and wait 60 seconds before the final notice and
session drain. Configure `OPENTW_SHUTDOWN_DELAY_SECONDS` (0..300) and allow enough
service-manager stop time for the warning plus persistence. See
[server-shutdown.md](server-shutdown.md) for the System-admin countdown, abort,
shutdown-now controls and API. The example systemd unit allows 600 seconds.

Set the service's `TZ` environment variable explicitly to the server's intended
game timezone, for example `America/New_York`. Death delays, daily entry dates,
and EXTERN's configured local schedule use this timezone, not the player's clock.
Changing it requires restarting the process. A prior-day death must not block
entry at the new local midnight while waiting for EXTERN.

EXTERN checkpoints a start marker before changing gameplay, and commits its
effects and completion timestamp in one game checkpoint. On interruption the
server retries the uncommitted run. A failed checkpoint may temporarily delay
commands in the affected game; check server logs for maintenance actor failures
and restore disk access rather than editing the completion timestamp manually.

## Web Administration

The server-hosted administration UI manages the live game catalog at
`http://127.0.0.1:<admin-port>/`. It creates and removes game slots, updates names
and gameplay rules, exports and imports versioned `.otw` edit packages, rebangs
universes, and starts games over from their stored generation settings.

The administration listener defaults to IPv4 loopback (`127.0.0.1`). Use a
loopback reverse proxy or SSH tunnel for remote administration. An explicit
`--admin-bind-address` or `OPENTW_ADMIN_BIND_ADDRESS` accepts an IPv4 or IPv6
address; for example `::1` selects IPv6 loopback, while `0.0.0.0` deliberately
exposes the IPv4 listener on all interfaces. Non-loopback binding requires
operator-managed firewall restrictions and TLS. Set non-default administrator
credentials before exposing the service. Existing direct remote-listener
deployments must choose their intended bind address explicitly when upgrading.

Operation responses and event streams do not expose their recovery request
contents. The owner-only administration state file retains those requests to
resume scheduled work, so it must remain private and be protected with backups.
Its event stream delivers committed events in sequence and requests a browser
refresh if retained history is no longer sufficient for a subscriber.

Live settings changes checkpoint the current universe identity and persist a
private recovery intent before applying revised settings. The new revision and
success event commit only after the revised gameplay state is checkpointed. While
an intent is pending, configuration reads/edits and destructive replacements for
that game return a conflict rather than treating an uncommitted draft as durable.
Gameplay keeps its running game object. The administration worker retries pending
settings when idle, and startup recovers them before accepting game sessions.
Recovery never rolls back the whole live game or re-grants an unchanged turn policy.

Queued create, rebang, reset and import jobs checkpoint the new game with the
job ID before making it available. On restart, a matching checkpoint lets the
worker finish the audit and status without replacing the game again. A job
without a checkpoint can resume, provided its target universe still matches.

Back up the gameplay and administration files together. Resolve pending intents
before rolling back to older binaries that do not understand them. Recovery refuses
to apply an intent to a different universe identity. This protocol adds two gameplay
checkpoints per settings update; large populated-game edit latency must be measured.
It does not make every administration action an atomic cross-file transaction.

Observer eligibility and tavern-wall clearing also use durable recovery intents.
Snapshot schema 77 retains the last applied action receipt so replay after a
control-file failure does not clear newer posts or overwrite later eligibility
changes. Startup and the idle administration worker finish pending actions;
conflicting administration mutations wait for recovery. Keep gameplay and
administration backups coordinated. These receipts do not cover every live-record
or roster mutation, and they do not change the OpenTW 1.0.0 release identity.

Automatic startup fallback from a missing or unreadable primary invalidates admin
editing revisions before writing the recovered checkpoint and opening listeners.
The recovery source backup is retained. An old browser form must reload the current
configuration rather than reuse its pre-recovery revision. Explicit offline CLI
restore writes an owner-only `.restore-pending` marker before replacing the
primary. Startup invalidates old admin editing revisions and commits its recovery
event before acknowledging that marker and opening listeners. A failed restore
attempt may conservatively invalidate tokens as well. Do not remove the marker
manually to bypass failed recovery bookkeeping. On gameplay-only restore, startup
invalidates pending settings and live-edit intents, and marks unfinished admin
jobs as failed. Completed audit history is retained. Review the restored state
before confirming and submitting a change again. To retain pending work, restore
a coordinated pre-upgrade gameplay and administration backup into a stopped,
isolated instance; do not pair restored gameplay with a newer control file.

Game snapshot schema 75 retains each alien homeworld's stable race identity across
capture, renaming and movement. Older snapshots infer that identity only when a
single planet has the matching race creator; ambiguous records are not guessed.
Keep a pre-upgrade backup for rollback: older binaries cannot read newer snapshot
schemas. The OpenTW release version remains 1.0.0.

Game snapshot schema 76 also stores authoritative planet-owner identities for
traders, corporations, alien races, unclaimed and rogue planets. Display names
remain presentation text, not permission keys. Legacy owner labels migrate when
they identify a single owner; ambiguous labels remain unresolved and require an
administrator to choose the owner in the live planet editor. Changing a trader's
alias or corporation does not transfer personally owned planets. Offline repair
tools must update the ownership identity as well as the displayed owner name.

Import requests are limited to 256 MiB, including non-seekable streams. Failed
admission removes unadmitted upload staging files. Operation timing must name a
supported mode; a scheduled date is valid only for a future maintenance window.

The initial browser credentials are `admin` / `admin`. Set
`OPENTW_ADMIN_USER` and `OPENTW_ADMIN_PASSWORD` (or the corresponding
`--admin-user` and `--admin-password` options) to seed the first System admin.
Once the identity file exists, use Settings > Accounts to change credentials;
environment defaults no longer overwrite saved accounts.
Successful browser logins create an HTTP-only, same-site session cookie that
expires after 12 hours or on server restart. `OPENTW_ADMIN_TOKEN` remains a
separate full System-admin bearer-token path for trusted automation and direct API access.
Settings > Accounts supports Game admin (assigned games), Server admin (all
games), and System admin (all games plus server settings and web accounts).
Account updates revoke that account's existing browser sessions immediately.
Back up `<state-file>.web-admin.json` separately: it contains server identity
and salted password hashes, is owner-readable/writable on Unix, and is never
part of a game edit export. Keep at least one enabled System admin.

The Settings workspace groups common controls by task, provides global search
and an Advanced switch, labels each field by effect timing, and shows an old/new
review before applying. Settings changes are atomic in-place transitions: an
active session retains the same game object and reads revised live-safe rules on
its next command or scheduled action. Universe topology fields are stored as the
plan for the next rebang and do not rewrite the running universe.

New-game and replacement workflows include packaged configuration presets. The
catalog currently contains the OpenTW standard profile plus configuration-only
captures from local TWX profiles. The extraction allowlist reads supported
`$GAME~...` configuration variables only; it does not read or package `.xdb`
database contents, generated sectors, players, hosts, login credentials, or
tokens. A loaded preset is always an editable draft and can be saved as the
slot's custom configuration.

An `.otw` export contains configuration and ship, planet, and alien catalogs
only. It contains no generated sectors, players, runtime state, or game
database. Importing it creates a fresh universe. TWA archives are accepted only
as legacy read-only import or conversion input. See
[opentw-edit-package.md](opentw-edit-package.md).

For offline export, use a `.otw` destination:

```bash
/usr/local/lib/opentw/current/admin/OpenTW.Admin export-game \
  --state-file /usr/local/var/opentw/state.json \
  --key A --output /path/to/opentw-A-edit.otw
```

This is separate from backup. To preserve an active game and its database,
follow the backup workflow below instead of exporting an edit.

The web console runs create, rebang, start-over, remove, and import as persisted
jobs. Rebang, start-over, removal, and replacement import drain and temporarily
block only their target game; other games remain playable. Jobs can run now,
wait for the target game to become empty, or wait for a maintenance time, and
can optionally disconnect target-game sessions. A readable SHA-256-protected
full-state snapshot is created before the point of no return. Ordinary settings
updates do not require players to disconnect. Destructive jobs validate the
exact selected game key and name; the web console supplies both from the
selected game rather than asking the administrator to retype them. Removing a
slot requires Server or System admin access; Game admins cannot remove their
assigned slots. The legacy v1 lifecycle routes retain their global zero-session
gate for compatibility. Protect the public admin listener with a host firewall
or a reverse proxy with authentication and TLS.

The shipped preset catalog combines the downloaded MicroBlaster TWA game
edits with the local TWA edits in `games/`. Each source is converted to OpenTW's configuration-only `.otw` format,
including its ship, planet, and alien catalogs but excluding the universe
database and underground password. To regenerate it during development:

```bash
dotnet run --project src/OpenTW.PresetBuilder -- \
  "$OPENTW_PRESET_INPUT" \
  src/OpenTW.Server/AdminWeb/presets \
  games
```

`OPENTW_PRESET_INPUT` identifies the external directory containing importable edit
packages. Local filenames supply the preset names. A matching filename slug replaces
the bundled preset while retaining its ID; other local edits are additions.
`games/StarWars.twa` replaces MicroBlaster's StarWars, while `BattleSTAR.twa`,
`SubzeroStarTrek.twa`, and `UltimateBorg.twa` add three presets, for 91 bundled
edits. Source metadata identifies these four as `local-twa-edit`. Omitting the optional third argument
builds only the original MicroBlaster collection.

In the planet catalog editor, **Citadel treasury > Daily interest (%)** sets
the treasury rate for each planet class. An omitted
`treasuryDailyInterestPercent` in a planet definition defaults to 2%; 0%
disables interest and negative rates reduce the balance. OpenTW accepts -10%
through 100% and preserves the setting in its packages. Newer TWA planet
records carry a signed rate in tenths of a percentage point; older records
retain the 2% default.

TWA imports default to owner-based capacity limits with buyouts disabled:
2,000 ships and 10,000 planets per corporation, plus 500 ships and 5,000
planets per user. In the web console, enabling **Allow buyouts** switches the
game to the traditional shared maximum-ship and maximum-planet registries.
Changing either mode or its limits is live and preserves existing assets; only
new allocations are blocked while an active limit is full.

Converted TWA edits normalize transport timing for the simplified web editor:
latency defaults to 50 ms, the global move delay defaults to zero, and legacy
Normal/Quarter/Third/Half/Double action-delay modes become explicit millisecond
values clamped to the editor's 0–250 ms range. The web editor stores those
values as constant delays while classic server reports continue to expose
script-compatible timing and crime settings.

The web editor constrains maximum port capacity to 2,000–512,000 units. Existing
schema-48 configurations below that range migrate to 2,000; imported TWA edits
are clamped to the same supported range.

## Backup And Validation

Stop the service before using the admin executable. Validate the primary and
automatic backup:

```bash
/usr/local/lib/opentw/current/admin/OpenTW.Admin validate \
  --state-file /usr/local/var/opentw/state.json
```

Create a timestamped manual backup on a separate durable volume:

```bash
/usr/local/lib/opentw/current/admin/OpenTW.Admin backup \
  --state-file /usr/local/var/opentw/state.json \
  --output /usr/local/var/opentw/backups/state-YYYYMMDD-HHMMSS.json
```

The backup command refuses to overwrite an existing destination. Retain
multiple validated manual backups; `state.json.bak` is only the automatic
previous-snapshot copy.

## Upgrade

1. Build and smoke the new package.
2. Stop the service gracefully.
3. Validate state and create a timestamped manual backup.
4. Install the new package in a new release directory.
5. Atomically repoint `current` to the new release.
6. Start the service and verify health, metrics, login, and expected game list.
7. Keep the prior release and pre-upgrade backup until the observation window
   closes.

## Restore And Rollback

For a corrupt primary with a valid automatic backup, keep the service stopped:

```bash
/usr/local/lib/opentw/current/admin/OpenTW.Admin restore-backup \
  --state-file /usr/local/var/opentw/state.json
```

This validates `state.json.bak`, archives the current primary as a unique
`.pre-restore.*` file, restores atomically, and validates the result.

For a release rollback:

1. Stop the service.
2. Preserve the failed primary and logs.
3. Repoint `current` to the prior version.
4. Restore the pre-upgrade manual backup only if validation or migration
   behavior requires it.
5. Validate with the prior admin executable.
6. Start and verify health plus authenticated gameplay.

Never overwrite the only known-good state or backup during recovery.

Rehearse the versioned symlink workflow against a copied representative state
before changing a live job:

```bash
tools/smoke-upgrade-rollback.sh \
  artifacts/release/opentw-<old>-osx-arm64 \
  artifacts/release/opentw-<new>-osx-arm64 \
  /path/to/representative-state.json
```

The drill never opens the source state for writing. It validates and starts the
baseline package, creates a pre-upgrade backup, switches to the candidate, and
then switches back. If the prior admin cannot validate the migrated copy, the
drill preserves the post-candidate state and atomically restores the validated
pre-upgrade backup before starting the baseline again.
