# Lower-density ecology, without a population cap

Flowers compete for light locally. Flora 1.5 increases the configured
competition radius from 7 to 8, not the minimum distance a seed needs to
land. Mature donors become less common in crowded patches, so fewer moths can
live there. Isolated plants have the same default growth and maintenance.
Pollination mechanics, moth costs, water, and mineral budgets are unchanged.
No existing entity is removed at activation. The migration starts with the
previous radius and approaches the target over 375 simulated seconds. State
includes the starting age and radius, so a hot activation or checkpoint
reload does not restart the transition.

The habitat report reads the effective radius. Open sites are geometric,
not automatically habitable; a hot clearing can still be unsuitable.
Historical defaults remain the defaults for other flora configurations.

## Matched reconstruction

Captured the public map and metrics at age 5,901,911 of r27. Reconstructed
plant positions, biomass, moth positions, reserve and carried mass from
appearance; used an archived checkpoint for hidden state and a uniform
initial soil mineral stock matching the observed total. Existing mature
plants were marked as food so the legacy bootstrap could not inject extra
colonies. Both sides shared the same warm-up checkpoint. Hidden traits and
weather phase were not recovered from production.

Abrupt comparison after 2,500 steps:

| Radius / seed spacing | Plants | Moths | Successful transfers |
| --- | ---: | ---: | ---: |
| 7.0 / 5.0 (control) | 282 | 488 | 131,571 |
| 7.5 / 5.2 | 279 | 418 | 105,589 |
| 8.0 / 5.0 | 273 | 375 | 92,249 |
| 8.5 / 5.0 | 269 | 342 | 80,125 |

The larger settings make more room but reduce successful contacts. The
middle target keeps more activity than 8.5 while making the scene less
crowded. It does not fix seedling recovery on its own: none of these
conditions had a natural birth of a new plant over those 2,500 steps.

With the 375-second transition, the matched run at step 2,500 had 273
plants, 363 moths and 93,893 successful transfers. The same-age control had
282 plants, 488 moths and 131,571 transfers. At step 3,000 the candidate
still had 273 plants and 377 moths, with 14 births and zero deaths in the
last 500 steps. The early adjustment did include mortalities; it was not
an imposed count or a removal on migration. Open samples reached 62 out of
1,024; these are not confirmed seedling sites. The active transition
resumed byte-for-byte for 90 steps after a save at step 200.
