# Plant overlays (not in use yet)

Every plant runs the same base release: the station files in `config/stations/base/`. A plant that
needs a station to behave differently will get an **overlay** here instead of a copy of the base
file, so a fix to the base reaches every plant and each plant's difference stays small and reviewable.

Planned layout:

```text
config/stations/plants/
  <plant>/                 one folder per plant, for example plant-b
    <workplace>.json       changes to that plant's copy of config/stations/base/<workplace>.json
```

An overlay will list changes by activity id, for example remove an activity, add one after a given
id, or change parameters. CI will validate each plant's merged result against the catalog and
replay the station's simulated cycles for that plant.

Until overlays are implemented, the validation tool rejects any `.json` file in this folder, so
nothing here can change a station without the check failing.
