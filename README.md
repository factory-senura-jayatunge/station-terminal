# Station Terminal

Operator terminals for a seat assembly line: a demo for Tier 1 Auto, built the way their plant software is built. A WPF terminal at each workplace walks the operator through the cycle; the cycle itself is a configured workflow; a device server talks to the PLC; production data lives in SQL Server.

Nothing here is production code or data. Orders, workers, release codes and PLC addresses are made up.

## What the operator sees

The terminal shows the current activity in the middle, the station's workflow steps on the right (done, current, next), and Help and Stop on the left. A part that fails a check turns the screen red (NIO). When the PLC reports a stop, the terminal asks for a release code before the cycle goes on.

The `build` CI job replays simulated cycles on the real WPF screen and uploads screenshots as the artifact `terminal-screenshots`.

## How a station is configured

Each workplace has one file in `config/stations/base/`. OP9000 today:

```mermaid
flowchart TD
    start(["OP9000: cycle start"])
    s_scan_order["1. Scan work order<br/>ScanWorkOrder"]
    s_downtime["2. Downtime handling<br/>DowntimeHandling: Stop, release code"]
    s_order_detail["3. Show order detail<br/>ShowOrderDetail"]
    s_scan_continue["4. Scan continue<br/>ScanContinue"]
    s_release["5. Release seat<br/>ReleasePart: Release"]
    done(["Part released"])
    start --> s_scan_order
    s_scan_order --> s_downtime
    s_downtime --> s_order_detail
    s_order_detail --> s_scan_continue
    s_scan_continue --> s_release
    s_release --> done
```

| Station | What it does |
|---|---|
| OP8000 | Recliner mounting: torque checked on the PLC |
| OP9000 | Front seat left, final assembly |
| OP9100 | Front seat right, final assembly: visual check for parts group 1563_FSR |
| OP9500 | End-of-line test: heater test for heated seats, quality release by a permitted worker |

- `config/catalog/` lists the activity types (scan work order, visual check, check worker permission, release part, ...) and the parameters each accepts.
- `config/simulation/<workplace>.json` is a simulated shift for the station: orders, workers, release codes, and cycles with the steps and result each must produce.
- `config/stations/plants/` is reserved for per-plant overlays on the base files. It is empty for now.

`stationcheck` checks all of it:

```text
$ dotnet run --project tools/StationTerminal.StationCheck -- validate --replay --station OP9000
Catalog: 10 activity types in config/catalog
OK    config/stations/base/OP9000.json  OP9000 Front seat left, final assembly, revision 1, 5 steps

OP9000  Front seat left, final assembly  (revision 1)
  Cycle 1: Parts group 1563_FSL
    order WO40012345-1563_FSL, parts group 1563_FSL, logged-in worker B-1001
     1. scan-order                   Scan work order            OK       WO40012345-1563_FSL, parts group 1563_FSL
     2. downtime                     Downtime handling          OK       no stop signal
     3. order-detail                 Show order detail          OK       showed sequenceNumber, productionNumber, needsTime, partsGroup
     4. scan-continue                Scan continue              OK       continue scanned
     5. release                      Release seat               OK       Release set, PLC acknowledged on ReleaseAck
    PLC writes: Release := 1, Release := 0
    result: IO (expected IO)
  ...
PASSED: 4 stations valid, 12 simulated cycles ran as expected.
```

An unknown activity type, an unknown or missing parameter, a value out of range, a PLC tag the station does not declare, or a simulated cycle that runs different steps than expected fails the check, with the file and line.

## Projects

| Project | Target | Role |
|---|---|---|
| `src/StationTerminal.Terminal` | net462, WPF | Operator terminal |
| `src/StationTerminal.Workflow` | net462, net8.0 | Config and validation, cycle runner, activity handlers, simulation, Mermaid |
| `src/StationTerminal.WorkflowServer` | net462 | Runs the cycle on Windows Workflow Foundation; WCF terminal service |
| `src/StationTerminal.DeviceServer` | net462, net8.0 | Device server with a simulated Modbus PLC (protected); net8.0 serves the same net.tcp contract on CoreWCF |
| `src/StationTerminal.Data` | net462 | SQL Server repository, ADO.NET (protected) |
| `src/StationTerminal.Contracts` | net462, net8.0 | WCF contracts |
| `src/StationTerminal.Common` | net462, net8.0 | Shared model and interfaces |
| `tools/StationTerminal.StationCheck` | net8.0 | `stationcheck` validation and diagram tool |
| `tools/StationTerminal.Net8Readiness` | net8.0 | `net8readiness`: what blocks each project from .NET 8, effort and order |
| `tests/StationTerminal.Workflow.Tests` | net8.0 | Tests that run on any OS |
| `tests/StationTerminal.Server.Tests` | net462 | PLC, WCF, Workflow Foundation and SQL Server tests (Windows) |
| `tests/StationTerminal.DeviceServer.BehaviorTests` | net462, net8.0 | Black-box tests that pin the device server's behavior over net.tcp, for each client and server build |

## Build, run, test

```bash
dotnet build StationTerminal.sln
dotnet test tests/StationTerminal.Workflow.Tests
dotnet run --project tools/StationTerminal.StationCheck -- validate --replay
```

On Windows, `dotnet test StationTerminal.sln` runs every test, and `StationTerminal.Terminal.exe --workplace OP9000` opens the terminal in demo mode with simulated orders and a simulated PLC. See [AGENTS.md](AGENTS.md) for running with the servers, the protected paths, and how to change a station.
