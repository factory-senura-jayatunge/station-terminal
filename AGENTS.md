# AGENTS.md

Station Terminal is a demo of the software that runs the operator terminals on a seat assembly line for Tier 1 Auto. Each workplace (for example OP9000, front seat left final assembly) has a terminal that walks the operator through a cycle: scan the work order, check the details, inspect the part, release it to the PLC. Process experts ask for changes as GitHub Issues, and agents turn them into specs and pull requests.

The cycle of each station is **configuration, not code**: `config/stations/base/<workplace>.json` lists the activities in order, and `config/catalog/` defines which activity types and parameters exist. Most plant requests are a change to one station file.

## Layout

| Path | What it is | Agents may change it? |
|---|---|---|
| `config/stations/base/` | **Station workflows**, one file per workplace: activities in order, parameters, `when` conditions, PLC tag addresses | Yes: most plant requests happen here |
| `config/simulation/` | One simulated shift per station: orders, workers, release codes, and cycles with the steps and result each must produce | Yes: update it with every station change |
| `config/catalog/` | Activity types and their parameters (kind, default, range, required) | Only together with the matching handler code |
| `config/stations/plants/` | **Plant overlays**: how one plant's station differs from the base release (`<plant>/<workplace>.json`), and that plant's simulated cycles (`<plant>/simulation/<workplace>.json`); see the folder's README | Yes: for requests that apply to one plant only |
| `src/StationTerminal.Workflow/` | Config loading and validation, the cycle runner and activity handlers, simulation and replay, the Mermaid generator (net462 and net8.0) | Yes |
| `src/StationTerminal.WorkflowServer/` | Hosts the cycle on Windows Workflow Foundation and serves production data to terminals over WCF (net462) | Yes |
| `src/StationTerminal.Terminal/` | The WPF operator terminal (net462) | Yes |
| `src/StationTerminal.Contracts/` | WCF contracts between terminal, workflow server and device server (net462) | Yes, but keep them backward compatible |
| `src/StationTerminal.Common/` | Work order, production records, `IProductionRepository` (net462 and net8.0) | Yes |
| `src/StationTerminal.DeviceServer/` | **PLC layer**: device server and simulated PLC (Modbus coils, discrete inputs, registers) | **No, protected** |
| `src/StationTerminal.Data/` | **Database layer**: SQL Server repository (ADO.NET) and `Sql/schema.sql` | **No, protected** |
| `tools/StationTerminal.StationCheck/` | `stationcheck`: validates the config (plant overlays included), replays simulated cycles, draws Mermaid diagrams, exports the configuration one plant runs (net8.0) | Yes |
| `deploy/` | Release and rollback scripts used by `.github/workflows/release.yml` and `rollback.yml`; `rings.json` lists which plants are in which ring | Yes, with the workflows |
| `tests/StationTerminal.Workflow.Tests/` | Config, validation, runner, replay and diagram tests (net8.0, run anywhere) | Yes |
| `tests/StationTerminal.Server.Tests/` | Simulated PLC, WCF, Workflow Foundation and SQL Server tests (net462, Windows only) | Yes |
| `tests/StationTerminal.DeviceServer.BehaviorTests/` | Black-box tests of the device server: start the real server process with fixture stations and check every answer and fault over net.tcp, once per server build (Windows only) | Yes, but only to add cases: they pin today's behavior |

## Protected paths

The PLC layer and the database layer must not change. The list lives in `.github/protected-paths.txt`:

- `src/StationTerminal.DeviceServer/**`
- `src/StationTerminal.Data/**`

Rules:
- Reach the PLC only through `IDeviceGateway` (tags named in the station's `plcTags`), and the database only through `IProductionRepository`. Never edit or bypass the files above.
- If a request cannot be done without changing a protected path, stop. Say which file would change and why in the issue or the pull request, and leave the change to a maintainer.
- Check before you push: `.github/scripts/check-protected-paths.sh origin/main`. CI runs the same check on every pull request. Only a maintainer may add the label `protected-paths-approved`, which lets the check pass.

## Changing a station

When a request says "change only the station's configuration", the pull request touches files under `config/stations/base/` and `config/simulation/` and nothing else.

1. Edit `config/stations/base/<workplace>.json`. Use only activity types and parameters from `config/catalog/`. Limit an activity to some parts groups with `"when": { "partsGroup": ["1563_FSL"] }`. Raise `revision` by one.
2. Update `config/simulation/<workplace>.json`: fix the expected steps of the existing cycles, and add a cycle for every new branch (a parts group that now gets a check, a defect that makes the part NIO, a worker without a permission).
3. Validate and replay: `dotnet run --project tools/StationTerminal.StationCheck -- validate --replay --station <workplace>`. It prints every simulated cycle step by step. Then run it once without `--station`.
4. Draw the change for the pull request: `git show origin/main:config/stations/base/<workplace>.json > /tmp/before.json`, then `dotnet run --project tools/StationTerminal.StationCheck -- mermaid <workplace> --base /tmp/before.json` (added activities green, changed ones amber), and `mermaid /tmp/before.json` for the before diagram.

## Changing a station for one plant

When a request applies to one plant only ("Plant B skips the visual check, every other plant keeps the common release"), do not edit the base station. Add an overlay; the pull request touches files under `config/stations/plants/` and nothing else.

1. Write `config/stations/plants/<plant>/<workplace>.json` (plant folders are lower-case, for example `plant-b`): name the activities to remove, insert or change by id, and say why in `note`. The folder's README lists every key.
2. If a step is removed or added, copy `config/simulation/<workplace>.json` to `config/stations/plants/<plant>/simulation/<workplace>.json` and fix the expected steps there; leave the base simulation as it is.
3. Validate and replay: `dotnet run --project tools/StationTerminal.StationCheck -- validate --replay --station <workplace> --plant <plant>`. It replays the base station and the plant's station one after the other. Then run it once without `--station` and `--plant`.
4. Draw both for the pull request: `mermaid <workplace>` (the base release, unchanged at every other plant) and `mermaid <workplace> --plant <plant> --base config/stations/base/<workplace>.json` (the plant, with removed activities listed).

A new activity type is a code change: a catalog file in `config/catalog/`, a handler in `src/StationTerminal.Workflow/Runtime/ActivityHandlers.cs`, the screen in `src/StationTerminal.Terminal/`, and tests.

## Build and run

Use the .NET 8 SDK (`global.json`). The net462 projects build on Linux and macOS too, through the `Microsoft.NETFramework.ReferenceAssemblies` package; running them needs Windows.

```bash
dotnet build StationTerminal.sln                                        # whole solution, WPF included
dotnet run --project tools/StationTerminal.StationCheck -- validate --replay
dotnet run --project tools/StationTerminal.StationCheck -- mermaid OP9000
```

On Windows:

```powershell
src\StationTerminal.Terminal\bin\Debug\net462\StationTerminal.Terminal.exe --workplace OP9000          # demo mode: simulated orders and PLC
src\StationTerminal.Terminal\bin\Debug\net462\StationTerminal.Terminal.exe --screenshots C:\temp\shots # replays OP9000 and OP9100, saves PNGs
src\StationTerminal.WorkflowServer\bin\Debug\net462\StationTerminal.WorkflowServer.exe --replay        # same replay on Workflow Foundation
```

With servers: start `StationTerminal.DeviceServer.exe` (net.tcp port 8701) and `StationTerminal.WorkflowServer.exe [--sql <connection string>]` (port 8702), then the terminal with `--server localhost --worker B-1001`.

## Tests

```bash
dotnet test tests/StationTerminal.Workflow.Tests     # net8.0, any OS, a few seconds
dotnet test StationTerminal.sln                      # Windows: adds the net462 server tests
```

- The SQL Server tests run only when `STATION_TERMINAL_TEST_SQL` holds a server connection string (for example `Server=(localdb)\MSSQLLocalDB;Integrated Security=true`); they create and drop their own database. Without it they are skipped.
- Tests use the in-memory repository and the simulated PLC; no test needs a real PLC.
- New behavior ships with tests. Every station change ships with simulated cycles that cover it.

## CI

`.github/workflows/ci.yml` runs on pull requests and on pushes to `main`:

- **build** (Windows): restore and build the whole solution, WPF terminal included, then run the terminal's screenshot tour and upload the PNGs as the artifact `terminal-screenshots`.
- **unit-tests** (Windows): all tests, the net462 server tests included, with SQL Server LocalDB; then the simulated cycles on Workflow Foundation.
- **protected-paths** (Linux): fails a pull request that touches a protected path, unless it has the label `protected-paths-approved`. On a push to `main`, the label of the merged pull request counts.
- **config-validation** (Linux): the net8.0 tests and `stationcheck validate --replay`, which covers every plant overlay. For each changed station file, the job summary shows its Mermaid diagram with the changes highlighted; for each changed plant overlay, the base station and the plant's station side by side.

## Releases and rollback

- **Release**: push a tag `vX.Y.Z` on a commit of `main` whose CI passed. `.github/workflows/release.yml` builds the solution on Windows, packages the terminal, both servers, `stationcheck` and `config/` as `station-terminal-vX.Y.Z.zip` (`deploy/package.sh`), checks every plant's configuration, publishes a GitHub Release with the package, then installs it ring by ring: `test-station`, `pilot-plant`, `all-plants` (plants per ring in `deploy/rings.json`). Each ring is a GitHub environment and waits for a reviewer.
- **Rollback**: run `.github/workflows/rollback.yml` from `main` with the version to go back to (empty: the release before the newest), the rings, and a reason.
- Installing is simulated: each plant gets a folder with its configuration from `stationcheck export --plant <plant>`, and every simulated cycle is replayed there (`deploy/stage-plant.sh`). A plant with overlays must be in `deploy/rings.json`, or packaging fails.
- Agents do not push release tags or run the rollback unless the human asks.

## Intake: issues, specs and pull requests

- Plant requests arrive as issues labelled `plant-request`; a request that only changes station files also gets `configuration`. Bugs carry `bug`. Triaged issues get `triaged`; issues that need a decision from the requester get `needs-info`.
- A request is written as **Today / Goal / Leave as is**, for example: "Today: at OP9100 the operator releases the seat without a check. Goal: a visual check for leather seats. Leave the code as is: change only the station's configuration."
- A spec restates the request as the problem, who it is for (process engineer, operator, quality), and how we will know it worked, and names the files that will change and the protected paths that will not.
- A pull request description says what changed, what stays untouched (always the protected paths; for configuration requests, all code), the tests run, how to try it, and how to roll it back. A station change shows the workflow before and after as Mermaid diagrams. Link the issue with `Closes #<n>`.
- Branches: `droid/<short-slug>`. Commits: Conventional Commits (`feat:`, `fix:`, `test:`, `docs:`, `chore:`, `ci:`).
- The default branch is `main`.
