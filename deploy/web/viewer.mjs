import { branchStyle, compatible, focusOpacity, intensity, legendCensus, mapLayers, POLL_MS, position, rotation, visibleAppearances } from "./scene.mjs";

const canvas = document.querySelector("#world");
const context = canvas.getContext("2d");
const connection = document.querySelector("#connection");
const label = document.querySelector("#connection-label");
const empty = document.querySelector("#empty");
const age = document.querySelector("#age");
const count = document.querySelector("#count");
const legend = document.querySelector("#legend");
const last = document.querySelector("#last-observation");
const focusReset = document.querySelector("#focus-reset");
const focusNote = document.querySelector("#focus-note");
const numbers = new Intl.NumberFormat("ru");
const time = new Intl.DateTimeFormat("ru", { timeStyle: "medium" });
const reducedMotion = matchMedia("(prefers-reduced-motion: reduce)");
const sprites = new Map();
const ground = document.createElement("canvas");
const groundContext = ground.getContext("2d");
let frame;
let previous = new Map();
let started = 0;
let duration = POLL_MS;
let failures = 0;
let scheduled = 0;
let pending = false;
let surface = { width: 0, height: 0 };
let groundSize = "";
const legendNodes = new Map();
let focus = "";
let legendSerial = 0;
let appearancesById = new Map();
const modes = document.querySelector("#map-modes");
const layerKey = document.querySelector("#layer-key");
const layerTitle = document.querySelector("#layer-title");
const layerDescription = document.querySelector("#layer-description");
const layerScale = document.querySelector("#layer-scale");
const layerRange = document.querySelector("#layer-range");
const layerEmpty = document.querySelector("#layer-empty");
const tileCanvas = document.createElement("canvas");
const tile = tileCanvas.getContext("2d");
const rangeNumbers = new Intl.NumberFormat("ru", { maximumFractionDigits: 2 });
const traitNumbers = new Intl.NumberFormat("ru", { maximumFractionDigits: 5 });
const traitNames = {
  fertility: "Плодовитость", search: "Дальность поиска", dispersal: "Расселение",
  "wing.area": "Площадь крыльев", "food.allocation": "Доля пищи",
  "growth.recycling": "Переработка тканей", "growth.redistribution": "Перераспределение",
  "mutation.stability": "Устойчивость наследования", "parent.investment": "Вклад родителя",
  stem: "Стебель", root: "Корень", leaf: "Лист", leg: "Опора", wing: "Крыло",
  hook: "Крючок", fibre: "Волокно", "animal-body": "Туловище", "insect-body": "Тело", living: "Живые"
};
function traitLabel(key) {
  if (!key) return "";
  const [property, part] = key.split(":");
  if (part) {
    const operation = { "part.add": "Добавление", "part.remove": "Утрата", "part.copy": "Копирование",
      "part.size": "Размер", "part.connection": "Проводимость", "part.attachment": "Крепление", gift: "Дар" };
    return (operation[property] ?? property) + " · " + (traitNames[part] ?? part);
  }
  const copy = key.match(/\.copy([12])$/);
  if (copy) return (traitNames[key.slice(0, -6)] ?? key.slice(0, -6)) + " (копия " + copy[1] + ")";
  return traitNames[key] ?? key;
}
const worldMode = { id: "world", label: "Мир", color: "#b7dca7" };
const modeButtons = new Map();
let selected = "world";
let layers = new Map();
let paintedGrid = null;
let layerMarkers = new Map();
let evolutionOverlay = false;
let selectedBranch = null;
let evolutionVersion = "";
let evolutionCount = 0;
let branchRequest = 0;
let eventRequest = 0;
let historyOffset = 0;
let historyCursor = 0;
let historyPrevious = [];
let historyNext = null;
let historyThrough = 0;
let branchRecords = [];
const evolutionPanel = document.querySelector("#evolution");
const branchList = document.querySelector("#branch-list");
const branchDetails = document.querySelector("#branch-details");
const historyType = document.querySelector("#history-type");
const historyProperty = document.querySelector("#history-property");
const historyFrom = document.querySelector("#history-from");
const historyTo = document.querySelector("#history-to");
const historyStatus = document.querySelector("#history-status");
const historyEvents = document.querySelector("#history-events");
const evolutionSummary = document.querySelector("#evolution-summary");
const overlayButton = document.querySelector("#branch-overlay");
const populationRegion = document.querySelector("#population-region");
const populationSummary = document.querySelector("#population-summary");
const historyPageSize = 256;
const lineageCanvas = document.querySelector("#lineage");

function drawLineage() {
  const width = Math.max(430, lineageCanvas.clientWidth);
  const visible = branchRecords.slice(-60);
  const height = Math.max(128, 48 + visible.length * 22);
  const ratio = Math.min(devicePixelRatio || 1, 2);
  lineageCanvas.height = Math.round(height * ratio);
  lineageCanvas.width = Math.round(width * ratio);
  const ctx = lineageCanvas.getContext("2d");
  ctx.scale(ratio, ratio);
  const end = Math.max(1, frame?.age ?? 1);
  const left = 105, right = width - 18;
  const x = t => left + Math.max(0, Math.min(1, t / end)) * (right - left);
  const positions = new Map(visible.map((branch, index) => [branch.id, 34 + index * 22]));
  ctx.font = "11px system-ui";
  ctx.fillStyle = "#afc7b7";
  ctx.fillText("Шаг 0", left, 16);
  ctx.textAlign = "right";
  ctx.fillText(numbers.format(end), right, 16);
  ctx.textAlign = "left";
  for (const branch of visible) {
    const y = positions.get(branch.id);
    ctx.strokeStyle = "#56776b";
    for (const parent of branch.parents) {
      if (!positions.has(parent)) continue;
      ctx.beginPath();
      ctx.moveTo(x(branch.age), positions.get(parent));
      ctx.bezierCurveTo(x(branch.age) - 12, positions.get(parent), x(branch.age) - 12, y, x(branch.age), y);
      ctx.stroke();
    }
    const style = branchStyle(branch.id);
    ctx.strokeStyle = style.color;
    ctx.fillStyle = style.color;
    ctx.globalAlpha = selectedBranch !== null && selectedBranch !== branch.id ? .65 : 1;
    ctx.lineWidth = 2 + Math.min(5, Math.sqrt(branch.living));
    ctx.setLineDash(branch.extinctAt == null ? [] : [4, 3]);
    ctx.beginPath(); ctx.moveTo(x(branch.age), y); ctx.lineTo(x(branch.extinctAt ?? end), y); ctx.stroke();
    ctx.setLineDash([]);
    ctx.lineWidth = 1;
    ctx.beginPath(); ctx.arc(x(branch.age), y, 3.5, 0, Math.PI * 2); ctx.fill();
    ctx.fillText(branch.name, 9, y + 4, left - 12);
    ctx.globalAlpha = 1;
  }
}

overlayButton.addEventListener("click", () => {
  evolutionOverlay = !evolutionOverlay;
  overlayButton.setAttribute("aria-pressed", String(evolutionOverlay));
});

function chooseBranch(id) {
  selectedBranch = selectedBranch === id ? null : id;
  renderBranches();
  resetHistory();
}

function isFiltered() {
  return selectedBranch !== null || historyType.value || historyProperty.value.trim() || historyFrom.value || historyTo.value;
}

function resetHistory() {
  historyCursor = 0;
  historyPrevious = [];
  historyNext = null;
  historyThrough = evolutionCount;
  readHistory();
}

function renderBranches() {
  drawLineage();
  branchList.replaceChildren();
  branchDetails.replaceChildren();
  for (const branch of branchRecords) {
    const button = document.createElement("button");
    const style = branchStyle(branch.id);
    button.type = "button";
    button.style.setProperty("--branch-color", style.color);
    button.className = "branch-button";
    button.setAttribute("aria-pressed", String(selectedBranch === branch.id));
    button.textContent = branch.name + " · " + numbers.format(branch.living);
    button.addEventListener("click", () => chooseBranch(branch.id));
    branchList.append(button);
  }
  const branch = branchRecords.find(b => b.id === selectedBranch);
  if (!branch) return;
  const heading = document.createElement("h3");
  heading.textContent = branch.name + " · " + (branch.living ? "Живущая ветвь" : "Нет живых представителей");
  const origin = document.createElement("p");
  origin.textContent = "Возникновение на шаге " + numbers.format(branch.age);
  branchDetails.append(heading, origin);
  for (const parent of branch.parents) {
    const button = document.createElement("button");
    button.type = "button";
    button.textContent = "Предок " + (branchRecords.find(b => b.id === parent)?.name ?? parent);
    button.addEventListener("click", () => chooseBranch(parent));
    branchDetails.append(button);
  }
  if (branch.parents.length) renderComparison(branch);
  const table = document.createElement("ul");
  for (const gene of branch.reference) {
    const item = document.createElement("li");
    item.textContent = traitLabel(gene.key) + " · " + traitNumbers.format(gene.expressed) +
      " (" + traitNumbers.format(gene.first) + " / " + traitNumbers.format(gene.second) + ")";
    table.append(item);
  }
  for (const part of branch.parts ?? []) {
    const item = document.createElement("li");
    item.textContent = traitLabel(part.kind) + " · " + traitNumbers.format(part.size);
    table.append(item);
  }
  branchDetails.append(table);
  const population = document.createElement("p");
  const groups = (frame?.evolution?.populations ?? []).filter(p => p.Branch === branch.id);
  population.textContent = groups.map(p => "Область " + (p.X + 1) + "/" + (p.Y + 1) +
    " — " + p.Count).join(" · ");
  branchDetails.append(population);
}

function renderComparison(branch) {
  const cards = document.createElement("div");
  cards.className = "comparison-grid";
  for (const parentId of branch.parents) {
    const parent = branchRecords.find(r => r.id === parentId);
    if (!parent) continue;
    const card = document.createElement("div");
    card.className = "comparison-card";
    const title = document.createElement("h4");
    title.textContent = parent.name + " → " + branch.name;
    card.append(title);
    const preview = document.createElement("canvas");
    preview.width = 300; preview.height = 64;
    preview.setAttribute("aria-label", "Эталонные части предка и потомка");
    preview.setAttribute("role", "img");
    card.append(preview);
    const ctx = preview.getContext("2d");
    const maximum = Math.max(1, ...(parent.parts ?? []).map(p => p.size), ...(branch.parts ?? []).map(p => p.size));
    for (const [parts, center] of [[parent.parts ?? [], 75], [branch.parts ?? [], 225]]) {
      ctx.save(); ctx.translate(center, 32);
      for (const [index, part] of parts.filter(p => p.size > 0).entries()) {
        const radius = 14 * Math.sqrt(part.size / maximum);
        const angle = index * 2.4;
        const x = part.attachment ? 14 * Math.cos(angle) : 0;
        const y = part.attachment ? 14 * Math.sin(angle) : 0;
        ctx.fillStyle = ({ wing: "#e9c78a", leaf: "#a2ca79", root: "#a08056", stem: "#7d9d64", leg: "#a98b71" })[part.kind] ?? "#a9b5a1";
        ctx.beginPath(); ctx.ellipse(x, y, radius * 1.35, Math.max(1, radius * .7), angle, 0, Math.PI * 2); ctx.fill();
      }
      ctx.restore();
    }
    ctx.fillStyle = "#b7cbbf"; ctx.font = "16px system-ui"; ctx.textAlign = "center"; ctx.fillText("→", 150, 37);
    for (const gene of branch.reference) {
      const old = parent.reference.find(g => g.key === gene.key);
      if (!old || old.first !== gene.first || old.second !== gene.second) {
        const line = document.createElement("p");
        line.textContent = traitLabel(gene.key) + " · " + (old ? traitNumbers.format(old.expressed) : "—") + " → " + traitNumbers.format(gene.expressed);
        card.append(line);
      }
    }
    for (const part of branch.parts ?? []) {
      const old = parent.parts?.find(p => p.key === part.key);
      if (!old || old.size !== part.size || old.attachment !== part.attachment || old.conductance !== part.conductance) {
        const line = document.createElement("p");
        line.textContent = traitLabel(part.kind) + " · " + (old ? traitNumbers.format(old.size) : "добавлено") + " → " + traitNumbers.format(part.size);
        card.append(line);
      }
    }
    for (const old of parent.parts ?? []) if (!(branch.parts ?? []).some(p => p.key === old.key)) {
      const line = document.createElement("p"); line.textContent = traitLabel(old.kind) + " · утрачено"; card.append(line);
    }
    cards.append(card);
  }
  branchDetails.append(cards);
}

function renderPopulations() {
  const evolution = frame?.evolution;
  if (!evolution) return;
  const previousRegion = populationRegion.value;
  if (populationRegion.options.length !== evolution.columns * evolution.rows + 1) {
    populationRegion.replaceChildren(new Option("Весь мир", ""));
    for (let y = 0; y < evolution.rows; y++) for (let x = 0; x < evolution.columns; x++)
      populationRegion.add(new Option("Область " + (x + 1) + "/" + (y + 1), x + "," + y));
    populationRegion.value = previousRegion;
  }
  const values = new Map();
  for (const p of evolution.populations ?? []) {
    if (populationRegion.value && populationRegion.value !== p.X + "," + p.Y) continue;
    if (!values.has(p.Species)) values.set(p.Species, new Map());
    const counts = values.get(p.Species);
    counts.set(p.Branch, (counts.get(p.Branch) ?? 0) + p.Count);
  }
  populationSummary.replaceChildren();
  for (const [species, counts] of values) {
    const total = [...counts.values()].reduce((sum, n) => sum + n, 0);
    const row = document.createElement("div"); row.className = "population-species";
    const name = document.createElement("span"); name.textContent = species + " · " + total;
    const distribution = document.createElement("div");
    const bar = document.createElement("div"); bar.className = "population-bar";
    const legend = document.createElement("div"); legend.className = "population-legend";
    const labels = [];
    for (const [id, n] of counts) {
      const percentage = 100 * n / total;
      const segment = document.createElement("span");
      segment.style.flexBasis = percentage + "%";
      segment.style.background = branchStyle(id).color;
      bar.append(segment);
      labels.push((branchRecords.find(b => b.id === id)?.name ?? id) + " · " + rangeNumbers.format(percentage) + "%");
    }
    legend.textContent = labels.join(" · ");
    distribution.append(bar, legend); row.append(name, distribution); populationSummary.append(row);
  }
  if (!values.size) populationSummary.textContent = "Нет живых популяций в области";
}
populationRegion.addEventListener("change", renderPopulations);

async function readHistory() {
  const version = evolutionVersion;
  const request = ++eventRequest;
  if (!version) return;
  const offset = historyOffset;
  const filtered = Boolean(isFiltered());
  historyStatus.textContent = "Загрузка истории…";
  try {
    let path = "/api/evolution/" + version + "/" + offset;
    if (filtered) {
      const property = historyProperty.value.trim();
      const translated = Object.entries(traitNames).find(([, label]) => label.toLocaleLowerCase("ru").includes(property.toLocaleLowerCase("ru")));
      const params = new URLSearchParams({ after: String(historyCursor), through: String(historyThrough),
        limit: "100", branch: selectedBranch === null ? "" : String(selectedBranch), kind: historyType.value,
        property: property ? translated?.[0] ?? property : "" });
      if (historyFrom.value) params.set("from", historyFrom.value);
      if (historyTo.value) params.set("to", historyTo.value);
      path = "/api/evolution/" + version + "/events?" + params;
    }
    const response = await fetch(path, { cache: "no-store" });
    if (!response.ok && evolutionCount) throw new Error("History unavailable");
    const payload = response.ok ? await response.json() : [];
    const events = filtered ? payload.events : payload;
    if (version !== evolutionVersion || request !== eventRequest) return;
    const labels = { mutation: "Мутация", intervention: "★ Вмешательство Господа", "branch-founded": "Возникновение ветви",
      "branch-extinct": "Исчезновение ветви", population: "Численность", "branch-mutation": "Связь с мутацией" };
    historyEvents.replaceChildren();
    for (const event of events) {
      if (selectedBranch !== null && !event.branches.includes(selectedBranch)) continue;
      if (historyType.value && event.kind !== historyType.value &&
          !(historyType.value === "mutation" && event.kind === "branch-mutation")) continue;
      const item = document.createElement("li");
      item.textContent = "Шаг " + numbers.format(event.age) + " · " + event.species + " · " +
        (labels[event.kind] ?? event.kind) + (event.property ? " · " + traitLabel(event.property) : "") +
        (event.before != null ? " " + traitNumbers.format(event.before) + " → " + traitNumbers.format(event.after) : "") +
        " · Ветви " + event.branches.join(", ");
      historyEvents.append(item);
    }
    if (filtered) {
      historyNext = payload.next;
      historyStatus.textContent = events.length ? "Показано " + events.length + " событий · до записи " +
        numbers.format(historyThrough) : "Нет совпадений";
      document.querySelector("#history-prev").disabled = historyPrevious.length === 0;
      document.querySelector("#history-next").disabled = historyNext === null;
      return;
    }
    historyStatus.textContent = evolutionCount ? "События " + (offset + 1) + "–" +
      Math.min(offset + historyPageSize, evolutionCount) + " из " + evolutionCount +
      (historyEvents.children.length ? "" : " · Нет совпадений на странице") : "История пока пуста";
    document.querySelector("#history-prev").disabled = offset === 0;
    document.querySelector("#history-next").disabled = offset + historyPageSize >= evolutionCount;
  } catch {
    if (request === eventRequest) historyStatus.textContent = "История временно недоступна";
  }
}

async function updateEvolution(next) {
  evolutionPanel.hidden = !next;
  if (!next) return;
  const changed = next.version !== evolutionVersion;
  if (!changed && next.events === evolutionCount) return;
  evolutionVersion = next.version;
  evolutionCount = next.events;
  if (changed) {
    branchRecords = [];
    selectedBranch = null;
    historyPrevious = [];
    historyCursor = 0;
    historyThrough = evolutionCount;
    historyOffset = Math.max(0, Math.floor((evolutionCount - 1) / historyPageSize) * historyPageSize);
  }
  evolutionSummary.textContent = numbers.format(evolutionCount) + " событий · " +
    next.columns + " × " + next.rows + " областей";
  const request = ++branchRequest;
  try {
    const after = branchRecords.length;
    const response = await fetch("/api/evolution/" + next.version + "/branches?after=" + after, { cache: "no-store" });
    if (!response.ok) return;
    const branches = await response.json();
    if (request !== branchRequest) return;
    if (Array.isArray(branches)) branchRecords = branches;
    else {
      branchRecords = branchRecords.slice(0, after).concat(branches.branches);
      for (let i = 0; i < branchRecords.length; i++) {
        branchRecords[i].living = branches.living[i];
        branchRecords[i].extinctAt = branches.extinctAt[i];
      }
    }
    renderBranches();
    renderPopulations();
    if (changed) readHistory();
  } catch { }
}

historyType.addEventListener("change", resetHistory);
historyProperty.addEventListener("change", resetHistory);
historyFrom.addEventListener("change", resetHistory);
historyTo.addEventListener("change", resetHistory);
document.querySelector("#history-prev").addEventListener("click", () => {
  if (isFiltered()) {
    if (historyPrevious.length) historyCursor = historyPrevious.pop();
    readHistory(); return;
  }
  historyOffset = Math.max(0, historyOffset - historyPageSize); readHistory();
});
document.querySelector("#history-next").addEventListener("click", () => {
  if (isFiltered()) {
    if (historyNext !== null) { historyPrevious.push(historyCursor); historyCursor = historyNext; }
    readHistory(); return;
  }
  if (historyOffset + historyPageSize < evolutionCount) historyOffset += historyPageSize;
  readHistory();
});
document.querySelector("#history-latest").addEventListener("click", () => {
  if (isFiltered()) { resetHistory(); return; }
  historyOffset = Math.max(0, Math.floor((evolutionCount - 1) / historyPageSize) * historyPageSize);
  readHistory();
});

function updateModes() {
  const active = layers.get(selected);
  if (!active && selected !== "world") {
    const focused = document.activeElement === modeButtons.get(selected);
    selected = "world";
    if (focused) modeButtons.get(selected)?.focus({ preventScroll: true });
  }
  for (const [id, button] of modeButtons) {
    if (id === "world" || layers.has(id)) continue;
    button.remove();
    modeButtons.delete(id);
  }
  for (const { id, label, color } of [worldMode, ...layers.values()]) {
    const button = modeButtons.get(id) ?? document.createElement("button");
    if (!modeButtons.has(id)) {
      button.type = "button";
      button.dataset.mode = id;
      button.setAttribute("aria-controls", "world");
      modes.append(button);
      modeButtons.set(id, button);
    }
    if (button.textContent !== label) button.textContent = label;
    button.style.setProperty("--mode-color", color);
    button.setAttribute("aria-pressed", String(selected === id));
  }
  layerKey.hidden = !active;
  layerMarkers = new Map();
  if (!active) return;
  layerTitle.textContent = active.label;
  layerDescription.textContent = active.description;
  layerScale.hidden = !active.grid;
  layerKey.style.setProperty("--layer-color", active.color);
  if (active.grid) {
    const range = rangeNumbers.format(active.minimum) + " – " + rangeNumbers.format(active.maximum) + " " + active.unit;
    if (layerRange.textContent !== range) layerRange.textContent = range;
  }
  layerEmpty.hidden = !active.markers || active.markers.length > 0;
  if (!layerEmpty.hidden) layerEmpty.textContent = "На текущем кадре нет отметок.";
  for (const marker of active.markers ?? []) {
    if (!layerMarkers.has(marker.entityId)) layerMarkers.set(marker.entityId, []);
    layerMarkers.get(marker.entityId).push(marker);
  }
}
modes.addEventListener("click", event => {
  const button = event.target.closest("button[data-mode]");
  if (button) { selected = button.dataset.mode; updateModes(); }
});
updateModes();

function drawLayerGrid(layer, width, height) {
  if (!layer?.grid) return;
  const { columns, rows, values, smooth } = layer.grid;
  if (paintedGrid !== layer) {
    paintedGrid = layer;
    tileCanvas.width = columns;
    tileCanvas.height = rows;
    const rgb = layer.color.slice(1).match(/../g).map(hex => parseInt(hex, 16));
    const pixels = tile.createImageData(columns, rows);
    values.forEach((value, i) => {
      const color = intensity(value, layer);
      pixels.data.set([...rgb, Math.round(14 + color * 208)], i * 4);
    });
    tile.putImageData(pixels, 0, 0);
  }
  context.save();
  context.imageSmoothingEnabled = smooth === true;
  context.drawImage(tileCanvas, 0, 0, width, height);
  if (!smooth) {
    context.strokeStyle = "#13211e70";
    context.beginPath();
    for (let x = 1; x < columns; x++) { const at = x * width / columns; context.moveTo(at, 0); context.lineTo(at, height); }
    for (let y = 1; y < rows; y++) { const at = y * height / rows; context.moveTo(0, at); context.lineTo(width, at); }
    context.stroke();
  }
  context.restore();
}

function drawLayerMarker(marker, layer, x, y, markerScale) {
  const weight = Math.sqrt(intensity(marker.value, layer));
  const size = (4 + 8 * weight) * markerScale;
  context.save();
  context.translate(x, y);
  context.globalAlpha = Math.min(1, marker.opacity) * (.63 + .37 * weight);
  radialGlow(marker.color, size * 2.4);
  context.strokeStyle = marker.color;
  context.lineWidth = 1.4;
  context.beginPath();
  context.arc(0, 0, size, 0, Math.PI * 2);
  context.stroke();
  context.restore();
}

function updateFocus(next = "") {
  focus = next;
  for (const [name, { button }] of legendNodes)
    button.setAttribute("aria-pressed", String(name === focus));
  focusReset.setAttribute("aria-pressed", String(!focus));
  focusNote.textContent = focus ? "В фокусе: " + focus : "Выбери вид, чтобы выделить его на карте.";
}

function updateLegend(entries) {
  for (const [name, { entry, button }] of legendNodes) {
    if (entries.has(name)) continue;
    if (button === document.activeElement) focusReset.focus({ preventScroll: true });
    entry.remove();
    legendNodes.delete(name);
  }
  for (const [name, { color, count }] of entries) {
    if (!legendNodes.has(name)) {
      const entry = document.createElement("li");
      const button = document.createElement("button");
      button.type = "button";
      button.className = "focus-choice";
      button.dataset.label = name;
      button.setAttribute("aria-pressed", String(name === focus));
      const dot = document.createElement("span");
      dot.className = "mark";
      dot.setAttribute("aria-hidden", "true");
      const title = document.createElement("span");
      title.textContent = name;
      const badge = document.createElement("span");
      badge.className = "species-count";
      // Live counts update several times per second. Keep button names stable for keyboards and readers.
      badge.id = "species-count-" + ++legendSerial;
      badge.setAttribute("aria-hidden", "true");
      button.setAttribute("aria-describedby", badge.id);
      button.append(dot, title, badge);
      entry.append(button);
      legend.append(entry);
      legendNodes.set(name, { entry, button, dot, badge });
    }
    const { dot, badge } = legendNodes.get(name);
    if (dot.dataset.color !== color) {
      dot.style.backgroundColor = color;
      dot.dataset.color = color;
    }
    const value = numbers.format(count);
    if (badge.textContent !== value) badge.textContent = value;
  }
  if (focus && !entries.has(focus)) updateFocus();
}

legend.addEventListener("click", event => {
  const button = event.target.closest("button[data-label]");
  if (button) updateFocus(focus === button.dataset.label ? "" : button.dataset.label);
});
focusReset.addEventListener("click", () => updateFocus());

function connectionStatus(state) {
  if (connection.dataset.state !== state) {
    connection.dataset.state = state;
    label.textContent = { connecting: "Подключение", live: "В эфире", offline: "Связь прервалась" }[state];
  }
  last.hidden = !frame || state !== "offline";
  if (!last.hidden) last.textContent = "Последний кадр " + time.format(new Date(frame.observedAt));
  if (!frame && state === "offline") empty.textContent = "Мир временно недоступен";
}

async function poll() {
  if (document.hidden || pending) return;
  pending = true;
  const requestTime = performance.now();
  try {
    const response = await fetch("/api/scene", { cache: "no-store", signal: AbortSignal.timeout(4000) });
    if (!response.ok) throw new Error("Scene unavailable");
    const next = await response.json();
    if (next.schemaVersion !== 2 || next.status !== "running") throw new Error("Unsupported scene");
    if (!frame || frame.epoch !== next.epoch || frame.sessionId !== next.sessionId || frame.sequence !== next.sequence) {
      const same = connection.dataset.state === "live" && compatible(frame, next);
      previous = same ? new Map(frame.entities.map(entity => [entity.id, entity])) : new Map();
      duration = same ? Math.max(POLL_MS, Math.min(500, new Date(next.observedAt) - new Date(frame.observedAt))) : POLL_MS;
      frame = next;
      renderPopulations();
      void updateEvolution(next.evolution);
      layers = mapLayers(next);
      updateModes();
      appearancesById = new Map(next.entities.map(entity => [entity.id, visibleAppearances(entity)]));
      started = performance.now();
      age.textContent = numbers.format(frame.age);
      count.textContent = numbers.format(frame.entities.length);
      updateLegend(legendCensus(appearancesById.values()));
      empty.hidden = true;
    }
    failures = 0;
    connectionStatus("live");
  } catch {
    failures += 1;
    connectionStatus("offline");
  } finally {
    pending = false;
    if (!document.hidden) {
      const delay = failures ? Math.min(8000, 1000 * 2 ** (failures - 1)) : Math.max(0, POLL_MS - (performance.now() - requestTime));
      scheduled = setTimeout(poll, delay);
    }
  }
}

function spriteFor(url) {
  if (!url || !/^\/api\/scene\/sprites\/[a-f0-9]{64}\.(png|webp)$/.test(url)) return null;
  let entry = sprites.get(url);
  if (!entry || (entry.failed && performance.now() > entry.retry)) {
    const image = new Image();
    entry = { image, failed: false, retry: 0 };
    image.addEventListener("error", () => { entry.failed = true; entry.retry = performance.now() + 4000; });
    image.src = url;
    if (sprites.size >= 128) sprites.delete(sprites.keys().next().value);
    sprites.set(url, entry);
  }
  return entry.image.complete && entry.image.naturalWidth ? entry.image : null;
}

function paintGround(width, height) {
  const size = width + "/" + height;
  if (size === groundSize) return;
  groundSize = size;
  ground.width = Math.ceil(width);
  ground.height = Math.ceil(height);
  const shade = groundContext.createLinearGradient(0, 0, width, height);
  shade.addColorStop(0, "#1c352a");
  shade.addColorStop(.57, "#162b25");
  shade.addColorStop(1, "#11261f");
  groundContext.fillStyle = shade;
  groundContext.fillRect(0, 0, width, height);
  // Fixed texture by coordinate so the terrain stays steady between observations.
  for (let i = 0; i < 1100; i += 1) {
    const x = ((i * 7381) % 1867) / 1867 * width;
    const y = ((i * 9377) % 2671) / 2671 * height;
    groundContext.fillStyle = i % 3 ? "#cbe3a60c" : "#030c0930";
    groundContext.fillRect(x, y, i % 5 ? 1 : 2, 1);
  }
  for (let i = 0; i < 165; i += 1) {
    const x = ((i * 1543) % 997) / 997 * width;
    const y = ((i * 1913) % 1327) / 1327 * height;
    groundContext.strokeStyle = i % 3 ? "#86a77b20" : "#b9c98a26";
    groundContext.beginPath();
    groundContext.moveTo(x, y);
    groundContext.quadraticCurveTo(x + 2, y - 5, x + (i % 7) - 3, y - 6);
    groundContext.stroke();
  }
}

function marker(color, radius) {
  context.fillStyle = "#07130c91";
  context.beginPath();
  context.ellipse(1, 2.5, radius + 1, radius * .7, 0, 0, Math.PI * 2);
  context.fill();
  context.fillStyle = color;
  context.beginPath();
  context.arc(0, 0, radius, 0, Math.PI * 2);
  context.fill();
}

function radialGlow(color, radius) {
  const glow = context.createRadialGradient(0, 0, 0, 0, 0, radius);
  glow.addColorStop(0, color + "80");
  glow.addColorStop(.23, color + "44");
  glow.addColorStop(.62, color + "21");
  glow.addColorStop(1, color + "00");
  context.fillStyle = glow;
  context.fillRect(-radius, -radius, radius * 2, radius * 2);
}

function paintParts(parts, radius) {
  const visible = parts.filter(p => p.size > 0);
  for (const [index, part] of visible.entries()) {
    const size = radius * Math.sqrt(part.size);
    const angle = index * 2.399963;
    context.save();
    context.fillStyle = part.color;
    context.strokeStyle = "#293b2d";
    context.lineWidth = .55;
    if (part.attachment) {
      context.rotate(angle);
      context.translate(radius * .35, 0);
    }
    context.beginPath();
    if (part.shape === "wing") {
      context.ellipse(0, -size, size * 1.4, size * .72, -.3, 0, Math.PI * 2);
      context.ellipse(0, size, size * 1.4, size * .72, .3, 0, Math.PI * 2);
    } else if (part.shape === "leaf") {
      context.moveTo(-size, 0);
      context.quadraticCurveTo(0, -size * 1.3, size * 1.5, 0);
      context.quadraticCurveTo(0, size * 1.3, -size, 0);
    } else if (part.shape === "hook") {
      context.arc(size * .5, 0, size, -.8, Math.PI * 1.4);
      context.strokeStyle = part.color; context.lineWidth = Math.max(.8, size * .35);
      context.stroke(); context.restore(); continue;
    } else if (part.shape === "leg" || part.shape === "root" || part.shape === "stem" || part.shape === "fibre") {
      context.ellipse(size * .4, 0, size * 1.3, Math.max(.6, size * .28), 0, 0, Math.PI * 2);
    } else {
      context.ellipse(0, 0, size * 1.4, size, 0, 0, Math.PI * 2);
    }
    context.fill(); context.stroke();
    context.restore();
  }
}

function draw(now) {
  requestAnimationFrame(draw);
  if (!surface.width || !surface.height) return;
  const { width, height } = surface;
  context.clearRect(0, 0, width, height);
  if (!frame) return;
  const unit = Math.min(width / frame.width, height / frame.height);
  const mapWidth = frame.width * unit;
  const mapHeight = frame.height * unit;
  const layoutScale = Math.min(mapWidth, mapHeight) / 700;
  const markerScale = Math.max(.65, layoutScale);
  const progress = connection.dataset.state !== "live" || reducedMotion.matches ? 1 : Math.min(1, (now - started) / duration);
  context.save();
  context.translate((width - mapWidth) / 2, (height - mapHeight) / 2);
  context.beginPath();
  context.rect(0, 0, mapWidth, mapHeight);
  context.clip();
  paintGround(mapWidth, mapHeight);
  context.drawImage(ground, 0, 0, mapWidth, mapHeight);
  if (evolutionOverlay && frame.evolution) {
    const cellWidth = mapWidth / frame.evolution.columns, cellHeight = mapHeight / frame.evolution.rows;
    if (populationRegion.value) {
      const [x, y] = populationRegion.value.split(",").map(Number);
      context.fillStyle = "rgba(155,229,210,.13)";
      context.fillRect(x * cellWidth, y * cellHeight, cellWidth, cellHeight);
    }
    context.strokeStyle = "rgba(180,220,200,.3)";
    context.lineWidth = .8;
    context.beginPath();
    for (let x = 1; x < frame.evolution.columns; x++) { context.moveTo(x * cellWidth, 0); context.lineTo(x * cellWidth, mapHeight); }
    for (let y = 1; y < frame.evolution.rows; y++) { context.moveTo(0, y * cellHeight); context.lineTo(mapWidth, y * cellHeight); }
    context.stroke();
  }
  const activeLayer = layers.get(selected);
  drawLayerGrid(activeLayer, mapWidth, mapHeight);
  const renders = [];
  const overlays = [];
  const branchMarks = [];
  for (const entity of frame.entities) {
    const before = previous.get(entity.id);
    const current = position(entity, before, progress, Math.min(frame.width, frame.height) / 4);
    const x = current.x * unit;
    const y = current.y * unit;
    if (entity.branch) branchMarks.push({ x, y, id: entity.branch });
    const appearances = appearancesById.get(entity.id);
    for (const marker of layerMarkers.get(entity.id) ?? []) overlays.push({ marker, x, y });
    const opacity = focusOpacity(appearances, focus);
    for (const appearance of appearances) {
      const oldRotation = current === entity ? undefined : before?.appearance.find(item => item.key === appearance.key)?.rotation;
      renders.push({ appearance, x, y, opacity, angle: rotation(oldRotation, appearance.rotation, progress),
        parts: appearance.label && appearance.primitive !== "glow" ? entity.parts : null });
    }
  }
  for (const { appearance, x, y, opacity, angle, parts } of renders.sort((a, b) => a.appearance.layer - b.appearance.layer)) {
    context.save();
    context.translate(x, y);
    context.rotate(angle);
    context.globalAlpha = appearance.alpha * opacity *
      (activeLayer ? (appearance.primitive === "glow" ? .16 : .58) : 1);
    const sprite = spriteFor(appearance.sprite);
    const size = appearance.size == null ? null : appearance.size * unit * appearance.scale;
    if (appearance.primitive === "glow") {
      radialGlow(appearance.color, Math.max(1, Math.min((size ?? 16) / 2, Math.max(mapWidth, mapHeight))));
    } else if (parts?.length) {
      paintParts(parts, Math.max(2.5, (size ?? 10 * markerScale) * .55));
    } else if (sprite) {
      const ratio = sprite.naturalWidth / sprite.naturalHeight;
      const widest = Math.min(size ?? Math.max(sprite.naturalWidth, sprite.naturalHeight) * appearance.scale * layoutScale,
        Math.min(mapWidth, mapHeight) * .7);
      const spriteWidth = ratio >= 1 ? widest : widest * ratio;
      const spriteHeight = ratio >= 1 ? widest / ratio : widest;
      context.drawImage(sprite, -spriteWidth / 2, -spriteHeight / 2, spriteWidth, spriteHeight);
    } else {
      marker(appearance.color, Math.min(28, Math.max(1.5, (size ?? 9 * markerScale * Math.min(appearance.sprite ? 1 : appearance.scale, 4)) / 2)));
    }
    context.restore();
  }
  for (const { marker, x, y } of overlays) drawLayerMarker(marker, activeLayer, x, y, markerScale);
  for (const mark of branchMarks) {
    const style = branchStyle(mark.id);
    context.save();
    context.translate(mark.x, mark.y);
    context.strokeStyle = style.color;
    context.fillStyle = style.color;
    context.globalAlpha = evolutionOverlay && selectedBranch !== null && selectedBranch !== mark.id ? .20 : .95;
    const size = evolutionOverlay ? 7 : 2;
    context.lineWidth = evolutionOverlay ? 1.6 : 1;
    context.beginPath();
    if (style.shape === 0) context.arc(0, evolutionOverlay ? 0 : -5, size, 0, Math.PI * 2);
    else if (style.shape === 1) context.rect(-size, -size, size * 2, size * 2);
    else if (style.shape === 2) {
      context.moveTo(0, -size); context.lineTo(size, 0);
      context.lineTo(0, size); context.lineTo(-size, 0); context.closePath();
    } else {
      context.moveTo(0, -size); context.lineTo(size, size); context.lineTo(-size, size); context.closePath();
    }
    if (evolutionOverlay) context.stroke(); else context.fill();
    context.restore();
  }
  context.restore();
}

new ResizeObserver(([entry]) => {
  surface = { width: entry.contentRect.width, height: entry.contentRect.height };
  const pixels = Math.min(devicePixelRatio || 1, 2);
  canvas.width = Math.round(surface.width * pixels);
  canvas.height = Math.round(surface.height * pixels);
  context.setTransform(pixels, 0, 0, pixels, 0, 0);
}).observe(canvas);
document.addEventListener("visibilitychange", () => {
  clearTimeout(scheduled);
  if (!document.hidden) poll();
});
requestAnimationFrame(draw);
poll();
