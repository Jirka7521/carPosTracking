# CarPosAPI

> ### ⚠️ Non-commercial test project
>
> Part of **[carPosTracking](../../README.md)** — a personal project built for learning and
> experimentation. **Not a product, not a service**: no warranty, no support, no uptime
> expectation. Licensed under the [PolyForm Noncommercial License 1.0.0](../../LICENSE) —
> **commercial use is not permitted**.
>
> The system handles precise vehicle location data, which is personal data under the GDPR.
> See the privacy policy at `/privacy` and the terms of use at `/legal`.

The web backend of **carPosTracking**. Two things live in one process:

1. **An MQTT ingest pipeline** — it subscribes to the broker, decrypts the
   ESP32's end-to-end-encrypted GNSS fixes, validates them and stores them in
   PostgreSQL.
2. **A REST API for the dashboard** — accounts and sessions, devices and their
   provisioning, positions, device sharing, and each device's **remote settings**.

Remote settings are the one place the API talks *to* a device rather than about
it: every saved revision is published retained to `devices/<id>/config`, and the
device reports back which revision it is running. See
[Remote device settings](#remote-device-settings) below.

## How it works

```
ESP32 ──(WSS, QoS 2)──► Mosquitto ──(WSS, QoS 2)──► MqttIngestService
   devices/GNSS01              devices/+                    │
   JSON array of encrypted                                  ▼
   envelopes (RSA-3072 OAEP-SHA256                    IngestPipeline
   wrapped AES-256-GCM)                 topic guard → device lookup → decode
                                        → decrypt → validate → batch insert
                                                            │
                                                            ▼
                                        PostgreSQL (devices, positions)
                                        INSERT … ON CONFLICT DO NOTHING
                                                            │
  ESP32 ◄──(encrypted ack)── Mosquitto ◄─────────── MqttAckPublisher
        devices/GNSS01/ack             stored[] / rejected[] per envelope id

ESP32 ──(WSS, QoS 2)──► Mosquitto ──(WSS, QoS 2)──► MqttIngestService
   devices/GNSS01/status    devices/+/status                │
   online / offline+reason                                  ▼
   + the Last Will, published                      StatusIngestPipeline
   by the BROKER on a dead session      device lookup → decode → decrypt
                                        → validate + classify → write
                                                            │
                                                            ▼
                                        PostgreSQL (device_events,
                                        devices.last_online_at)
```

Key properties:

- **At-least-once, deduplicated.** MQTT QoS 2 + a persistent broker session
  (clean_session=false, stable client id `carpos-api`) mean nothing is lost
  while the API is down; the unique index on `(device_id, fix_time)` plus
  `ON CONFLICT DO NOTHING` make redelivery and backlog replays harmless.
- **Poison-safe.** Malformed, undecryptable or invalid envelopes are logged
  (aggregated, without coordinates — location data is personal data) and
  consumed; only database outages trigger redelivery (unacknowledged message +
  reconnect after a pause).
- **Delivery is confirmed, not assumed.** After a successful write the API
  publishes an encrypted ack to `devices/<id>/ack` naming, per envelope id, what
  was `stored` and what was `rejected` (with the reason). The firmware clears a
  fix from its SD card only on that ack — a broker QoS-2 ack alone proves only
  that Mosquitto took the message. The ack is published **only** on the success
  path: a database outage stays unacknowledged so the broker redelivers.
- **Keys encrypted at rest.** Device RSA-3072 private keys are stored in
  `devices.private_key_ciphertext`, AES-256-GCM-encrypted under a 32-byte
  master key with the device id as associated data. They are never logged and
  must never be exposed by any endpoint.
- **The ack key runs the other way, and never touches this server.** An ack is
  sealed *to* the device, so the device holds the private half and
  `devices.ack_public_key_pem` holds only the public one. That key pair is
  generated off-server — with `openssl` and `--ack-public-pem`, or in the
  operator's browser from the dashboard, which posts back only the public half to
  `POST /api/devices/{deviceId}/ack-key`. No endpoint, DTO or rendered `Config.h`
  ever carries a device private key, and the import path rejects a PEM that
  contains one.
- **Fail-fast startup.** Missing connection string, MQTT password, or a
  missing/short master key aborts startup, as does a broker URI that is not
  `ws`/`wss`/`mqtt`/`mqtts` — so a typo like `http://` fails at boot rather than
  surfacing as a warning inside the reconnect loop. Plaintext schemes *are*
  allowed: the deployed API reaches Mosquitto over the host's container network,
  and the telemetry is end-to-end encrypted either way (see
  [`Options/MqttOptions.cs`](Options/MqttOptions.cs)).
- **Single instance only.** The persistent session is keyed by the MQTT client
  id — two instances would kick each other off the broker.

## Device status — why a tracker went offline

Each device says why it is leaving, what woke it and how its motion wake moved on,
and the broker says it for the device when it cannot. Everything arrives on
`devices/<id>/status`, sealed in the same envelope as a fix (so the broker still
sees only ciphertext), as a JSON array — one envelope for a live message, many for
a burst the device kept on its SD card while out of range. The decrypted payload is
`Dtos/DeviceStatusPayloadDto`:

| Message | When | Stored as (`device_events`) |
|---|---|---|
| `{"type":"offline","reason":"sleep","sleep_s":300}` | before a deep sleep on the reporting interval | `offline` / `sleep` / **normal** |
| `… "reason":"sleep_no_motion"` | before a deep sleep because the car was found parked (motion wake armed) | `offline` / `sleepNoMotion` / **normal** |
| `… "reason":"power_off"` | the power switch was turned off | `offline` / `powerOff` / **normal** |
| `… "reason":"battery_low"` | the pack fell below the firmware's cut-off | `offline` / `batteryLow` / **alert** |
| `… "reason":"error","detail":"gnss_init"` | a fault the firmware caught itself | `offline` / `error` / **error** |
| `… "reason":"connection_lost"` | the **Last Will** — published by the broker ~1.5× the keep-alive after a session dies without a goodbye (crash, power cut, lost link) | `offline` / `connectionLost` / **error** |
| `{"type":"online","reset_reason":"PANIC"}` | first connection after a boot | `restart` / `crash` / **error** (also `INT_WDT`, `TASK_WDT`, `WDT`, `SW`) |
| `… "reset_reason":"BROWNOUT"` | | `restart` / `powerLoss` / **alert** |
| `… "reset_reason":"POWERON"` | | `restart` / `powerOn` / **normal** |
| `{"type":"online"}` (or `DEEPSLEEP`, `EXT`) | every other connection | no row — only `devices.last_online_at` moves |
| `{"type":"wake","reason":"timer"}` | woke from deep sleep on its timer | `wake` / `timer` / **normal** |
| `… "reason":"accelerometer"` / `"power_switch"` | woke because the car moved / the switch was turned on | `wake` / `accelerometer` / `powerSwitch` / **normal** |
| `{"type":"motion","reason":"checking"}` | the boot began a check for movement | `motion` / `checking` / **normal** |
| `… "reason":"activity"` / `"motion_on"` | a check began on a jolt while awake / because motion wake was switched on | `motion` / `activity` / `motionOn` / **normal** |
| `… "reason":"moving"` | a fast fix — the trip started | `motion` / `moving` / **normal** |
| `… "reason":"no_motion"` / `"stopped"` | a check found the car parked / a trip ended | `motion` / `noMotion` / `stopped` / **normal** |
| `… "reason":"motion_off"` | motion wake was switched off | `motion` / `motionOff` / **normal** |
| `{"type":"bluetooth","reason":"found","detail":"accelerometer","bt_found":["<ref>"]}` | a search for known Bluetooth devices found some; `detail` says what started it (`accelerometer` / `interval`) | `bluetooth` / `found` / **normal** |
| `… "reason":"not_found"` | the search found none | `bluetooth` / `notFound` / **alert** |

Two more types, `bt_pairing` and `bt_removed`, and two fields of `online`, `cmd_nonce`
and `bt_known`, belong to the command exchange and add no row by themselves — see
[Known Bluetooth devices](#known-bluetooth-devices).

Optional fields everywhere: `time_utc` (only while the device trusts its clock),
`battery_pct` (0 = charging), `sleep_s`, `detail`. A bad optional field is dropped
to null; an unknown `type` or `reason`, or a payload whose `device` does not match
the topic, rejects the message. `wake` and `motion` never move
`devices.last_online_at`: they may describe something that happened hours ago.

- **Severity is decided here, never on the device** —
  [`Services/Ingest/DeviceEventClassifier.cs`](Services/Ingest/DeviceEventClassifier.cs)
  is the only mapping, pinned by `DeviceEventClassifierTests`. Re-judging a reason
  is an API deploy, not a reflash of every tracker.
- **The event time is `occurred_at`.** Normally the server's receive time — the
  Last Will is sealed when the device connects and published whenever the broker
  gives up on it, so it carries no clock, and a live message is published at the
  moment it describes. But offline, wake and motion events said out of range wait
  on the device's card and arrive late, so when `time_utc` is more than two minutes
  before the receive time (`DeviceStatusWriter.ReplayThreshold` — beyond transit
  and clock drift) the device's clock is the event's time instead, never later than
  the receive time. The Events tab, its range filter, the badge's latest-offline
  pick, range erasure and the export all go by `occurred_at`; `received_at` and
  `device_time` are kept beside it.
- **No dedupe, no API ack** (except Bluetooth searches: the same time and trigger is
  the same search). A status message has no natural identity — the Last
  Will is legitimately the same bytes after every reconnect within one boot. The
  device clears its card on the broker's QoS-2 ack alone: this API's persistent
  session keeps the message through an outage, and a rejection is final. A QoS-2
  redelivery after a crash between commit and PUBREC, or a burst the device
  re-sends because the broker's ack never reached it, can repeat rows; that is
  accepted.
- **"Online" is two signals.** `devices.last_online_at` (set by online messages, even
  when no fix follows) and `devices.last_seen_at` (set by positions). The dashboard
  treats a device as back when either is newer than its last offline event, so a lost
  online message cannot leave it looking offline.
- **The broker ACL must let each device WRITE its status topic** — see
  [One-time server setup](#mosquitto--ingest-account--acl--persistence). Mosquitto
  checks the will topic against it too, so deploy the ACL before firmware that sets one.

## Configuration

[`appsettings.json`](appsettings.json) is committed and **secret-free**, and
doubles as the **example**: every key the API needs is listed there, with the
secret ones left empty. Ingest limits have code defaults in
[`Options/IngestOptions.cs`](Options/IngestOptions.cs).

These four keys are secrets and are blank in the committed file:

| Key | Meaning |
|---|---|
| `ConnectionStrings:CarPos` | Npgsql connection string (BE role, TLS — see below) |
| `Mqtt:Password` | Broker password for the `carpos-api` account |
| `DeviceKeyProtection:MasterKeyBase64` | Base64 of exactly 32 random bytes |
| `Jwt:SigningKey` | HMAC-SHA256 key for session tokens, **≥ 32 bytes** |

Delivery acks are configured under the same `Mqtt` section, all non-secret:

| Key | Default | Meaning |
|---|---|---|
| `Mqtt:AckEnabled` | `true` | Master switch. `false` restores the pre-ack behaviour (devices never hear back and fall back to their own timeout) — a useful kill switch if the broker ACL is wrong. |
| `Mqtt:AckQos` | `1` | At-least-once is right: verdicts are keyed by envelope id, so a duplicate ack is idempotent. |
| `Mqtt:AckPublishTimeoutSeconds` | `5` | Bounds the publish. The ack is sent from inside the message handler MQTTnet awaits, so an unbounded wait for a PUBACK could stall ingest behind its own reply. |

The two subscriptions are configured beside them:

| Key | Default | Meaning |
|---|---|---|
| `Mqtt:TopicFilter` | `devices/+` | Position batches. One id segment, so no `devices/x/…` topic ever matches it. |
| `Mqtt:StatusTopicFilter` | `devices/+/status` | Status messages and Last Wills (see [Device status](#device-status--why-a-tracker-went-offline)). A second filter rather than `devices/#`, which would also deliver this API's own `/ack`, `/config` and `/schedule` publishes back to it. |

`Jwt:SigningKey` has no default and no fallback: anyone holding it can mint a
session for any account, so a deployment without a real one refuses to start.
Rotating it invalidates every active session, which is the intended effect.
Generate one with `openssl rand -base64 48`.

The `Privacy` section names who is answerable for the personal data this system
holds, and which privacy-policy version is in force. None of it is secret:

| Key | Default | Meaning |
|---|---|---|
| `Privacy:ControllerName` | `Jiri Majer` | The controller, as published in the privacy policy and the Art. 30 record. |
| `Privacy:ControllerContactEmail` | `SET-CONTROLLER-CONTACT-EMAIL` | Where data-subject requests go. **The API refuses to start outside Development while this is still the placeholder** — a published policy naming no reachable contact is worse than no policy, because it looks like an answer. |
| `Privacy:PolicyVersion` | `2026-12-24` | Versions the terms of use **and** the privacy policy together — one acceptance covers both. Stamped on every account that accepts it at registration, and required to match on register. Bump it whenever either changes materially; the text lives in `FE/src/i18n/locales/{en,cs}/legal.json`. |

The `Sharing` section caps temporary share links. Neither key is secret:

| Key | Default | Meaning |
|---|---|---|
| `Sharing:MaxWindowDays` | `30` | Longest window one link may cover, measured from its own start rather than from now. The failure mode this guards against is not a broken link but a forgotten one — a share created "just for now" with an end date years out is a permanent public tracker nobody remembers making. |
| `Sharing:MaxLiveLinksPerDevice` | `10` | How many *live* links one device may carry. Expired and revoked links do not count, so this never blocks re-sharing. |
| `Sharing:InvitationLifetimeDays` | `7` | How long an invitation link (sharing with another account) stays acceptable. It works once either way. |
| `Sharing:MaxPendingInvitationsPerDevice` | `10` | How many open invitations one device may have at once; expired ones are cleared when a new one is made. |

The `Jwt` section carries three further keys for share tokens. `Jwt:ShareIssuer`
and `Jwt:ShareAudience` **must differ from `Jwt:Issuer` and `Jwt:Audience`**, and
the API refuses to start if they do not. Share tokens are signed with the same
`Jwt:SigningKey` as sessions, so those two values are the entire separation
between an anonymous visitor and an account holder — set them alike and every
share link silently becomes a login. `Jwt:ShareLifetimeHours` (default `12`) caps
a share session; the link's own window caps it further, whichever is shorter.

| Key | Default |
|---|---|
| `Jwt:ShareIssuer` | `carpos-share-api` |
| `Jwt:ShareAudience` | `carpos-share` |
| `Jwt:ShareLifetimeHours` | `12` |

The `AuthCookie` section controls how the session is carried. The defaults are
the production values; the only one normally worth changing is
`AuthCookie:SecureCookies`, which [`appsettings.Development.json`](appsettings.Development.json)
sets to `false` — over plain HTTP a `Secure` cookie is never sent back, so
sign-in would appear to succeed and every following request would 401.
`false` does not switch the flag off everywhere: a cookie issued in answer to a
request that arrived over **HTTPS** (as resolved from the trusted proxy's
`X-Forwarded-Proto`) is `Secure` regardless. So a deployment serving the public site
through the TLS tunnel and the dashboard on a plain-HTTP LAN address sets `false`
and still gets `Secure` cookies on the public side. `true` forces the flag on every
response, plain HTTP included.

It also names `AuthCookie:ShareCookieName` (default `carpos_share`), the
`HttpOnly` cookie an anonymous share visitor holds. It is separate from the
session cookie so the two credentials cannot be confused at any layer: different
cookie, different authentication scheme, different issuer and audience. A browser
holding both — somebody checking a link they created themselves — sends both, and
each endpoint reads only the one it asked for.

Leaving them empty is deliberate — startup validation rejects blank secrets, so
a missing local file fails fast with a clear message instead of a confusing
error on the first message.

### Resilience and limits

None of these are secret, and all have working defaults.

| Key | Default | Meaning |
|---|---|---|
| `Kestrel:Limits:MaxRequestBodySize` | `262144` (256 KB) | Caps an inbound request body. Kestrel's own default is ~30 MB, and nothing here comes near either number: the largest legitimate request is a device registration carrying up to 32 share grants (~11 KB), and the next is a 4 KB public key. Position fixes do not arrive over HTTP at all — they come in over MQTT, capped separately by `IngestOptions`. Exceeding it answers **413**. |
| `Logging:LogLevel:Microsoft.EntityFrameworkCore.Database.Command` | `Warning` | EF logs every statement it executes at `Information`, which under the `Default` level fills the log with query text and buries what it exists to surface. [`appsettings.Development.json`](appsettings.Development.json) turns it back up, where reading the SQL is the point. |

**Transient database faults are retried in-process** — three attempts inside five
seconds, via Npgsql's `EnableRetryOnFailure`. A failover, a reset connection or a
pool timeout is a few seconds of bad luck rather than a failed request, and only a
fault that outlives the retries reaches the caller as a 500. Note the consequence
for anyone adding code: EF refuses a hand-opened transaction outside an execution
strategy, so a new `BeginTransactionAsync` must be wrapped in
`Database.CreateExecutionStrategy().ExecuteAsync(...)`, and **its body must be
safe to run twice** — see the comments in `DeviceService.CreateAsync` and
`DeviceConfigRevisionWriter` for the two traps (a change tracker still holding the
failed attempt's entities, and an in-memory counter already incremented by it).

**No background worker can take the API down.** The MQTT ingest, the schedule
worker and the trip worker each supervise their own loop and restart it after a
bounded pause (the trip worker backs off from 1 up to 10 minutes), and the host is configured not to stop when a background service throws. A
worker that dies anyway shows up on `/health` rather than as an outage.

### `Hosting:PathBase` — published under a path prefix

The Cloudflare tunnel in front of this deployment routes
`https://jimajer.cz/carPosAPI/*` here and forwards the prefix **as part of the
path** — a tunnel has no way to strip it. `Hosting:PathBase` (default
`/carPosAPI`) is what the API strips back off, via `UsePathBase` as the very
first step of the pipeline in [`Program.cs`](Program.cs).

It strips the prefix only from requests that actually carry it, so **both
spellings work at once** and nothing that addressed the API before has to change:

| Request | Reaches |
|---|---|
| `GET /health` | the healthcheck, from inside the compose network |
| `GET /carPosAPI/health` | the same endpoint, through the tunnel |
| `GET /api/me` | the frontend's nginx proxy, unchanged |
| `GET /carPosAPI/api/me` | the same endpoint, through the tunnel |

Matching is case-insensitive, and generated URLs (a `201`'s `Location` header)
get the prefix back automatically, because ASP.NET Core keeps it in
`HttpRequest.PathBase`. Set the key to an empty string to serve at the root only;
the value must be absolute and carry no trailing slash, which is validated at
startup.

The frontend does not use this: its nginx proxies `<prefix>/api/` to the API as
`/api/`, so the dashboard works whether or not the API's own tunnel route exists.

### `ReverseProxy` and `AllowedHosts` — behind the proxies

Requests reach the API through two proxies: the frontend's nginx
(`192.168.124.6`, for `/carPosFE/api/*`) and the Cloudflare tunnel connector
(`192.168.122.50`, which routes `/carPosAPI/*` here directly). The containers sit
on a macvlan VLAN, so other hosts can reach port 8080 as well — which is why
forwarding headers are believed **only from those two addresses**
([`Middleware/ForwardedClientResolver.cs`](Middleware/ForwardedClientResolver.cs)):

| Peer | Client address used for rate limits and logs |
|---|---|
| a `CloudflareTunnelProxies` address | `CF-Connecting-IP` (Cloudflare sets it; a visitor cannot) |
| a `TrustedProxies` address | the right-most `X-Forwarded-For` entry (nginx writes exactly one) |
| anyone else | the peer itself — its headers are ignored |

`X-Forwarded-Proto` follows the same trust, and decides whether HSTS is sent.

| Key | Default | Meaning |
|---|---|---|
| `ReverseProxy:TrustedProxies` | `192.168.124.6,192.168.122.50` | Comma-separated IPs whose `X-Forwarded-*` headers are believed. Empty trusts nobody. Invalid entries (a CIDR, a host name) fail start-up. |
| `ReverseProxy:CloudflareTunnelProxies` | `192.168.122.50` | Comma-separated IPs whose `CF-Connecting-IP` is believed and preferred. |
| `AllowedHosts` | `*` | Host headers the API answers (others get **400**). The deployment bundle sets it from `API_ALLOWED_HOSTS`, defaulting to `jimajer.cz;localhost;127.0.0.1;<BE_HOST>;<FE_HOST>` — the tunnel's host, loopback, the name the healthcheck and nginx's upstream use, and the frontend's LAN name (nginx forwards the browser's `Host`). |
| `DeviceRegistration:MaxActiveDevicesPerUser` | `20` | Active devices one account may have registered itself. Deleting one frees a slot. |
| `Registration:Mode` | `InviteOnly` | Who may sign up: `InviteOnly` (a single-use code from [`create-registration-invite`](#create-registration-invite--let-someone-sign-up)), `Open` (anyone) or `Closed` (nobody; existing accounts keep working). |
| `Registration:InviteLifetimeDays` | `14` | How long a newly minted invite code stays usable, unless the CLI is given `--days`. |

Override from the environment as `ReverseProxy__TrustedProxies` etc. — the lists
are plain strings so an environment variable replaces them whole.

### `Mqtt:BrokerUri` — one address, two consumers

There is a single broker address, and it does two jobs: it is what this API
dials, **and** what device provisioning writes into the firmware snippet as
`kMqttBrokerUri`. In the deployed stack it points at Mosquitto on the shared
container network, so no MQTT traffic leaves the host:

```jsonc
"Mqtt": { "BrokerUri": "mqtt://mqtt.local:1883" }
```

`mqtt.local` is the network alias the broker stack gives the Mosquitto service
and `1883` is its internal TCP listener. Not the WebSocket listener (`9001`):
that is the internet's entrance through the tunnel, with its own, smaller set of
accounts and its share of everyone's connection limit. Development keeps whatever
`appsettings.Local.json` sets (normally the public `wss://` URI), because outside
Docker that alias does not resolve. The broker refuses the API's `dashboard`
account on that public listener by default (`DASHBOARD_ON_WEBSOCKETS=false` in
`Container/MQTTBroker/.env`), so a dev API dialling the public URI gets no MQTT
connection — `/health` reports `mqtt` as degraded, everything else works — until
that flag is set to `true` on the broker for the session.

**Plaintext schemes are accepted** (`ws`, `mqtt`) alongside the TLS ones. TLS is
not required because the deployed hop stays on the host's container network, and
telemetry is already end-to-end encrypted by the firmware — so the transport
carries ciphertext either way. What a plaintext hop does expose is the broker
password, to anything able to read traffic on that network. Startup still rejects
anything outside `ws`/`wss`/`mqtt`/`mqtts`, so a typo fails fast.

> ⚠️ **Provisioning caveat.** Because devices are handed this same value, an
> address that only resolves inside the container network is **not reachable by a
> device**. With `mqtt://mqtt.local:1883` configured, the `kMqttBrokerUri` line in
> a generated snippet must be replaced by hand with something the device can
> actually reach before flashing it.

### Development — `appsettings.Local.json`

Real values go in **`appsettings.Local.json`** next to `appsettings.json`. The
file is **git-ignored** (root [`.gitignore`](../../.gitignore)), optional, and
loaded last in [`Program.cs`](Program.cs) — so it overrides everything below it,
including user-secrets and environment variables. It is also excluded from
`dotnet publish` output, so it can never ride along into a deployment.

```jsonc
{
  "ConnectionStrings": {
    "CarPos": "Host=jimajer.cz;Port=5432;Database=carpos;Username=BE;Password=<BE password>;SSL Mode=VerifyFull;Root Certificate=<path to ca.crt>"
  },
  "Mqtt": { "Password": "<carpos-api broker password>" },
  "DeviceKeyProtection": { "MasterKeyBase64": "<base64 of exactly 32 random bytes>" },
  "Jwt": { "SigningKey": "<at least 32 bytes of random text>" }
}
```

Generate the master key once and keep it safe — losing it makes stored device
keys undecryptable. To change it, re-encrypt the stored keys with the
[`rotate-master-key`](#rotate-master-key--replace-the-master-key) CLI mode; just
swapping the value makes every device key unreadable:

```powershell
$bytes = [byte[]]::new(32)
[System.Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
[Convert]::ToBase64String($bytes)
```

**user-secrets still work** and remain a fine alternative if you would rather
keep secrets outside the repo folder entirely — `appsettings.Local.json` simply
wins when both define the same key:

```powershell
dotnet user-secrets set "Mqtt:Password" "<carpos-api broker password>"
dotnet user-secrets set "ConnectionStrings:CarPos" "Host=…;Username=BE;Password=<BE password>;SSL Mode=VerifyFull;Root Certificate=<path to ca.crt>"
```

### Production — environment variables

No `appsettings.Local.json` exists on a server. The same keys use `__`
separators: `ConnectionStrings__CarPos`, `Mqtt__BrokerUri`, `Mqtt__Password`,
`DeviceKeyProtection__MasterKeyBase64`, `Jwt__SigningKey`, `Hosting__PathBase`
(from the optional `API_PATH_BASE`).

**The four secrets arrive as files**, not variables: the bundle mounts
`secrets/<key>` read-only at `/run/secrets/<key>` (e.g.
`/run/secrets/Jwt__SigningKey`) and the key-per-file configuration provider reads
them, `__` becoming `:`. A file wins over an environment variable of the same name,
and without the directory environment variables work as before. Docker stores a
container's environment in plain text in its config on the host and prints it in
`docker inspect`; a mounted file is neither. They are supplied by the deployment
bundle's git-ignored `.env`, which is generated by
[`../../scripts/Publish-Deployment.ps1`](../../scripts/Publish-Deployment.ps1)
(Ctrl+Shift+M) from the template in
[`../../scripts/deploy-template/`](../../scripts/deploy-template/).

## Database

PostgreSQL 18 + PostGIS 3.6 from [`../../Container/Postgres/`](../../Container/Postgres/)
— **always runs on the server**. Two roles exist: `admin` (owner; migrations)
and `BE` (runtime; SELECT/INSERT/UPDATE/DELETE only, granted automatically on
future tables).

Schema (from `InitialCreate` up to the latest, `AddShareLinkConditions`; the
full list is in [`Data/Migrations/`](Data/Migrations/)):

- **devices** — `id` (uuid PK), `device_id` (unique MQTT identity, e.g.
  `GNSS01`), `display_name`, `public_key_pem`, `private_key_ciphertext`
  (encrypted at rest), `ack_public_key_pem` (nullable — the device's *public*
  ack key, the mirror image of `private_key_ciphertext`: the server seals acks
  with it and only the firmware can open them, so the private half never
  reaches this database; null means acks are not configured for that device and
  its fixes are stored but never confirmed), `last_seen_at` (only "device
  alive" signal — the firmware sends no heartbeat), `is_active`/`deactivated_at`
  (soft delete), `created_at`. For Bluetooth commands also `command_public_key_pem`,
  `command_private_key_ciphertext` (encrypted at rest like the telemetry key),
  `command_nonce` (what the tracker announced with its latest connection) and
  `command_sequence`.
- **positions** — `id` (bigint identity PK), `device_id` (FK, delete
  restricted), `fix_time` (GNSS time), `received_at`, `latitude`, `longitude`,
  `speed_kmph`, `altitude_m` (all CHECK-constrained), the optional sensor columns
  `battery_pct` (nullable, 0–100 with `0` = *charging*), `accel_x_g`/`accel_y_g`/
  `accel_z_g` (nullable, ±16 g — the raw ADXL345 sample, or the strongest
  per-axis reading of the reporting interval when the device runs with
  `kAccelPeakEnabled`; all sensor columns CHECK-constrained; the modem
  temperature column `temperature_c` was dropped by migration
  `RemoveModemTemperature`),
  **UNIQUE (device_id, fix_time)** (the dedupe key), and a database-generated
  `location geography(Point,4326)` column + GIST index (derived from lat/lon —
  the app needs no spatial dependency). The sensor columns are nullable because
  older firmware and sensor-disabled devices omit them.
- **users** — `id` (int identity PK), `email` (unique, stored lower-cased),
  `password_hash` (PBKDF2 via ASP.NET Core's `PasswordHasher`), `first_name`,
  `last_name`, `created_at`, and `maps_consent_version`/`maps_consent_granted_at`
  (the account's standing consent to load the Google map — both null when there
  is none, cleared on withdrawal; migration `AddMapsConsent`).
- **accesses** — the entire authorisation model: one row per (user, device)
  with `can_read`/`can_delete`/`can_share`/`can_modify_settings`, `granted_by`
  for audit, and `is_active` for soft revocation. The unique index is
  **partial** (`WHERE is_active`), so a revoked grant stays for the audit trail
  and does not block re-granting later.
- **device_aliases** — a user's private nickname for a device, unique per
  (user, device). Separate from `devices.display_name` because it is per-user:
  a read-only viewer may set their own without touching what anyone else sees.
- **device_config_versions** — one **immutable** row per revision of a device's
  remote settings: `version` (unique per device, increasing from 1), the six
  settings, `created_by_user_id` (null for the factory defaults), `created_at`.
  Every numeric column carries a CHECK constraint mirroring
  [`Dtos/DeviceConfigRules.cs`](Dtos/DeviceConfigRules.cs). Rows are **never
  updated** — a change is an insert, which is what lets the dashboard resolve the
  revision a device is *still running* back to real values while a newer one
  waits. It doubles as the audit trail.

  `devices` carries only pointers into it: `config_version` (what the device
  should run), `config_applied_version` and `config_applied_at` (what it last
  confirmed). Keeping the values in exactly one place is why the two can never
  disagree.
- **trips** (migration `AddTrips`) — one row per detected trip, holding only its
  times and the user's organisation of it:
  - `id` (bigint identity, kept stable across recomputes);
  - `device_id` (FK, delete restricted);
  - `start_time` (the trip's first moving fix);
  - `end_time` (since `AddJourneyLocationRules`), the fix where it parked or the
    last fix before a long silence. It is NULL while the newest trip's stop is
    unconfirmed. CHECK `end_time IS NULL OR end_time >= start_time`;
  - `journey_id` + `journey_pinned` (CHECK: a journey is only stored on a trip
    the user placed by hand);
  - an optional `name`.

  Distance, duration and speeds are recomputed from `positions` on every read,
  using the same stop-finding code that detected the start and end
  (`Services/Trips/`), so nothing can go stale. The stored end exists so SQL can
  match place rules on it. The `(device_id, start_time DESC)` index is
  deliberately not unique: the detector updates starts in place inside one
  transaction.
- **journeys** — nested (`parent_id`, delete restricted), per-device groups of
  trips with an optional live date range `[range_from, range_to)`. Names are
  unique among siblings (`NULLS NOT DISTINCT`, so top-level journeys cannot share
  a name).
- **journey_location_rules** — place rules: a point (`latitude`, `longitude`), a
  `radius_m` (50–10 000), `match_start` / `match_end`, the target `journey_id`
  (FK, delete restricted), `valid_from`, and, once ended, `ended_at` +
  `end_reason` (`user` / `journeyDeleted`).
  - `center geography(Point,4326)` is a **generated** column added by raw SQL,
    like `positions.location`, and is not in the EF model.
  - An ended rule is kept as history; there is no delete.
  - `journey_id` is NULL only on a rule ended because its top-level journey was
    deleted.
- **trip_effective_journeys** (view) + **trip_points** / **trip_near** (SQL
  functions) — the single definition of which journey a trip is in. Nothing is
  written onto the trip: every trip list, detail and summary read goes through the
  view (`TripQueries.Rows`, a keyless EF entity mapped with `ToView`). The
  detector, the export and the erasure paths use `trips` directly.
  - `trip_points` finds a trip's start, parking and end fixes (`positions.location`
    and latitude), each one index probe on `(device_id, fix_time)`.
  - `trip_near` says whether those points lie within a radius: PostGIS
    `ST_DWithin`, behind a latitude test that only skips points that cannot match.
  - The view looks a trip's points up once and tests every rule against them, so
    index probes grow with the number of trips, not trips × rules; each rule
    adds only a comparison.
  - The view applies manual pin → place rule → date range.
  - SchemaSync ignores all three, since they are not tables.
- **bluetooth_devices** (migration `AddBluetoothDevices`) — the phones, watches and
  tags a tracker recognises: `id` (uuid, also the reference the tracker stores), shared
  `name`, `category`, `protection`, who added and removed it and when,
  `erased_on_tracker_at` and `missing_since`. No key and no Bluetooth address — both
  stay in the tracker. Removal is a soft delete, so old trips still name the device.
- **bluetooth_searches** / **bluetooth_sightings** — every search a tracker made (time,
  trigger, whether anything answered) and which known devices answered it. A search
  belongs to its `device_events` row and is deleted with it.
- **share_link_bluetooth_devices** + `share_links.require_bluetooth` / `share_links.zone`
  (migration `AddShareLinkConditions`) — the optional conditions of a share link, with the
  SQL function `share_zone_covers`; see [Conditions](#conditions-on-a-share-link).
- **device_trip_settings** — a device's trip detection thresholds (minimum
  stop, stop radius, minimum trip distance), CHECK-bounded from
  [`Dtos/TripRules.cs`](Dtos/TripRules.cs). Server-side only — never sent to the
  tracker; no row means the defaults.
- **trip_detection_state** / **trip_detection_cursor** — worker bookkeeping, no
  personal data: per device the earliest fix time still to recompute
  (`dirty_from`), an `epoch` that invalidates in-flight work, and the row every
  trip writer locks first; plus the single position-id watermark the worker
  scans for new fixes (seeded at 0, so its first pass backfills the history).

Apply migrations manually **as `admin`** (never auto-migrate):

```powershell
dotnet ef database update --connection "Host=jimajer.cz;Port=5432;Database=carpos;Username=admin;Password=<admin password>;SSL Mode=VerifyFull;Root Certificate=<path to ca.crt>"
```

### Seeing what would change first — the `schema-sync` CLI mode

`dotnet ef database update` applies migrations blind: nothing shows what is about
to change, and nothing warns that a step drops a column with rows behind it. The
`schema-sync` mode answers that question before you commit to it.

**The intended front door is Ctrl+Shift+M → option 2**
([`scripts/Sync-DatabaseSchema.ps1`](../../scripts/Sync-DatabaseSchema.ps1)), which
picks the database, drives the prompts and holds the confirmation gate. Its "dev"
choice reads its own connection string, `ConnectionStrings:CarPosSchemaSync` in
`appsettings.Local.json`, not the API's `CarPos`: the API's BE login is DML-only and
cannot ALTER anything, so this one names a DDL-capable login such as `admin`. The API
never reads it. Leave its `Password` out to be asked for it on each run:

```jsonc
"ConnectionStrings": {
  "CarPos": "…;Username=BE;Password=<BE password>",
  "CarPosSchemaSync": "Host=carPosSql.local;Port=5432;Database=carpos;Username=admin;SSL Mode=Disable"
}
```

The mode is usable directly too:

```powershell
# What differs, as a numbered list. Exit 0 = in sync, 2 = differences, 1 = error.
dotnet run -- schema-sync report --connection "<conn>" [--summary <path.json>]

# Apply only the numbers you chose from that report.
dotnet run -- schema-sync apply --connection "<conn>" --select 1,2,4 `
    [--verify <path.json>] [--allow-data-loss]
```

It reads the target's **real** tables and columns out of the catalog and compares
them with the compiled EF model, so it sees drift the migration history cannot —
a column somebody added by hand, a type changed in place. Differences a pending
migration covers are grouped under that migration and applied by EF's own migrator;
the rest are repaired by generated DDL that is **printed before it runs**.

Four things are worth knowing:

- **`--allow-data-loss` is required** for anything that drops or retypes a populated
  object, and `apply` refuses without it. A statement counts as destructive only when
  the table it targets actually exists *and holds rows* — so a first-time deployment
  is not plastered with warnings that cannot apply to it.
- **`--verify` guards against a stale choice.** `apply` rebuilds the plan (so it never
  acts on an out-of-date picture), which means the numbers could shift if the database
  moved in between. Passing the summary you confirmed makes it refuse rather than apply
  something you did not pick.
- **Objects created by raw migration SQL are never offered for deletion.** The
  `positions.location` generated column is absent from the EF model but very much part
  of the source, so it is reported as a note instead of a stray to drop.
- **It will not invent data.** Adding a `NOT NULL` column to a populated table is
  reported and explained, not attempted — that needs a migration with a default or a
  backfill.

Migrations are still reviewed before they are applied, and the database is still
never auto-migrated; this mode exists to make that review possible, not to replace it.

## REST API

Every endpoint requires a session except `POST /api/auth/register`,
`POST /api/auth/login`, `POST /api/auth/logout`, `GET /api/privacy/policy`,
`POST /api/shares/redeem`, `POST /api/shares/leave` and `GET /health`
(`GET /api/shares/view` takes the share cookie instead). This is enforced by an
authorization **fallback policy**: an endpoint with no `[Authorize]` or
`[AllowAnonymous]` of its own requires a session, so a forgotten attribute fails
closed. `EndpointAccessMetadataTests` lists the anonymous actions by name.

Every response carries `X-Content-Type-Options: nosniff`, `Referrer-Policy:
no-referrer`, `X-Frame-Options: DENY` and `Content-Security-Policy: default-src
'none'; frame-ancestors 'none'`, plus `Strict-Transport-Security` when the client
came in over HTTPS ([`Middleware/SecurityHeadersMiddleware.cs`](Middleware/SecurityHeadersMiddleware.cs)).

| Method & route | Purpose |
|---|---|
| `POST /api/auth/register`, `POST /api/auth/login` | returns `{ user }`, sets the session cookies. Register needs `inviteCode` while `Registration:Mode` is `InviteOnly`. The code is checked **first**, so without a usable one the only answer is **400** `inviteCodeInvalid` (one code for missing, unknown, used or expired), not even `emailTaken`. `Closed` answers **403** `registrationClosed`. The code is claimed in the same transaction as the account insert, so a refused registration (e.g. email taken) leaves it unused |
| `POST /api/auth/logout` | expires them |
| `GET /api/me` | the caller's profile — also the frontend's session probe |
| `GET /api/me/devices` | the caller's devices, each with `customName`, `permissions`, `accessCounts`, `lastPosition` (`{ latitude, longitude, fixTime }` of the newest fix or null — the dashboard turns it into an address in the browser, only with standing maps consent), `lastOnlineAt`, `lastOfflineEvent` (`{ reason, severity, receivedAt, sleepSeconds }` or null — drives the status badge) and `bluetoothAlert` (`{ occurredAt, trigger }` when the latest search found no known Bluetooth device, else null — the red alert) |
| `PUT /api/me/devices/{deviceId}/alias` | set/clear the caller's private device name (204) |
| `GET /api/users/{id}` | fetch a user's profile — only yourself, or somebody you share a device with; anyone else answers 404 |
| `PUT /api/users/{id}`, `PUT /api/users/{id}/password` | update own names; change own password |
| `POST /api/devices` | register a device + provision its key pair (201). Body must carry `trackingDeclarationAccepted: true` — the caller confirming they may lawfully track this vehicle and will tell its drivers; false or absent answers **400**, and the acceptance time is stamped on the device row. Rate-limited per account (10 / hour); an account with `DeviceRegistration:MaxActiveDevicesPerUser` active devices of its own answers **409** `deviceLimitReached` |
| `DELETE /api/devices/{deviceId}` | **soft**-delete (204). Every share link on the device is revoked with it |
| `GET /api/devices/{deviceId}/provisioning` | re-render the device's complete `Config.h` |
| `POST /api/devices/{deviceId}/ack-key` | store a rotated ack **public** key; returns its fingerprint |
| `GET /api/devices/{deviceId}/config` | desired + running settings, both with values |
| `GET /api/devices/{deviceId}/config/history?limit=` | past revisions, newest first (default 20, max 100) |
| `PUT /api/devices/{deviceId}/config` | replace the settings — new revision, published retained |
| `POST /api/devices/{deviceId}/config/republish` | re-send the current revision (204; 503 if the broker is down) |
| `GET /api/devices/{deviceId}/report-interval` | `{ maxIntervalSeconds, overdueAfterSeconds }` for the map's overdue pin; **any grant** may read it (the settings themselves need `CanModifySettings`). The interval is the longest any settings set that may be in force allows. With a schedule in force (enabled, no live override), that means the plan active now and the plan the device last reported. Otherwise it means the desired and applied revisions. Within a set it is the standby interval, or the moving one if that is longer and motion wake is on. `overdueAfterSeconds` = 2 × that. Both are null for a retired device or one with no stored settings |
| `GET /api/devices/{deviceId}/schedule` | profiles, rules, what is in force now, next switch, any override |
| `PUT /api/devices/{deviceId}/schedule` | enable/disable and set the fallback profile |
| `POST`/`PUT`/`DELETE` `/api/devices/{deviceId}/schedule/profiles[/{profileId}]` | profile CRUD (409 while a rule or the fallback references it) |
| `POST`/`PUT`/`DELETE` `/api/devices/{deviceId}/schedule/rules[/{ruleId}]` | weekly-window CRUD |
| `POST /api/devices/{deviceId}/schedule/resume` | end a manual override early and reapply the scheduled profile |
| `GET /api/positions?deviceId=&from=&to=` | positions, newest first, **max 1000** |
| `GET /api/devices/{deviceId}/events?from=&to=&minSeverity=&limit=` | the device's history (offline reasons, notable restarts, wakes, motion steps, Bluetooth searches and list changes), newest first. Bluetooth entries also carry `foundDeviceNames`, or `actorName`, `subjectName` and `previousName`. `minSeverity` = `normal`/`alert`/`error` keeps that and worse (anything else → 400); `limit` default 200, max 1000; `from`/`to` bound the event's time (`occurredAt`) |
| `DELETE /api/devices/{deviceId}/positions?from=&to=` | **permanently erase** a device's positions **and its connection events** over the same range; needs `CanDelete`. Trips that started in the range go too, and the range is recomputed. Returns `{ deletedCount, deletedEventCount }` |
| `GET /api/devices/{deviceId}/bluetooth` | known Bluetooth devices, for **any grant**: `{ setup, commandPublicKeyPem, maxDevices, devices[] }`. `setup` = `needsKey` / `needsFirmware` / `ready`; the public key only with `CanModifySettings` |
| `POST /api/devices/{deviceId}/bluetooth/command-key` | create the command key of a device registered before this feature; returns the overview. Everything below needs `CanModifySettings` (**403** `noPermissionManageBluetooth`) |
| `PUT /api/devices/{deviceId}/bluetooth/{id}` | body `{ name, category }`: rename a device for everybody (204) |
| `DELETE /api/devices/{deviceId}/bluetooth/{id}` | remove it here and from the tracker (204; **404** `noSuchBluetoothDevice`) |
| `GET`/`POST`/`DELETE` `/api/devices/{deviceId}/bluetooth/pairing` | poll, start or cancel a pairing session. POST answers **409** `bluetoothNotReady`, `bluetoothPairingInProgress` or `bluetoothLimitReached`. Only the person who started a session sees the nearby devices and the code |
| `POST /api/devices/{deviceId}/bluetooth/pairing/select` | body `{ candidate, name, category? }`: pair one of the devices found (**409** `bluetoothPairingChanged` when the session has moved on) |
| `POST /api/devices/{deviceId}/bluetooth/pairing/confirm` | body `{ codesMatch }`: whether the phone shows the same six digits |
| `GET /api/devices/{deviceId}/trips?journey=all\|none\|{journeyId}&before=&limit=` | the device's trips, newest first, keyset-paged (`before` = the previous page's `nextCursor`; `limit` default 50, max 100). `journey` filters to trips in no journey, or directly in one. Only each trip's start and end times are stored: distance, duration and speeds are **rebuilt from the positions per response**, within a fix budget — trips it does not reach come back `statsPending`. `bluetooth` says which known devices were in the car and when, or null when the tracker knew none ([rules](#presence-on-trips-and-the-alert)). Each trip says why it is in its journey: `journeySource` = `manual` / `locationRule` / `dateRange` / null, plus `locationRuleId` and `locationRuleAtEnd` for a place rule. `isRecalculating` while older trips are being recomputed |
| `GET /api/devices/{deviceId}/trips/{tripId}` | one trip, rebuilt the same way (404 `noSuchTrip` — a recompute may have merged it) |
| `PUT /api/devices/{deviceId}/trips/{tripId}` | name a trip; an empty name clears it (204). Needs `CanModifySettings` |
| `POST /api/devices/{deviceId}/trips/assign` | body `{ tripIds, journeyId, automatic }`: pin up to 500 trips to a journey (`journeyId` null = to no journey), or `automatic: true` to hand them back to the place rules and date ranges. Needs `CanModifySettings`. Returns `{ moved }` |
| `GET /api/devices/{deviceId}/trips/summary?from=&to=&journeyId=` | what a date range holds — trip count, how many were placed by hand elsewhere, total distance and duration — for the journey dialog's preview |
| `GET /api/devices/{deviceId}/journeys` | every journey, flat (`parentId`), with direct and rolled-up trip counts, plus `allTripCount` and `unassignedTripCount` |
| `GET /api/devices/{deviceId}/journeys/{journeyId}/summary` | a journey's totals including sub-journeys, computed from the positions on request |
| `POST`/`PUT`/`DELETE` `/api/devices/{deviceId}/journeys[/{journeyId}]` | journey CRUD; needs `CanModifySettings`. Body `{ name, parentId, rangeFrom, rangeTo, includePinned, place?, endPlaceRuleId? }`. `place` `{ ruleId, name, latitude, longitude, radiusMeters, matchStart, matchEnd, validFrom }` adds a place rule for this journey (`ruleId: null`) or replaces one of its own rules in force; `endPlaceRuleId` ends one of them instead. Either is saved in the **same transaction** as the journey, so a refused place (`tooManyLocationRules`, `locationRuleInvalid`, **404** `noSuchLocationRule`, **409** `locationRuleEnded`) saves nothing; both absent leaves the rules alone. Names are unique among siblings (**409** `duplicateJourneyName`), nesting is at most 5 deep (`journeyTooDeep`), ranges must be disjoint or nested (**409** `journeyRangeOverlap`), at most 10 000 per device. A range is a **live rule** — trips starting in it are in the journey unless placed by hand; `includePinned` also hands the ones placed by hand elsewhere back to it. DELETE moves sub-journeys, trips and place rules up one level; at the top level its rules end (`journeyDeleted`) (204) |
| `GET /api/devices/{deviceId}/location-rules` | every place rule of the device, active first, then ended (history), each with `tripCount` — the trips it places now |
| `GET /api/devices/{deviceId}/location-rules/preview?latitude=&longitude=&radiusMeters=&matchStart=&matchEnd=&validFrom=&excludeRuleId=` | what a rule would catch, computed in SQL: `tripCount`, `startCount`, `endCount`, `pinnedCount` (placed by hand, so not moved), `otherRuleCount` (placed by another rule now; precedence decides which keeps them), plus up to 500 start/end `points` to draw (`pointsTruncated` past that). `excludeRuleId` leaves out the rule being edited |
| `POST /api/devices/{deviceId}/location-rules`, `PUT …/{ruleId}` | create or edit a place rule; needs `CanModifySettings`. Body `{ journeyId, name, latitude, longitude, radiusMeters, matchStart, matchEnd, validFrom }`. Radius 50–10 000 m; at least one of `matchStart` / `matchEnd` (**400** `locationRuleInvalid`). At most 100 active and 1 000 in all per device (**409** `tooManyLocationRules`, `max`). An unknown journey is **404** `noSuchJourney`. Only an active rule can be edited (**409** `locationRuleEnded`). Changes apply live, to past trips too |
| `POST /api/devices/{deviceId}/location-rules/{ruleId}/end` | end a rule now; needs `CanModifySettings`. The trips it placed (those starting before now) stay in the journey; the rule stays as history (**409** `locationRuleEnded` if already ended, **404** `noSuchLocationRule`) |
| `GET /api/devices/{deviceId}/trip-settings`, `PUT …` | trip detection thresholds `{ minStopSeconds, stopRadiusMeters, minTripDistanceMeters }` (+ `isDefault` on GET). Server-side only — never sent to the tracker. Saving changed values recomputes every trip of the device; PUT needs `CanModifySettings` |
| `GET /api/privacy/policy` | the privacy-policy version in force + controller contact (**unauthenticated** — the registration form needs it before anyone has an account) |
| `GET /api/me/export` | streams **everything** held about the caller as a JSON download (GDPR Art. 15/20). Uncapped: the 1000-row read limit does not apply. Rate-limited per account (5 / 5 min) |
| `DELETE /api/me` | **permanently erase** the caller's account (GDPR Art. 17). Body carries the current password. Returns a summary of what went. Rate-limited per account (5 / 5 min) |
| `GET /api/me/maps-consent` | the caller's standing agreement to load the Google map: `{ version, grantedAt }`, both null when there is none. Deliberately not on the profile DTO, which other users also receive |
| `PUT /api/me/maps-consent` | record "Always load maps" for the account. Body `{ version }` — the dashboard's prompt version; the server stamps the time. Returns the stored agreement |
| `DELETE /api/me/maps-consent` | withdraw it (GDPR Art. 7(3)); clears both columns. 204 either way |
| `GET /api/access?deviceId=`, `PUT /api/access/{id}`, `DELETE /api/access/{id}` | list, edit and revoke sharing grants (`CanShare`). `bluetoothDeviceCount` is how many known Bluetooth devices that person added; `DELETE …?removeBluetoothDevices=true` removes them with the grant, otherwise they stay. There is **no** `POST`: a grant only comes from an accepted invitation |
| `POST /api/access/invitations` | make a single-use invitation link for a device. Body `{ deviceId, canDelete, canShare, canModifySettings }` — same rules as editing a grant (`CanShare`, active device, `GrantChangePolicy`). Returns `{ invitation, token }`; the token is shown **once** and stored only as a digest. **409** `tooManyInvitations` past `Sharing:MaxPendingInvitationsPerDevice` |
| `GET /api/access/invitations?deviceId=` | the device's open invitations, without tokens (`CanShare`) |
| `DELETE /api/access/invitations/{id}` | withdraw one; its link stops working at once (204) |
| `POST /api/access/invitations/preview` | body `{ token }`: device, inviter's name, offered permissions, expiry, `alreadyHasAccess` |
| `POST /api/access/invitations/accept` | body `{ token }`: become a grantee; the link is spent. Re-checks the inviter's **current** access (**400** `invitationNoLongerValid`), refuses one's own invitation, **409** `accessExists` |
| `POST /api/access/invitations/decline` | body `{ token }`: spend the link without sharing anything (204) |
| `GET /api/shares?deviceId=` | temporary share links on a device, live and dead; needs `CanShare`. **Never returns a link's secrets** |
| `POST /api/shares` | mint a share link (201). Optional conditions: `bluetoothDeviceIds` and `zone` (`[{ latitude, longitude }]`), null when off — see [Conditions](#conditions-on-a-share-link). **The only response that ever carries the link and its code** — neither is recoverable afterwards |
| `PUT /api/shares/{shareId}` | change a link's window, label, scope, telemetry flags and conditions (a full replacement: a condition left out is removed). **The link and code are untouched**, so whoever holds them keeps access. 409 on a revoked link |
| `POST /api/shares/{shareId}/reissue` | mint a **new** link and code for an existing share, keeping its window, scope, label and redeem history. The previous pair stops working at once. 409 on a revoked link |
| `DELETE /api/shares/{shareId}` | revoke a share link (204). Takes effect on the visitor's next request |
| `POST /api/shares/redeem` | **unauthenticated**: open a link with its code. Token in the **body**, never the URL. Sets the `carpos_share` cookie |
| `GET /api/shares/view?from=&to=` | the shared positions. Share-token scheme only; range clamped to the window. `overdueAfter` is the instant the newest returned fix becomes overdue (its time + the device's `overdueAfterSeconds`), or null. The settings are not sent, but the threshold can be worked out by subtracting the newest fix's time. That is accepted: the pin turning red reveals it too |
| `POST /api/shares/leave` | **unauthenticated**: clear the share cookie (204) |
| `GET /health` | health (unauthenticated). From outside the container just `{ "status" }`; the full report, one entry per dependency, only over loopback or from the container's own address — see [The health endpoint](#the-health-endpoint) |

### Errors

**Every** failure returns **`ProblemDetails`** (`application/problem+json`) — one
shape for the whole surface, including the statuses the framework would otherwise
answer with an empty body (401, 403, a 404 from an unmatched route, 405, 429).

| Field | Meaning |
|---|---|
| `status`, `title` | the status code and a short, generic summary |
| `detail` | written for the end user, in English. Never an exception message, SQL, or a stack trace |
| `code` | stable machine-readable name of the failure (`noSuchDevice`, `profileInUse`, …) — see `Services/Common/ErrorCodes.cs`. This is what the frontend translates, so a client must key on it, never on `detail` |
| `params` | only when the message mentions values: the values by name, e.g. `{ "name": "Night", "count": 2 }`. `count` selects the plural form |
| `traceId` | correlation id for this one request — quote it when reporting a fault and it finds the matching log line |
| `errors` | on a 400 from DataAnnotations only: field name → messages |

`code` is on **every** error: a service failure sets its own, and a response the
framework builds (the DataAnnotations 400 → `validationFailed`, a bare 401/403/404/
405/429, a 413/431, a 500) gets a generic one from its status
(`Middleware/ProblemCodeDefaults.cs`). The `detail` wording may change freely; a
code may not, because the frontend's `errors:api.<code>` translations are keyed on
it — **a new code needs its English and Czech text in
`FE/src/i18n/locales/*/errors.json` in the same change.**

A 500 always says the same thing (`"The server encountered an error. Please try
again later."`) whatever actually failed. The exception behind it — message,
stack trace, inner exceptions and all — goes to the log and nowhere else; a
varying message would let a caller probe the server by reading the differences.
The same applies to a request Kestrel refuses to read: it keeps its real status
(413 for an oversized body, 431 for oversized headers, 400 otherwise) but the
`detail` never names the limit that was hit.

Status codes follow the service outcome, not the cause: **403** is a permission
failure, **404** a missing row *or* one the caller may not see, **409** a
duplicate. That a hidden device answers 404 rather than 403 is deliberate — a 403
would confirm the id exists, which is what an enumeration attempt is after.

The one case where a clean error cannot be returned is `GET /api/me/export`,
which streams: if it faults partway through, a `200` and part of the body are
already on the wire and cannot be recalled. The connection is **aborted** mid-body
instead, so the client reports a failed transfer rather than saving a truncated
file that looks complete. The exception is logged in full, as always. Callers
should treat a short or interrupted export as a failure and retry it — the file is
only complete if the transfer finished cleanly.

### Temporary share links

The one unauthenticated route to anybody's position data. Five properties hold it
together; each is enforced server-side, and none of them depends on the frontend
behaving:

1. **Two independent secrets, sent by separate channels.** The URL carries
   `selector.verifier` (16 and 32 random bytes); the code is generated separately
   from an unambiguous alphabet. **Both are stored in the clear** (decision of
   2026-09-12), so a creator can retrieve a link after the one-time reveal —
   `GET /api/shares` returns them, behind the session cookie and `CanShare` on the
   device. The accepted cost: a dump is a snapshot, but a live link is ongoing
   access, so an old backup that leaks yields working credentials to the *running*
   system for any share still inside its window. Weighed against the position
   history already being stored in the clear, and against the codes being
   machine-generated rather than user-chosen, so no password-reuse risk arises.
   Comparison stays constant-time for both halves — it is free, and it denies the
   byte-at-a-time timing signal that is the only thing that would make guessing a
   43-character verifier tractable. **Account passwords are unaffected and are
   still PBKDF2.**
2. **The share session grants nothing on its own.** Every request re-reads the
   `share_links` row and re-checks window, revocation and cooldown, exactly as
   `DeviceAccessAuthorizer` does for accounts. Revoking is therefore instant.
3. **A share token can never be a session.** Separate scheme, separate cookie,
   separate issuer and audience, and **no `sub` claim**, so `CurrentUserAccessor`
   can never resolve a user from one. `ShareSchemeIsolationTests` proves both
   directions of rejection.
4. **A leaked URL alone proves nothing.** An unknown selector, a wrong verifier and
   a malformed token return one identical 404, and the miss path computes a dummy
   PBKDF2 so the timing does not separate them either. Past that point the caller
   demonstrably holds the link, so the messages become honest ("expired",
   "revoked", "wrong code", "wait five minutes") — that reveals nothing to anyone
   who does not already have the link, and its absence would turn every ordinary
   expiry into a phone call.
5. **The visitor sees the minimum.** A separate query service, a separate DTO, and
   server-side clamping to the window. The `deviceId` — the case-sensitive MQTT
   topic name — never reaches a visitor; they get a label the creator chose.

Two limits guard the code, and they do different jobs. `ShareCooldownPolicy` makes
repeated guessing against **one** link progressively useless (four free attempts,
then 1 / 5 / 15 / 60 minutes, holding at an hour, reset on success); the `share`
rate-limit policy caps how fast one address can work through **many**.

A `latestOnly` share **ignores any requested time range**. Honouring an upper bound
while returning one row would let a visitor walk the window backwards a fix at a
time and reconstruct the whole track — the thing that scope exists to withhold.

#### Conditions on a share link

The window is mandatory. On top of it a link may carry two conditions, and a fix is
shown only when every one that is set holds:

- **Bluetooth** (`require_bluetooth` + `share_link_bluetooth_devices`): the newest search
  at or before the fix found at least one of the chosen devices, and is no older than
  twice the longest search interval among the tracker's settings in use
  (`BluetoothFreshnessReader`; 20 minutes by default). The tracker does not search while
  parked, so a parked car stops qualifying after that time. Searches without the tracker's
  own clock never count.
- **Zone** (`share_links.zone`): the fix lies inside one simple polygon of 3–50 corners,
  border included. It is PostgreSQL's built-in `polygon` (points are longitude, latitude),
  tested by the SQL function `share_zone_covers`; `ShareZoneGeometry` refuses outlines that
  touch themselves. Drawn across the 180th meridian it is refused too.

Four rules follow from "never tell the visitor":

- **Conditions never affect validity.** `status`, redeeming and the visitor's session
  depend on the window and revocation alone, and no DTO a visitor receives mentions a
  condition (`SharedPositionShapeTests` fails if one starts to).
- **They are judged in SQL, before the row cap**, so hidden fixes neither leave the
  database nor use up the visible ones' places.
- **A `latestOnly` link keeps the last fix that met them** once they stop holding (decision
  of 2026-12-24). Its pin turns overdue there, with wording that does not claim the tracker
  went silent.
- **They fail closed.** An empty device list is refused, and a link whose devices are all
  gone shows nothing.

> **Upgrading and rolling back.** Apply `AddShareLinkConditions` before starting this
> version. An older version of the API ignores the conditions and shows **every** fix in the
> window, so before going back to one, revoke the links that have any.

**Editing a link keeps its secrets**, which is the whole point of editing rather
than reissuing: the recipient's link and code go on working. Two consequences
follow, and both are deliberate. Widening the window is a real disclosure —
moving `validFrom` earlier retroactively shows a recipient history they could not
see a moment ago, so the UI says so before the fields rather than letting it
happen as a side effect of renaming something. And an edit is held to exactly the
same window ceiling as a creation, or `Sharing:MaxWindowDays` would be avoidable
by minting a short link and stretching it.

**"Show me the link again" is answered by `GET /api/shares`**, which returns each
link's `token` and `passphrase` alongside its settings. That follows from the
storage decision in point 1 and is the reason for it. The response is therefore
credential-bearing: it needs the creator's session and `CanShare` on the device,
and the UI keeps each row's secrets collapsed until asked, so a share list is not
something that leaks by being on screen.

`POST /api/shares/{id}/reissue` remains, for when a link should be replaced rather
than re-read — it has leaked, or it should go to a different person. It mints a
fresh pair on the same row, keeps the window, scope, label and redeem history, and
clears the cooldown, which is the one place clearing it is right: the counter had
accrued against a code that no longer exists, and carrying it over would lock
somebody out of a code they had not yet typed once. The cost is stated in the UI
before the button does anything — **the previous link and code stop working
immediately**, so whoever is using the share loses it until they are sent the new
pair.

**Revocation is the one irreversible act.** An expired link may be edited — its
window ran out by the clock, the recipient still holds it, and extending is the
same act as sending a fresh one without communicating a new code. A revoked link
answers 409 for ever: revoking is what somebody does when a link has reached the
wrong person, and an edit that quietly reopened it would make `DELETE` a promise
this API does not keep. The rule lives in `ShareLinkStatusResolver.IsEditable` and
gates reissuing as well as editing — both are ways back, so both are closed.

**`[AllowAnonymous]` now appears outside register/login/health**, on
`POST /api/shares/redeem` and `POST /api/shares/leave`. It is declared per action
rather than on `ShareAccessController`, because a controller-level one would
override the share-scheme `[Authorize]` on `GET /api/shares/view` and leave the
read path open to anyone. The analyser catches that (ASP0026); do not silence it.

### Sessions

The JWT is delivered in an **`HttpOnly`, `Secure`, `SameSite=Strict` cookie**
(`carpos_session`), not in the response body and not in an `Authorization`
header. The frontend is served from the same origin (nginx proxies `/api` to
this API), so the browser attaches it automatically and no script can read it —
which means an XSS bug cannot steal a session.

Both cookies expire by **`Max-Age`**, not `Expires`
([`Services/Auth/SessionCookieWriter.cs`](Services/Auth/SessionCookieWriter.cs)):
a duration the browser resolves against its own clock, so a server whose clock
has drifted still issues usable sessions. An absolute `Expires` computed here
would be judged there — and a server running more than `Jwt:LifetimeHours`
behind would hand out cookies that are already expired on arrival, making every
sign-in look successful and every request after it 401.

**Sessions are revocable** although the token is a stateless JWT
([`Services/Auth/SessionRegistry.cs`](Services/Auth/SessionRegistry.cs), checked in
`OnTokenValidated`). Each token carries the user's **security stamp** (`stamp`) and
its own id (`jti`):

- **Sign-out** puts the token's `jti` on a deny-list (`revoked_sessions`) until the
  token would have expired, so a copied cookie stops working with it; the user's
  other browsers stay signed in. Expired entries are pruned on every sign-out.
- **A password change** replaces the stamp, ending every session of the account;
  the caller gets a fresh cookie in the same response.
- A token without a stamp (anything issued before this existed), for an erased
  account, or with a superseded stamp is refused with 401.

Both lookups go through a 30-second in-memory cache that this process updates or
evicts as it writes, so a revocation takes effect on the very next request. Share
tokens are not covered — a share session re-checks its link on every request, so
revoking the link already ends it.

The cost of cookies is CSRF, so every mutating request must also echo the
readable `carpos_csrf` cookie in an **`X-CSRF-Token`** header
([`Middleware/CsrfProtectionMiddleware.cs`](Middleware/CsrfProtectionMiddleware.cs)).
The check only applies when a session cookie is present — without one there is
no ambient authority to abuse, and requiring a token would break sign-in itself.

`POST /api/auth/*` is rate-limited per client address (20/minute); it is the
only place an *unauthenticated* attacker gets free guesses. A sign-in for an
email with no account still runs a full PBKDF2 verification (against a dummy
hash), so the answer takes as long as a wrong password and timing does not tell
registered addresses apart. Passwords are hashed with PBKDF2-HMAC-SHA512 at
**210,000** iterations; older hashes still verify and are rewritten at the
owner's next sign-in.

"Client address" is the real client only because the forwarding headers are
believed from the configured proxies alone — see
[`ReverseProxy` and `AllowedHosts`](#reverseproxy-and-allowedhosts--behind-the-proxies).

`GET /api/me/export` and `DELETE /api/me` are rate-limited per **account**
(5 requests / 5 minutes, partitioned on the `sub` claim). Holding a session is not
a limit for either: the export dumps an entire uncapped position history on every
call, and erasure takes the current password, which makes it a guessing surface
the sign-in limiter never sees.

### Authorisation

What a user may do is entirely decided by their active row in `accesses`, resolved on **every** request by
[`Services/Authorization/DeviceAccessAuthorizer.cs`](Services/Authorization/DeviceAccessAuthorizer.cs).
Reading it from the database each time (rather than baking it into the token) is
what makes a revoked share stop working immediately.

Two invariants are enforced server-side and never taken from the client:

- **`CanRead` is always true** on an active grant.
- **`CanShare` coerces `CanModifySettings` on** — being able to hand out a right
  you do not hold makes no sense. See
  [`Services/Authorization/CapabilitySet.cs`](Services/Authorization/CapabilitySet.cs).

`CanShare` is not a master key either
([`Services/Sharing/GrantChangePolicy.cs`](Services/Sharing/GrantChangePolicy.cs)):

- **Nobody edits their own grant** (`PUT /api/access/{id}` on it answers **403**
  `cannotChangeOwnAccess`). Revoking one's own grant is still allowed — it only
  takes rights away.
- **The owner** — the account that registered the device (`accesses.is_owner`,
  one active owner per device) — **cannot be edited or revoked** through sharing,
  by anyone (**403** `ownerAccessImmutable`); ownership cannot be handed over yet.
  `AccessDto.isOwner` tells the dashboard which row to show read-only.
- **Only the owner gives or takes `CanDelete`** (**403** `onlyOwnerManagesDelete`).
- **A grant may only gain capabilities the caller holds** (**403**
  `cannotGrantUnheldCapability`), when making an invitation and on `PUT` alike.
  Keeping or removing a capability the grantee already has is not a gain.

A device you cannot see answers **404**, not 403 — a 403 would confirm it
exists. The last account able to share a device cannot be revoked or demoted:
since devices are only soft-deleted, that state would be permanent.

**Share links follow the access they were made with.** Revoking a grant, or taking
`CanShare` away from it, revokes every share link that account created on the
device; deleting a device revokes all of its links. Otherwise a sharer who had been
removed could keep watching the device through any link they had handed out, for up
to `Sharing:MaxWindowDays`. Expired-but-unrevoked links are revoked too, because an
expired link can still be edited back into a live window. The revocation is saved
in the same transaction as the grant or device change (`Services/Sharing/ShareLinkRevoker`).

**Sharing needs the other person's consent.** A grant comes into being only when
its recipient accepts an invitation link (`Services/Sharing/AccessInvitationService`).
The link is addressed to nobody: the sharer sends it however they like, so making one
reveals nothing about who has an account here. Accepting re-checks everything
against the inviter's access **as it is then** (device active, `CanShare` held,
every offered capability still givable), and the invitation row is deleted in the
same save as the grant is created, so a link works exactly once. Losing `CanShare`,
being revoked or deleting the device also removes that person's (or that device's)
open invitations.

The same reasoning covers people. `GET /api/users/{id}` answers only for the caller
themselves or somebody they share a device with — and "share a device" now means
both agreed to it. It used to be wider. There was also an email search
(`GET /api/users?email=`), and `POST /api/access` granted any user id on the spot
without asking. Between them they let any signed-in account create a "shared device"
with anyone and harvest every user's name and email address. Both are gone.

Every device in `GET /api/me/devices` also carries an `accessCounts` object —
`{ people, activeLinks }` — which the dashboard renders as one pill beside the
battery and status badges. It is deliberately **counts, not identities**, because
it goes to everybody who can see the device, `CanRead`-only accounts included:
learning that three people can see a car you can also see discloses nothing about
them, whereas their names and addresses would. *Who* they are stays behind
`CanShare`, at `GET /api/access` and `GET /api/shares`.

`people` counts accounts with an **active** grant, one per account whatever its
capabilities and including the caller, so it is never below 1. `activeLinks`
counts share links that are **live at that instant** — not revoked, and inside
their window — one per link however many times it has been opened. Revoked,
expired and not-yet-started links are excluded, which is what makes it a
"currently" figure; the rule matches
[`Services/Sharing/ShareLinkStatusResolver.cs`](Services/Sharing/ShareLinkStatusResolver.cs)
and has to be kept in step with it by hand, since a resolver that takes one row
cannot also be a SQL predicate. Both figures are correlated subqueries inside the
existing list projection, so the endpoint is still one round trip; a translation
test fails the build if EF ever decides to count them in memory instead.


## Privacy and data-subject rights

[`Services/Privacy/`](Services/Privacy/) implements the GDPR rights the dashboard
exposes. Two things about it are worth knowing before changing anything there.

**`GET /api/me/export` streams.** It writes JSON straight to the response body
with `Utf8JsonWriter` over `AsAsyncEnumerable()` queries, and it deliberately
ignores `PositionQueryService.MaxPositionsPerQuery`: that 1000-row cap protects
the dashboard, and a truncated export is not portability. It must never emit a
password hash or a device private key — the two entities that carry secrets,
`User` and `Device`, are projected into `*ExportRow` records that have no field
to leak, and `DataExportShapeTests` pins that down. Each device also carries its
complete `statusEvents[]` (offline, restarts, wakes, motion steps — in the order
they happened), streamed the same way. Each configuration profile the caller authored
carries its `scheduleRules[]`. Sort before projecting into an `*ExportRow`: EF cannot
translate an `OrderBy` on the finished record, and the export then fails for everybody.
`DataExportServiceTests` runs every query of the export to catch that.

**`DELETE /api/me` really deletes.** It is the one place in this codebase that
breaks the "records are never physically removed" rule the rest of it follows,
because a soft-delete flag on a row still holding an email address and a year of
movements is not erasure by any reading of Art. 17. What survives is deliberately
impersonal: a grant this account handed to somebody else stays (that other user
still has access) with `granted_by` nulled, and configuration revisions stay with
`created_by_user_id` nulled. A device nobody else could see is deleted outright,
positions and connection events and all, and its retained `config`/`schedule`
messages are cleared off the broker — a retained message outlives the row it came
from.

`device_events` follows the positions everywhere: never pruned automatically, erased
by the same two paths, and over the same range by `DELETE …/positions` — it records
when the vehicle was in use just as surely as the trail does.

Known Bluetooth devices follow the tracker: erased with it, and exported per device as
`knownBluetoothDevices[]` and `bluetoothSearches[]`. The export says whether *you* added a
device, never who else did. Erasing a time range deletes the searches in it with their
events; erasing an account leaves the devices it added on a shared tracker, without the
name of who added them. What a pairing scan sees — mostly strangers' devices — is held in
memory for the minutes the pairing takes and never stored or logged.

Trips are derived data kept to a minimum: only each trip's start and end times are
stored (see [Trips and journeys](#trips-and-journeys)), so erasing positions leaves
no stored trace of a route. `DELETE …/positions` deletes the trips that started in the
erased range, names and manual placements included, and marks the range for
recomputation. Journeys and place rules survive it, the journeys without those
trips. Place rules are user input, not derived data. A user ends a rule but never
deletes it, so a rule's point stays until the device goes. Deleting a device with
the account deletes its trips, place rules, journeys and thresholds. The export
carries, per device, `tripDetectionSettings` (null while the defaults apply),
`journeys[]`, `locationRules[]` and `trips[]` (with `endTimeUtc`), through the same
`*ExportRow` records.

Positions are **never** deleted automatically. There is no retention job and no
TTL; `DELETE /api/devices/{deviceId}/positions` is the only thing that ever ends
a location history. That choice, and why it is stated plainly rather than papered
over, is in the policy served at `/privacy` (see [`docs/PRIVACY.md`](../../docs/PRIVACY.md)).

## Provisioning a device

Two routes: the endpoint generates a key pair for a brand-new device, the CLI
imports one you already have (and is how you rotate a key).

### `POST /api/devices` — generate and register (recommended)

```jsonc
// Request — authenticated (session cookie + CSRF header)
{
  "deviceId": "GNSS02",
  "displayName": "Test car",
  "trackingDeclarationAccepted": true
  // No list of people to share with: share afterwards by invitation link
  // (POST /api/access/invitations), which the other person has to accept.
}
```

Generates an RSA-3072 key pair, stores the private half encrypted under the
master key, creates the device row **and the caller's full access grant in one
transaction**, and returns **201** with the public half plus a paste-ready block
of `constexpr` lines for
[`../../ESP32/src/config/Config.h`](../../ESP32/src/config/Config.h):

```jsonc
{
  "device": {
    "deviceId": "GNSS02",
    "displayName": "Test car",
    "customName": null,
    "isActive": true,
    "createdAt": "2026-07-22T12:00:00Z",
    "deactivatedAt": null,
    "lastSeenAt": null,
    "lastBatteryPct": null,
    "lastPosition": null,
    "lastOnlineAt": null,
    "lastOfflineEvent": null,
    "accessCounts": { "people": 1, "activeLinks": 0 },
    "permissions": { "canRead": true, "canDelete": true, "canShare": true, "canModifySettings": true }
  },
  "provisioning": {
    "deviceId": "GNSS02",
    "displayName": "Test car",
    "telemetryTopic": "devices/GNSS02",
    "configTopic": "devices/GNSS02/config",
    "brokerUri": "wss://jimajer.cz:443/mqttBroker",
    "publicKeyPem": "-----BEGIN PUBLIC KEY-----\n…",
    "publicKeyFingerprint": "9F1C…",   // SPKI-SHA256, uppercase hex
    "configSnippet": "// --- carPosTracking device \"GNSS02\" …"
  }
}
```

The `provisioning` half can be read again later with
`GET /api/devices/{deviceId}/provisioning` (requires `canModifySettings`). That
re-renders the **stored public key** rather than generating a new pair, so it is
always safe to call — a device already in the field keeps working.

`configSnippet` is a **complete `Config.h`**, not a block to merge: save it as
`ESP32/src/config/Config.h` and run `pio run`. It is the firmware's own
`Config.example.h` with this device's values substituted in:

| `Config.h` constant | Source |
|---|---|
| `kReceiverPublicKeyPem` | generated — public half of the new key pair |
| `kDeviceId`, `kMqttClientId`, `kMqttUsername` | the requested `deviceId` |
| `kTelemetryTopic` | `devices/<deviceId>` |
| `kConfigTopic` | `devices/<deviceId>/config` |
| `kAckTopic` | `devices/<deviceId>/ack` |
| `kAckEnabled` | `true` only when an ack public key is on file, otherwise `false` |
| `kCommandTopic` | `devices/<deviceId>/cmd` |
| `kCommandPublicKeyPem` | public half of the device's Bluetooth command key |
| `kBluetoothEnabled` | `true` only when that key exists, otherwise `false` |
| `kMqttBrokerUri` | `Mqtt:BrokerUri` — **replace by hand** if that address is container-internal |
| `kDefault*`, `kFixAcquireTimeoutSeconds`, `kSdMaxQueuedFixes`, `kRetry*Hours` | the device's **current** settings revision, so a freshly flashed tracker is already right before the broker replays its config |
| `kMin*` / `kMax*` clamps | `DeviceConfigRules` — the same numbers this API validates against |
| `kMqttPassword`, `kWifiSsid`, `kWifiPassword`, `kDeviceAckPrivateKeyPem` | **emitted empty — see below** |
| everything else (pins, timings, feature flags) | copied verbatim from the template |

> **The four blanks are deliberate and are filled in by the dashboard, in the
> browser.** Three are simply not the server's to know (your WiFi credentials, and
> a broker password the API never issued). The fourth is stronger than that:
> `kDeviceAckPrivateKeyPem` is the *device's own* secret, and the ack direction
> only works because this server never holds it — see
> [`--ack-public-pem`](#--ack-public-pem--enable-delivery-acks-for-a-device) below.
> The dashboard generates that pair with WebCrypto and posts back only the public
> half, so none of the four ever travels through this API.

**Where the template lives.** `Services/Provisioning/ConfigTemplate.h.txt`, an
embedded resource. It is a **verbatim, machine-written copy** of
`ESP32/src/config/Config.example.h` — the `StageFirmwareConfigTemplate` target in
`CarPosAPI.csproj` refreshes it on every build. It is embedded rather than read
from `ESP32/` because the API image is built with `../../API` as its Docker
context and the firmware tree does not exist where this code runs.

**Never edit that file by hand, and never add a constant to it.** Nothing here
needs to change when the firmware gains one: `ConfigSnippetBuilder` rewrites
constants **by name** through `ConfigConstantWriter`, so a constant it does not
name passes through carrying whatever value the firmware set. Only a *rename* of
a constant the builder rewrites needs an edit here — and `ConfigConstantWriter`
throws rather than skipping, so that failure is loud rather than a tracker
publishing to the template's placeholder topic.

It used to be a hand-maintained copy with `{{TOKEN}}` holes, guarded by a
hand-written list of firmware constant names. Both drifted: the firmware gained
three fix-averaging constants and the dashboard served a `Config.h` that no longer
compiled. The guards now are `StagedTemplateMatchesFirmwareSource` (whole-file
comparison, no maintenance) and build warning `CARPOS001`, which fires when the
staged copy was behind — **commit the refreshed file with the firmware change**,
because the Docker build cannot regenerate it.

The dashboard's reference table is parsed out of the rendered file too
(`FE/src/utils/parseFirmwareConfig.ts`), so it cannot fall behind either.

> **The broker account is still a manual step.** The API does not manage MQTT
> credentials or ACLs: create the account on the server (`mosquitto_passwd`) and
> grant it `write devices/<id>` plus `read devices/<id>/config`, then paste the
> password into `Config.h` yourself. Note that Mosquitto needs that explicit read
> rule before it will *deliver* the retained config — without it the subscription
> is ACK'd and every message is silently dropped.

Status codes: **201** created, **409** the device id is already taken (ids are
permanent — use the CLI to rotate a key), **400** validation failure. Device ids
are limited to `[A-Za-z0-9_-]{1,64}`, matching the ingest's topic guard, and are
stored case-sensitively because MQTT topics are.

**No restart is needed** — `DeviceRegistry` loads unknown devices on demand. The
one exception: if something published to that topic *before* provisioning, the
rejection is negatively cached for `Ingest:UnknownDeviceNegativeCacheMinutes`
(default 5).

> **Authentication required.** This endpoint creates a device the ingest will
> trust, so it sits behind `[Authorize]` like every other endpoint here. It used
> to be gated to Development for want of anything else to guard it with; that
> gate is gone now that sessions exist.

### `import-device-key` — import an existing key (and rotate)

The ingest decrypts with the receiver private key that pairs with the
`kReceiverPublicKeyPem` flashed into the device. Import it once (and after any
rotation):

```powershell
dotnet run -- import-device-key --device GNSS01 --pem receiver_private.pem --public-pem receiver_public.pem --name "GNSS01"
```

The key is validated (RSA-3072; public/private pairing when `--public-pem` is
given), encrypted under the master key and upserted. Only a SPKI-SHA256
fingerprint is printed. **Restart the API afterwards** — keys are cached (the
cache also refreshes itself every 60 minutes).

### `rotate-master-key` — replace the master key

Re-encrypts every stored device private key — the telemetry key and the Bluetooth
command key — from the current master key to a new one, in **one transaction**. It first opens every key with the current master key
and writes nothing if any fails. Each re-encrypted key is proven to open under the
new key before it is stored. The new key is read from **standard input only**,
never an argument or a prompt, so it stays out of shell history and off the screen.
Only counts and device ids are printed.

```bash
# On the Pi, in the deploy folder. Stop the API first: it caches decrypted keys.
printf '%s' "$(openssl rand -base64 32)" > secrets/DeviceKeyProtection__MasterKeyBase64.new
chmod 600 secrets/DeviceKeyProtection__MasterKeyBase64.new
docker compose stop api
docker compose run --rm -T api rotate-master-key --dry-run    # every key opens? changes nothing
docker compose run --rm -T api rotate-master-key < secrets/DeviceKeyProtection__MasterKeyBase64.new
mv secrets/DeviceKeyProtection__MasterKeyBase64.new secrets/DeviceKeyProtection__MasterKeyBase64
chmod 644 secrets/DeviceKeyProtection__MasterKeyBase64
docker compose up -d api
```

In development the same works with `dotnet run -- rotate-master-key < new-key.txt`.
Afterwards, put the new key everywhere that talks to the same database: the deploy
bundle's `Application/secrets/` on the dev machine (the publisher reuses it), and
`appsettings.Local.json` when development shares the database. A failure exits
non-zero with the database unchanged. Start the API again with the old key.

### `create-registration-invite` — let someone sign up

Sign-up is invite-only by default (`Registration:Mode`). Mint one single-use code
per person:

```bash
docker compose run --rm api create-registration-invite --days 14   # on the Pi
dotnet run -- create-registration-invite                           # development
```

It prints the code (`XXXX-XXXX-XXXX`) once, plus the link form
`<dashboard address>/register?invite=<code>`, which prefills the registration form.
Send it however you like. Only a SHA-256 digest is stored in
`registration_invites`, with no record of who it was for or who used it. A lost
code is simply minted again, and an unused one expires on its own.

### `--ack-public-pem` — enable delivery acks for a device

Acks are sealed **to** the device, so the key roles invert: the device holds the
private half and this server needs only the public one.

> **From the dashboard instead:** the device's Settings tab can mint the pair with
> WebCrypto in your browser, splice the private half into the `Config.h` it hands
> you, and store only the public half through
> `POST /api/devices/{deviceId}/ack-key`. Same rule, same validation
> (`AckPublicKeyValidator`, shared by both paths) — it just saves a shell session.
> It deliberately stores the key **only after** you confirm you have saved the
> file: doing it the other way round would leave the device with a server-side key
> whose private half was never written down anywhere.

To do it by hand, generate the pair yourself — **the private key must never reach
this server** — and import only the public half:

```powershell
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 -out GNSS01_ack_private.pem
openssl rsa -in GNSS01_ack_private.pem -pubout -out GNSS01_ack_public.pem

dotnet run -- import-device-key --device GNSS01 --ack-public-pem GNSS01_ack_public.pem
```

Then paste the **private** PEM into `kDeviceAckPrivateKeyPem` in the firmware's
git-ignored `Config.h`, set `kAckEnabled = true`, and delete the loose `.pem`.

`--ack-public-pem` may be given on its own — adding acks to an existing device
must not require handling its receiver private key. The command refuses a file
containing a private key, and there is deliberately no pairing round-trip: we do
not have the private half and would not want it. Until a device has an ack key it
is simply not sent acks; its fixes are still ingested normally.

**The broker ACL must also allow it**, or Mosquitto ACKs the subscription and
silently drops every ack:

```
user GNSS01
topic read devices/GNSS01/ack

user dashboard
topic write devices/+/ack
```

## Remote device settings

Seven knobs on each tracker are server-owned and editable from the dashboard, with
no reflash and without the device being online at the time:

| Field | Meaning | Range | Default |
|---|---|---|---|
| `intervalSeconds` | seconds between position reports (the **standby** interval while motion wake is on) | 5 – 86400 | 1200 |
| `sleepBetween` | deep-sleep + modem power-down between reports | — | false |
| `fixTimeoutSeconds` | how long to chase a GNSS lock before giving up on a cycle | 15 – 900 | 180 |
| `queueMaxFixes` | undelivered fixes the SD queue may hold — in either mode | 100 – 100000 | 20000 |
| `retryIntervalHours` | hours between attempts on a rejected fix — in either mode | 1 – 720 | 24 |
| `retryMaxAgeHours` | abandon a still-rejected fix after this long; `0` = never — in either mode | 0 – 8760 | 168 |
| `configCheckSeconds` | how often an **awake** device re-asks for this document — in either mode | 60 – 86400 | 3600 |

The bounds live in [`Dtos/DeviceConfigRules.cs`](Dtos/DeviceConfigRules.cs) and
**mirror the firmware's clamps** in `ESP32/src/config/Config.h`. The two sides
enforce them differently on purpose: this API answers **400**, because a person at
a dashboard can be told to fix their input, while the device *clamps*, because a
tracker in a field has nobody to ask. Change one side and you must change the other.

> **These ranges are also database check constraints.** They are interpolated into
> `ck_device_config_versions_*` (and `ck_device_config_profiles_*`) by
> [`DeviceConfigVersionConfiguration`](Data/Configurations/DeviceConfigVersionConfiguration.cs),
> so changing a bound needs a migration as well as the constant.

### Motion wake

`intervalSeconds`, `sleepBetween` and `fixTimeoutSeconds` above are the **standby**
set — what a parked tracker runs. With motion wake on, the device keeps a second,
**moving** copy of those three and runs that while the vehicle is driving: an
accelerometer interrupt wakes it, it looks for a fix faster than `motionSpeedKmph`,
and from then on it reports on the moving set until `motionStopWaitSeconds` have
passed since the last moving fix. The other four values above — the queue, both retry
settings and the config re-check — are **shared by both modes** and have no moving
copy. Eight more values carry this, appended to every settings request and response
(three more, for Bluetooth, follow [below](#search-settings)):

| Field | Meaning | Range | Default |
|---|---|---|---|
| `motionEnabled` | motion wake on; off, every other value below is stored but inert | — | true |
| `motionThresholdMg` | accelerometer wake threshold, milli-g | 63 – 2000 | 188 |
| `motionSpeedKmph` | a fix counts as moving when its speed is **strictly above** this | 1 – 50 | 3 |
| `motionWakeWaitSeconds` | how long a wake may look for a moving fix before going back to sleep | 30 – 3600 | 600 |
| `motionStopWaitSeconds` | how long after the last moving fix the device stays in moving mode | 60 – 7200 | 900 |
| `movingIntervalSeconds` | `intervalSeconds` while moving | 5 – 86400 | 30 |
| `movingSleepBetween` | `sleepBetween` while moving | — | false |
| `movingFixTimeoutSeconds` | `fixTimeoutSeconds` while moving | 15 – 3600 | 180 |

The moving set has **no bounds of its own**: a setting means the same thing in either
mode, so each `moving*` value is held to its standby counterpart's range (the table
repeats them for convenience; the constants are the standby ones in
[`DeviceConfigRules`](Dtos/DeviceConfigRules.cs)). The defaults are the firmware's, and
motion wake is **on** by default: a new tracker reports every 30 s while driving and
every 20 min while parked.

Two things the dashboard should say rather than leave a user to discover:

- **The threshold is quantised.** The ADXL345 compares in steps of 62.5 mg and the
  firmware rounds `motionThresholdMg` to the nearest, so 63 mg is step 1 — the most
  sensitive setting there is, and therefore the floor. The default 188 is step 3
  (187.5 mg), stored as the step the sensor actually uses.
- **A mode switch never loses data.** The queue cap and the rejected-fix give-up age
  are shared by both modes, so parking can never be what trims the queue or abandons
  a rejected fix.

The dashboard's request and response shapes carry these **flat and camelCase**, like
the seven above. **On the device they are nested and snake_case:** the config document gains
a `motion` object after `config_check_s`, and the same object follows `config_check_s`
in every schedule-bundle profile and in the override, so a schedule switch changes
the whole motion configuration along with the standby values:

```json
{ "version": 12, "interval_s": 1200, "sleep_between": true, "fix_timeout_s": 180,
  "queue_max_fixes": 20000, "retry_interval_h": 24, "retry_max_age_h": 168,
  "config_check_s": 3600,
  "motion": { "enabled": true, "threshold_mg": 188, "speed_kmph": 3,
              "wake_wait_s": 600, "stop_wait_s": 900,
              "moving": { "interval_s": 30, "sleep_between": false, "fix_timeout_s": 180 },
              "bluetooth": { "enabled": true, "interval_s": 600, "search_s": 60 } } }
```

[`DeviceConfigDocumentDto`](Dtos/DeviceConfigDocumentDto.cs),
[`DeviceMotionDocumentDto`](Dtos/DeviceMotionDocumentDto.cs) and
[`DeviceModeDocumentDto`](Dtos/DeviceModeDocumentDto.cs) are the wire shape, pinned by
`DeviceConfigDocumentSerializationTests` and `ScheduleBundleSerializationTests`; they
must match the firmware's `SettingsCodec` character for character. The one place the
flat values become the nested object is
[`DeviceMotionDocumentFactory`](Services/Devices/DeviceMotionDocumentFactory.cs).

> **This is a breaking change for clients of the settings endpoints.** A settings
> save and a profile create/update are **full replacements**, so
> `PUT /api/devices/{deviceId}/config` and
> `POST`/`PUT .../schedule/profiles` now require all eight motion fields, and a client built
> before them answers **400** until it sends them.
>
> **Existing data is unaffected.** The `AddMotionWakeSettings` migration backfills every
> revision and profile with the defaults of the time (motion off), and deliberately does not
> bump any device's `config_version`: nothing a device runs changes, so showing the
> fleet as "pending" would be wrong. Each document is republished with the new
> `motion` object at the next broker reconnect, under the same version.
>
> **Shared storage settings (`ShareStorageSettingsAcrossMotionModes`).** The moving
> copies of the queue cap, both retry settings and the config re-check were removed
> again: the migration drops the four `moving_*` columns (and their CHECKs) from
> `device_config_versions` and `device_config_profiles`, so any moving value that
> differed from the standby one is **lost** and the standby value applies in both
> modes. It also moves the column defaults to the new factory defaults above; rows
> already stored keep their values, so no existing device changes behaviour. Deploy
> this API **before** applying the migration — the previous build's INSERTs name the
> dropped columns. A client still sending `movingQueueMaxFixes` and friends is not
> rejected: unknown members are ignored.

### Search settings

When the car moves, a tracker looks for its known Bluetooth devices, and again at an
interval for as long as it keeps moving:

| Field | Meaning | Range | Default |
|---|---|---|---|
| `bluetoothEnabled` | search at all | — | true |
| `bluetoothIntervalSeconds` | time from one search to the next, whether or not the last one found anything | 60 – 86400 | 600 |
| `bluetoothSearchSeconds` | how long one search looks before it reports "nobody" | 10 – 300 | 60 |

They travel as `motion.bluetooth` in the config document, in every schedule profile and
in the override. `PUT …/config` and the profile endpoints **require** them, like the
motion fields. The `AddBluetoothDevices` migration gives existing revisions and profiles
the defaults without bumping a version. Firmware that does not know the object ignores it.

### The flow

```
PUT /api/devices/GNSS01/config
      │
      ├─ insert device_config_versions row (version = previous + 1)   ┐ one
      └─ devices.config_version → that row                            ┘ transaction
      │
      ▼  (after commit)
MqttConfigPublisher ──retained, QoS 1──► devices/GNSS01/config
                                               │
                                               ▼  broker replays on subscribe
                                          ESP32 adopts + caches to SD
                                               │
                                               ▼  settings_version in every fix
PositionWriter ──► devices.config_applied_version / config_applied_at
```

**Retain is the whole mechanism.** A device with `sleepBetween` on is awake for a
few seconds per cycle and would essentially never catch a live publish; the broker
holds the document and replays it the instant the device subscribes, which it does
on every wake. `MqttIngestService` also calls `RepublishAllAsync` after each
successful subscribe, so a broker restarted without persistence heals itself
rather than leaving a fleet on stale settings.

**An awake device applies a change in under a second.** It holds an open
subscription, so the publish above reaches it unasked — no polling from either
side. Its application task blocks on a FreeRTOS event group that the arriving
message signals, which costs exactly what the plain delay it replaced did. Three
paths deliver a document, all converging on the same handler: push (this one), the
retained replay on every reconnect, and the device's own periodic re-check
(`configCheckSeconds`), which exists only to recover from a connection that looks
alive but delivers nothing. See *Staying in step* in
[`../../ESP32/README.md`](../../ESP32/README.md).

**Publishing happens after the commit**, deliberately: if the broker is down the
save still stands and the reconnect sweep delivers it, whereas publishing first
could hand a device a revision a failed commit then erased.

**The applied version only ever moves forward.** A backlog drained from an SD card
carries the revisions its fixes were *taken* under — possibly days and several
revisions old — so `PositionWriter` takes the version from the newest fix in the
batch and updates only when it is higher than what is stored.

**Saving unchanged values is a no-op.** No revision is created, so a double-click
or a form that re-submits cannot inflate the history.

### Broker ACL

The API publishes to `devices/+/config`, which needs a write grant for whichever
account `Mqtt:Username` resolves to (`dashboard` in the deployed stack), and the
device needs the matching read:

```
user dashboard
topic write devices/+/config
topic write devices/+/schedule

user GNSS01
topic read devices/GNSS01/config
topic read devices/GNSS01/schedule
```

Without the write rule the publish is refused; without the read rule Mosquitto
ACKs the subscription and silently drops the document. Both are in
[`../../Container/MQTTBroker/mosquitto/acl`](../../Container/MQTTBroker/mosquitto/acl).

The `schedule` pair is newer than the `config` pair — see
[the schedule ACL note](#️-the-broker-acl-must-grant-the-schedule-topic) for what
a missing grant looks like from the dashboard.

## Settings schedules

A device can switch between named **profiles** on a weekly timetable — reporting
every minute on weekday mornings, sleeping through the night, something else at
weekends.

**The device does the switching.** It used to be entirely server-side: the
scheduler evaluated the rules and republished the ordinary configuration
document, so `ESP32/` needed no change and a tracker could not tell a scheduled
revision from a manual one. That worked, and it only worked *while the broker
could reach the tracker* — which is the wrong property for a car parked in an
underground garage overnight, the exact case a night profile exists for.

So the whole schedule is now published to the device as a **bundle** and
evaluated there. **This server still evaluates the same rules, but to verify
rather than to drive**: it checks the profile the device reports and corrects it
only on a genuine disagreement. See [The bundle](#the-bundle) and
[Verify, not drive](#verify-not-drive) below.

Three tables and the columns that drive them:

| Table / column | Holds |
|---|---|
| `device_config_profiles` | a name plus the same values — the seven standby ones and the [motion block](#motion-wake) — under the same CHECK constraints |
| `device_config_profiles.schedule_slot` | the 0-based index the **firmware** knows this profile by; unique per device, never reused while it lives |
| `device_config_schedule_rules` | one weekly window: `days_mask_utc`, `start_minute_utc`, `duration_minutes`, `priority`, `is_enabled` |
| `devices.config_schedule_enabled` / `..._fallback_profile_id` | whether rules drive this device, and what applies where none matches |
| `devices.config_override_until` | while in the future, the scheduler leaves this device alone |
| `devices.config_schedule_evaluated_at` | when the worker last completed a pass (diagnostic) |
| `devices.schedule_bundle_version` | the bundle revision published; bumped on every schedule change |
| `devices.reported_profile_slot` / `..._schedule_version` | what the device last said it was running, and under which bundle |
| `devices.reported_profile_at` | the **fix time** of that report — not its arrival time |
| `device_config_versions.source` / `source_profile_id` | `Manual` or `Schedule`, and which profile — so the history can say *why* |

**Everything is UTC, and the API never converts a local time.** A rule is a start
minute plus a length, not a start and an end: a duration needs no midnight-wrap
convention and survives timezone conversion untouched. The dashboard
(`FE/src/utils/schedule.ts`) is the only party that converts, because it is the
only one that knows the reader's offset. The accepted consequence is that a window
entered as 22:00 in winter is stored as `21:00Z` and renders as 23:00 local after
the spring change — the stored instant did not move, the local clock did. Every
rule is shown with **both** times so this is visible; re-entering the time fixes it.
Storing an IANA zone name per schedule is the only way to remove the drift, and
would be a one-column change.

### Evaluation

[`ScheduleEvaluator`](Services/Scheduling/ScheduleEvaluator.cs) is pure — no
database, no clock of its own, the instant is a parameter — which is why the
awkward cases (a window past midnight, one across the Sunday seam, overlapping
priorities) are covered by plain unit tests in `CarPosAPI.Tests`. Windows are
half-open `[start, start + duration)` in minute-of-week space, so two rules meeting
at 06:00 have neither a gap nor an overlap. The highest-priority enabled rule whose
window contains the instant wins; ties break on age, then id. If none matches, the
fallback applies.

> ⚠️ **This file now has a second implementation.**
> `ESP32/src/settings/ScheduleEvaluator.cpp` is a port of it and must produce
> identical answers — a divergence does not surface as a wrong answer but as this
> server "correcting" a device that was, by its own lights, right. Any change to
> the minute-of-week numbering, the half-open window, the priority tie-break or
> the boundary walk must be made on both sides in the same commit. This joins
> `DeviceConfigDocumentDto` ⇄ `SettingsCodec` as a parity obligation.

### The bundle

[`ScheduleBundleBuilder`](Services/Scheduling/ScheduleBundleBuilder.cs) turns a
device's profiles, rules, fallback and override into a
[`DeviceScheduleBundleDto`](Dtos/DeviceScheduleBundleDto.cs), published
**retained, QoS 1, plaintext** to `devices/<id>/schedule` by
[`MqttConfigPublisher`](Services/Ingest/MqttConfigPublisher.cs). It carries no
position data, so there is nothing to encrypt end to end; the broker hop is TLS.

`devices/<id>/config` is **unchanged** and still carries exactly the document it
always did. It remains what an unscheduled device runs, the channel a correction
travels on, and the reason firmware without this feature keeps working untouched.

Two things about the shape are load-bearing:

- **Profiles travel as `schedule_slot`, not as their Guid.** The slot is echoed
  back inside *every* encrypted fix, and a 36-character identifier in that
  position, for ever, would be a poor trade for what one byte says as well. It is
  persisted rather than derived, so a profile deleted between a publish and the
  device's next report cannot silently re-map a slot some fix is still carrying.
- **`override` is omitted, not null**, when there is none — the firmware tests for
  the key's presence, which is why the publisher serialises the bundle with
  `WhenWritingNull`.

[`IScheduleBundlePublisher`](Services/Scheduling/IScheduleBundlePublisher.cs) is
the single entry point: it bumps `schedule_bundle_version` and republishes, and
every mutation on `DeviceConfigScheduleService` ends there. The version is bumped
unconditionally, even when the rebuilt bundle is identical — it is not a content
hash, its job is to let a device say "I have seen everything up to revision N",
and a change that did not move it would leave a device that missed it looking
perfectly in step.

### The worker

[`DeviceConfigScheduleWorker`](Services/Scheduling/DeviceConfigScheduleWorker.cs)
runs a pass at startup and then every **30 s**. It **reconciles rather than fires**:
it asks "is this device running the right values?", not "did a boundary just pass?".
A pass that ran late, a process restarted over a boundary, two passes in the same
second and a broker that was down all converge without special handling. Both the
manual save and the scheduler go through
[`DeviceConfigRevisionWriter`](Services/Devices/DeviceConfigRevisionWriter.cs), so
there is one code path that appends a revision and publishes it — and its
"unchanged values append nothing" rule is what makes a quiet pass cost two reads
and no writes.

### Verify, not drive

[`ScheduleReconciler`](Services/Scheduling/ScheduleReconciler.cs) now decides, per
device, whether the server needs to intervene at all. Four of the five branches do
nothing:

| The device… | The pass… | Why |
|---|---|---|
| reports **no** `sched_v` | drives it unconditionally, exactly as before | firmware that does not switch itself. This branch is the whole backward-compatibility story |
| reports a **lower** `sched_v` than published | does nothing | a delivery in flight, not a fault. Nothing is republished: the bundle is already retained, the device re-subscribes on every wake, and a publish every 30 s until it next reports would be a storm |
| last reported **> `StaleReportAfter`** ago (25 h) | does nothing | genuinely offline. It is switching itself from the bundle it holds, and a correction from a day-old observation is noise in the history |
| reports the slot the rules called for **at that fix's time** | does nothing | agreement — the common path, and it costs no writes |
| reports a **different** slot | writes a revision **and** stamps an override to the next boundary | a genuine disagreement |

**The comparison is made at the reported fix's instant, not at "now".** A fix
taken five minutes before a 22:00 boundary *should* report the profile that was in
force then, and judging it against the present would make every switch look like a
failure on a device with a long reporting interval. That is also why
`reported_profile_at` stores the fix time rather than the arrival time, and why it
only ever moves forward — a backlog drain must not replace a fresh observation with
a week-old one.

The correction is an override rather than only a new config document because the
device is evaluating its own schedule and would otherwise switch straight back at
the next boundary it computes. It self-expires at that boundary, so a correction
costs one wrong stretch rather than pinning a tracker until somebody notices —
which matters, because the likeliest cause of a disagreement is a drifted clock
on a board with no crystal.

### Manual overrides

Saving settings by hand on a device whose schedule is **enabled** is temporary: it
holds until the next scheduled switch, which then reasserts its profile.

- The API **refuses the save** unless `acknowledgeOverride` is true, so a client
  that has not been updated gets an error rather than the surprise. The dashboard
  collects it with a dialog naming the returning profile and the exact time.
- On success, `devices.config_override_until` is stamped with the next boundary —
  a timestamp, not a flag, so an override **expires on its own**. A crash or a
  restart cannot strand a tracker off its schedule.
- `POST .../schedule/resume` ends it early.
- A schedule that never switches (one rule covering the whole week, or only a
  fallback) has nothing for an override to expire at, so such a save is refused
  with a message pointing at the profile.

### ⚠️ The broker ACL must grant the schedule topic

Corrections and manual saves still go out on `devices/+/config`, which is already
granted. **The bundle does not** — it is a new topic, and it needs two grants:

```
# the account this API connects as (see Mqtt:Username) must be able to write it
topic write devices/+/schedule

# ...and each device must be able to READ its own, or Mosquitto ACKs the
# subscription and silently drops every bundle:
#   user GNSS01
#   topic read devices/GNSS01/schedule
```

The device-side failure is quiet by design and easy to misread: the tracker
subscribes successfully, never receives a bundle, keeps running whatever the
config topic last told it, and looks completely healthy. The dashboard is where it
shows up — the banner reports the device has never said which profile it is
running. This is the same trap the ack topic has, and it has caught us before.

## Known Bluetooth devices

A tracker can recognise up to 15 phones, watches and tags
([`Services/Bluetooth/`](Services/Bluetooth/)). It looks for them when the car moves and
regularly while it drives, and reports every search. The dashboard shows who was in the
car on each trip, and a red alert when nobody known was.

> **Needs firmware with Bluetooth, and motion wake on.** Until a tracker announces itself
> with a `cmd_nonce`, `setup` stays `needsFirmware` and pairing answers
> `bluetoothNotReady`. The device side is described in the
> [firmware README](../../ESP32/README.md#known-bluetooth-devices).

**Where the pairing lives.** The pairing key and the Bluetooth address stay in the
tracker's own flash. This database holds the name, the category, who added it and the
random reference both sides share, so a leaked database lets nobody imitate a phone.
How hard a device is to imitate is its `protection`:

| Value | Meaning |
|---|---|
| `secure` | paired with a six-digit code compared on both screens; recognised only by proving it holds the key |
| `weak` | paired without a code (headphones have no screen): somebody present at the pairing could have interfered |
| `copyable` | cannot pair; recognised by its address alone, which anybody nearby can copy. It still clears the alert, by the owner's choice |

### Commands

`devices/<id>/cmd`, QoS 1, **not retained**, plaintext but signed:

```json
{ "payload": "<base64 JSON>", "sig": "<base64 DER ECDSA P-256 / SHA-256 over the payload bytes>" }
{ "v": 1, "device": "GNSS01", "nonce": "<32 hex>", "seq": 7, "cmd": "bt_pair",
  "session": "<guid>", "candidate": 2, "ref": "<guid>" }
```

`cmd` is `bt_scan`, `bt_pair`, `bt_confirm` (with `accept`), `bt_cancel` or `bt_remove`;
fields that do not apply are left out. The tracker must check the signature against
`kCommandPublicKeyPem`, its own id, the nonce **it** sent with this connection, and that
`seq` only rises. So nobody who controls the broker can add a device, and a recorded
command is worthless. The signing key is one per tracker, separate from the telemetry
key, encrypted under the master key and never returned.

The tracker answers on its status topic, sealed like everything else there:

| Message | Meaning |
|---|---|
| `online` + `cmd_nonce`, `bt_known: [refs]` | this connection's nonce and what the tracker keeps. Each one is a reconciliation: devices removed here, or never known here, are ordered to be forgotten, and one the tracker has lost gets `missingSince` |
| `bt_pairing` + `session`, `state` | `scanning` (with `candidates: [{ n, name, kind, rssi, pairable }]`, at most 20), `pairing`, `code` (with `code`), `paired` (with `ref`, `protection`) or `failed` (with `reason`: `timeout`, `rejected`, `not_supported`, `limit`, `other`). Never queued on the SD card |
| `bt_removed` + `ref` | forgotten |

A pairing session waits up to 60 minutes for a sleeping tracker, then 5 minutes for each
step. It lives in memory only, so restarting the API ends it. A device the tracker reports
as paired **without a session waiting for it** is never stored; the tracker is told to
forget it.

### Presence on trips and the alert

- A search belongs to a trip when it ran during it, or up to 10 minutes before the
  departure if movement started it — but never before the previous trip's end.
- `status` is `known` (somebody was found at least once), `none` (searches ran, nobody was
  found: red) or `noData` (no search ran). `spans` joins consecutive searches that found
  the device; one that missed it ends the span.
- It is computed on every read (`BluetoothPresenceCalculator`), so searches that arrive
  late from the SD card count as soon as they are stored.
- `bluetoothAlert` on a device means its **latest** search found nobody. The next one that
  finds somebody clears it. It is off while Bluetooth is disabled or no device is known.
- A search sent without a trusted clock is in the event log but counts for neither.

**Who may do what.** Everybody with a grant sees names and presence; managing the list
needs `CanModifySettings`. Temporary share links show nothing about Bluetooth; their creator
can only make them [depend on a device being in the car](#conditions-on-a-share-link). Adding,
renaming and removing are written to the event log with the name of who did it.

## Trips and journeys

A **trip** runs from one stop to the next. The tracker knows nothing about trips;
the API works them out from stored positions, in
[`Services/Trips/`](Services/Trips/). The firmware, the MQTT topics and the device
contract are unchanged by any of it.

**A stop is a place, not a gap.** A parked car keeps reporting (about 15 min
awake, then a fix every 20 min), so silence alone means little. A stop is a run of
fixes that stay within the stop radius of the first one for at least the minimum
stop (`StopFinder`). Two rules cover silence: a gap after the car had already
stood still for 5 min counts as parked time, because the firmware only sleeps
after standing still; and a gap of 2 h or more across which the car moved further
than the radius ends the trip, rather than inventing a straight-line drive. A trip
shorter than the minimum distance is dropped as GNSS drift. The thresholds are per
device (`…/trip-settings`; Expert-only in the dashboard), and a device with no row
in `device_trip_settings` uses the defaults:

| Threshold | Default | Allowed |
|---|---|---|
| Minimum stop that ends a trip | 20 min | 1 min – 4 h |
| Stop radius | 150 m | 20 – 1000 m |
| Shortest trip kept | 500 m | 0 – 20 km |

**Only times are stored.** A `trips` row is a start and an end time plus what the
user did with it (name, journey). The detector stores the end only so SQL can match
place rules on it. Distance, duration and speeds are rebuilt from `positions` on
every read by `TripSegmentAnalyzer`, which walks the fixes with the same
`StopFinder` the detector used, so the end a read finds is the end the detector
stored (`TripDetectorTests` pins that down) and nothing derived can go stale. The
newest trip has no stored end until the stop after it is confirmed. Reads are bounded: one list page
or one trip reads at most 100,000 fixes, and trips past that budget come back with
`statsPending: true` for the dashboard to fetch one at a time; a range or journey
summary reads at most 500,000.

**Detection follows saves, not a clock.** `PositionWriter` raises
`ITripDetectionSignal` after every batch that stored at least one row. The call
never blocks and never throws, and ingest never touches the trip tables, so a
detection bug — or the `AddTrips` migration not yet applied — cannot cost a
position. `TripDetectionWorker` wakes on that signal and runs a pass at once;
signals that arrive during a pass fold into a single follow-up. When no data
arrives, nothing runs. The only other passes are one at startup (catch-up, and on
the very first start a backfill of the whole history), an immediate follow-up
while a pass has work left over its 20 s budget, and retries after a failure
(1 min, doubling up to 10 min). Saving thresholds and erasing positions raise the
same signal.

A pass reads positions above a single id cursor, marks each device dirty from its
earliest new fix — a late SD-card backlog included — and recomputes only from the
stop before that point. It applies the result under the device's
`trip_detection_state` lock and updates rows in place, so trip ids, names and
manual placements survive a recompute. While a mark older than an hour is still
pending (new thresholds, a long offline backlog), the list answers
`isRecalculating: true` and the dashboard shows a banner. The `trips` entry of
[`/health`](#the-health-endpoint) reports the last pass.

**Journeys** group one device's trips: nested up to 5 levels, at most 10,000 per
device, names unique among siblings. A trip is in

1. the journey a user put it in by hand (`journey_pinned`; pinned to no journey
   means "taken out by hand"), otherwise
2. the journey of a place rule that catches it (below), otherwise
3. the innermost journey whose date range `[range_from, range_to)` contains its
   start, otherwise
4. no journey.

Steps 2 and 3 are evaluated at query time, in the view `trip_effective_journeys`.
A rule or a range therefore keeps collecting trips that are detected later, or
whose fixes arrive late.

Ranges on one device must be disjoint or nested (`journeyRangeOverlap`), which is
what keeps "innermost" unique. Saving a journey never rewrites trips, except that
`includePinned: true` hands the trips in its range that were placed elsewhere by
hand back to the automatic rules.

Deleting a journey moves its sub-journeys and its place rules up a level and pins
its trips to the parent. At the top level there is no parent: the trips go back to
automatic and the journey's active place rules end with
`end_reason = 'journeyDeleted'`. Trips are
never deleted with a journey.

**Place rules** (`journey_location_rules`, `LocationRuleService`). A user picks a
point, a radius (50–10 000 m), a journey and a start date. Every trip that starts
or ends inside the circle then joins that journey. Each rule has a checkbox for
each end ("starts here", "ends here"). All matching is SQL, in `trip_points` (which
fixes) and `trip_near` (which are inside):

- **Starts there:** the trip's first fix is within the radius, **or** its parking
  fix is. The parking fix is the last fix before the start, counted only when it
  lies after the previous trip's `end_time`. After a sleep, the first moving fix
  can already be hundreds of metres from the parking spot.
- **Ends there:** the fix at `end_time` is within the radius.
- **Period:** a rule covers trips that start in `[valid_from, ended_at)`.
  `valid_from` may be in the past, so a rule works retroactively. Editing a rule
  applies at once, to past trips too.
- **Several rules:** a match on the trip's end beats a match on its start, then
  the smaller radius wins, then the newer rule.

A journey's dialog can also set one place with the journey: the journey's
`place` / `endPlaceRuleId` fields add a rule, replace or end one of the journey's
own rules in force, in the journey's own transaction. Both paths write through
`LocationRuleWriter`, so they check the same values and caps and refuse with the
same codes.

Ending a rule (`POST …/end`) keeps the trips it placed, because they started
before `ended_at`. The rule stays, read-only, as history. There is no delete.
Rule and journey writes on one device take the same advisory lock
(`TripOrganisationLock`), so a journey delete cannot race a rule save. The
preview (`…/location-rules/preview`) counts and samples matches with raw SQL
(`Database.SqlQuery`) over the same view and functions. The API logs ids only
(user, device, rule), never coordinates or names.

Applying `AddJourneyLocationRules` marks every device for recomputation, so the
first worker pass afterwards recomputes all trips once to fill `end_time`. The
Trips tab shows its "Recalculating trips…" banner meanwhile. Trip ids, names and
manual placements are kept. `SpeedUpLocationRuleMatching` only replaces the view
and the functions (same columns, same results) and needs no recompute.

**Who may do what.** Any access grant reads a device's trips, journeys, place
rules and thresholds. Organising them (names, journeys, moves, rules,
thresholds) needs `CanModifySettings` (403 `noPermissionManageTrips`). Temporary
share links do not expose trips.

## Build, test, run

```powershell
dotnet build                       # must be clean
dotnet test ..\CarPosAPI.Tests     # crypto/codec/validator/health unit tests
dotnet run                         # http://localhost:5135 (https://localhost:7032)
dotnet format                      # before finishing a change
```

### The health endpoint

`GET /health` is unauthenticated. The tunnel publishes it as
`jimajer.cz/carPosAPI/health`, so a caller from **outside the container** gets
the overall status only — `{ "status": "Healthy" }` — with the same status code.
Over **loopback, or from the container's own address** (the bundle's healthcheck
probes `BE_URL`, which the network alias resolves back to the container) it
returns a **JSON report with one entry per dependency**, written by
[`Services/Health/HealthReportWriter.cs`](Services/Health/HealthReportWriter.cs).
Anything that arrived through a proxy is never "internal"
([`Services/Health/HealthDetailPolicy.cs`](Services/Health/HealthDetailPolicy.cs)).
To read the full report on the server:

```bash
docker exec carpos-api wget -qO- http://127.0.0.1:8080/health
```

```json
{
  "status": "Degraded",
  "checkedAtUtc": "2026-09-01T10:12:33.421Z",
  "totalDurationMs": 12.41,
  "checks": {
    "database":   { "status": "Healthy",  "durationMs": 11.2, "description": "connection ok",
                    "data": { "latencyMs": 11.2, "provider": "Npgsql.EntityFrameworkCore.PostgreSQL" } },
    "mqtt":       { "status": "Degraded", "durationMs": 0.01, "description": "disconnected; the reconnect loop is running",
                    "data": { "connected": false, "messagesReceived": 1204, "positionsInserted": 1190,
                              "positionsDuplicate": 12, "envelopesRejected": 2,
                              "lastMessageAtUtc": "2026-09-01T10:04:02Z", "secondsSinceLastMessage": 511.0 } },
    "migrations": { "status": "Healthy",  "durationMs": 0.9,  "description": "schema up to date",
                    "data": { "appliedCount": 10, "pendingCount": 0, "pending": [] } },
    "scheduler":  { "status": "Healthy",  "durationMs": 0.01, "description": "reconciling on schedule",
                    "data": { "passesCompleted": 412, "passesFailed": 0, "consecutiveFailures": 0,
                              "devicesChangedTotal": 7, "lastSuccessfulPassAtUtc": "2026-09-01T10:12:03Z",
                              "secondsSinceLastPass": 30.4 } },
    "trips":      { "status": "Healthy",  "durationMs": 0.01, "description": "trips follow saved positions",
                    "data": { "passesCompleted": 1190, "passesFailed": 0, "consecutiveFailures": 0,
                              "tripsChangedTotal": 233, "lastSuccessfulPassAtUtc": "2026-09-01T10:04:02Z" } },
    "process":    { "status": "Healthy",  "durationMs": 0.0,  "description": "running",
                    "data": { "version": "1.0.0", "environment": "Production", "uptimeSeconds": 84213 } }
  }
}
```

| Check | Healthy | Degraded | Unhealthy |
|---|---|---|---|
| `database` | connection opened, with its latency | — | unreachable, or slower than the 5 s probe timeout |
| `mqtt` | broker connected | disconnected — the reconnect loop is self-healing | never |
| `migrations` | the database has every migration this build carries | some are pending, **or the state could not be read** | never |
| `scheduler` | a pass succeeded within 4 intervals (2 min) | stale, or failing since the last success | never |
| `trips` | the last trip pass succeeded — however long ago: the worker only runs after a position save, so a parked fleet is legitimately quiet | no pass yet, or failing since the last success | never |
| `process` | always — it reports the build, not a dependency | — | — |

**Only the database can produce a 503.** `Healthy` and `Degraded` both answer
**200**, which is the contract the container healthcheck reads: a broker blip or
a stale schedule pass is worth reporting, not worth restarting the process over —
and a restart fixes neither. The overall `status` is the worst of the entries.

**Nothing here leaks.** Because the endpoint is unauthenticated, the writer
deliberately drops `HealthReportEntry.Exception` — an Npgsql failure message
names the host, the database and the role — and every `description` is text this
codebase wrote. The real failure goes to the log instead. The broker URI,
username and client id are never included either.

The migrations check memoises its answer for **5 minutes**: pending migrations
change only when someone runs `--schema-sync`, while the container probes every
30 s. It degrades rather than fails when it cannot read `__EFMigrationsHistory`,
so a least-privilege runtime role cannot take a healthy container down.

OpenAPI is mapped in Development only. The frontend's nginx serves `/api/` and
nothing else, but the tunnel's own `/carPosAPI` route does reach `/health` —
hence the summary-only answer above.

To run the whole stack in containers (API + frontend + nginx), see
[`../../Container/App/docker-compose.yml`](../../Container/App/docker-compose.yml).
Migrations are still applied by hand as `admin` — the container never migrates
on start-up.

### Working on the frontend at the same time

`dotnet run` on the `http` profile and `npm run dev` in [`../../FE`](../../FE)
work together: the Vite dev server proxies `/api` to `localhost:5135`, which
reproduces the container's single-origin setup, cookies and all.

## One-time server setup (ops)

These are applied manually on the server (nothing here edits
[`../../Container/`](../../Container/)):

### Mosquitto — ingest account + ACL + persistence

```conf
# mosquitto.conf
persistence true
persistence_location /mosquitto/data/
autosave_interval 300
# A full SD-backlog drain is ~500 QoS 2 messages; the default queue cap (1000)
# silently drops beyond it — raise it.
max_queued_messages 5000
```

```bash
mosquitto_passwd -b /mosquitto/config/passwords carpos-api '<password>'
# ACL for the ingest account: read telemetry, write delivery acks.
#   user carpos-api
#   topic read devices/+
#   topic write devices/+/ack
# ...and the device must be allowed to READ its ack topic, or the broker ACKs the
# subscription and silently drops every ack:
#   user GNSS01
#   topic read devices/GNSS01/ack
#
# The dashboard account additionally writes the config document and the schedule
# bundle, and each device reads its own of both:
#   user dashboard
#   topic write devices/+/config
#   topic write devices/+/schedule
#   user GNSS01
#   topic read devices/GNSS01/config
#   topic read devices/GNSS01/schedule
#
# Each device WRITES its own status topic - its online/offline messages and its
# Last Will, which Mosquitto checks against this same rule. The ingest account
# already reads it through devices/#:
#   user GNSS01
#   topic write devices/GNSS01/status
#
# Bluetooth commands: written by the dashboard account, read by the one device:
#   user dashboard
#   topic write devices/+/cmd
#   user GNSS01
#   topic read devices/GNSS01/cmd
```

**Verify actual delivery, not just the SUBACK** — this broker once granted a
subscription while silently filtering delivery (2026-07-03):

```bash
mosquitto_sub -h jimajer.cz -p 443 --capath /etc/ssl/certs -u carpos-api -P '<password>' -t 'devices/+' -q 2 -v &
mosquitto_pub -h jimajer.cz -p 443 --capath /etc/ssl/certs -u GNSS01 -P '<device password>' -t 'devices/GNSS01' -q 2 -m '[]'
# The subscriber must print the message. (An empty array is consumed and logged
# as invalid by the API — harmless as a probe.)

# The status topic the same way - including as the device's account, which is the
# grant its Last Will depends on:
mosquitto_sub -h jimajer.cz -p 443 --capath /etc/ssl/certs -u carpos-api -P '<password>' -t 'devices/+/status' -q 2 -v &
mosquitto_pub -h jimajer.cz -p 443 --capath /etc/ssl/certs -u GNSS01 -P '<device password>' -t 'devices/GNSS01/status' -q 2 -m '[]'
```

### PostgreSQL — TLS for remote connections

The API always reaches the database over the network, so the server must offer
TLS. On the server, mount a certificate and enable SSL (compose override):

```yaml
services:
  postgres:
    command: >-
      -c ssl=on
      -c ssl_cert_file=/certs/server.crt
      -c ssl_key_file=/certs/server.key
    volumes:
      - ./certs:/certs:ro
```

The key file must be owned by the container's postgres user (uid 999) with mode
`600`. Prefer `hostssl … scram-sha-256` entries (no plain `host` lines for
remote ranges) in `pg_hba.conf`. The client connection string then uses
`SSL Mode=VerifyFull;Root Certificate=<ca.crt>`.

Stricter alternative: keep 5432 bound to `127.0.0.1` on the server and reach it
through an SSH tunnel from the dev machine
(`ssh -L 5432:localhost:5432 user@jimajer.cz`, then `Host=localhost` in the
connection string).

## Verification checklist (end to end)

1. Startup without secrets fails fast with a clear message; with secrets it
   logs "Connected to MQTT broker … Subscribed to devices/+ and devices/+/status
   at QoS 2".
2. `\d positions` (psql) shows the CHECKs, the unique index and the generated
   `location` column + GIST index; the `BE` role can DML but not DDL.
3. Publish a captured device envelope to `devices/GNSS01` → one row appears
   with the correct UTC `fix_time`; publish the same message again → log shows
   `inserted 0, duplicates 1`.
4. Malformed junk on the topic → aggregated warning, service keeps running, no
   coordinates or key material anywhere in the logs.
5. Stop the API, publish, start it → the queued message arrives (persistent
   session). Stop PostgreSQL mid-flow → bounded retries, reconnect cycle,
   message lands after PostgreSQL returns.
6. Live device test including a forced SD backlog (multi-envelope arrays).
7. `POST /api/devices` (Development) returns 201; repeating it returns 409 and a
   `deviceId` containing `/` returns 400. Neither the response body nor the log
   contains `PRIVATE KEY`, and in psql
   `SELECT device_id, public_key_pem IS NOT NULL, private_key_ciphertext IS NOT NULL
   FROM devices WHERE device_id = 'GNSS02';` is true for both.
8. Save the returned `configSnippet` **as** `ESP32/src/config/Config.h` (back the
   existing one up first — it holds real secrets) and `pio run` compiles it
   untouched. This is the check that matters: the C string literal escaping is the
   part most likely to be subtly wrong, and a comment line ending in `\` silently
   swallows the next one under `-Werror=comment`.
9. Repeat with the dashboard's fields filled in and a generated ack key — that is
   the file an operator actually flashes, and it exercises the browser-side
   substitution as well as this renderer.
10. With status-capable firmware: a sleeping device adds `wake`/`timer`, its
    motion steps and an `offline`/`sleep` (or `sleepNoMotion`) row to
    `device_events` per cycle and moves `devices.last_online_at` on every wake;
    pulling its power mid-session adds `offline`/`connectionLost` about 1.5× its
    keep-alive later (the Last Will); `GET /api/devices/GNSS01/events?minSeverity=alert`
    returns only the latter. Events from a drive out of WiFi range arrive in a burst
    on return, each row's `occurred_at` placed when it happened.

## Roadmap (later phases)

Done: the ingest pipeline, API-driven provisioning, the REST endpoints per the
contract in [`CLAUDE.md`](CLAUDE.md), cookie sessions, device sharing, versioned
remote device settings, and the container deployment in
[`../../Container/App/`](../../Container/App/).

Still to do:

1. **Position retention/pruning job** — *deliberately not built, not forgotten.*
   `positions` grows without bound because indefinite retention is the chosen
   policy, stated plainly in the policy served at `/privacy` rather
   than papered over: the point of the project is looking at history. What bounds
   a history instead is the user — `DELETE /api/devices/{id}/positions`, or
   erasing the account. If a timed job is ever wanted, it is one hosted service
   over the same `ExecuteDeleteAsync` that
   [`Services/Positions/PositionErasureService.cs`](Services/Positions/PositionErasureService.cs)
   already uses.
2. **Session revocation** — tokens carry a `jti` but there is no deny-list, so
   signing out on one device does not invalidate a session already issued to
   another. Changing `Jwt:SigningKey` is the only blunt instrument today.
