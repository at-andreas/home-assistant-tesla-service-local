## 0.3.13

- Support off, low and high via the MQTT select and a locally extended signed command proxy.
- Keep the steering wheel heater binary sensor and control in sync with telemetry heat levels.

## 0.3.12

- Detect the selected vehicle model and allow explicit overrides.
- Generate telemetry JSON from checkboxes with Standard, Extended, All and Custom shortcuts.
- Allow API polling every 30 minutes to 24 hours.

## 0.3.11

- Add model-specific package selection, saved SQLite profiles and the mandatory FSD distance threshold.
- Show configuration errors next to the streaming controls and link untested models to GitHub issues.
- Report upstream HTTP 400 errors over MQTT with observed firmware history.

## 0.3.10

- Wake the MQTT publishing loop on climate and heater telemetry, including automatic changes.

## 0.3.9

- Add an optional compact profile with HVAC, five seat heaters and steering wheel heat.

- Default to local telemetry for installations without a remote broker, verify MQTT subscriptions and show raw packet counts before VIN filtering.

- Use signed seat_position commands for both rows and publish rear heater selects.
- Use the signed on/off steering wheel command and report measured state.
- Process MQTT controls immediately and check for updates faster after commands.

## 0.3.8

- Verify accepted climate, front seat heating, steering wheel heat level and
  temperature commands against fresh telemetry or live data.
- Request at most one targeted climate snapshot for unconfirmed command batches
  without blocking MQTT, waking the vehicle or retrying vehicle commands.
- Add opt-out `verify_climate_commands` for installations avoiding extra API reads.
- Preserve all entity IDs and publish only observed vehicle values.

## 0.3.7

- Use the unfiltered Tesla default live response for regular retrieval and polling when location access is enabled. Keep the restricted location-disabled and manual diagnostic options.
- Discover additional read-only vehicle media, software progress, speed limit and vehicle metadata entities.
- Add meaningful sensor units and tire pressure warnings/timestamps without changing existing scalar entity IDs.
- Accept the observed climate_state.battery_heater key for the existing battery heater entity.
- No extra automatic live requests or changes to polling intervals, wake behavior or the telemetry profile.

## 0.3.6

- Add manual live data diagnostics with an unfiltered Tesla default request and allowlisted individual data blocks.
- Show requested, returned and missing blocks; preserve exact response JSON.
- Retain the latest block per source for MQTT publishing so partial responses do not replace unrelated data.
- Ignore invalid, unknown and unavailable scalar placeholders rather than replacing valid readings.
- Preserve existing polling, wake-up, telemetry profiles and entity IDs.

## 0.3.5

- Expand the official Fleet Telemetry documentation catalogue to 261 signals (snapshot 2026-12-21), with everyday, extended and full experimental profiles.
- Map window, door, HVAC, Sentry and additional charging signals to stable MQTT entity IDs; decode typed enum values explicitly. Additional documented data is surfaced dynamically as sensors or attributes.
- Add Home Assistant charging type, last charging GPS location and cumulative vehicle energy sensors with long-term statistic metadata. HA Recorder owns historical data.
- Add explicit MQTT charge-port, horn, lights and trunk buttons and a steering-wheel-heater select when a supported state is available.
- Localize the display labels of all 72 documented vehicle commands and 11 additional read options while preserving their technical names and parameter keys.
- Add configurable routine and sensitive action confirmations; OAuth, signing, Ingress restrictions and explicit manual actions remain required.
- Add additional private vehicle reads, service history pagination and service-visit lookup. The public status page reports the static API and telemetry catalogue only.
- Future protocol changes are documented with XML summaries and links. No new public vehicle/control endpoints.

## 0.3.4

- English MQTT entity IDs and display names independent of UI language.
- Preserve established MQTT discovery topics, unique IDs and persisted readings across upgrades.
- Publish known read-only sensors before the first valid reading; leave missing values unknown, without inventing any state or control capability.
- Include scalar schedule fields when returned by the Fleet API.
- Update panel package references and provide a preview-first HA entity-registry migration helper.

# 0.3.3

- Add local Fleet Telemetry MQTT source for the separate Home Assistant receiver app.
- Preserve the existing remote TLS MQTT mode and REST discovery.
- Distinguish broker connection, vehicle stream state, and last successfully received signal.
- Use a conservative documented initial signal profile; add mapped charging current and range fields.
- Preserve existing entity IDs, MQTT command topics and persisted data.

# 0.3.2

- Move user-facing messages, UI text, public status page and entity display names into English and German language resources.
- Add `ui_language` configuration (default `de`, optional `en`).
- Keep existing Home Assistant entity IDs, MQTT topics and unique IDs via a separate compatibility mapping.
- Preserve embedded, release-matched UI assets from 0.3.1.

# 0.3.1

- Embed the UI directly in the service assembly and explicitly serve only release-matched assets.
- Version JavaScript and CSS URLs to avoid stale Ingress/browser caches.
- Display UI and backend versions separately; detect mismatches.
- Keep OAuth storage, MQTT behavior and the app slug unchanged.

# 0.3.0

- Publish HA entities via MQTT Discovery using typed field mappings and observed scalar data.
- Optional HA controls with non-retained commands and no optimistic state.
- Official pinned Vehicle Command Proxy; expanded OAuth scopes and explicit confirmation.
- Fleet status, telemetry configuration/read/delete/errors, and documented vehicle command routing.
- Remote Fleet Telemetry MQTT bridge with TLS; separate pinned VPS receiver deployment for CGNAT.
- Expanded versioned API catalogue and private setup UI.
- Requires live verification; enterprise/energy/account/billing APIs are outside this release.

# 0.2.1

- Add opt-in scheduled wake-and-live mode (30–60 minute interval).
- Check connectivity before wake, send at most one wake per cycle, wait up to six 10-second checks.
- Share wake cooldown with manual requests; suppress further scheduled work when disabled or reconfigured.
- Preserve energy-saving modes and existing saved polling schedules.
- Public status page with central endpoint catalogue, API version paths and introduction releases.
- Use assembly version for status page, response header and private UI.

# 0.2.0

- Explicit vehicle wake-up with cooldown and bounded status checks, online-only live reads.
- Optional persistent polling schedule with live/cache modes and request counter.
- Public liveness page and JSON endpoint, no vehicle or account information exposed.
- Preserve existing OAuth token store, keys, and app slug.

# 0.1.2

- Serve exact public PEM path directly before request routing. Add X-Tesla-Service-Version response header to diagnose stale builds.

# 0.1.1

- Serve the public PEM key on the isolated callback listener at the exact Tesla-required path. All other public paths remain blocked.

# 0.1.0

- Home Assistant App with Ingress and isolated OAuth callback port
- EU Fleet API OAuth authorization-code login and serialized refresh
- Protected persistent SQLite storage
- Public key download and explicit partner registration
- Manual vehicle list, Tesla cached-data and online-only live diagnostics
- German administration UI
- Read-only scope; no MQTT, no wake or vehicle commands yet
