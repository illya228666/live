# Pilot: local moisture and mineral uptake

Flora optionally reads the latest available water-cycle soil grid and bilinearly
interpolates stored wetness at each plant. Zero strength, missing soil or missing
weather leaves the old uptake rule intact. There is no required weather package
or cross-module scheduler order.

Only potential mineral uptake changes, linearly by up to 10% at either extreme
with neutral wetness at 0.5. Demand still cannot exceed biomass headroom; roots
sharing a cell still share its finite mineral stock. No direct biomass bonus,
rain-induced spawn, change to seed placement, or use of water stock by flora.
Habitat diagnostics calculate their full-supply limit from the same modifier.

In the browser, a cyan root glow is proportional to actual mineral uptake
weighted by wetness above neutral. It is not a claim that the plant grew
faster or that all observed uptake came from the rain.

Pilot only: test against the same saved world, comparing mineral uptake, plant
biomass and surviving cohorts. Do not advance to the live branch based on a
visual effect alone.

## First paired run (4,000 steps)

An archived World Only checkpoint was advanced with identical weather, once
with the prior flora and once with the pilot. Both finished with 238 plants.
Root uptake increased from 707.277 to 710.030; final biomass changed from
218.732 to 218.980. Completed 200-step cohort survival was 305/497 versus
317/498. These are exploratory outputs from one deterministic trajectory,
not independent replicates or evidence of improved population health.
The fixture has no moths, so this run cannot establish pollination effects.
Up to 50 plants at the sampled times emitted nontrivial wet-root intensity;
peak absolute water residual was 1.8e-14.
