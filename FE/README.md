# Frontend — React SPA

> ### ⚠️ Non-commercial test project
>
> Part of **[carPosTracking](../README.md)** — a personal project built for learning and
> experimentation. **Not a product, not a service**: no warranty, no support, no uptime
> expectation. Licensed under the [PolyForm Noncommercial License 1.0.0](../LICENSE) —
> **commercial use is not permitted**.
>
> The system handles precise vehicle location data, which is personal data under the GDPR.
> See the [privacy policy](../docs/PRIVACY.md).

Single-page application built with **React 19**, **TypeScript**, and **Vite**, charting with **Recharts**. Displays GNSS positions on an interactive Google Maps view, plots telemetry over time, registers tracker devices, handles user authentication, and manages device sharing.

Served in production by **nginx**, which also proxies `/api` to the backend container — see [Deployment](#deployment).

---

## Prerequisites

- Node.js 22 LTS or newer
- A Google Maps JavaScript API key (with the **Maps JavaScript API** enabled in Google Cloud Console)
- The backend API running (locally or deployed)

---

## How it talks to the API

Two decisions shape almost everything in `src/services/` and `src/auth/`:

**1. Same origin.** The API is always at the relative path `/api` — never an absolute URL, and there is no variable to point it somewhere else. In production nginx serves this app and proxies `/api` to the API container; in development the Vite dev server proxies the same path (see [`vite.config.ts`](vite.config.ts)). One origin means no CORS at all, and it is what makes the next point possible. When the app is served under a path prefix the API moves with it — `/carPosFE/api` — which is [its own section](#served-under-a-path-prefix) below; it is still the same origin and still the same nginx.

**2. The session is an `HttpOnly` cookie**, not a token in `localStorage`. No script can read it, so an XSS bug cannot walk off with a valid session. Three consequences worth knowing:

- **The app cannot tell whether it is signed in** without asking. `AuthProvider` issues one `GET /api/me` on mount, and `status` stays `'loading'` until it answers. Route guards wait rather than redirect — treating "unknown" as "signed out" would flash the login page on every reload and discard the deep link.
- **Every mutation carries a CSRF token.** The API sets a readable `carpos_csrf` cookie beside the session; `apiClient.ts` echoes it in the `X-CSRF-Token` header on every non-GET request. A cross-site attacker can make the browser send cookies but cannot read them, so it cannot produce that header.
- **Logging out is a round-trip.** `POST /api/auth/logout` is what expires the cookies; there is nothing local to clear.

Devices are addressed by their **MQTT device id** (e.g. `GNSS01`) everywhere — in URLs, in API calls, and in the broker topic the firmware publishes to. There is no separate numeric id.

---

## Served under a path prefix

The Cloudflare tunnel publishes the dashboard at `https://jimajer.cz/carPosFE` and forwards that prefix **as part of the path** — a tunnel cannot strip it. So the same build has to work at `/login` and at `/carPosFE/login`, and it does: **both are live at once**, and nothing in the app's own code knows which one it is being reached through.

The chain is three links, each of which just passes the answer along:

1. **nginx decides.** A request that carries the prefix has it stripped (`rewrite … last` in [`nginx.conf`](nginx.conf)), so `/api/`, `/assets/`, `/config.js` and the SPA fallback are each reached by exactly one code path either way. The prefix is remembered from `$request_uri` and, when `index.html` goes out, `sub_filter` rewrites its `<base href="/" />` to `<base href="/carPosFE/" />`.
2. **The browser follows the base.** Every URL in the document is relative (`base: './'` in [`vite.config.ts`](vite.config.ts)), so `./assets/*`, `./config.js` and `./favicon.svg` resolve under the prefix without anything being rewritten in the bundle. Because a `<base>` overrides the *document* URL, this holds on a deep link too: `/carPosFE/device/GNSS01/map` still asks for `/carPosFE/assets/…`, not `/carPosFE/device/GNSS01/assets/…`.
3. **The app reads it back.** [`runtimeConfig.ts`](src/services/runtimeConfig.ts) derives `BASE_PATH` from `document.baseURI`; `main.tsx` hands it to `<BrowserRouter basename>`, `apiClient.ts` prefixes `/api` with it, and `assetUrl()` prefixes files served from `public/`. Routes in [`App.tsx`](src/App.tsx) stay written as plain `/login` and `/device/:deviceId` — the router adds and strips the prefix.

### Referring to an asset

The one rule: **never write a root-absolute path like `/favicon.svg` in a component or a stylesheet.** A leading slash ignores the `<base href>` and resolves against the origin, so it 404s behind the tunnel while working perfectly at the root — which is exactly the kind of bug that only shows up in production.

| Asset | How to refer to it | Why |
|---|---|---|
| Bundled — anything under `src/assets/` | `import hero from '../assets/hero.png'` | Vite fingerprints it and emits a relative URL; nothing else to do. |
| Static — anything in `public/` (`favicon.svg`, `icons.svg`) | `assetUrl('favicon.svg')` from [`runtimeConfig.ts`](src/services/runtimeConfig.ts) | These are copied through untouched, so the prefix has to be added at runtime. |
| In `index.html` | a relative URL (`./config.js`) | Resolved against the `<base href>` that nginx stamps in. |
| External (Google Maps) | the absolute `https://…` URL | Unaffected by the prefix; must be allowed by the CSP. |

`assetUrl()` returns a root-relative path *with* the prefix (`/carPosFE/favicon.svg`) rather than a bare relative one, so it is correct regardless of the current route and does not quietly depend on the `<base>` tag still being there.

The prefix is **not baked into the build**. It comes from `CARPOS_BASE_PATH` on the container (default `/carPosFE`, empty turns the handling off) and is substituted into the nginx config at start-up by [`docker-entrypoint.sh`](docker-entrypoint.sh), so renaming the tunnel route is a restart, not a rebuild.

The API's own tunnel route (`/carPosAPI`, handled by `Hosting:PathBase` on the backend) is **independent of this** — the dashboard reaches the API through its own nginx, so it works whether or not that route exists.

In local development none of this is engaged: Vite serves at the root, `BASE_PATH` is `''`, and the app behaves exactly as it did before.

---

## Environment Variables

The Maps key is **runtime** configuration, not build-time: `index.html` loads `/config.js` before the bundle and [`src/services/runtimeConfig.ts`](src/services/runtimeConfig.ts) reads it from `window`. The same image therefore runs in every environment.

**In the container, `/config.js` is generated by nginx**, not written to disk — the entrypoint substitutes the key into a `location = /config.js` block that returns it directly. It used to be a file, which meant the app's configuration depended on a step that could fail *after* the site config had been rendered; because the stock nginx image starts the server even when a `/docker-entrypoint.d/` script exits non-zero, the result was a container serving the entire app with `/config.js` 404ing and the map silently dead. Generating it removes that state: either the key is substituted or nginx has no config and does not start.

| Variable | Where it is set | Description |
|----------|-----------------|-------------|
| `CARPOS_GOOGLE_MAPS_API_KEY` | the **container's** environment | Google Maps JavaScript API key. Restrict it by HTTP referrer in the Google Cloud console — it is served to the browser and cannot be kept secret. |
| `CARPOS_BE_URL` | the **container's** environment | Where nginx proxies `/api/`. Defaults to `http://api:8080`; no trailing slash and no path (see the comment in [`nginx.conf`](nginx.conf)). |
| `CARPOS_BASE_PATH` | the **container's** environment | Path prefix the app is also served under, on top of the root. Defaults to `/carPosFE` — the tunnel's route. Empty serves at the root only. See [Served under a path prefix](#served-under-a-path-prefix). |

There is no `VITE_BACKEND_API_URL` any more (the API is at `/api` by construction) and no build-time `VITE_GOOGLE_MAPS_API_KEY`.

**In local development** `/config.js` does not exist; the 404 is harmless and the app simply reports that the map is not configured. To work on the map locally, create `public/config.js`:

```js
window.__CARPOS_CONFIG__ = { googleMapsApiKey: "your-key-here" }
```

`public/config.js` is git-ignored, so a real key cannot be committed by accident.

---

## Local Development

```bash
npm install        # install dependencies
npm run dev        # start Vite dev server on http://localhost:61074
```

Start the API first (`dotnet run` in [`../API/CarPosAPI`](../API/CarPosAPI)) — the dev server proxies `/api` to `http://localhost:5135`, matching the `http` launch profile. Development also sets `AuthCookie:SecureCookies=false` on the API, because a `Secure` cookie would never come back over plain HTTP and every request after sign-in would 401.

The dev server uses a fixed port (`61074`). If that port is in use it exits immediately (`strictPort: true`) rather than silently moving elsewhere.

---

## Languages

The dashboard ships in **English and Czech**, chosen from the 🌐 picker in the header — and, because the sign-in and registration pages render their own shell rather than `AppLayout`'s, from the top-right corner of those two as well. Somebody who cannot read English has to be able to switch *before* they can sign in.

The choice is remembered in `localStorage` under `carpos.language`, the same `carpos.` namespace the CSV separator preference uses. A first-time visitor gets their browser's language (`cs-CZ` resolves to `cs`; anything unsupported falls back to English). It is a **per-browser** preference, not a per-account one — `UserProfileDto` carries no locale and the API is not involved.

### How it is put together

| | |
|---|---|
| [`src/i18n/index.ts`](src/i18n/index.ts) | i18next set-up, `SUPPORTED_LANGUAGES`, locale discovery |
| [`src/i18n/resources.ts`](src/i18n/resources.ts) | the English catalogue, imported statically — it is also the key TYPE |
| [`src/i18n/i18next.d.ts`](src/i18n/i18next.d.ts) | feeds that type to i18next, so `t()` is checked by `tsc` |
| [`src/i18n/format.ts`](src/i18n/format.ts) | the one place `Intl` is configured — dates and numbers |
| `src/i18n/locales/<lang>/*.json` | the catalogues, one file per namespace |

Twelve namespaces, following the route areas so a screen's strings sit together: `common` (buttons, units, weekdays, relative times, permissions), `auth`, `home`, `device` (the shell and the map / positions / charts tabs), `trips` (the Trips tab and its journeys), `settings` (device settings, config panels, firmware table), `bluetooth` (known Bluetooth devices, pairing, who was in the car), `schedule`, `profile`, `share` (temporary share links), `errors`, and `legal` (the privacy policy and the legal notice).

**Catalogues are bundled, not fetched.** There is no `i18next-http-backend` on purpose: anything fetched at runtime would have to have `BASE_PATH` prepended or it 404s behind the `/carPosFE` prefix while working perfectly at the root — see [Referring to an asset](#referring-to-an-asset), which is the same trap. Two small languages cost a few kB gzipped, and i18next is ready synchronously, so there is no loading gate and no flash of untranslated text.

### Adding a string

```tsx
const { t } = useTranslation(['device', 'common'])
…
<h2>{t('device:positions.title')}</h2>
<button>{t('common:actions.saveChanges')}</button>
```

Then `npm run i18n:extract`, and fill in the Czech value. **Forgetting either step fails a build**, from opposite directions: a key that is not in the English JSON is a `tsc -b` error (the types come from that file), and a key the code uses that the catalogues lack fails `npm run i18n:check`.

Counts take `count`, never a hand-written plural — `t('device:positions.loaded', { count: total })`. English has two forms, Czech has four, and `_one`/`_other` is not a shape the others can be squeezed into.

A sentence with markup inside it uses `<Trans>` rather than three separate keys, so the translator gets a whole sentence and can reorder it:

```tsx
<Trans i18nKey="config.updatesHint" ns="settings" components={{ strong: <strong /> }} />
```

### Adding a language

1. Copy `src/i18n/locales/en/` to `src/i18n/locales/<code>/` and translate it.
2. Add `{ code: '<code>', nativeName: '…' }` to `SUPPORTED_LANGUAGES` in [`src/i18n/index.ts`](src/i18n/index.ts).

That is all. Every language except English is discovered from disk by an `import.meta.glob`, so nothing else in the app changes. `nativeName` is deliberately not translated — a language is always listed in its own language, so somebody stranded in one they cannot read can still find the way out.

### Dates, numbers and what stays untranslated

Everything user-visible goes through [`src/i18n/format.ts`](src/i18n/format.ts). This is not cosmetic: `toFixed()` always writes a `.`, while `toLocaleString()` groups thousands the reader's way, so the two used side by side showed a Czech reader `1 234` and `12.3` in the same table row.

Three things deliberately bypass it:

- **`<input type="datetime-local">` values** — the format is fixed by the HTML spec (`formatDateTimeLocal` in [`utils/dates.ts`](src/utils/dates.ts)).
- **The CSV export** — ISO-8601 UTC timestamps, `.` decimals, and the API's own field names as headers, because the file is read back by a machine. The *separator* is the reader's choice and handles the Czech-Excel case on its own.
- **Config.h, MQTT topics and firmware constant names** — they must match what the firmware spells.

### Known gap: API error messages

The .NET API returns its ProblemDetails `detail` text in English, and `describeError()` displays it verbatim. So a few server-side errors — a wrong current password, a duplicate device id — still read English in a Czech UI. Fixing that means `Accept-Language` and resources on the backend; it is out of scope for the frontend and is the one place the translation is knowingly incomplete. Every message the *frontend* generates, including the fallback used when the server sends nothing usable, is translated.

### Label tables and dynamic keys

A number of tables map an enum to a label — `CONFIG_FIELD_LABEL_KEYS`, `SERIES[].labelKey`, `CSV_DELIMITERS`, the weekday names, the share-link statuses. They hold **translation keys, not text**, and the component resolves them, which is what keeps `utils/` free of any particular language.

Because those call sites read `t(SOME_TABLE[key])`, a source scan cannot see them — and `removeUnusedKeys` defaults to true. Every such family is listed under `preservePatterns` in [`i18next.config.ts`](i18next.config.ts). **If you add another table like this, add its prefix there in the same commit**; `tsc` will not catch the loss, because deleting the English key deletes the type along with it.

The extractor resolves rather more than that suggests — it follows a `.map()` over an `as const` array declared in the same file — but not a table reaching a component through a **prop**. The privacy policy was written that way first, and the result was not a silent deletion but a junk `…` key appearing in `legal.json` on every run. Hence [`PrivacyPage`](src/pages/PrivacyPage.tsx) and [`TermsPage`](src/pages/TermsPage.tsx) spell every `t('…')` key out as a literal. It is repetitive, and for two documents that are read as legal statements it is the right trade: both the extractor and `tsc -b` check every key, and neither page needs a `preservePatterns` entry.

### Browser page translation

Readers are free to run the browser's own translator (Edge, Chrome) over the dashboard, and that used to blank it: the device page rendered, then went white a second later with `NotFoundError: Failed to execute 'removeChild' on 'Node'` in the console. The translator replaces the page's text nodes with `<font>` elements of its own. React still holds the originals, and the moment it tries to **remove** one, or **insert** something before one, the node is no longer where React left it and the browser throws.

So the rule is: **text that appears, disappears or swaps with an element goes in its own element** — usually a plain `<span>`.

```tsx
// Breaks under translation — the ' …' text node is created and removed
{totals}{day.hasPending ? ' …' : ''}

// Safe — React adds and removes a <span>, which the translator leaves alone
{totals}{day.hasPending ? <span> …</span> : null}
```

What is already safe and needs no wrapper: a string (or a string ternary) that is the *only* child of its element, because React sets `textContent`; text whose value changes but which never comes or goes; and an element added *after* the last piece of text. Text that merely changes value in place cannot crash, though the translator will keep showing the old translation until it is switched off and on.

A spot that slips through no longer blanks the app. [`AppErrorBoundary`](src/components/AppErrorBoundary.tsx), around everything in [`App.tsx`](src/App.tsx), catches any render error and shows [`AppErrorFallback`](src/components/AppErrorFallback.tsx) — a translated "this page could not be shown" with **Reload page** and **Back to devices**, and a hint that page translation can cause it. Navigating to another path clears it. The error itself goes to the browser console only; nothing is sent anywhere. When you see that message, look in the console for the `NotFoundError` and wrap the text it points at.

---

## Available Scripts

| Script | Description |
|--------|-------------|
| `npm run dev` | Start Vite dev server with hot-module reload |
| `npm run build` | Type-check and produce a production build in `dist/` |
| `npm run preview` | Serve the `dist/` build locally for final checks |
| `npm run lint` | Run ESLint across all source files |
| `npm run i18n:extract` | Add keys the code uses to every catalogue; prune dead ones. Run after adding strings |
| `npm run i18n:check` | Read-only version of the above — **fails when the catalogues are stale**. For CI |
| `npm run i18n:missing` | List keys English has that another language does not, and ones still holding the English text |
| `npm run i18n:lint` | Advisory scan for hardcoded strings. Not part of `npm run lint` — it also reports the decorative `aria-hidden` emoji used as section icons, and there is no way to exclude those without also excluding the `<span>`s carrying real text |

---

## Project Structure

```
FE/
├── public/                        Copied through verbatim — refer to these with assetUrl()
│   ├── favicon.svg                Browser tab icon, also the in-page logo mark
│   ├── icons.svg                  SVG sprite
│   └── staticwebapp.config.json   Legacy SPA routing fallback (nginx handles this now)
├── src/
│   ├── App.tsx                    Router — public and protected route definitions
│   ├── main.tsx                   Entry point — sets <BrowserRouter basename> from BASE_PATH
│   ├── auth/
│   │   ├── AuthContext.tsx        Session probe, current user, login/logout helpers
│   │   └── RequireAuth.tsx        Route guard — waits for the probe, then redirects
│   ├── uiMode/                    Normal / Expert switch — see "Normal and Expert mode" below
│   │   ├── UiModeProvider.tsx     Holds the mode, remembers it in localStorage (carpos.uiMode)
│   │   └── useUiMode.ts           { mode, isExpert, setMode }
│   ├── i18n/                      See "Languages" above
│   │   ├── index.ts               i18next set-up, SUPPORTED_LANGUAGES, locale discovery
│   │   ├── resources.ts           The English catalogue — also the type every t() key is checked against
│   │   ├── i18next.d.ts           Module augmentation that feeds that type to i18next
│   │   ├── format.ts              The only place Intl is configured — dates and numbers
│   │   └── locales/<lang>/*.json  One file per namespace; adding a language is adding a folder
│   ├── components/                Reusable UI components (one file per component)
│   │   ├── AppLayout.tsx          Sticky navigation bar shell
│   │   ├── AppErrorBoundary.tsx   Catches render errors so the app never goes blank — see "Browser page translation"
│   │   ├── AppErrorFallback.tsx   Its translated "reload / back to devices" message
│   │   ├── LanguageMenu.tsx       The 🌐 language picker — header, plus the login and register pages
│   │   ├── SessionLoading.tsx     Spinner shown while the session probe runs
│   │   ├── DeviceMap.tsx          Google Maps component: the track as a line, one pin on the latest position
│   │   ├── MapsConsentPrompt.tsx  "Load the map once / always" — the consent gate DeviceMap and the picker share
│   │   ├── LocationPickerMap.tsx  Click a point, drag/resize a circle; draws the trip starts and ends a rule would catch
│   │   ├── ShareConditionsFields.tsx  Share link form: only with a Bluetooth device, only inside an area
│   │   ├── ShareZoneField.tsx     The area's half: map consent, where to open the map, undo / clear
│   │   ├── ShareZonePickerMap.tsx  Click to add a corner, drag to move it — one polygon
│   │   ├── PlaceSearchBox.tsx     "Find a place" above those maps — Google Places Autocomplete, 1.2 s after typing or on Enter
│   │   ├── TelemetryChart.tsx     Recharts line chart — one Y axis per unit; optional dashed marker lines
│   │   ├── SeriesPicker.tsx       The chart's series checkboxes, which double as its legend (Charts tab, trip page)
│   │   ├── ProvisioningPanel.tsx  Complete Config.h for a device: secrets typed in here, ack key generated here
│   │   ├── FirmwareParameterTable.tsx  Read-only reference of every firmware parameter
│   │   ├── PermissionBadges.tsx   Badge row showing canRead/canDelete/canShare/canModifySettings
│   │   ├── BatteryBadge.tsx       Battery level pill (⚡ when charging; 0 = charging sentinel)
│   │   ├── DeviceLinkBadge.tsx    Connection pill: Online, or offline and why (Sleeping, Battery low, Connection lost…)
│   │   ├── DurationField.tsx      Number input plus a seconds/minutes/hours combobox — stores canonical units
│   │   ├── BasicConfigFields.tsx  Normal-mode settings form: motion switch, report interval(s), wake wait
│   │   ├── ExpertOnly.tsx         Route guard — Expert mode renders the tab, Normal redirects to ../map
│   │   ├── BluetoothSection.tsx   Settings › Known Bluetooth devices — see "Known Bluetooth devices" below
│   │   ├── BluetoothDeviceRow.tsx One known device: name, protection, who added it, rename / remove
│   │   ├── BluetoothPairingDialog.tsx  Pairing step by step: search, pick, compare the code, name it
│   │   ├── BluetoothCandidateList.tsx  What the tracker sees around it while pairing
│   │   ├── BluetoothNameFields.tsx  Name + kind, shared by the pairing dialog and the rename form
│   │   ├── BluetoothProtectionPill.tsx  Secure / weaker / can be copied — how hard the device is to forge
│   │   ├── BluetoothSearchFields.tsx  Settings form: search on movement, interval, search duration
│   │   ├── BluetoothAlertNotice.tsx  The red "no known device in the car" alert (device page and card)
│   │   ├── AccessRemoveDialog.tsx Removing someone's access: keep or remove the Bluetooth devices they added
│   │   ├── TripPresence.tsx       A trip's known devices as bars: who was there, from when to when
│   │   ├── ScheduleModeSwitch.tsx One set of settings, or a schedule — radio cards, saved by the panel
│   │   ├── RefreshToolbar.tsx     Auto-refresh toggle, countdown pill and the manual Refresh button
│   │   ├── DeviceCard.tsx         One card in the device grid on the Home page
│   │   ├── DeviceAddress.tsx      "📍 D1 · Průhonice" under a device — its last fix in words (hooks/useDeviceAddress.ts)
│   │   ├── SharedUserCard.tsx     One row in the "People with access" list
│   │   ├── CapabilityCheckboxes.tsx  Permission flag checkboxes (Delete / Share / Settings)
│   │   ├── JourneySidebar.tsx     Trips tab's left column: All / Not in a journey / the journey tree + search
│   │   ├── JourneyTreeItem.tsx    One journey in that tree; children drawn only while it is open
│   │   ├── JourneyOverview.tsx    An open journey's header: path, date rule, place rules, totals, sub-journeys
│   │   ├── LocationRuleDialog.tsx Create / edit a place rule: LocationPlaceFields plus the journey picker
│   │   ├── LocationPlaceFields.tsx  A rule's place: name, map, radius, starts/ends, valid from, live preview (state in hooks/usePlaceDraft.ts)
│   │   ├── LocationRuleEndDialog.tsx  Confirms ending a rule — its trips stay, the rule stays as history
│   │   ├── LocationRuleList.tsx   Place rules as rows: radius, which ends, period, status, trip count
│   │   ├── LocationRulesView.tsx  The ?view=rules pane: every rule of the car, active first, then the history
│   │   ├── JourneyDialog.tsx      Create / edit a journey: live date-range preview, and one place saved with the journey
│   │   ├── JourneyDeleteDialog.tsx  Confirms a delete and says where the contents go
│   │   ├── JourneyMoveDialog.tsx  "Move N trips to…" around a JourneyPicker
│   │   ├── JourneyPicker.tsx      Search box over the journey list — for thousands of journeys
│   │   ├── TripDayGroup.tsx       One day of the trip list with its totals
│   │   ├── TripRow.tsx            One trip: times, distance, duration, average speed; 📌 placed by hand, 📍 by a place rule
│   │   ├── TripFigure.tsx         A computed figure: the value, "…" while pending, or —
│   │   ├── TripListEmpty.tsx      What an empty trip list says, per view
│   │   ├── TripSelectionBar.tsx   Sticky bar for selected trips: move, remove, back to automatic
│   │   ├── TripStatTiles.tsx      A trip's figures: the server's distance/time/speeds + climb, altitude, battery
│   │   ├── TripNameEditor.tsx     A trip's optional name, edited in place
│   │   ├── TripRouteMap.tsx       The trip's route — DeviceMap behind the maps consent gate
│   │   ├── TripCharts.tsx         The Charts tab's chart and series picker for one trip, plus its average speed
│   │   ├── TripDetectionSection.tsx  Settings › Trip detection (Expert): the server's trip thresholds
│   │   ├── PersonalInfoSection.tsx   Edit first/last name form (used on Profile page)
│   │   └── ChangePasswordSection.tsx Change password form (used on Profile page)
│   ├── pages/                     Full-page route components
│   │   ├── LoginPage.tsx          Sign-in form
│   │   ├── RegisterPage.tsx       Account creation form
│   │   ├── HomePage.tsx           Device list + register-device panel
│   │   ├── ProfilePage.tsx        Edit name and change password
│   │   ├── DevicePage.tsx         Device shell — loads device data, owns the page's refresh timer, renders the tab bar
│   │   ├── DeviceMapTab.tsx       Map tab — live Google Maps view with auto-refresh
│   │   ├── PositionListTab.tsx    Positions tab — paginated GPS position table
│   │   ├── DeviceTripsTab.tsx     Trips tab — detected trips by day, organised into nested journeys
│   │   ├── DeviceTripDetailTab.tsx  One trip — figures, route map and charts
│   │   ├── DeviceChartsTab.tsx    Charts tab — plot selected telemetry series over time
│   │   ├── DeviceEventsTab.tsx    Events tab — device history: offline and why, restarts, wakes, motion steps
│   │   └── DeviceSettingsTab.tsx  Settings tab — info, alias, firmware config (Expert mode), sharing, delete
│   ├── services/
│   │   ├── apiClient.ts           All fetch calls; cookies + CSRF header
│   │   ├── apiTypes.ts            TypeScript DTOs matching the backend contracts
│   │   └── runtimeConfig.ts       Reads window.__CARPOS_CONFIG__; derives BASE_PATH, API_BASE_PATH, assetUrl()
│   └── utils/
│       ├── dates.ts               Date/time formatting helpers
│       ├── devices.ts             Device label fallback (customName → displayName → deviceId)
│       ├── deviceEvents.ts        Online / offline / overdue resolution + the event label tables
│       ├── bluetooth.ts           Bluetooth label tables, signal strength, presence bar geometry
│       ├── overdue.ts             When the map's latest-position pin turns red
│       ├── telemetry.ts           Plottable series table + PositionDto → chart rows
│       ├── googleMapsLoader.ts    Loads the Maps JS API once, for every map on the page; Places / Geocoding libraries on first use
│       ├── addressLabel.ts        Reverse-geocoding answer → "Chlumecká 765/6, Praha 9" or "D1 · Průhonice"
│       ├── trips.ts               Trip list by day, refresh merging, whole-day journey ranges, place-rule limits
│       ├── journeyTree.ts         Flat journey list → tree; paths, search, the 5-level placement rule
│       ├── tripTelemetry.ts       A trip's fixes → altitude range, climb, battery at both ends, gaps
│       ├── configSecrets.ts       Splices your secrets into the rendered Config.h — in the browser
│       ├── ackKeyPair.ts          WebCrypto RSA-3072 ack key generation (private half never uploaded)
│       ├── firmwareParameters.ts  Static table of every Config.h constant, for the reference panel
│       ├── timeUnits.ts           Seconds ⇄ minutes/hours/days for DurationField; picks the best unit for a value
│       ├── downloadTextFile.ts    Blob download helper (used for Config.h)
│       └── errors.ts              describeError() helper over ApiError
├── Dockerfile                     Multi-stage build → nginx
├── nginx.conf                     SPA serving + /api proxy + caching
├── nginx-security-headers.conf    CSP and friends, included by every location
├── docker-entrypoint.sh           Substitutes BE URL, base path and Maps key into the nginx config
├── scripts/
│   └── i18n-missing.mjs           Reports untranslated keys — see npm run i18n:missing
├── i18next.config.ts              Key extraction; preservePatterns for keys reached through a table
├── vite.config.ts
├── tsconfig.json
└── eslint.config.js
```

---

## Routing

| Path | Access | Description |
|------|--------|-------------|
| `/` | any | Redirects to `/home` (authenticated) or `/login` (guest) |
| `/login` | public | Sign in |
| `/register` | public | Create account — requires acknowledging the privacy policy and, while sign-up is invite-only, an invite code (`?invite=CODE` prefills it) |
| `/privacy` | public | Privacy policy. Reachable **signed in as well as out** — unlike `/login`, it does not bounce an authenticated user to `/home`, or the footer link would be dead for exactly the people whose data it is |
| `/legal` | public | Legal notice: non-commercial test project, licence, no warranty |
| `/share/:token` | public | A temporary share link. `:token` is the link secret; the page reads it once and then rewrites the address to `/share` |
| `/share` | public | The same page after the token has left the address bar, and where a reload lands |
| `/home` | protected | List of accessible devices + register a new one |
| `/profile` | protected | Edit first/last name, change password, and the privacy controls: export your data, revoke map consent, delete your account |
| `/invite/:token` | protected | An invitation to share someone's device: shows the offer and lets the signed-in visitor accept or decline. Signing in first brings them back here. nginx redacts `/invite/` paths in its access log |
| `/device/:deviceId/map` | protected | Live map for a device |
| `/device/:deviceId/positions` | protected | Position history table |
| `/device/:deviceId/trips` | protected | Trips the server detected, newest first and grouped by day, and the journeys they are organised into. `?journey=all` (default), `none` (in no journey) or a journey id picks the view, so it survives a reload and Back. `?view=rules` shows the car's place rules (active, then the history). `?newRuleAt=<lat>,<lon>` (optionally with `&newRuleJourney=<id>`) opens the place-rule dialog on that spot for a reader with `canModifySettings`. For anyone, it is then replaced by `?view=rules`. Organising needs `canModifySettings`; reading needs any grant. Ignores the shared date range — older trips are paged in |
| `/device/:deviceId/trips/:tripId` | protected | One trip: its figures, its route on the map (behind the usual maps consent) and its readings in the same chart as the Charts tab (same series picker, same ticked series), with the average speed as a dashed line. Keeps the list's `?journey=` for "← Trips"; "Show on the Map tab" sets the shared date range to the trip. "📍 Place rule from where it started / ended" opens the list's place-rule dialog on that fix (`?newRuleAt=`) |
| `/device/:deviceId/charts` | protected | Telemetry charts — speed, altitude, battery, acceleration over time |
| `/device/:deviceId/events` | protected | Device history — every time the tracker went offline and why, notable restarts, every wake and motion step; filter to alerts and errors. Expert mode only: in Normal mode the tab is hidden and the route redirects to `map` |
| `/device/:deviceId/settings` | protected | Device settings (info, alias, firmware config and trip detection in Expert mode, sharing, erase position history, delete) |

`:deviceId` is the tracker's MQTT identity, e.g. `/device/GNSS01/map`.

`/privacy` and `/legal` render their own shell
([`components/LegalPageShell.tsx`](src/components/LegalPageShell.tsx)) rather than
`AppLayout`, for the same reason the auth pages do: `AppLayout` lives behind
`<RequireAuth>`, and somebody deciding whether to register has to be able to read
what happens to their data first.

### Normal and Expert mode

The dashboard has two levels of detail, switched by **Expert mode** in the account
menu (the person icon in the header) and remembered per browser in `localStorage`
(`carpos.uiMode`, [`uiMode/`](src/uiMode/)). It is a display preference, not an
account setting, and it only **hides** controls — the API and the permission flags
are unchanged.

| | Normal (default) | Expert |
|---|---|---|
| Device tabs | Map, Positions, Trips, Charts, Settings | + Events |
| Reporting & Power | Wake-on-motion switch, report interval (parked + moving when motion wake is on), wait for movement after a wake ([`BasicConfigFields`](src/components/BasicConfigFields.tsx)) | Every setting ([`ConfigValuesFields`](src/components/ConfigValuesFields.tsx)) |
| Reporting & Power while a schedule is on | Hidden — settings come from the profiles | Shown, as a temporary override |
| Firmware configuration | Hidden | Shown |
| Trip detection (minimum stop, stop radius, shortest trip) | Hidden | Shown — read-only without `canModifySettings` |
| Schedule rule priority | Hidden (existing value kept, new rules get 100) | Shown |

A value hidden in Normal mode is never reset: the form still carries every value and
saves them as they are. Device information, access management, temporary share links
and the danger zone look the same in both modes.

The **schedule** sits behind its own question in both modes: *One set of settings* or
*Different settings on a schedule*, two radio cards like the motion-wake choice
([`ScheduleModeSwitch`](src/components/ScheduleModeSwitch.tsx)), applied with their own
**Save** button. It is off by default. Off, the section is that question; profiles and
rules are kept on the server and come back with it. The first switch-on saves the
device's current settings as a profile called *Default* and makes it the fallback, so
nothing changes on the tracker until a rule is added
([`ScheduleSection`](src/components/ScheduleSection.tsx)).

### Temporary share links

A device's settings tab can mint a link that shows that tracker to somebody with
no account, for a window its creator picks
([`components/ShareLinkManager.tsx`](src/components/ShareLinkManager.tsx)). The
visitor's page is [`pages/SharePage.tsx`](src/pages/SharePage.tsx). Three things
about it are load-bearing rather than stylistic:

- **The code screen reveals nothing.** No tracker name, no owner, not even
  confirmation that the link resolves to anything. A leaked URL on its own must
  not establish that somebody has a tracker, so everything the share knows about
  itself arrives only after the code is accepted.
- **A refresh reopens the same share.** Two things make that work together: the
  token stays in the address bar, and the first thing the page does on *any* mount
  is ask whether the HttpOnly share cookie already opens a share. So F5 normally
  reopens silently, and when the cookie has lapsed the token is still there to
  enter the code against.

  An earlier version swapped the token out with `history.replaceState` for
  screenshot hygiene, and started the load only after a code was entered. Together
  those made a refresh strictly worse: the URL became a bare `/share` with nothing
  to fall back on, and even a valid cookie re-prompted for the code. Both are gone.
  Nothing is stored client-side in the token's place — `sessionStorage` would park
  a live credential where an XSS on this page could read it, and the URL already
  holds it.
- **The bounds are the server's.** The range shown comes from the share's own
  window, and the API clamps to it again whatever is asked for. For a
  "current position only" share the API ignores the range entirely — honouring an
  upper bound while returning one row would let a visitor walk the window
  backwards a fix at a time and rebuild the whole track.

Besides the period, the form offers two optional conditions
([`components/ShareConditionsFields.tsx`](src/components/ShareConditionsFields.tsx)):
only with one of the chosen Bluetooth devices in the car, and only inside an area drawn
on the map ([`components/ShareZonePickerMap.tsx`](src/components/ShareZonePickerMap.tsx)).
The creator sees them in the list of links; the visitor's page never mentions them. That is
why its empty state and its red pin use neutral wording: "nothing recorded" or "the tracker
has not reported" would be untrue whenever a condition is what hides the position.

A link's settings can be changed after it is sent — the same form serves create
and edit, so a disclosure control cannot drift between two copies of it. Editing
**keeps the link and code**, which is why the edit form leads with a warning
rather than trailing one: the recipient keeps working access, and moving the start
of the window earlier hands them history they could not see a moment ago. Expired
links stay editable so a window can be extended; **revoked links do not**, and the
API refuses them too.

**The link and code can be shown again** — each row has a "Show link and code"
toggle, collapsed by default because these are live credentials and a list showing
several at once is one nobody can screen-share. "New link and code" is the
separate action for replacing a link rather than re-reading it; its confirmation
says plainly that the previous pair stops working, because that breaks whoever is
using the share right now. The reveal panel carries different wording for a reissue than for a fresh
link, and the two travel as one piece of state so they cannot drift apart.

Row buttons reuse the schedule cards' `.schedule-card-actions` /
`.schedule-card-buttons` and `common:actions.*` labels, so the two panels read as
one system. Only the alignment is overridden: a schedule card is horizontal and
ends with its buttons, a share row stacks its content and the buttons follow.

The visitor's calls pass `suppressSessionExpired` through
[`services/apiClient.ts`](src/services/apiClient.ts): a 401 from a share endpoint
means "this link needs its code again", and firing the global session-expired
event for it would sign out an owner who was merely previewing their own link.

[`nginx.conf`](nginx.conf) redacts `/share/...` from the access log — the URL is
the credential. The Cloudflare tunnel in front of it logs URIs where no rule of
ours applies; that residual exposure is known and is the price of carrying the
token in the path rather than the fragment.

### The map asks before it loads

[`components/DeviceMap.tsx`](src/components/DeviceMap.tsx), the place-rule
picker [`components/LocationPickerMap.tsx`](src/components/LocationPickerMap.tsx) and the
share-area picker [`components/ShareZonePickerMap.tsx`](src/components/ShareZonePickerMap.tsx)
do not contact `maps.googleapis.com` until the viewer agrees. All show the same
[`MapsConsentPrompt`](src/components/MapsConsentPrompt.tsx). Loading the Maps API tells Google
the viewer's IP, browser and — through the viewport — roughly where the tracked
vehicle is, so the tab shows a placeholder with "load once" and "always load"
until somebody chooses. The prompt links the Google Maps Additional Terms of
Service and Google's Privacy Policy, which the Maps Platform requires end users
to be pointed to. "Load once" stores nothing. Where "always" is remembered
depends on who is looking — the caller decides and hands the map the answer
(`hasStandingConsent`, `onGrantStandingConsent`, `consentScope`):

- **Signed in** — on the account, through `GET`/`PUT`/`DELETE /api/me/maps-consent`
  ([`hooks/useAccountMapsConsent.ts`](src/hooks/useAccountMapsConsent.ts)), so one
  "always" covers every device the user signs in on, and the prompt says so.
  Revocable from `/profile`.
- **Share-link visitor** — in the `carpos_maps_consent` cookie
  ([`utils/mapsConsent.ts`](src/utils/mapsConsent.ts)): 180 days, scoped to
  `<base>/share` so it never rides along on `/api` calls. Revocable on the share
  page itself, since a visitor has no profile.

For signed-in users the same answer covers two lookups that send Google more than
a viewport, and the prompt adds a paragraph saying so (share visitors see neither):

- **Place search** in the place-rule map
  ([`PlaceSearchBox`](src/components/PlaceSearchBox.tsx), Places Autocomplete (New)):
  the text typed into it. It appears once the map has loaded, whether "once" or
  "always".
- **Device address** on the Home cards and the device header
  ([`hooks/useDeviceAddress.ts`](src/hooks/useDeviceAddress.ts), the Maps JS
  `Geocoder`): each visible device's exact last position, reverse-geocoded. Only
  on a **standing** ("always") answer, since there is no map on those pages to say
  "once" to. The address is kept in page memory and never stored — Google's terms
  do not allow caching it.

Both store the prompt's version (`MAPS_CONSENT_VERSION`); bump it when the
prompt's wording changes materially and everyone is asked again. The old
per-browser `carpos.mapsConsent` localStorage key is deleted at start-up and not
carried over — it was given for one browser, not for an account.

### One pin, and when it turns red

The map draws the track as a red line with a single pin on the **latest** position.
Older fixes have no pins of their own. Clicking anywhere on the line opens the
details of the recorded fix nearest to the click.

The pin is blue, and turns **red** once the latest fix is older than
`overdueAfterSeconds`. That is twice the longest reporting interval the device
may be running: the current schedule plan's standby interval, as a rule. The API
works it out (`GET /api/devices/{id}/report-interval`) because it needs the
settings and the schedule, which only `canModifySettings` may read, while every
viewer needs the answer. [`utils/overdue.ts`](src/utils/overdue.ts) adds it to
the newest drawn fix's GNSS time, not to `lastSeenAt`.
[`hooks/useIsOverdue.ts`](src/hooks/useIsOverdue.ts) arms a timer for that
instant, so the answer flips without a reload. The pin and the legend both read
that one answer, so they never disagree.

The legend states only what holds **now**: "Latest position — up to date" (blue
dot), or "Latest position, overdue" (red dot). It is not a key to every colour
the pin could have. When the threshold is unknown, it just says "Latest
position".

- **Map tab:** re-reads the interval on every refresh. The overdue legend names
  the threshold.
- **Share page:** gets the finished instant in `SharedViewDto.overdueAfter`. No
  setting is sent, though the threshold can be worked out from that instant and
  the newest fix's time. The legend gives no duration.
- **Trip page:** passes nothing, so the pin stays blue. It marks where the trip
  ended, not where the car is.

This is not the device badge's **Overdue** ([Online, offline, and
why](#online-offline-and-why)). The badge is about a planned sleep that ran past
its wake time. The pin is about how old the latest fix is, against twice the
reporting interval.

---

## Staying up to date

Nothing here polls the device — the tracker publishes when it publishes. What
the dashboard can do is stop showing an answer it read minutes ago, and that is
what [`useAutoRefresh`](src/hooks/useAutoRefresh.ts) is for: a 30 s countdown
plus a manual **Refresh**, exposed by
[`RefreshToolbar`](src/components/RefreshToolbar.tsx) and rendered inside
[`RangeToolbar`](src/components/RangeToolbar.tsx) on the tabs that also pick a
date range.

The hook never moves the goalposts. It bumps a **token**, which each load effect
carries in its dependency array, so a refresh re-runs the *same* query rather
than rewriting the date range to "now".

**One timer per page.** [`DevicePage`](src/pages/DevicePage.tsx) owns the device
page's, reloads the device on every tick — which is what keeps the header's
battery pill and status badge honest — and hands it to every tab through the
outlet context (`autoRefresh`). The tabs use it instead of starting their own,
so there is one countdown however many controls are on screen, and pressing
Refresh anywhere advances all of it. The Home page runs its own, for the battery
and last-fix on the device cards.

**One range per page, too.** A tab is unmounted as soon as you leave it, so
`DevicePage` also owns the reader's view choices and hands them down the same
way: the date range (one window for Map, Positions, Charts and Events), the
table's sort and page size, the ticked chart series and the events filter. Pick
"Past hour" on the map and the table, charts and events show the same hour; sort
the table by speed and it is still sorted when you come back. They live in
memory only, so leaving the device page or reloading starts from the defaults
again.

Deliberately **not** refreshed: the firmware-configuration panel (an on-demand
block holding a key, and re-rendering it under the reader would be hostile) and
the access roster (it changes when a person changes it).

### Online, offline, and why

The tracker announces each new connection and says why before it goes offline
(a planned sleep, the power switch, a low battery, an error); when it drops
without a word, the broker publishes its Last Will — "connection lost" — for it.
The API stores those as events and hands each device's latest offline event and
last online time out with the device list.

[`DeviceLinkBadge`](src/components/DeviceLinkBadge.tsx) turns that into one pill
on the card and in the device header, and the rules live in one place,
[`utils/deviceEvents.ts`](src/utils/deviceEvents.ts):

- **Online** when the device's online time *or* its last fix is newer than its
  last offline event — both, so a lost online message cannot leave a reporting
  tracker looking offline.
- **Offline, with the reason**, coloured by the severity the API assigned (grey
  for a sleep or switch-off, amber for an alert, red for an error), always with a
  word as well. A sleep also says when the tracker should be back.
- **Overdue** when a sleeping tracker is more than five minutes past that time —
  the one case the dashboard judges itself, because only it knows "now". "Now" is
  sampled on each device reload, so the badge changes on the page's refresh
  cadence, never mid-render.
- **Nothing at all** for firmware that sends no status messages, exactly as the
  battery pill behaves for a device without the sensor.

The tracker also reports every wake from deep sleep (timer, accelerometer, power
switch), every motion-wake step (checking for movement, moving, parked, stopped)
and whether a sleep was on the interval or because the car was parked. Events
said out of WiFi range wait on its SD card and arrive in a burst later; each one
carries `occurredAt`, so the badge and the list place it when it happened, not
when it arrived. Both kinds of sleep read "Sleeping" on the badge.

The **Events** tab lists the history behind it, newest first by `occurredAt`,
sharing the date range with the other tabs, plus a filter for alerts and errors
only — a tracker that sleeps between reports logs several routine events every
cycle. The table shows the newest 1000 events of the range (the API's cap per
request); **Export CSV** writes a file, and when the range may hold more than the
table shows it asks whether the file should hold all of it — in which case
[`eventPager`](src/services/eventPager.ts) walks the range back a thousand events
at a time, up to 50 000. The file carries the API's own keys (`reason`,
`severity`), ISO-8601 UTC times and empty cells for missing values, so it reads
the same whatever language the dashboard was in.

The **Positions** tab exports the same way and asks the same question when older
fixes are still on the server (its "all" answer loads them into the table, up to
50 000). The button and separator menu are
[`CsvExportMenu`](src/components/CsvExportMenu.tsx), the question is
[`ExportLengthDialog`](src/components/ExportLengthDialog.tsx) — one of each,
shared by both tabs.

### The settings form under a refresh

[`DeviceConfigSection`](src/components/DeviceConfigSection.tsx) is the one place
where a background reload could destroy work, so it is explicit about what a
tick may touch:

- The **state around the form** — the sync badge, the pending-change table, the
  per-field "device still on 60 s" notes, the version history if it is expanded
  — is always replaced. That is the point: "Pending" becomes "In sync" only when
  the *device* reports the new revision back, and there was previously no way to
  learn that short of reloading the page.
- The **form inputs** are re-seeded only when there is nothing unsaved in them.
  With edits in progress they are left exactly as typed and the form says so.
- A tick landing **mid-save** is skipped, and a tick that **fails** leaves the
  panel it has rather than replacing it with an error.

### The schedule banner reports the tracker, not just the rules

The tracker evaluates its own schedule, from a bundle cached on its SD card, so
that it keeps switching profiles with no broker in reach. That means it can be
somewhere the rules did not put it — a clock that has drifted (the board has no
RTC crystal and re-seeds only from a GNSS fix), or a bundle that never arrived.

[`ScheduleStatusBanner`](src/components/ScheduleStatusBanner.tsx) therefore shows
two different things and does not blur them: everything above the last line is
what the rules **say**, and the last line is what the hardware **did** —
`Tracker reported Night at Thu 22:04`. Three states:

- **agreeing** — a quiet grey line. The normal case must not read as a warning.
- **behind** — it has not picked up the newest bundle yet. A delivery in flight,
  not a fault, and said so in words rather than shown as a profile mismatch.
- **adrift** — amber. The server has already sent a correction, so this is a
  thing to know, not a thing to do.

The comparison behind `isDeviceInStep` is made **server-side, at the reported
fix's own timestamp**, not against the browser's clock or the present moment — a
fix taken five minutes before a boundary should report the older profile, and
judging it against "now" would light this up after every single switch. The line
is absent entirely for firmware that does not switch itself; such a device is
driven by the server exactly as it always was.

### Durations are typed in the unit you choose

Every duration is stored in one canonical unit — whole seconds for the reporting
interval, the GNSS lock timeout and the settings re-check; whole hours for the
two retry knobs — and that is what goes on the wire, unchanged.
[`DurationField`](src/components/DurationField.tsx) puts a unit combobox at the
end of the input row so six hours can be entered as `6 hours` rather than
`21600`, and opens on whichever unit the current value reads most naturally in
(see [`utils/timeUnits.ts`](src/utils/timeUnits.ts)).

Changing the unit changes nothing but the display — 180 seconds simply re-reads
as 3 minutes. Where the chosen unit is finer than storage (minutes on an
hours-based field) the input's `step` keeps the value landing on something
storable.

### Motion wake: two sets of settings

Choosing **React to motion wake-up** in the form's settings-mode switch
(`motionEnabled`; the other answer is **Same settings all the time**) lets the tracker's accelerometer wake
it from deep sleep when the car starts to move, and gives it a second copy of the
three settings that differ by mode — the **moving** set (`movingIntervalSeconds`,
`movingSleepBetween`, `movingFixTimeoutSeconds`) — to run while driving. The
original three become the **standby (parked)** set; the queue, retry and re-check
settings have **one value for both modes**. All eight new values are flat fields on
`DeviceConfigValuesDto`, saved in the same revision as everything else, and the
schedule's profile editor shows them too: a profile holds the same values. It is
the default for a new device and a new profile.

- **What the tracker does with them.** After an accelerometer wake from standby it
  looks for a GNSS fix for up to `motionWakeWaitSeconds` and publishes only the
  first. A fix strictly faster than `motionSpeedKmph` switches it to moving;
  otherwise it goes back to sleep. A wake from the standby timer does not wait: it
  takes one fix, publishes it and sleeps again, unless that fix is already faster
  than `motionSpeedKmph`. Moving, it falls back to standby once no fix has been
  above that speed for `motionStopWaitSeconds`.
- **The threshold is entered in mg, but the sensor counts in 62.5 mg steps.** The
  firmware rounds to the nearest, `clamp(round(mg / 62.5), 1, 255)`, and the form
  shows where the typed value lands (`motionThresholdStep` in
  [`utils/deviceConfig.ts`](src/utils/deviceConfig.ts)). 63 mg is step 1 — 62.5 mg,
  the most sensitive setting; the default 188 mg is step 3 (187.5 mg).
- **A mode switch never deletes data.** The queue cap and the rejected-fix give-up
  age are shared by both modes (`SHARED_KEYS`), so parking can never be what trims
  the queue. The queue's span hint gives both figures — parked and moving — because
  one cap covers two reporting intervals.

On the page, [`ConfigValuesFields`](src/components/ConfigValuesFields.tsx) opens with
[`ConfigModeSwitch`](src/components/ConfigModeSwitch.tsx) — the two modes as radio
cards — and composes [`ModeValuesFields`](src/components/ModeValuesFields.tsx) — the
three per-mode controls, rendered once for the standby keys and once for the moving
keys (`STANDBY_KEYS` / `MOVING_KEYS`, with the moving ids prefixed `…-moving-`) —
after [`MotionWakeFields`](src/components/MotionWakeFields.tsx), and then
[`SharedValuesFields`](src/components/SharedValuesFields.tsx) — the queue, retry and
re-check groups, once, in a **Both modes** block. With motion wake off only the
standby set and the shared groups show, without a block around them. That is the
Expert mode form; in Normal mode `ConfigValuesFields` hands the same props to
[`BasicConfigFields`](src/components/BasicConfigFields.tsx) instead (see "Normal and
Expert mode" above).

Every group of the form is a [`ConfigCollapsible`](src/components/ConfigCollapsible.tsx):
a `<details>` that folds to its title and a one-line summary of the values
(`describeReportingSummary` in [`utils/deviceConfig.ts`](src/utils/deviceConfig.ts)
for interval · sleep). Reporting and power, the motion knobs and the standby block
start open; the rest start folded. A group opens itself when it holds a change the
device has not applied yet (and shows ⚠ in its header), and when a field inside fails
browser validation — a closed `<details>` cannot be focused, so Save would otherwise
silently do nothing. The schedule's profile cards tag profiles that react to motion.

---

## Registering a device

`POST /api/devices` does more than create a row: the API generates the device's RSA-3072 key pair, stores the private half encrypted at rest, and returns the public half inside a **complete `Config.h`** — the firmware's own template with this device's id, topics, broker URI, key and current settings already substituted in. The Home page shows it in a `ProvisioningPanel` immediately after registration, and the device's Settings tab can re-read it later (`GET /api/devices/{deviceId}/provisioning`, requires `canModifySettings`). Save it as `ESP32/src/config/Config.h` and build; there is nothing left to merge by hand.

**The receiver private key never leaves the server** — not in that response, not on any endpoint. That is what stops the broker, or anyone who steals the tracker, from reading positions.

### Secrets are filled in by the browser, not the server

The API renders four constants empty on purpose, and `ProvisioningPanel` fills them in locally from its own form: `kWifiSsid`, `kWifiPassword`, `kMqttPassword` and `kDeviceAckPrivateKeyPem`. The substitution lives in [`utils/configSecrets.ts`](src/utils/configSecrets.ts) — pure functions over the file text, so **none of those values is ever sent anywhere**, stored, or kept across a reload. Typing an SSID also flips `kWifiEnabled` on, which the API leaves off precisely because a station with no credentials burns a full connect timeout on every boot.

### Rotating the delivery-ack key

Acks invert the key roles: the API encrypts and the *device* decrypts, so the device owns the private half and the server may hold only the public one. [`utils/ackKeyPair.ts`](src/utils/ackKeyPair.ts) generates the pair with WebCrypto (RSA-3072, PKCS#8 + SPKI — byte-compatible with `openssl genpkey` and with what the firmware's mbedTLS parses), which is what keeps that true from a dashboard at all.

The order of the flow is a safety property, not a formality:

1. **Generate** — the pair exists only in the page.
2. **Download or copy** the `Config.h`, which now carries the private key.
3. **Activate** — only then is the public half `POST`ed to `/api/devices/{deviceId}/ack-key`.

The activate button stays disabled until step 2 has happened. If the key were stored first and the file were then lost, the device would be left with a server-side key whose private half exists nowhere, and every fix would sit waiting out the ack timeout with nothing to explain why. Abandoning the flow before step 3 costs one regeneration and changes nothing on the server.

Device ids match `^[A-Za-z0-9_-]{1,64}$`. The frontend checks that as a hint; the server enforces it as a security control, because the id is interpolated into MQTT topics and must not be able to smuggle in a separator or a wildcard.

Registering a device does not share it with anyone. Sharing happens afterwards from the device's Settings tab (`components/AccessInvitationPanel.tsx`): choose permissions, create a single-use invitation link, and send it yourself. The other person accepts it at `/invite/:token`, and nothing is shared until they do. The link is shown only once, because the server keeps only a digest of it.

### Known Bluetooth devices

A tracker can remember up to 15 Bluetooth devices (a phone, a watch, a tag) and look
for them when the car starts to move and then at an interval. What they are for is one
question: is somebody we know in the car? The protocol, the pairing cryptography and
the alert rules are described in the API's README; the dashboard only draws the result.

- **Settings › Known Bluetooth devices**
  ([`BluetoothSection`](src/components/BluetoothSection.tsx)) lists them with the
  shared name, who added each one and when it was last seen. It is shown to everyone
  with a permanent grant; adding, renaming and removing need `canModifySettings`.
  Temporary share links never receive any of it.
- **Pairing** ([`BluetoothPairingDialog`](src/components/BluetoothPairingDialog.tsx))
  polls the session every 1.5 s. Closing the dialog leaves the session running and the
  section offers to return to it; **Cancel pairing** ends it on the tracker. The
  six-digit code must be compared by a person — the dialog never confirms it itself.
- **Protection** is always shown next to the name: *secure* (code compared), *weaker*
  (paired without a code, e.g. headphones) or *can be copied* (a tag recognised only by
  its address). All three clear the alert.
- **The red alert** ([`BluetoothAlertNotice`](src/components/BluetoothAlertNotice.tsx))
  is `DeviceDto.bluetoothAlert` and nothing else: the API decides, so the card, the
  device page and later a notification can never disagree.
- **Trips** show a red *No known device* badge or the names in the list, and
  [`TripPresence`](src/components/TripPresence.tsx) draws a bar per device on the trip
  page. A bar covers the time between searches that found it, so its ends are as exact
  as the search interval.
- **Events** log every search, found or not, and every device added, renamed or removed
  with the person who did it. The CSV has four more columns for these; user-typed names
  are guarded against spreadsheet formula injection.
- **The search settings** ([`BluetoothSearchFields`](src/components/BluetoothSearchFields.tsx))
  only show with motion wake on: the accelerometer is what starts a search.
- **Removing someone's access** asks what to do with the devices they added
  ([`AccessRemoveDialog`](src/components/AccessRemoveDialog.tsx)): remove them
  too (preselected, so a former user's phone stops silencing the alert) or keep them.

---

## Permission model

Four boolean flags on one access grant per (user, device):

| Flag | Meaning |
|------|---------|
| `canRead` | See the device and its positions. Always true on an active grant. |
| `canDelete` | Soft-delete (deactivate) the device. |
| `canShare` | Grant, change and revoke others' access. Implies `canModifySettings`. |
| `canModifySettings` | Change settings and read the firmware configuration block. |

The flags the UI receives are **hints for hiding controls**. Every mutation is re-authorised server-side against the caller's grant, so a client that lies about its permissions gets a 403, not an effect.

---

## Building for Production

```bash
npm run build
```

Output goes to `dist/`. TypeScript strict mode is on and the build runs `tsc -b` first, so type errors fail it.

---

## Deployment

The app ships as a Docker image that bundles nginx — `nginxinc/nginx-unprivileged`, so nginx runs as uid 101 rather than root. It still listens on port 80 (the tunnel's ingress targets it); the compose files lower the container's `net.ipv4.ip_unprivileged_port_start` to `0`, a namespaced sysctl that changes nothing on the host. The deployment bundle also runs it with a read-only root filesystem and tmpfs for `/tmp`, `/var/cache/nginx` and `/etc/nginx/conf.d` (where the entrypoint renders the site config). The image's `npm ci` runs with `--ignore-scripts`, and both base images are pinned by digest.

```bash
# from the repository root
docker compose -f Container/App/docker-compose.yml up -d --build
```

See [`Container/App/.env.example`](../Container/App/.env.example) for the variables the stack needs. nginx:

- serves the SPA with an `index.html` fallback so deep links and reloads work;
- serves it at the root **and** under `$CARPOS_BASE_PATH` (`/carPosFE`, the tunnel's route), stripping the prefix and stamping it into the page's `<base href>`;
- proxies `/api/` to the `api` container (`http://api:8080`), **setting** `X-Forwarded-For` to the client address rather than appending to whatever the client sent; that address comes from `CF-Connecting-IP` when the request came through the Cloudflare tunnel connector (`set_real_ip_from 192.168.122.50`) and is the TCP peer otherwise;
- answers with relative redirects (`absolute_redirect off`), so a redirect behind the TLS-terminating tunnel never points at `http://`;
- does **not** proxy `/health` or `/openapi` — those are for the operator, not the internet;
- sends a strict CSP and the usual security headers on every response;
- caches `/assets/*` for a year (Vite fingerprints the filenames) and never caches `index.html` or `config.js`.

The one deliberate CSP relaxation is `style-src 'unsafe-inline'`, which the Google Maps library requires for its own controls. `script-src` has no such exception.

Google is allowed exactly where it is used: `maps.googleapis.com` (the Maps script, tiles, and the Geocoder behind the device address) and `places.googleapis.com` (the place search) in `connect-src`, plus Google's image hosts. All of it is reached only after the viewer's maps consent.

---

## Code Quality

```bash
npm run lint         # ESLint — TypeScript, React Hooks, React Refresh rules
npm run i18n:check   # Fails when the translation catalogues are stale
npm run i18n:missing # Fails when a language is missing a string
```

---

## Troubleshooting

| Symptom | Cause and fix |
|---------|---------------|
| **404 on `config.js`** from the container | Should now be impossible — nginx returns it from its own config. If you still see one, the container is running an **older image**: rebuild with `docker compose up -d --build`. A current start logs `Serving /config.js from the site config (Maps key length: N)` |
| Map shows "not configured" | The key reached the container empty. Check the `Maps key length:` line in `docker logs carpos-fe`; if the entrypoint rejected the value it names the offending characters (quotes around the value in `.env` are the usual cause) |
| Map area blank, CSP errors in the console | The Maps API key is restricted to a different referrer, or the CSP is blocking a host Google has newly started using |
| Signed out immediately after signing in | The session cookie is `Secure` but the site is served over plain HTTP. In development set `AuthCookie:SecureCookies=false` on the API (already the default in `appsettings.Development.json`) |
| Every mutation returns 403 "Invalid CSRF token" | The `carpos_csrf` cookie is missing — usually because the app and the API are not actually on the same origin. Check the nginx or Vite proxy |
| `401` on every call right after login | The API and the browser disagree about the cookie's host. Confirm nginx passes `Host` through unchanged |
| Blank page after deploy | The SPA fallback is not in effect — check `try_files` in `nginx.conf` |
| Blank page **only** through the tunnel, `/assets/*` 404s | The `<base href>` was not rewritten. `CARPOS_BASE_PATH` must match the tunnel's route (the entrypoint prints what it settled on), and the `sub_filter` search string in `nginx.conf` must match the `<base href="/" />` tag in `index.html` **byte for byte** |
| One image is broken through the tunnel but the page works | That reference is a root-absolute path. Use `assetUrl()` — see [Referring to an asset](#referring-to-an-asset) |
| A raw key such as `device:positions.title` renders instead of text | That key is missing from the catalogue. In development the console also warns. Run `npm run i18n:extract`, then fill the value in |
| One screen is English while the rest is Czech | Either the Czech value is empty (i18next falls back to English) — `npm run i18n:missing` lists those — or the text came from the API, which is still English by design. See [Known gap](#known-gap-api-error-messages) |
| A whole group of translations vanished after `npm run i18n:extract` | Those keys are reached through a table (`t(SOME_TABLE[key])`), which a source scan cannot see, so `removeUnusedKeys` pruned them. Add the prefix to `preservePatterns` in [`i18next.config.ts`](i18next.config.ts) and restore the values |
| Map not configured **only** in the image you built from a clone, `GET /config.js` 404s at the origin while `<prefix>/config.js` returns 200 | `index.html` asked for `/config.js` instead of `./config.js`, so the request ignored the `<base href>`. Vite silently rewrites a root-absolute public reference to a relative one **only when the file exists in the build context** — and `public/config.js` is git-ignored, so it is present on the machine that created it and absent in a clone. That is why this reproduces in the image and never on the developer's PC. Keep the `./` in `index.html`; `public/config.js` is in `.dockerignore` so both builds behave the same |
| Tunnel URL loads but every API call 404s | nginx is not stripping the prefix from `<prefix>/api/…`. Confirm the request arrives with the prefix you configured — the match is case-sensitive |
| API answers 404 on `/carPosAPI/health` | `Hosting:PathBase` on the **backend** is unset or spelled differently — that route bypasses this nginx entirely |

---

## See Also

- [API README](../API/CarPosAPI/README.md) — backend endpoints, configuration and ops
- [Container/App](../Container/App/docker-compose.yml) — the deployment stack
