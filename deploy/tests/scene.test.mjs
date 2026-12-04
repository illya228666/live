import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
import { compatible, focusOpacity, legendCensus, position, rotation, visibleAppearances } from "../web/scene.mjs";

const frame = { sessionId: "world", epoch: "worker-a", revision: 1, sequence: 5, age: 15, width: 100, height: 100 };

test("only frames in the same active generation can be interpolated", () => {
  const next = { ...frame, sequence: 6, age: 18 };
  assert.equal(compatible(frame, next), true);
  for (const changed of [{ epoch: "worker-b" }, { age: 10 }, { revision: 2 }, { sequence: 5 },
    { width: 96 }, { sessionId: "other" }]) {
    assert.equal(compatible(frame, { ...next, ...changed }), false);
  }
});

test("interpolate movement and wrap angles without drawing a teleport trail", () => {
  const before = { id: "1", x: 4, y: 12 };
  const entity = { id: "1", x: 20, y: 20 };
  assert.deepEqual(position(entity, before, .5, 25), { id: "1", x: 12, y: 16 });
  assert.equal(position(entity, before, .5, 10), entity);
  assert.ok(Math.abs(rotation(3.1, -3.1, .5) - Math.PI) < 1e-6);
});

test("an arbitrary module can supply a legend entry and hide its own appearance", () => {
  const style = { label: "Мох", color: "#38a788", visible: true, scale: 1, alpha: 1 };
  assert.deepEqual([...legendCensus([[style], [style]])], [["Мох", { color: "#38a788", count: 2 }]]);
  const hidden = visibleAppearances({ appearance: [{ ...style, visible: false }] });
  assert.equal(legendCensus([hidden]).size, 0);
  assert.equal(visibleAppearances({ appearance: [] })[0].primitive, "disc");
});

test("moth cargo adds a variable glow without replacing the moth or its legend label", () => {
  const path = new URL("../../src/ArtificialLife.Modules.Garden/package.json", import.meta.url);
  const garden = JSON.parse(readFileSync(path, "utf8"));
  const { visuals } = garden.packages.find(item => item.manifest.id === "pollination").manifest;
  const moth = visuals.find(item => item.key === "moth");
  const glow = visuals.find(item => item.key === "moth-cargo");
  const [binding] = glow.bindings;
  assert.equal(glow.component, moth.component);
  assert.equal(binding.component, moth.component);
  assert.equal(binding.field, "cargo");
  assert.equal(binding.property, "alpha");
  assert.equal(glow.browser.primitive, "glow");
  assert.equal(glow.browser.slot, undefined);
  assert.ok(glow.layer < moth.layer);
  const body = { label: moth.browser.label, color: "#" + moth.color, visible: true, scale: 1, alpha: 1 };
  const atCargo = cargo => ({ appearance: [body, { ...glow.browser, visible: true, scale: 1,
    alpha: cargo * binding.scale + (binding.offset ?? 0) }] });
  assert.deepEqual(visibleAppearances(atCargo(0)), [body]);
  assert.equal(visibleAppearances(atCargo(0.02))[1].alpha, 0.5);
  assert.equal(visibleAppearances(atCargo(0.04))[1].alpha, 1);
  assert.deepEqual([...legendCensus([atCargo(0), atCargo(0.04)].map(visibleAppearances))],
    [["Мотылёк", { color: "#" + moth.color, count: 2 }]]);
});

test("focus counts organisms, not visible layers, and keeps all layers of the focused organism", () => {
  const moth = { label: "Moth", color: "#eac6a0", visible: true, scale: 1, alpha: 1 };
  const leaf = { ...moth, label: "Plant", color: "#98cf80" };
  const glow = { ...moth, label: "", primitive: "glow" };
  const a = { appearance: [moth, glow, moth] };
  const b = { appearance: [moth, { ...leaf, visible: false }] };
  const c = { appearance: [leaf] };
  const census = legendCensus([a, b, c].map(visibleAppearances));
  assert.deepEqual([...census], [
    ["Moth", { color: "#eac6a0", count: 2 }],
    ["Plant", { color: "#98cf80", count: 1 }],
  ]);
  assert.equal(focusOpacity(visibleAppearances(a), "Moth"), 1);
  assert.equal(focusOpacity(visibleAppearances(c), "Moth"), .15);
  assert.equal(focusOpacity(visibleAppearances(b), "Plant"), .15);
  assert.equal(focusOpacity(visibleAppearances(c), ""), 1);
});

test("ground glow follows actual grazing nutrient return, not the animal's presence", () => {
  const path = new URL("../../src/ArtificialLife.Modules.Garden/package.json", import.meta.url);
  const garden = JSON.parse(readFileSync(path, "utf8"));
  const { visuals } = garden.packages.find(item => item.manifest.id === "grazing").manifest;
  const glow = visuals.find(item => item.key === "nutrient-return");
  assert.equal(glow.browser.primitive, "glow");
  assert.equal(glow.browser.label, undefined);
  assert.ok(glow.layer < visuals.find(item => item.key === "grazer").layer);
  assert.deepEqual(glow.bindings.map(binding => [binding.property, binding.component, binding.field]),
    [["alpha", "grazing.animal", "soilReturnPerSecond"]]);
});

test("map layer catalogue accepts future keys and ignores missing or malformed data", async () => {
  const { mapLayers, intensity } = await import("../web/scene.mjs");
  const description = { label: "Future field", description: "A measure", color: "#b9e8a7", minimum: 0, maximum: 10, unit: "%" };
  const future = { ...description, id: "future-field", grid: { columns: 2, rows: 1, values: [0, 10] } };
  const bad = { ...description, id: "bad-grid", grid: { columns: 3, rows: 2, values: [5] } };
  const empty = { ...description, id: "event-layer", markers: [null, { entityId: "4", color: "#xxxxxx", value: 1, opacity: 1 }] };
  assert.deepEqual([...mapLayers({ mapLayers: [null, future, bad, empty] }).keys()], ["future-field", "event-layer"]);
  assert.deepEqual(mapLayers({ mapLayers: [empty] }).get("event-layer").markers, []);
  assert.equal(mapLayers({ schemaVersion: 2 }).size, 0);
  assert.deepEqual([-2, 5, 20].map(v => intensity(v, future)), [0, .5, 1]);
});
