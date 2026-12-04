# Recruitment diagnostics

This observes, but does not change, seed formation, landing or growth.
For each open cell center in the existing 32 x 32 habitat grid it distinguishes:

1. There is a mature parent whose seed radius includes this position.
2. That parent's interval has elapsed and the current population is below
   the actual Flora cap (including an inherited cap).
3. Gross growth could exceed maintenance here at maximum mineral uptake.

The annulus uses the same inherited trait and min/max distances as live
dispersal, not just a distance cap. Multiplying these counts does not
estimate birth probability: a grid cell is one sample and the adult clock
can change before the next update. Empty hot sites are not necessarily
habitable. minCoolingForHeatBlockedSite is a lower bound in heat units for
the easiest heat-blocked open sample, not the measured cooling or a
promised survival rate. Zero means no heat-blocked sample (or a zero-margin
case). These metrics don't run inside physics or draw markers.

An upgrade that does not change the competition target and duration now
preserves the ongoing ramp rather than restarting its clock.

## Paired replay

From the same saved lower-density test world, 50 metric snapshots over
1,000 steps matched on every previous metric, with exact final serialized
world state except the module revision. The added observations showed:

- 62 open cell centers; at least 7.99 heat units of relief were needed even
  at the least severe heat-blocked, best-case sample.
- No mature parent and therefore no ready parent reaching those sites.
- The configured population cap was not active in this replay.

The live r30 check separately saw 54 open cell centers, all heat blocked,
and no mature parent at the time of those measurements. The earlier
rain-refugia pilot offered up to 6 units of relief, so its lack of
recruitment was not evidence that seed travel distance was too short.
