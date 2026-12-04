# Water cycle

A standalone, hot-loadable weather module. A front crosses the world and deposits
water through a smooth, bounded footprint. Sunless background evaporation
recovers water from every cell, and temperature emitters increase evaporation
locally. There are 36 cells and a shared atmospheric reservoir. Soil saturation
leaves excess rain in the atmosphere; no precipitation or evaporation is a mass
source. The only water injection is one documented stock on first installation.
Phase, water and counters persist through a checkpoint without refilling.

The existing browser scene displays a bright cyan streak layer proportional to
actual rainfall, plus a blue ground wake proportional to stored moisture.
Neither wet ground nor the front advertises an animal-perception component.
The module observes heat when an emitter exists and also runs without one.
Plant growth, territory, pollination and seed rules do not consume water yet;
this release establishes the environmental field before coupling it to flora.

Check the live API keys water-cycle:rainRate, water-cycle:wetCells and
water-cycle:waterBalanceError. A valid long-run residual is near zero.
Locally verified a conserved mass budget for 720 steps, thermal drying,
exact reload, and existing World Only checkpoint continuation for 1000 steps.
