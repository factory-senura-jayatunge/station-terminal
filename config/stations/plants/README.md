# Plant overlays

Every plant runs the same base release: the station files in `config/stations/base/`. When one plant
needs a station to behave differently, it gets an **overlay** here instead of a copy of the base
file. A fix to the base still reaches every plant, and each plant's difference stays small and
reviewable. A plant without a folder here runs the base release unchanged.

```text
config/stations/plants/
  <plant>/                       one folder per plant, for example plant-b
    <workplace>.json             how this plant's copy of config/stations/base/<workplace>.json differs
    simulation/<workplace>.json  this plant's simulated cycles, when the base ones no longer fit
```

## Writing an overlay

An overlay names activities by their `id` in the base station. Every key except `workplace` and
`note` is optional:

```json
{
  "workplace": "OP9100",
  "note": "Why this plant differs, in one sentence, with the request it came from",
  "line": "Front seats, line 3",
  "remove": ["order-detail"],
  "insert": [
    { "after": "scan-continue", "activity": { "id": "scan-cover", "type": "ScanContinue", "parameters": { "continueCode": "COVER" } } }
  ],
  "parameters": { "scan-continue": { "continueCode": "WEITER", "prompt": null } },
  "when": { "visual-check": { "partsGroup": ["1563_FSR", "1564_FSR"] } },
  "plcTags": { "Release": "coil:201" }
}
```

| Key | What it does |
|---|---|
| `line` | Replaces the station's line text. |
| `remove` | Removes these activities (a container with everything in it). |
| `insert` | Adds an activity `after` or `before` an id, written as in a station file. |
| `parameters` | Sets parameters of an activity; `null` goes back to the catalog default. |
| `when` | Replaces an activity's condition; `null` makes it run for every parts group. |
| `plcTags` | Adds or changes PLC tag addresses; `null` removes a tag. |

They apply in this order: `line`, `remove`, `parameters`, `when`, `insert`, `plcTags`. The base
station's `revision` is kept, so a plant's station is always "base revision N plus this overlay".

## Simulated cycles

The plant's station is replayed with `simulation/<workplace>.json` from the plant folder if it
exists, otherwise with the base station's cycles from `config/simulation/`. When an overlay removes
or adds a step, the base cycles no longer fit and validation says so: copy the base file into the
plant's `simulation/` folder and change the expected steps.

## Checking

```bash
dotnet run --project tools/StationTerminal.StationCheck -- validate --replay --plant plant-b --station OP9100
dotnet run --project tools/StationTerminal.StationCheck -- mermaid OP9100 --plant plant-b --base config/stations/base/OP9100.json
dotnet run --project tools/StationTerminal.StationCheck -- export --plant plant-b --out /tmp/plant-b
```

`validate` checks the overlay, then validates the merged station against the catalog like any
station file, and with `--replay` runs the base station's cycles and the plant's. `mermaid --plant`
draws the station as the plant runs it; with `--base` pointing at the base file, the differences are
highlighted and listed. `export` writes the configuration a plant runs (every station with the
plant's overlays applied) to a folder that the terminal and servers load with `--root`; the release
pipeline installs that folder at each plant.
