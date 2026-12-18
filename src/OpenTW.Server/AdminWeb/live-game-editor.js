// Structured, allowlisted editors for live instances. Configuration/catalog editing remains separate.
const liveGameUi = {
  key: null, kind: "sectors", offset: 0, page: null, record: null, dirty: false, saving: false,
  listRequest: 0, recordRequest: 0, rankingRequest: 0, timer: null, searchTimer: null,
  rankings: null, sort: "experience", descending: true, pending: null
};

function confirmLiveRecordNavigation() {
  if (liveGameUi.saving) { showToast("Wait for the live edit to finish before changing games.", true); return false; }
  return !liveGameUi.dirty || window.confirm("Discard the unsaved live-record edits?");
}

function resetLiveGameSelection(key) {
  if (liveGameUi.key === key) return;
  liveGameUi.key = key;
  liveGameUi.record = liveGameUi.page = liveGameUi.rankings = null;
  liveGameUi.dirty = false;
  liveGameUi.offset = 0;
  liveGameUi.listRequest++; liveGameUi.recordRequest++; liveGameUi.rankingRequest++;
  if (byId("liveRecordSearch")) byId("liveRecordSearch").value = "";
  byId("liveRecordList")?.replaceChildren();
  renderLiveRecord();
  renderSelectedGameRankings();
}

function syncLiveGamePolling() {
  clearTimeout(liveGameUi.timer);
  if (state.section !== "game" || !state.selectedKey || document.hidden) return;
  if (state.activeTab === "overview") refreshSelectedGameRankings();
  else if (state.activeTab === "live-editor") refreshLiveRecordList();
  else return;
  liveGameUi.timer = setTimeout(syncLiveGamePolling, 15000);
}

async function refreshSelectedGameRankings() {
  const key = state.selectedKey, request = ++liveGameUi.rankingRequest;
  if (!key) return;
  byId("selectedRankingsStatus").textContent = "Updating live standings…";
  try {
    const response = await api(`/admin/api/v2/games/${encodeURIComponent(key)}/rankings`, { json: false });
    const snapshot = await readJson(response, "Selected game standings");
    if (key !== state.selectedKey || request !== liveGameUi.rankingRequest) return;
    liveGameUi.rankings = snapshot;
    renderSelectedGameRankings();
    byId("selectedRankingsStatus").textContent = `As of ${new Date(snapshot.capturedAtUtc).toLocaleTimeString()} · refreshes every 15 seconds`;
  } catch (error) {
    if (key === state.selectedKey && request === liveGameUi.rankingRequest)
      byId("selectedRankingsStatus").textContent = `Standings unavailable: ${error.message}`;
  }
}

function renderSelectedGameRankings() {
  const container = byId("selectedGameRankings");
  if (!container) return;
  const snapshot = liveGameUi.rankings;
  container.replaceChildren();
  if (!snapshot) { container.textContent = "Loading this game's standings…"; return; }
  const corporate = byId("selectedRankingKind").value === "corporations";
  const search = byId("selectedRankingSearch").value.trim().toLowerCase();
  const limit = Number(byId("selectedRankingLimit").value);
  const entries = (corporate ? snapshot.corporations : snapshot.players).filter(entry =>
    !search || `${entry.playerName || ""} ${entry.corporationName} ${entry.corporationNumber} ${(entry.memberNames || []).join(" ")}`.toLowerCase().includes(search));
  const columns = corporate ? [
    ["corporationName", "Corporation"], ["experience", "Experience"], ["totalCredits", "Total credits"],
    ["totalFighters", "Total fighters"], ["sectorsGridded", "Grid sectors"]
  ] : [
    ["playerName", "Player"], ["corporationName", "Corporation"], ["experience", "Experience"], ["alignment", "Alignment"],
    ["shipFighters", "Ship fighters"], ["totalFighters", "Total fighters"], ["totalCredits", "Total credits"],
    ["sectorsGridded", "Grid sectors"], ["shipName", "Current ship"]
  ];
  const sortKey = columns.some(([key]) => key === liveGameUi.sort) ? liveGameUi.sort : "experience";
  entries.sort((a, b) => {
    const left = a[sortKey] ?? 0, right = b[sortKey] ?? 0;
    const result = typeof left === "string" ? left.localeCompare(String(right), undefined, { sensitivity: "base" }) : left - right;
    return (liveGameUi.descending ? -result : result) || String(a.playerName || a.corporationName).localeCompare(String(b.playerName || b.corporationName));
  });
  if (!entries.length) { container.classList.add("empty-state"); container.textContent = search ? "No matching entries." : "No registered players or corporations in this game yet."; return; }
  container.classList.remove("empty-state");
  const table = document.createElement("table"); table.className = "live-data-table standings-table";
  const caption = document.createElement("caption"); caption.className = "sr-only"; caption.textContent = `${snapshot.name}: ${corporate ? "corporation" : "player"} standings`;
  table.append(caption);
  const head = document.createElement("thead"), header = document.createElement("tr");
  const rank = document.createElement("th"); rank.textContent = "#"; rank.scope = "col"; header.append(rank);
  for (const [key, label] of columns) {
    const cell = document.createElement("th"); cell.scope = "col";
    if (sortKey === key) cell.setAttribute("aria-sort", liveGameUi.descending ? "descending" : "ascending");
    const button = document.createElement("button"); button.type = "button"; button.textContent = label + (key === sortKey ? liveGameUi.descending ? " ↓" : " ↑" : "");
    button.addEventListener("click", () => { liveGameUi.descending = liveGameUi.sort === key ? !liveGameUi.descending : !key.endsWith("Name"); liveGameUi.sort = key; renderSelectedGameRankings(); });
    cell.append(button); header.append(cell);
  }
  head.append(header); table.append(head);
  const body = document.createElement("tbody");
  for (const [index, entry] of (limit ? entries.slice(0, limit) : entries).entries()) {
    const row = document.createElement("tr");
    row.innerHTML = `<td>${index + 1}</td>`;
    for (const [key] of columns) {
      const cell = document.createElement("td");
      if (key === "playerName") {
        const link = document.createElement("button"); link.type = "button"; link.className = "live-text-link"; link.textContent = entry.playerName;
        link.addEventListener("click", () => openLiveEntity("players", entry.playerId));
        cell.append(link);
        if (entry.isShipDestroyed) {
          const status = document.createElement("span"); status.className = "ranking-dead"; status.textContent = "Ship destroyed";
          status.title = "Temporary ship loss, not permanent elimination. The player remains in the standings and can return after the daily death delay."; cell.append(status);
        }
        const rankTitle = document.createElement("small"); rankTitle.textContent = entry.rankTitle || ""; cell.append(rankTitle);
        if (entry.isOnline && !entry.isShipDestroyed) { const online = document.createElement("span"); online.className = "ranking-online"; online.title = "Online now"; online.setAttribute("aria-label", "Online now"); cell.append(online); }
      } else if (key === "corporationName") {
        cell.textContent = entry.corporationNumber ? `#${entry.corporationNumber} · ${entry.corporationName}` : "Independent";
        if (corporate) { const members = document.createElement("small"); members.textContent = entry.memberNames.join(", "); cell.append(members); }
      } else if (key === "shipName") {
        cell.textContent = entry.isShipDestroyed ? "# Ship Destroyed #" : entry.shipName;
        const type = document.createElement("small");
        type.textContent = entry.isShipDestroyed ? `Last sector ${entry.sectorId}` : `${entry.shipType} · Sector ${entry.sectorId}`;
        cell.append(type);
      } else {
        cell.className = "live-number"; cell.textContent = Number(entry[key] || 0).toLocaleString();
        if (!corporate && (key === "totalCredits" || key === "totalFighters") && entry.corporationNumber > 0)
          cell.title = `Personal assets. Shared corporation ${key === "totalCredits" ? "credits" : "fighters"}: ${Number(entry[key === "totalCredits" ? "sharedCorporationCredits" : "sharedCorporationFighters"] || 0).toLocaleString()} (shown separately in Corporation standings).`;
      }
      row.append(cell);
    }
    body.append(row);
  }
  table.append(body); container.append(table);
}

async function openLiveEntity(kind, id) {
  if (!confirmLiveRecordNavigation()) return;
  liveGameUi.kind = kind; liveGameUi.offset = 0;
  byId("liveRecordSearch").value = "";
  switchTab("live-editor");
  await loadLiveRecord(kind, id, true);
}

async function refreshLiveRecordList() {
  const key = state.selectedKey, kind = liveGameUi.kind, request = ++liveGameUi.listRequest;
  if (!key) return;
  for (const button of document.querySelectorAll("[data-live-kind]")) {
    const active = button.dataset.liveKind === kind; button.classList.toggle("active", active); button.setAttribute("aria-pressed", String(active));
  }
  const params = new URLSearchParams({ offset: String(liveGameUi.offset), limit: "50", search: byId("liveRecordSearch").value.trim() });
  try {
    const response = await api(`/admin/api/v2/games/${encodeURIComponent(key)}/live/${kind}?${params}`, { json: false });
    const page = await readJson(response, "Live record list");
    if (key !== state.selectedKey || request !== liveGameUi.listRequest) return;
    liveGameUi.page = page;
    const list = byId("liveRecordList"); list.replaceChildren();
    for (const row of page.items) {
      const button = document.createElement("button"); button.type = "button";
      button.className = "live-record-item" + (liveGameUi.record?.id === row.id && liveGameUi.record?.kind === kind ? " active" : "");
      button.innerHTML = `<strong>${escapeHtml(row.name)}${row.isOnline ? ' <span class="ranking-online" title="Online"></span>' : ""}</strong><small>${escapeHtml(row.detail)}</small><small>Sector ${row.sectorId.toLocaleString()}</small>`;
      button.addEventListener("click", () => loadLiveRecord(kind, row.id)); list.append(button);
    }
    if (!page.items.length) list.textContent = "No matching records.";
    byId("liveRecordListStatus").textContent = page.total ? `${page.offset + 1}–${Math.min(page.offset + 50, page.total)} of ${page.total.toLocaleString()} ${kind}` : `No ${kind} found`;
    byId("liveRecordPrevious").disabled = page.offset === 0;
    byId("liveRecordNext").disabled = page.offset + 50 >= page.total;
  } catch (error) {
    if (key === state.selectedKey && request === liveGameUi.listRequest) byId("liveRecordListStatus").textContent = `Unable to load: ${error.message}`;
  }
}

async function loadLiveRecord(kind, id, confirmed = false) {
  if (!confirmed && !confirmLiveRecordNavigation()) return;
  const key = state.selectedKey, request = ++liveGameUi.recordRequest;
  byId("liveRecordStatus").textContent = "Reading live record…";
  try {
    const response = await api(`/admin/api/v2/games/${encodeURIComponent(key)}/live/${kind}/${encodeURIComponent(id)}`, { json: false });
    const record = await readJson(response, "Live record");
    if (key !== state.selectedKey || request !== liveGameUi.recordRequest) return;
    liveGameUi.record = record; liveGameUi.dirty = false;
    renderLiveRecord(); refreshLiveRecordList();
  } catch (error) { if (key === state.selectedKey && request === liveGameUi.recordRequest) showLiveRecordError(error.message); }
}

function showLiveRecordError(message) {
  byId("liveRecordError").hidden = !message; byId("liveRecordError").textContent = message || "";
}

function renderLiveRecord() {
  if (!byId("liveRecordFields")) return;
  const container = byId("liveRecordFields"), record = liveGameUi.record;
  container.replaceChildren(); showLiveRecordError("");
  byId("liveRecordTitle").textContent = record ? record.title : "Select a record";
  byId("liveRecordReload").disabled = !record || liveGameUi.saving;
  byId("liveRecordReview").disabled = true;
  byId("liveRecordDraftStatus").textContent = "No changes";
  if (!record) { container.className = "empty-state"; container.textContent = "Choose a record from the list to inspect or edit it."; return; }
  container.className = "live-record-groups";
  byId("liveRecordStatus").textContent = `Live snapshot · ${new Date(record.capturedAtUtc).toLocaleTimeString()} · edits checked against this version`;
  const groups = new Map();
  for (const [index, field] of record.fields.entries()) {
    if (!groups.has(field.group)) {
      const section = document.createElement("fieldset"), legend = document.createElement("legend"), grid = document.createElement("div");
      section.className = "live-record-group"; legend.textContent = field.group; grid.className = "form-grid two-column"; section.append(legend, grid); container.append(section); groups.set(field.group, grid);
    }
    const grid = groups.get(field.group), label = document.createElement("label"), caption = document.createElement("span");
    label.dataset.liveAdvanced = String(field.advanced); caption.textContent = field.label; label.append(caption);
    const value = record.values[field.key];
    if (field.readOnly) {
      const output = document.createElement("output"); output.className = "live-readonly";
      output.textContent = value === null ? "Not set" : typeof value === "boolean" ? value ? "Yes" : "No" : typeof value === "number" ? value.toLocaleString() : String(value);
      label.append(output);
    } else {
      let input;
      if (field.options) {
        input = document.createElement("select");
        for (const option of field.options) { const choice = document.createElement("option"); choice.value = option.value; choice.textContent = option.label; input.append(choice); }
        if (!field.options.some(option => option.value === String(value))) {
          const legacy = document.createElement("option"); legacy.value = String(value); legacy.textContent = `Current: ${value} (not in available choices)`; input.append(legacy);
        }
        input.value = String(value);
      } else {
        input = document.createElement("input"); input.type = field.type === "boolean" ? "checkbox" : field.type === "integer" || field.type === "number" ? "number" : field.type === "password" ? "password" : field.type === "datetime" ? "datetime-local" : "text";
        if (field.type === "boolean") { input.checked = value; label.classList.add("toggle-label"); }
        else input.value = field.type === "datetime" ? String(value).slice(0, 19) : value ?? "";
        if (field.type === "datetime") { input.step = "1"; caption.textContent += " (UTC)"; }
        if (field.type === "password") input.autocomplete = "new-password";
        if (input.type === "number") { input.min = String(field.minimum ?? 0); input.max = String(field.maximum ?? Number.MAX_SAFE_INTEGER); input.step = field.type === "integer" ? "1" : "any"; input.required = true; }
        else if (input.type === "text") input.maxLength = 160;
      }
      input.id = `live-record-field-${index}`; input.dataset.liveField = field.key; input.disabled = liveGameUi.saving; label.htmlFor = input.id; label.append(input);
      input.dataset.initialValue = input.value;
      if (field.type === "boolean") { const toggle = document.createElement("span"); toggle.className = "toggle"; toggle.setAttribute("aria-hidden", "true"); label.append(toggle); }
    }
    if (field.help) { const help = document.createElement("small"); help.className = "field-help"; help.textContent = field.help; label.append(help); }
    grid.append(label);
  }
  applyLiveAdvanced();
}

function applyLiveAdvanced() {
  const advanced = byId("liveRecordAdvanced").checked;
  for (const label of byId("liveRecordFields").querySelectorAll("[data-live-advanced]")) label.hidden = label.dataset.liveAdvanced === "true" && !advanced;
  for (const group of byId("liveRecordFields").querySelectorAll("fieldset")) group.hidden = ![...group.querySelectorAll("label")].some(label => !label.hidden);
}

function liveRecordChanges() {
  const changes = {}, record = liveGameUi.record;
  if (!record) return changes;
  for (const input of byId("liveRecordFields").querySelectorAll("[data-live-field]")) {
    const field = record.fields.find(field => field.key === input.dataset.liveField);
    if (field.type === "datetime" && input.value === input.dataset.initialValue) continue;
    const value = field.type === "boolean" ? input.checked : field.type === "integer" || field.type === "number" ? Number(input.value) : field.type === "datetime" && input.value ? new Date(input.value + "Z").toISOString() : input.value;
    if (field.type === "integer" && !Number.isSafeInteger(value)) throw new Error(`${field.label} must be an exact whole number within the supported range.`);
    if (value !== record.values[field.key]) changes[field.key] = value;
  }
  return changes;
}

function markLiveRecordDirty(event) {
  if (!event.target.matches("[data-live-field]")) return;
  try {
    const count = Object.keys(liveRecordChanges()).length; liveGameUi.dirty = count > 0;
    byId("liveRecordDraftStatus").textContent = count ? `${count} unsaved live change${count === 1 ? "" : "s"}` : "No changes";
    byId("liveRecordReview").disabled = !count || liveGameUi.saving;
  } catch (error) { liveGameUi.dirty = true; showLiveRecordError(error.message); }
}

function reviewLiveRecord(event) {
  event.preventDefault();
  if (!liveGameUi.record || liveGameUi.saving || !byId("liveRecordForm").reportValidity()) return;
  try {
    const changes = liveRecordChanges(); if (!Object.keys(changes).length) return;
    const record = liveGameUi.record;
    liveGameUi.pending = { key: state.selectedKey, kind: record.kind, id: record.id, version: record.version, changes };
    byId("liveEditReviewTarget").textContent = `${selectedGame().key} · ${selectedGame().name} / ${record.kind} / ${record.title}`;
    const table = document.createElement("table"); table.className = "live-data-table";
    table.innerHTML = "<thead><tr><th>Field</th><th>Before</th><th>After</th></tr></thead>";
    const body = document.createElement("tbody");
    const display = (field, value) => field.type === "password" ? value ? "[password replacement]" : "[not displayed]" : field.options?.find(option => option.value === String(value))?.label ?? (typeof value === "boolean" ? value ? "On" : "Off" : String(value));
    for (const [key, value] of Object.entries(changes)) {
      const field = record.fields.find(field => field.key === key), row = document.createElement("tr");
      for (const text of [field.label, display(field, record.values[key]), display(field, value)]) { const cell = document.createElement("td"); cell.textContent = text; row.append(cell); }
      body.append(row);
    }
    table.append(body); byId("liveEditReviewChanges").replaceChildren(table);
    byId("liveEditReviewError").hidden = true;
    byId("liveEditReviewDialog").showModal();
  } catch (error) { showLiveRecordError(error.message); }
}

async function saveLiveRecord(event) {
  event.preventDefault();
  if (!byId("liveEditReviewForm").reportValidity() || liveGameUi.saving || !liveGameUi.pending) return;
  const pending = liveGameUi.pending;
  liveGameUi.saving = true; byId("confirmLiveEdit").disabled = true;
  try {
    const response = await api(`/admin/api/v2/games/${encodeURIComponent(pending.key)}/live/${pending.kind}/${encodeURIComponent(pending.id)}`, {
      method: "PATCH", headers: { "If-Match": `"${pending.version}"` },
      body: JSON.stringify({ changes: pending.changes })
    });
    const updated = await readJson(response, "Live edit");
    if (state.selectedKey === pending.key) {
      liveGameUi.record = updated; liveGameUi.dirty = false;
      renderLiveRecord(); refreshLiveRecordList();
    }
    byId("liveEditReviewDialog").close(); showToast(`Live ${pending.kind} record saved for game ${pending.key}`);
    refreshSelectedGameRankings();
  } catch (error) {
    byId("liveEditReviewError").hidden = false; byId("liveEditReviewError").textContent = error.message;
    if (error.status === 412) showLiveRecordError("This record changed during play. Keep your draft visible, then use Reload record to discard it and start from the latest values.");
  } finally {
    liveGameUi.saving = false; byId("confirmLiveEdit").disabled = false;
    for (const input of byId("liveRecordFields").querySelectorAll("[data-live-field]")) input.disabled = false;
    byId("liveRecordReload").disabled = !liveGameUi.record;
  }
}

document.addEventListener("DOMContentLoaded", () => {
  byId("refreshSelectedRankings").addEventListener("click", refreshSelectedGameRankings);
  for (const id of ["selectedRankingKind", "selectedRankingSearch", "selectedRankingLimit"]) byId(id).addEventListener("input", renderSelectedGameRankings);
  for (const button of document.querySelectorAll("[data-live-kind]")) button.addEventListener("click", () => {
    if (button.dataset.liveKind === liveGameUi.kind || !confirmLiveRecordNavigation()) return;
    liveGameUi.kind = button.dataset.liveKind; liveGameUi.record = null; liveGameUi.dirty = false; liveGameUi.offset = 0; liveGameUi.recordRequest++;
    byId("liveRecordList").replaceChildren();
    byId("liveRecordSearch").value = ""; renderLiveRecord(); refreshLiveRecordList();
  });
  byId("liveRecordSearch").addEventListener("input", () => { clearTimeout(liveGameUi.searchTimer); liveGameUi.offset = 0; liveGameUi.searchTimer = setTimeout(refreshLiveRecordList, 200); });
  byId("liveRecordPrevious").addEventListener("click", () => { liveGameUi.offset = Math.max(0, liveGameUi.offset - 50); refreshLiveRecordList(); });
  byId("liveRecordNext").addEventListener("click", () => { liveGameUi.offset += 50; refreshLiveRecordList(); });
  byId("liveRecordReload").addEventListener("click", () => { if (liveGameUi.record) loadLiveRecord(liveGameUi.record.kind, liveGameUi.record.id); });
  byId("liveRecordAdvanced").addEventListener("change", applyLiveAdvanced);
  byId("liveRecordForm").addEventListener("input", markLiveRecordDirty);
  byId("liveRecordForm").addEventListener("submit", reviewLiveRecord);
  byId("liveEditReviewForm").addEventListener("submit", saveLiveRecord);
  document.addEventListener("visibilitychange", syncLiveGamePolling);
  window.addEventListener("beforeunload", event => { if (liveGameUi.dirty) { event.preventDefault(); event.returnValue = ""; } });
});
