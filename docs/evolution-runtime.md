# Evolution in World Only

The `evolution` package is a runtime module. It provides `IEvolution` through the Core service registry. Organism packages call it at reproduction and keep ownership of timing, parenting, feeding, and resource accounting. The Garden packages use the same service for seed formation, boar conception, and moth reproduction.

## Extension contracts

- Register physical descriptions with `ModuleBuilder.PhysicalParts`. A part can have support, lift, surface, absorption, hook and fibre properties. A specialized donated part can set `Natural: false`, excluding its direct appearance from natural addition.
- `Genome` contains paired numerical variants, structural variants and their attachments. The evolution service generates the offspring once, and `Birth` assigns the branch and writes the genome. Boars persist the result until delivery. A lost pregnancy retains its mutation events.
- `Develop` uses current mass and available energy. Recovered tissue is local to the source, resources cross connections in one simultaneous transport phase, and the species subtracts the reported costs. Physical effects read developed parts.
- `IPopulationResolver` can replace the fixed region rule. The current rule groups live individuals by species, branch and grid cell.
- `ModuleBuilder.MutationInfluences` lets environmental modules supply local factors. The temperature and water modules provide temperature and humidity influences.

## Intervention

A package can register an `EvolutionIntervention` via `ModuleBuilder.Interventions`. The same command format is supported in the evolution package's `interventions` settings array. A command has a unique `Id`, mode, part key, optional species/branch and recipient IDs, size and supplied material.

Supported modes are `individual`, `next-offspring`, `group`, `subspecies`, `species` and `founder`. The founder command also specifies world coordinates. Species keys currently are `Растение`, `Кабан` and `Мотылёк`. The command runs during `RuntimeSession.Step`, records its completion, creates a heritable part and accounts for supplied material in the species' ledger. Subsequent transmission is ordinary inheritance.

## Observation and archive

Evolution history contains sequential mutation, branch, intervention and aggregate population events. Checkpoints store history in separately checksummed segments, with a sequence index in `world.json`. The active runtime retains the complete journal in memory. Long archive retention and performance should be measured in a sustained run.

The browser receives visible body geometry, branch IDs, population counts and the history version in `/api/scene`. The history itself is available through separate paginated requests. The browser has a branch overlay, a chronological lineage graph and filters over the archive. The public projection contains no individual ancestry records.

## Fresh deployment

The first evolution release rebuilds Core, the Host and the package catalogue as one set. The CI smoke test starts a new world and opens its own checkpoint.

Follow [MyPocketWorld operations](../deploy/README.md) for staging the Host. For this release, stop `live-reconcile.timer`, `live-reconcile.path` and `live-world.service` on the deployment guest. Move the stopped world directory aside and install the new release into a fresh world directory via bootstrap. Update the deployed Python origin together with the Host/browser release. Resume the services and verify the new session, increasing age, the `evolution` package, `/api/scene` and history queries. The previous checkpoint format is outside this rollout.

Mutation rates, branch thresholds, region dimensions, and growth/transport settings are initial parameters. A short reproduction scenario verifies the mechanics. A sustained free simulation is necessary to assess the persistence of all three populations.
