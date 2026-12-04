# Map overlays

The read-only scene API stays on schema v2. Each optional entry in
`mapLayers` declares an ID, label, description, unit, color and range,
plus either a row-major grid or entity-ID markers. The viewer builds its
controls and legend from the data. A scene with no overlays still shows the
normal map. Species focus remains independent of the selected layer.

- Minerals: exact stored soil-cell values, with a legend for the current range.
- Moisture: water-cycle cell wetness, 0 to 100 percent.
- Temperature: the ambient value plus the current oscillating emitter field,
  sampled at cell centers and smoothed for display.
- Pollination: recipient plants only, fading over 16 seconds of world time.
  The timestamp and mass are updated only on a successful deposit, not on
  pickup. Older saves have no fabricated event history.
- Biomaterial: current moth cargo and the boar's undeposited organic reserve,
  identified by turquoise and amber respectively.

To add another field, publish a grid or a list of entity markers from a new
source in `PublicMapLayers` using real snapshot data and add a projection
test. No new control or drawing method is needed for either existing shape.
The projection never feeds changes back into the simulation.

The viewer and projection ship with Host; fresh pollination markers also
need the updated pollination package. The prior color-only bloom is not
treated as a pollination event on older packages.
