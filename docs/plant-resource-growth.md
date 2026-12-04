# Plant growth from local resource budgets

In World Only, with soil and the water cycle active, gross production is the least of the light, temperature, water, mineral and tissue-capacity budgets. Light provides potential production, not mass. Soil minerals in the root reserve become new tissue one-for-one in the simulation's mass units. A hot site increases plant maintenance and water demand. Dry plants use their stored water first and lose tissue faster if maintenance water is unavailable. The older growth model remains available when the resource modules aren't active.

Roots claim from cells they reach; overlapping plants share each cell proportionally. First allocate water, then claim minerals for that attainable production and a small storage buffer. Maintenance and growth water return to atmospheric vapor; water in living plants is part of the closed water ledger. Maintenance scales with living tissue plus a basal cost, so a seedling does not pay for adult-sized tissue, but ongoing starvation is still fatal. Shed tissue and unused mineral stores return to organic soil, where the existing mineralization process acts. Seeds receive a portion of the parent's reserves; dispersal losses leave organic material at the parent. The update does not fill new reserves by fiat or change the ground grid, world size, entities, or clock.

**What limits growth** reports the tightest budget rather than terrain suitability alone. **Growth and losses** shows measured tissue changes from plant physiology; subsequent grazing is a separate process. The former habitat diagnostic assumed additive mineral growth and is not published while the integrated model is active.

Validate paired dry/wet sites, thermal and mineral limits, water and plant mineral ledgers, a checkpoint continuation, and a short comparison of the existing world before deploying. A successful short run says these rules and balances work; it does not prove that a persistent colony or front has already emerged.

## Periodic transport, bounded organisms

When a field transfers material between adjacent cells, the first and last column
and the first and last row are neighbors. Mineral diffusion is currently the only
direct cell-to-cell transport. Its periodic seams conserve stock, count in
`soil:mineralTransferred`, and do not increment the historical
`soil:mineralExported` counter. Migration does not restore material lost before
the change. The water cycle already exchanges water through a shared vapor
reservoir, and temperature is computed from emitters rather than transported
between cells. Neither behavior changes. Entity positions, movement, root reach,
sensing and dispersal still use ordinary bounded coordinates. Future field
transport should use periodic neighbors without changing entity geometry.
