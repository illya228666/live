# Spatial competition: first iteration

**Hypothesis:** an adult crown should inhibit a nearby seedling more than the seedling inhibits it, while an isolated plant should keep its old growth rate. Together with local mineral uptake and inherited seed dispersal, this can make occupied interiors and expanding edges behave differently without creating explicit territories.

- Plants sample every neighbor from the same pre-growth snapshot. Shade is `sum(clamp(biomass, 0, 1) × (1 − distance² / radius²))` within the existing local radius, excluding the plant itself. The growth multiplier is `1 / (1 + strength × shade)` after transition; temperature, maintenance and mineral uptake still act independently. This is a light attenuation proxy, not a mass ledger or a new water cycle.
- The published module interpolates from the prior crowding law over 180 simulated seconds. Neither module activation nor the map adds or moves organisms, injects resources, or changes the existing population ceiling. The transition itself survives checkpoint/reopen. The local index also supplies seed-spacing and habitat diagnostic queries.
- **Vegetation** maps live biomass per 100 world-area units on a fixed scale. **Shade** highlights only measured light loss at existing plants. A blank patch is not evidence that the site has been sampled.

The focused checks compare nearby seedlings and adults with an unchanged isolated plant, and require consistent continuation after activation. Read the live density alongside minerals and moisture before attributing a new gap or front to shade. A short replay can validate the rules, not establish long-term ecological outcomes; leave map size unchanged until the first live comparison.
