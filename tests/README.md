# Tesla Service tests

Run `pwsh -File tests/test.ps1` from the repository root with .NET SDK 10 and
PowerShell 7. The script restores the local report tool and NuGet dependencies.
For a quick test run use `dotnet test TeslaService.slnx -c Release`.

xUnit v3 creates a fresh fixture per test. Data-driven cases exercise all five
seat positions at four levels. The command translator is shared with the MQTT
handler. Tests use synthetic readings and timestamps without a broker, Tesla
account, signing proxy, hardware, delays or vehicle requests.

Telemetry tests cover unit conversions, signal profiles, malformed packets,
location permissions and MQTT discovery. NSubstitute captures MQTT traffic
in memory. Each pipeline test uses its own temporary SQLite cache and
ephemeral data protection provider. No Home Assistant installation is needed.

Vehicle command tests replace the signed proxy with an in-memory substitute.
They check route and payload, serialized dispatch, explicit confirmation and
fallback scheduling. Proxy response tests use a local HTTP message handler to
exercise error mapping and redaction without sending any network requests.

Each run writes TRX and Coverlet results to a unique folder under
`artifacts/results`. Open `artifacts/coverage/index.html` for the latest report.
GitHub Actions uploads the report and TRX on pushes and pull requests.

The gate uses ReportGenerator's merged Cobertura counts for the TeslaService
assembly, including generated state machines merged into their source classes.
It checks both overall rates and full line and branch coverage of
ClimateCommandConfirmation. Raise the floors in test.ps1 as coverage improves.
JavaScript and external
services are outside this C# measurement.
