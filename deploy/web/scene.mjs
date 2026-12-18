export const POLL_MS = 250;

export function branchStyle(id) {
  const colors = ["#9be5d2", "#f6ad85", "#d0b1fa", "#f3d37e", "#8dc1ff", "#ef9fca"];
  const value = Number(id) - 1;
  return { color: value < colors.length ? colors[value] :
    "hsl(" + ((value * 137.508) % 360).toFixed(2) + " 75% 72%)", shape: Math.floor(value / colors.length) % 4 };
}

const marker = Object.freeze({
  key: "", visible: true, layer: 0, scale: 1, rotation: 0, alpha: 1,
  color: "#9db5ab", primitive: "disc", label: "Другие объекты",
});

export function visibleAppearances(entity) {
  const styles = entity.appearance.length ? entity.appearance : [marker];
  return styles.filter(style => style.visible && style.scale > 0 && style.alpha > 0);
}

// An entity can have several layers (body, cargo glow, etc.). Count it once per label.
export function legendCensus(visibleLayersByEntity) {
  const entries = new Map();
  for (const appearances of visibleLayersByEntity) {
    const labels = new Set();
    for (const { label, color } of appearances) {
      if (!label || labels.has(label)) continue;
      labels.add(label);
      const current = entries.get(label);
      entries.set(label, { color: current?.color ?? color, count: (current?.count ?? 0) + 1 });
    }
  }
  return entries;
}

export function focusOpacity(appearances, focus) {
  return !focus || appearances.some(style => style.label === focus) ? 1 : .15;
}

export function compatible(previous, next) {
  return previous && previous.sessionId === next.sessionId && previous.epoch === next.epoch
    && previous.revision === next.revision && next.sequence > previous.sequence
    && next.age >= previous.age && previous.width === next.width && previous.height === next.height;
}

export function position(entity, before, progress, limit) {
  if (!before || Math.hypot(entity.x - before.x, entity.y - before.y) > limit) return entity;
  return { ...entity, x: before.x + (entity.x - before.x) * progress,
    y: before.y + (entity.y - before.y) * progress };
}

export function rotation(from, to, progress) {
  if (from === undefined) return to;
  const angle = to - from;
  return from + Math.atan2(Math.sin(angle), Math.cos(angle)) * progress;
}

const hexColor = /^#[0-9a-f]{6}$/i;

export function mapLayers(scene) {
  const valid = new Map();
  for (const layer of Array.isArray(scene?.mapLayers) ? scene.mapLayers.slice(0, 24) : []) {
    if (!layer || !/^[a-z][a-z0-9-]{0,40}$/.test(layer.id) || layer.id === "world" || valid.has(layer.id) ||
        typeof layer.label !== "string" || typeof layer.description !== "string" || typeof layer.unit !== "string" ||
        !hexColor.test(layer.color) || !Number.isFinite(layer.minimum) || !Number.isFinite(layer.maximum) ||
        layer.maximum <= layer.minimum) continue;
    const grid = layer.grid;
    if (grid && Number.isInteger(grid.columns) && Number.isInteger(grid.rows) && grid.columns > 0 && grid.rows > 0 &&
        grid.columns <= 64 && grid.rows <= 64 && Array.isArray(grid.values) && grid.values.length === grid.columns * grid.rows &&
        grid.values.every(Number.isFinite)) {
      valid.set(layer.id, { ...layer, grid, markers: null });
    } else if (Array.isArray(layer.markers)) {
      const markers = layer.markers.filter(marker => marker && typeof marker.entityId === "string" &&
        hexColor.test(marker.color) && Number.isFinite(marker.value) && marker.value > 0 &&
        Number.isFinite(marker.opacity) && marker.opacity > 0);
      valid.set(layer.id, { ...layer, grid: null, markers });
    }
  }
  return valid;
}

export function intensity(value, layer) {
  return Math.max(0, Math.min(1, (value - layer.minimum) / (layer.maximum - layer.minimum)));
}
