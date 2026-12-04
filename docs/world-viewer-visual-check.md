# Visual check for MyPocketWorld

The map is the main view, not a dashboard behind a wall of charts. Every
visible effect should report real state: cargo glow, growth, individual movement
or another measured process. Keep decorative terrain subtle; it is not a
simulation field unless backed by data.

Before shipping a visual change, check the scene at ordinary scale with dense
moths on desktop and a phone-size viewport. Count entities, not render layers.
An organism should still be distinguishable when crowded; its optional signal
should not drown out the map. A selectable view must be reversible, work with a
keyboard and not change the simulation. Check stale or disconnected frames as
well as a running one. Use the existing module manifest for species visuals;
keep viewer behavior independent of hard-coded species names.

The browser viewer is packaged with Host. Testing a new view on a copy or opening
a preview does not require restarting or altering the live world.
