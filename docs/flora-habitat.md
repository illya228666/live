# Flora habitat diagnostics

The live flora manifest opts into snapshot-only habitat metrics. The metrics take
no part in simulation execution and never call RNG.

- `flora:seedMaturePlants` counts plants whose standing biomass reaches the
  existing 0.85 threshold. It does not assert that their seed timer is ready.
- `flora:maxPlantBiomass` is the maximum observed mass in the same frame.
- `flora:openHabitatSamples` counts centers of a 32×32 lattice that satisfy the
  real minimum plant spacing, out of `flora:habitatSamples`.
- `flora:viableOpenHabitatAtFullUptake` counts open samples with positive
  initial net growth at configured maximum soil uptake. It is an upper-bound
  diagnostic, not a seedling survival forecast or a measurement of actual uptake.
- `flora:heatBlockedOpenHabitatAtFullUptake` counts open samples that fail
  that upper bound with the actual heat emitters but pass if heat is set to zero.
  The same heat, crowding and spacing parameters feed the runtime flora rule.

Observation can miss gaps smaller than a lattice cell. The diagnostic does not
test whether any adult can send a seed to those cells. On an archived World Only
checkpoint, a release candidate produced exactly the same world-state bytes
as the original after 1,000 steps while the new metrics were read every 20.
