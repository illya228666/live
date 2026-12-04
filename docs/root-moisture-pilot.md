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

## Projection and control switch (1.4.1)

The independent showWetRootUptake setting can show real uptake in wet sites
even if moistureUptakeStrength is zero. It does not change mineral demand.
The visual field is initialized to zero on activation, normal registration,
and heritable births. If the visual is declared but switched off, it still
receives an explicit zero instead of falling back to the renderer's opaque
default. Local public projection: all 285 existing plants started dark; after
sampling, 79 of 286 had visible glow. The actual web viewer rendered the
snapshot and displayed its legend at both desktop and mobile widths.

## Paired replay with moths

Plants and moths were reconstructed from the public r27 scene at age 5,880,506
on an archived World Only checkpoint. Hidden traits, timings and soil layout
are not in the scene. The mineral starting stock was spread uniformly at
either the observed total or 10% of it; the two scenarios have distinct
warm-ups. Each pair used the same saved post-warm-up state, ran 3,000 steps
and differed only by enabling the 10% moisture modifier (1.4.0 physics,
unchanged by the 1.4.1 glow fix).

| Initial mineral stock | Moths, start | Moths, control / pilot | Fertilizations during replay, control / pilot | Plants, control / pilot |
| --- | ---: | ---: | ---: | ---: |
| Observed total | 493 | 498 / 489 | 156,185 / 151,452 | 290 / 291 |
| 10% of observed total | 508 | 546 / 492 | 156,771 / 151,242 | 290 / 291 |

Pollination was down 3.0% and 3.5%, respectively, with essentially unchanged
plant counts. Root uptake was approximately 2% lower in each condition. Keep
the uptake modifier off master: the current replay does not show enough
benefit to justify perturbing the moth ecology. These are exploratory
trajectories, not a population forecast. If the visual goes forward alone,
set moistureUptakeStrength to 0 and keep showWetRootUptake enabled.
