# Record of Processing Activities (GDPR Art. 30)

**carPosTracking** — a non-commercial personal test project. Version `2026-12-24`.

> Art. 30(5) exempts organisations under 250 people from keeping this record *unless* the
> processing is "not occasional" or involves data on a large scale. Continuous vehicle
> location tracking is not occasional, so the exemption is assumed **not** to apply and this
> record is kept anyway. It is deliberately short: the processing is small and simple.

---

## 1. Controller

| | |
|---|---|
| Controller | Jiří Majer, natural person, Czech Republic |
| Contact for data-protection matters | `SET-CONTROLLER-CONTACT-EMAIL` |
| Joint controllers | None |
| Representative (Art. 27) | Not applicable — the controller is established in the EU |
| Data Protection Officer | None appointed; not required at this scale |

---

## 2. Processing activities

### A. User accounts and authentication

| | |
|---|---|
| **Purpose** | Let a person create an account, sign in, and be identified to people they share a device with |
| **Data subjects** | Registered users |
| **Categories of data** | Email address, first and last name, salted password hash, account creation time, privacy-policy version and acceptance timestamp; if the user chose "Always load maps", the version of that prompt and when they agreed (the Art. 7(1) record of the map consent, cleared on withdrawal) |
| **Legal basis** | Art. 6(1)(b) contract; Art. 6(1)(f) legitimate interest for the security measures |
| **Recipients** | Other users the subject shares a device with (name and email only). Cloudflare as TLS terminator. |
| **Third-country transfers** | Cloudflare (USA) — EU–US Data Privacy Framework |
| **Retention** | Until the user deletes their account (`DELETE /api/me`), which erases the row |
| **Security measures** | PBKDF2-HMAC-SHA256 password hashing with per-password salt and rehash-on-login; `HttpOnly`/`Secure`/`SameSite=Strict` session cookie; CSRF double-submit token; sign-in rate limiting (20/min per IP); emails and names never written to logs |

### B. Vehicle position and telemetry

| | |
|---|---|
| **Purpose** | Record and display where a tracker-equipped vehicle has been, and how it was driven |
| **Data subjects** | Users who operate a tracker, and any other person driving or travelling in a tracked vehicle |
| **Controller split** | For the account holder’s own data the operator is controller. For **other drivers and passengers** the *account holder* is the controller and the operator is a **processor** acting on their instructions; the Art. 28 terms are the `yourDevices` section of the terms of use, accepted at registration and re-confirmed per device (`devices.tracking_declaration_accepted_at`). Drivers without an account are told in the privacy policy to write to the controller contact, and the request is passed to the responsible account holder. |
| **Categories of data** | Latitude, longitude, speed, three-axis acceleration, altitude, GNSS fix time, receive time, battery percentage, device identifier — **precise geolocation and behavioural data**. Also the tracker's **device history** (`device_events`, `devices.last_online_at`): when it went offline and why (sleep, sleep because parked, switched off, low battery, fault, connection lost), notable restarts, every wake and its cause (timer, accelerometer, power switch), every motion-wake step (checking, moving, parked, stopped), and when it last connected — no location, but a detailed record of when the vehicle was driven and parked. Kept, exported and erased exactly like the positions. |
| **Special categories (Art. 9)** | None intended. A location history can incidentally reveal e.g. visits to a place of worship or a clinic; the system does not seek or derive such inferences. |
| **Legal basis** | Art. 6(1)(b) contract — storing and displaying a location history is the service the account holder accepted the terms of use to obtain. **Not** consent: consent bundled into a policy acknowledgement is not freely given or specific (Recital 43), and a basis that collapses under scrutiny would make the whole processing unlawful. |
| **Recipients** | Users granted access to that device. Google LLC receives IP, browser data and — through the map viewport — the approximate area, **only after the viewer consents to loading the map.** With that consent a signed-in user's browser also sends Google the text typed into the place search and — with standing consent only — the exact last position of each device they can see, to show its address (shown, never stored). Cloudflare as TLS terminator. |
| **Third-country transfers** | Google LLC and Cloudflare, Inc. (USA) — EU–US Data Privacy Framework |
| **Retention** | **Indefinite.** No automatic deletion. Erased on user request: per device (`DELETE /api/devices/{id}/positions`, which takes the connection history over the same range with it) or by account deletion. Retention is bounded by purpose rather than by a timer: reviewing history is the purpose, so it is kept while the account holder wants it, and the erasure controls are immediate and unconditional. Stated in the policy at `/privacy`. |
| **Security measures** | End-to-end encryption device→backend (RSA-3072-OAEP-SHA256 + AES-256-GCM per message); device private keys encrypted at rest under a master key; coordinates never logged; per-request re-authorisation against the caller's access grant; invisible devices answer 404 not 403 |

### B1. Known Bluetooth devices

| | |
|---|---|
| **Purpose** | Tell whether somebody the account holder knows is in the vehicle when it moves, warn when nobody is, and show on each trip who was there |
| **Data subjects** | Owners of the devices added (often family members without an account); the users who add them; for the minutes of a pairing, owners of Bluetooth devices near the vehicle |
| **Controller split** | As activity B: for other people's devices the account holder is the controller and tells them |
| **Categories of data** | The device's name (free text), kind and protection level; who added, renamed or removed it and when; the time, trigger and result of every search, including which device was found — **presence of a person in the vehicle at a time**. Not held: the Bluetooth address and pairing keys, which stay in the tracker. |
| **Legal basis** | Art. 6(1)(b) contract — optional, and used only by a user who adds a device |
| **Recipients** | Users granted permanent access to that device. Never shown through temporary share links; a link's creator can only make its positions depend on a device being present (activity C2). |
| **Third-country transfers** | Cloudflare as TLS terminator (USA) — EU–US Data Privacy Framework |
| **Retention** | Searches as the device history of activity B: no automatic deletion, erased with the positions over the same range. A removed device's name stays so that past trips remain readable, until the tracker is deleted. On account deletion the "added by" reference is nulled. |
| **Security measures** | Pairing only from a session a user with the settings permission starts, confirmed by comparing a code where the device can show one; commands to the tracker are signed and cannot be replayed; the strangers' devices a pairing scan sees are kept in memory only, shown only to the person pairing, never stored or logged |

### B2. Trips and journeys

| | |
|---|---|
| **Purpose** | Show a vehicle's history as trips (from one stop to the next) with their distance, duration and speeds. Let users group trips into named journeys ("Croatia 2026"). A journey can collect trips on its own: every trip between two dates, or, through a place rule, every trip that starts or ends near a chosen point. |
| **Data subjects** | As activity B: the account holder and anyone driving or travelling in the vehicle; the users who name trips and journeys |
| **Categories of data** | **Derived:** the start and end time of each detected trip (`trips.start_time`, `trips.end_time`). A background job works them out from the positions, using per-device thresholds (`device_trip_settings`: minimum stop, stop radius, shortest trip). **Nothing else derived is stored**: a trip's route, distance, duration and speeds are recomputed from the positions on every read. **User-entered:** trip names; journeys (name, nesting, an optional date range); which trips a user placed in a journey by hand; place rules (`journey_location_rules`: a point the user chose, often home or work, a radius, a name, the target journey, and the period the rule applied). The place rules are the only coordinates this activity stores. |
| **Legal basis** | Art. 6(1)(b) contract — organising and summarising the location history the account holder keeps is part of the same service as activity B |
| **Recipients** | Users granted access to that device, who see its trips, journeys and place rules (organising them needs the settings permission). Not shown through temporary share links. |
| **Third-country transfers** | As activity B, for the route map and the place search in the place-rule map only (Google, after consent); Cloudflare as TLS terminator |
| **Retention** | Follows the positions it is derived from, with no automatic deletion. Erasing positions erases the trips that started in the erased range. Deleting the device with the account deletes its trips, journeys, place rules and thresholds. Journeys survive a position erase, empty, until a user deletes them. Place rules also survive a position erase. A user can end a rule but not delete it: an ended rule stays as history until the device or the account is deleted. |
| **Safeguards** | Data minimisation by design: only trip start and end times are kept, so erasing positions leaves no stored trace of the routes. The job and the API log counts and ids only, never coordinates. Trips, journeys and place rules are in the Art. 15/20 export. |

### C. Device sharing and access control

| | |
|---|---|
| **Purpose** | Let a device owner offer, change and revoke another account's access to a device. Access is offered by a single-use invitation link and exists only once the recipient accepts it — nobody is added to a device, or made visible to another account, without agreeing |
| **Data subjects** | Registered users |
| **Categories of data** | User↔device grant with four capability flags, who granted it, grant time, per-user device nickname; open invitations (device, inviting account, offered capabilities, creation and expiry time — the link secret only as a SHA-256 digest; no recipient is recorded) |
| **Legal basis** | Art. 6(1)(b) contract |
| **Recipients** | The two users involved |
| **Retention** | Until revoked or the account is deleted. On account deletion the grant rows are deleted and the "granted by" reference on any surviving grant is nulled, so the operational record survives without the personal link. An invitation is deleted when accepted, declined or withdrawn, expires after `Sharing:InvitationLifetimeDays` (7), and is deleted with its creator's account, its device, or the creator's sharing right. |

### C2. Temporary share links

| | |
|---|---|
| **Purpose** | Let a user show one tracker's position to somebody who has no account, for a window that user chooses, and withdraw it at any time |
| **Data subjects** | Registered users (the creator); the persons whose movements the vehicle records; **recipients are not data subjects of this activity — see below** |
| **Categories of data** | Device reference, a creator-chosen label, the validity window, what the link exposes (current position only, or the track; optionally speed and battery), optional conditions (which known Bluetooth devices, one of which must be in the vehicle, and the corners of an area the creator drew), revocation time, and three usage counters: times opened, last opened, consecutive wrong codes. The link secret and the access code are stored **only as SHA-256 digests**; they are shown once, at creation or reissue — see the safeguards row. |
| **Legal basis** | Art. 6(1)(b) contract — the user asked for the disclosure and controls its scope and duration |
| **Recipients** | Whoever the creating user chooses to send the link and its code to. **This system does not learn, and does not record, who that is** — no IP address, no user agent, no identifier of any kind is stored for a share visitor. The counters above are the entire record that a link was used. |
| **Retention** | The row survives revocation and expiry so that "this was shared, and withdrawn at this time" stays answerable. On account deletion the creator's links are **deleted outright** rather than anonymised: unlike a grant handed to another account, nobody would remain who could revoke one. |
| **Safeguards** | Two independent secrets sent by separate channels: a 256-bit link verifier and a generated code, both compared in constant time. **Only digests of both are stored** (since 2026-11; from 2026-09-12 they were readable), so a copy of the database or a backup does not contain working links; the plain values are shown to the creator once, at creation or reissue, and a lost link is reissued. The digests are excluded from the Art. 15 export. A growing cooldown after wrong codes, and an IP rate limit outside it. Every read re-checks the window and the revocation flag, so withdrawal takes effect immediately. A "current position only" share discloses no route at all, and the API refuses any time range for it so the track cannot be reconstructed a fix at a time. The recipient never learns the device's identifier, only the creator's label, and is never told that a link has conditions or what they are. On a "current position only" link the pin stays on the last position that met them, so its place can suggest where the vehicle left the area; the form says so. |

### D. Device configuration and tracking schedules

| | |
|---|---|
| **Purpose** | Let a user change how often a tracker samples, and on what weekly schedule; keep an auditable revision history |
| **Data subjects** | Registered users |
| **Categories of data** | Sampling intervals, schedule rules (which reveal *when* a vehicle is tracked closely), the authoring user id, timestamps |
| **Legal basis** | Art. 6(1)(b) contract; Art. 6(1)(f) legitimate interest in an auditable configuration history |
| **Retention** | Revision history indefinite; the authoring user reference is **nulled** when that account is deleted |

### E. Operational logs

| | |
|---|---|
| **Purpose** | Keep the deployment running and diagnosable; resist brute-force sign-in |
| **Data subjects** | Anyone connecting to the deployment |
| **Categories of data** | IP addresses (broker and reverse-proxy access logs), MQTT client identifiers, connection times, user ids and device ids in application logs, request method and path on failures |
| **Not logged** | Coordinates, email addresses, passwords, tokens, keys, request bodies. Share-link URLs are **redacted** in the frontend's access log, since the URL is itself a credential; the Cloudflare tunnel in front of it logs URIs outside this deployment's control, which is a known residual exposure. |
| **Legal basis** | Art. 6(1)(f) legitimate interests — security and availability |
| **Retention** | Bounded container logs: 10 MB per file, 3 files per service, oldest discarded |

---

## 3. Processors

| Processor | Role | Safeguard |
|---|---|---|
| Cloudflare, Inc. | Tunnel and TLS termination — sees all traffic in the clear | EU–US Data Privacy Framework; Cloudflare's standard DPA |
| Google LLC | Google Maps JavaScript API — maps, place search (Places API) and device address (Geocoding API) — loaded in the viewer's browser only after consent | EU–US Data Privacy Framework |

No other processors. The database, the API and the MQTT broker are self-hosted on hardware in
the controller's possession.

---

## 4. Data protection impact assessment (Art. 35)

Systematic monitoring of location is on the kind of list that normally triggers a DPIA. A full
DPIA has **not** been carried out because this is a personal test project with a handful of
accounts and no commercial purpose. The mitigations that a DPIA would ask for are nonetheless
in place: end-to-end encryption, no coordinate logging, consent before any third-party map
call, per-device access control, self-service export and erasure, and a plainly-stated
retention position. **If this were ever operated at scale or for anyone else's benefit, a DPIA
would have to be done first** — as would appointing a contact, a breach-notification procedure,
and a retention schedule.

---

## 5. Breach procedure (Art. 33/34)

One person maintains this. In the event of a personal-data breach: assess scope from the
container logs and database, notify the Czech DPA (ÚOOÚ) within 72 hours if the breach is
likely to result in a risk to data subjects, and notify affected users by email at the address
on their account if the risk is high. Given the scale, this is a manual procedure and is
recorded here rather than in a separate runbook.
