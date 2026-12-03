# Seed storage pilot (branch only)

**Do not roll this branch into the persistent world solely to create new plants.**
The most recent public r24 scene had 281 plants, none above the standing-mass
threshold of 0.85. More importantly, the free sites in a fine grid were close
to the heat source and remained net-negative under full root uptake. This is a
habitat constraint, not a bug that should spawn plants by fiat.

In this pilot, plants partition up to 18% of positive post-maintenance growth
into a bounded seed budget. Allocation never draws standing tissue under 0.76;
it cannot occur when net growth is negative. The 0.24 budget is paid only for a
successful seed. An out-of-bounds or crowded attempt keeps the budget for a future
attempt. Declining plants can still exhaust their tissue; an unused seed budget
then goes to the existing soil ledger. Disabling the feature reincorporates stored
mass into living tissue where there is room, with the excess going to soil.
The browser's faint pink glow indicates a reserve above 0.1875, not a birth.

## Bounded measurements

The diagnostic was reconstructed from a public live frame, not from the original
server save: same positions, measured foliage/moth mass, trial r24 metabolism,
estimated soil, same clocks and random sequence in each comparison. Test starts
use the same 544 moths. A controlled comparison created six vacancies in cooler
outer regions **only in the disposable fixture**. The production world was not
edited to introduce those gaps.

| Fixture at step 3,500 | New flora seedlings | Live plants | Moths | Transfers |
| --- | ---: | ---: | ---: | ---: |
| Six vacancies, usual rules | 0 | 283 | 505 | 180,684 |
| Six vacancies, 18% storage at 0.76 | 3 | 285 | 501 | 173,466 |

On the unmodified crowded frame, the 0.76 profile accumulated reserves but
produced no additional seedlings even after 4,500 steps. The more aggressive
0.70 minimum at 12% created 219 fully provisioned plants and 19,707
crowding rejections by step 3,500, still zero seedlings. Do not equate many
stored seeds with more vegetation.

Tests cover exact expenditure, failed-site conservation, return of stored matter,
descriptor glow, and exact checkpoint continuation. Next comparison should use
naturally opened viable vacancies and verify the 200-step survivor cohort
instead of tuning the global heat or forcing germination.
