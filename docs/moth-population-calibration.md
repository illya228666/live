# Moth population calibration

Tune the marginal cost of a moth, not the stock of shared soil nutrients or the
plant pickup/delivery rules. The production pollination package spends 0.00125
reserve per simulated second (previously 0.001), regardless of whether a moth rests
or flies. Individual state and the population at package activation are unchanged.
The flight cost, size of pickup and reproductive threshold are unchanged.
Old manifests with no explicit setting keep consuming 0.001 per simulated second.

A bounded comparison reconstructed plant biomass, moth reserve/cargo and positions
from the public r23 scene (575 moths, 281 plants). It ran the Garden systems with
the same initial state in each trial and an adequately supplied soil grid.
It is not a replay of the server checkpoint: exact timers, underground stocks
and random state are not available in the public scene.

| Maintenance/sec | Moths at step 2,000 | Births | Deaths | Deliveries to plants |
| --- | ---: | ---: | ---: | ---: |
| 0.001 | 572 | 465 | 468 | 96,091 |
| 0.00115 | 539 | 136 | 172 | 98,628 |
| **0.00125** | **504** | **70** | **141** | **102,361** |
| 0.0013 | 481 | 9 | 103 | 101,890 |
| 0.0014 | 450 | 2 | 127 | 95,946 |
| 0.0018 | 357 | 0 | 218 | 72,328 |

0.00125 is a first calibration, not a population target. Stronger interventions
look less crowded but nearly suspend births in this scenario. Validate on the
existing session with births, deaths and deliveries per world step across
consecutive windows, and track plant count as a cross-module side effect.

A separate flight-only check doubled the cost per unit from 0.0001 to 0.0002:
488 moths, 24 births, and 102,449 deliveries at step 2,000. It reduced
recruitment more than the chosen maintenance adjustment for a similar effect
on density. Increasing it to 0.00035 stopped births in that check.
