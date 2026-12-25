# Tesla Service 0.3.13

Tested with a **Tesla Model Y Long Range Premium (03/2026)**. The vehicle accepted the
218-signal profile and the separate rear-drive profile. The 219-signal profile still needs
vehicle verification. Acceptance does not guarantee a reading for every signal.

## Steering wheel heating

Include Seats and steering wheel when configuring telemetry. The MQTT select offers off, low
and high. Existing panels detect these options and expose the third button automatically.
The Docker build adds a level command to the pinned Tesla SDK. The action layout follows
Teslemetry/python-tesla-fleet-api 1.5.0. Signing and transport remain in the Tesla SDK.
Use with climate running. Vehicle acceptance still needs verification.

## Model Y telemetry and diagnostics

The selected vehicle determines the model locally. Use Change model to override the
package list. The vehicle receiving the configuration is still the one selected above.
Changing vehicles restores automatic detection. If detection fails, choose the model manually.
Model 3, S, X, Cybertruck and Semi are untested. Report failures through the issue link in the UI
without including a VIN, tokens or location data.

Inside Signal packages, Standard checks climate, charging and driving (including odometer).
Extended adds tyres, doors/windows/lights, software updates and charging schedule/ports.
All checks every available package (219 signals for Model Y with location enabled).
Other combinations show Custom. The checkboxes generate the editable JSON preview.
Model definitions and intervals remain in protected SQLite storage. Previously saved
profiles remain stored and are separate from the four selection shortcuts.
Disabling location removes geographic fields from the available selection while preserving saved data.

Each selection replaces
the previous configuration when sent. Location fields require location permission.
The full profile includes navigation, media and frequent driving updates that may incur costs.
For `SelfDrivingMilesSinceReset` the service automatically sends `minimum_delta: 1` alongside
the configured interval. Tesla requires HW4 and firmware 2025.44.25.5 or later for this field.

Fleet API and signed command HTTP 400 responses are logged without request data. With MQTT
and a selected vehicle, the bridge publishes a non-retained event on `tesla_service/errors/400`.
The companion Home Assistant automation logs it and maintains one open task in `todo.family`.
The last observed vehicle firmware change is historical context, not proof of the cause.
No extra vehicle request is made. Local validation and OAuth errors are excluded.


Local Home Assistant app for Tesla Fleet API (Europe), built with C# / ASP.NET Core 10, Kestrel and SQLite. ARM64 and AMD64 are supported.

## Installation and updates

[![Add repository to Home Assistant](https://my.home-assistant.io/badges/supervisor_add_addon_repository.svg)](https://my.home-assistant.io/redirect/supervisor_add_addon_repository/?repository_url=https%3A%2F%2Fgithub.com%2Fat-andreas%2Fhome-assistant-tesla-service-local)

1. Click the button above or open **Settings > Apps > App Store > Repositories** and add `https://github.com/at-andreas/home-assistant-tesla-service-local`.
2. Refresh the app store, select **Tesla Service**, and click **Install**.
3. Configure and start the app. The Supervisor builds the Docker image using the internet connection for the .NET base images, NuGet and the pinned Tesla command proxy.
4. Open the private web interface through HA Ingress.

Install new versions through the normal App Store update workflow. To rebuild an already-installed version, use the app Rebuild action. A rebuild alone does not necessarily advance the Supervisor version.

**Do not uninstall to update:** uninstalling deletes persistent app data. Keep a backup.

The app needs no HA API token, `/config` access or privileged mode. `/ssl` is read-only for a public telemetry certificate. The private UI is served exclusively through HA Ingress (internal port 8099). Public callback port 8100 is disabled by default.

## Climate command feedback (0.3.8)

Fleet Telemetry remains the primary vehicle state source. After an acknowledged HVAC
start/stop, front seat heater, steering wheel heat level or temperature command,
the MQTT bridge waits for a new matching measurement for 12 seconds. If no such
measurement arrives, it performs at most one targeted live `climate_state` request
for the outstanding batch, after checking vehicle connectivity. It never wakes
the vehicle or resends a command. The MQTT loop continues to publish while the
read runs. Failed reads leave the last reported state intact.

The `verify_climate_commands` app option is enabled by default; disable it to use
only normal telemetry and configured polling. Fallback live requests may incur
Fleet API charges. The MQTT control state is always based on observed data,
not predicted from command acknowledgement. No entity IDs change.

## Live data diagnostics (0.3.7)

The Tesla default, without an endpoints filter, is the normal live request for manual refresh, MQTT refresh and polling when location access is enabled. Some vehicles returned only the first block of a combined filter. Location-disabled installations retain the restricted request. Combined and individual blocks remain available for diagnosis, with the exact returned response and requested/returned block information. Each retrieval still makes the normal online check and only one live data request; there are no automatic extra requests. Request location_data separately if needed, or use Fleet Telemetry for ongoing location.

The observed standard response includes charge, climate, driving, settings, configuration and vehicle state. Additional known nested fields in media_info, media_state, software_update and speed_limit_mode are published as individual read-only MQTT entities, as are allowlisted vehicle metadata. Existing automatically discovered scalar entity IDs remain stable; supported numeric fields receive appropriate units, and tire measurement timestamps use ISO 8601. Missing or invalid values are never invented. Fleet Telemetry remains the recommended continuous data source.

## Tesla developer application

Create a dedicated developer application at https://developer.tesla.com/ so other integrations do not share rotating refresh tokens. Grant the appropriate scopes: `openid`, `offline_access`, `vehicle_device_data`, `vehicle_cmds`, `vehicle_charging_cmds` and optional `vehicle_location`.

Example for your own host:

- App domain: `tesla.example.com`
- Allowed origin: `https://tesla.example.com`
- Allowed redirect URI: `https://tesla.example.com/oauth/callback`

The redirect URI must match exactly. In the HA app configuration, set:

```yaml
client_id: "YOUR_CLIENT_ID"
client_secret: "YOUR_CLIENT_SECRET"
redirect_uri: "https://tesla.example.com/oauth/callback"
app_domain: "tesla.example.com"
ui_language: de
```

Save and restart the app. Never share credentials, tokens or private keys. `ui_language` accepts `de` (default) or `en`.

## HTTPS, public key and OAuth

Enable the host mapping for `8100/tcp` in the HA app's network settings. The separate public listener serves the public P-256 key, OAuth callback and public liveness/status page. The private key remains in the persistent protected store.

Add a host route to your existing Cloudflare Tunnel, preserving all other hosts. Example for the locally managed Cloudflared app:

```yaml
external_hostname: ha.example.com
additional_hosts:
  - hostname: tesla.example.com
    service: http://192.168.0.10:8100
```

For a remotely managed tunnel, configure the equivalent public hostname route. Check the following URLs after DNS and HTTPS become active:

- `https://tesla.example.com/.well-known/appspecific/com.tesla.3p.public-key.pem`: public PEM key (HTTP 200).
- `https://tesla.example.com/oauth/callback`: without state/code, an OAuth error is expected.
- `https://tesla.example.com/health`: liveness JSON with service version.
- `https://tesla.example.com/` or `/status`: public status page and implemented API catalogue.

Other public paths are blocked. The private interface is not published by this route. No additional NAT forwarding is needed for OAuth. TLS and the registered Tesla app domain must match the configured host.

1. Verify the public PEM before registering the partner app.
2. Open the private UI and select Register app. The service obtains a partner token and registers the domain with the EU Fleet API.
3. Start Tesla sign-in and follow the generated link to `auth.tesla.com`.
4. Grant the requested permissions. The callback validates a single-use random state (valid for ten minutes), exchanges the authorization code server-side and saves tokens in SQLite.
5. Return to the app and check the connection and expiry. Refresh token can be tested manually. Otherwise, the service checks every minute and refreshes when expiry is approaching (90 seconds).

Previously issued read-only tokens do not automatically gain new command/location scopes. Re-authorize after a scope change. If a partner registration or login is rejected, check the domain, origin, exact redirect URI, keys, client credentials and permissions.

## Vehicle data and polling

Retrieve vehicles, select your Model Y, then retrieve the Tesla cache. Cached data may be several hours old; the local snapshot remains available if a request fails. Fetch timestamps and original timestamps can differ. The app only requests live data after confirming the vehicle is online.

The Wake up button requests one wake-up, then checks the state up to six times at ten-second intervals and retrieves live data if online. Requests can incur API fees. There is no automatic immediate wake retry.

Optional persistent polling modes:

- `cache_only`: cached Tesla data, no deliberate wake-up.
- `live_when_online`: live if online, otherwise cached data, no deliberate wake-up.
- `wake_and_live`: checks status, wakes sleeping/offline vehicles at most once per cycle, and tries live data when online. All modes accept 30 to 1440 minutes. Previously enabled shorter intervals migrate to 30 minutes. Automatic wake calls are at least 30 minutes apart within a service run. An unreachable vehicle uses cache where available.

Polling is disabled by default. It runs without the UI and survives an app restart once enabled. Disabling it stops new scheduled requests; an in-progress request may finish. Rate/permission/billing errors trigger a delay. The request count is diagnostic, not a billing calculation; a Tesla cost alert is not necessarily a spending limit. Prefer Fleet Telemetry to frequent polling when streaming is available.

## Home Assistant MQTT entities

Install Mosquitto and configure the MQTT integration in HA. Add to the Tesla Service app configuration, retaining existing OAuth settings:

```yaml
mqtt_enabled: true
mqtt_host: core-mosquitto
mqtt_port: 1883
mqtt_username: "YOUR_MQTT_USERNAME"
mqtt_password: "YOUR_MQTT_PASSWORD"
mqtt_vin: ""
entity_prefix: carport_tesla_my2026
mqtt_controls: false
location_enabled: true
```

Use your broker's internal hostname/IP if different. Give the app account access to the relevant discovery and Tesla service topics; never expose the local broker to the internet. Restart the app, retrieve vehicles, then retrieve live or cached data. With one known vehicle the VIN is selected automatically; with multiple vehicles set `mqtt_vin`. Check the **Home Assistant / MQTT** section for broker connection and published entity count. New entities appear under HA Settings > Devices & services > MQTT > Tesla Model Y.

The curated read-only catalogue is registered as soon as the selected vehicle is known; fields without data stay unknown. Additional scalar entities are created from received values. Availability depends on firmware, permission and data source. Values are not invented. `source` and `observed_at` attributes describe provenance and timestamp. Sleeping vehicles retain the last readings; these can be stale. The tire pressure readings for the existing panel are converted from bar to psi, as expected by its conversion logic.

From 0.3.4, suggested entity IDs follow `<domain>.<entity_prefix>_<english-suffix>` and MQTT display names are English, independent of the UI language. Established discovery topics, unique IDs and stored values are preserved through `legacy-entity-ids.json` so updates do not create duplicate devices. Home Assistant does not automatically rename already registered entity IDs when discovery defaults change; rename existing entries in the entity registry before deploying the migrated panel packages. The migration bundle includes a read-only preview and confirmation-gated helper. Manually overridden HA names are respected. If the desired ID already exists, resolve the conflict without deleting another device or assigning duplicate IDs.

## Signed vehicle commands

Pair the virtual key in the vehicle using the private UI link (`https://tesla.com/_ak/<app-domain>`), follow the Tesla app/vehicle prompts, then check Fleet status. The locally extended Vehicle Command Proxy 0.4.1 signs commands using the same P-256 private key. The local signer is loopback-only, using a distinct TLS certificate and certificate pinning. Every UI command requires explicit confirmation, with a second confirmation for sensitive operations. The exact support depends on firmware and the official SDK. There are no automatic retries.

Enable `mqtt_controls: true` only after a manual signed command has succeeded. Depending on available data, the service exposes lock, charge-port cover, charging switch, sentry switch, charge limit/current, climate, seat heaters, wake and update controls. State updates are not optimistic. Retained and duplicate MQTT commands are ignored; commands do not automatically wake a sleeping vehicle. Use a properly secured local broker.

## Local Fleet Telemetry receiver (public IP)

The separate `tesla_fleet_telemetry` HA app runs the official receiver directly on the same HA host. Follow the [Fleet Telemetry receiver README](https://github.com/at-andreas/home-assistant-tesla-fleet-telemetry-local). Use a publicly reachable DNS-only hostname and forward only the external receiver port. Keep the existing OAuth callback and public key endpoint unchanged.

Since 0.3.9, the default is local. Legacy `remote` configurations without a broker host use local MQTT too. Select `disabled` to opt out. The packet counter includes non-retained telemetry and connectivity messages before VIN filtering. If packets increase without accepted signals, check the selected vehicle and signal profile.

Set `telemetry_mqtt_source: local` in Tesla Service to receive the raw stream from the already configured local MQTT broker. The service subscribes to `tesla/telemetry/+/v/+` and connectivity events, restricted in processing to the selected VIN. Use `telemetry_host` and `telemetry_port` for the **external** vehicle endpoint and `telemetry_ca_file` for the public CA in /ssl. Remote MQTT fields are unused in local mode. The private UI distinguishes the broker connection, last reported vehicle connectivity and last recognized signal; broker connectivity alone is not proof of streaming.

The 0.3.5 everyday telemetry profile includes 67 signals when location is enabled. Extended and full experimental profiles select broader sets from the embedded 261-signal documentation catalogue. Selecting a profile changes the editor only; explicitly apply it to the vehicle. Reduce or disable REST polling after streaming is confirmed. Not every documented signal is supported by every vehicle. MQTT discovery topics and unique IDs from earlier releases are preserved. The 0.3.4 English entity registry IDs require the migration described above.

## Fleet Telemetry behind CGNAT

The optional `tesla-telemetry-vps` deployment runs the official Tesla receiver on a publicly reachable host. Do not copy that directory into the HA app directory. The regular Cloudflare HTTP tunnel terminates TLS and cannot forward the original vehicle mTLS session directly. A publicly reachable receiver (VPS or suitably configured home server) is required for streaming.

The C# service opens an outbound TLS MQTT connection to the receiver broker. The HA MQTT broker remains local. The existing OAuth/health route remains unchanged. Follow the receiver README, then set the `telemetry_*` options, including the public CA filename in `/ssl`. Pair the virtual key, select the vehicle, check Fleet status and sign the telemetry configuration. Inspect `fleet_telemetry_config` and `fleet_telemetry_errors` for diagnostics. Start with a limited field set and reasonable intervals; field delivery and configuration can incur charges. REST-based MQTT discovery continues to work independently of telemetry. Reduce polling once streaming is stable.

## Localization and source layout

The application source, identifiers and technical logs are English. User-facing text is in two embedded resource files:

- `resources-en.json`: English resource and canonical set of translation keys.
- `resources-de.json`: German translations using the same keys.
- `legacy-entity-ids.json`: externally visible identifiers retained solely for HA compatibility; do not translate or rename them casually.
- `L10n.cs`: resource loading, formatting and HTML escaping.
- `TeslaUi.html`, `TeslaUi.js`, `TeslaUi.css`: embedded private UI. HTML uses `[[loc:key]]`, JavaScript uses `t(key, ...args)` and C# uses `L10n.Get(key, ...args)`.
- `UiAssets.cs`: serves release-matched embedded HTML, CSS, JS and translations. The old `wwwroot` directory is ignored. The UI and backend release numbers must agree; the app fails rather than silently serving mismatched assets.

When adding localization keys, update both dictionaries and keep positional format arguments identical. Set the desired `ui_language` and restart. Technical Tesla API values and compatibility IDs are intentionally not translated. Versioned resource URLs and no-store responses reduce stale browser/Ingress cache problems. Reload the page in a private browser window if an old UI remains visible.

Core components:

- `TeslaApi.cs`: endpoint constants and API catalogue with introduction release and URL namespace.
- `TeslaClient.cs`: OAuth, HTTP queries, vehicle data and polling.
- `SecureStore.cs`: protected, local SQLite state.
- `ServiceStatusPage.cs`: local liveness and API catalogue, no vehicle data or Tesla calls.
- `Program.cs`: routing and isolation between private Ingress and public listener.
- `VehicleOperations.cs`, `CommandProxy.cs`: validated vehicle commands and signing.
- `VehicleFields.cs`, `MqttBridge.cs`: decoding, units, discovery and data merging.

For each release, bump `tesla_service/config.yaml`, `TeslaService.csproj`, the release markers and asset URLs in `TeslaUi.html`/`TeslaUi.js`, and `CHANGELOG.md`. Do not change the app slug or data paths.

## Security and verification

OAuth tokens, the private key and vehicle snapshots are protected with ASP.NET Core Data Protection in SQLite. The database and keys share the persistent `/data` volume; this protects against accidental plaintext exposure, not administrators with access to the entire volume. Keep backups private. Rotating tokens are stored together and refreshes are serialized. The public callback verifies the OAuth state. Ingress accepts the Supervisor peer only and requires a service header for POST requests. There is no CORS exposure or token logging. The public status page does not disclose vehicle or connection data.

Implemented API coverage is documented in the public catalogue: Fleet v1, OAuth v3, official Command Proxy 0.4.1, optional Fleet Telemetry v0.9.4 and MQTTnet 5.2.0.1603. Not every listed command has been tested on a real vehicle. Partner-only fleet-business, user profile, energy-product and billing APIs remain outside this private Model Y implementation. The development environment has no .NET SDK or Docker; the archive, resources, version consistency and JavaScript syntax can be checked locally, but the HA build and real car/receiver behavior must be verified on the target installation.

## References

- https://contributors.home-assistant.io/apps/first-app/
- https://contributors.home-assistant.io/apps/guides/ingress/
- https://developer.tesla.com/docs/fleet-api/authentication/third-party-tokens
- https://developer.tesla.com/docs/fleet-api/endpoints/partner-endpoints
- https://developer.tesla.com/docs/fleet-api/endpoints/vehicle-endpoints
- https://developer.tesla.com/docs/fleet-api/billing-and-limits
- https://developer.tesla.com/docs/fleet-api/fleet-telemetry


## 0.3.5 telemetry and recorder

The public build catalogue lists the documented fields with their categories, types and REST equivalents where provided. The private UI sends numeric minimum intervals through the existing signed configuration endpoint. Unknown future scalar signals are still surfaced dynamically. The full profile is experimental, including model-specific signals; consider the extended profile for a Model Y and monitor Tesla billing. No profile is automatically applied on update.

The standard MQTT controls are enabled with `mqtt_controls: true`. The app options `confirm_actions` and `confirm_sensitive_actions` independently control browser dialogs; both default to true. A false setting does not remove authentication, command signing, the explicit UI button press, vehicle-side checks or the MQTT broker's security boundary. Sensitive commands remain private manual API actions rather than MQTT entities.

Home Assistant Recorder stores GPS tracker attributes and charging-location changes. Lifetime vehicle energy used, charged, DC charged and recovered by regeneration are separate kWh counters with total_increasing metadata. They are distinct from grid or wallbox consumption and must not be added together. The service caches the latest observations only, not a second historical database. HA Recorder retention and exclusions determine raw history availability. Long-term numerical statistics do not preserve a detailed permanent GPS track. For indefinite raw history, the owner can explicitly configure `recorder: {auto_purge: false}` and monitor database growth; see https://www.home-assistant.io/integrations/recorder/.

Scope: the documented vehicle commands are passed to the pinned official command proxy; individual hardware/firmware and permission checks can reject them. Additional consumer vehicle reads include nearby charging sites, alerts, release notes, service information and visit details, and share invites. Partner-only North American data reports, user/enterprise/energy-product billing APIs, invitation creation/redeeming/revocation and driver-access mutations are not exposed in this release. The signed-command and signed-telemetry transports are handled by the official proxy. No account-management actions or destructive commands are exposed via MQTT.

References:
- https://developer.tesla.com/docs/fleet-api/fleet-telemetry/available-data
- https://developer.tesla.com/docs/fleet-api/endpoints/vehicle-endpoints
- https://developer.tesla.com/docs/fleet-api/endpoints/vehicle-commands
- https://github.com/teslamotors/fleet-telemetry/blob/main/protos/vehicle_data.proto
- https://www.home-assistant.io/integrations/recorder/

