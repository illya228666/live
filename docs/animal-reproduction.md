# Paired animal reproduction

`ArtificialLife.Modules.Reproduction` is a reusable logic assembly, not an
installed species or a system that scans the world. The species calls
`PairedReproduction.Advance` with its own living population, eligibility,
reproductive roles, partner preference, contact ranges and birth callbacks.
The library takes one eligibility snapshot, matches reciprocal choices with
stable tie-breaking, and processes due births or conceptions in species order.
It does not own save data, create entities, read terrain or consume randomness.

The boar adapter in `Garden/BoarLifecycle.cs` owns the energy budget,
gestation duration, litter size and inheritance, movement, nursing and
newborn creation. It keeps existing `grazing.boar-life` keys, timers and
random streams. The host still loads the `grazing` package; the packager
includes and hashes the new DLL beside the existing plugin. The release
fingerprint covers the shared source so edits invalidate consuming packages.

Another paired species calls the same engine for its own population and
supplies its own conception and birth handlers. Moths reproduce from one
parent's reserve; they do not call the paired engine.
