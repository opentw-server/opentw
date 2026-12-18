// Server navigation and account management. Game editing remains in app.js.
function roleLabel(role) {
  return { GameAdmin: "Game admin", ServerAdmin: "Server admin", SystemAdmin: "System admin" }[role] || "Administrator";
}

function normalizeConsoleIdentity(identity, authenticatedUserName) {
  const userName = identity?.userName || authenticatedUserName || "admin";
  const hasKnownRole = ["GameAdmin", "ServerAdmin", "SystemAdmin"].includes(identity?.role);
  const hasAuthorizationFlags = typeof identity?.canManageSystem === "boolean"
    || typeof identity?.canCreateGames === "boolean";
  if (!identity || typeof identity !== "object" || (!hasKnownRole && !hasAuthorizationFlags)) {
    // Older OpenTW processes authenticated every web operator as a full admin and
    // did not return a role object. Preserve that behavior while the process is
    // restarted to pick up the role-aware API served with this UI.
    return {
      id: `legacy:${userName}`,
      userName,
      displayName: userName,
      role: "SystemAdmin",
      gameKeys: [],
      enabled: true,
      version: 1,
      canManageSystem: true,
      canCreateGames: true,
      legacyServer: true
    };
  }

  const role = hasKnownRole
    ? identity.role
    : identity.canManageSystem === true
      ? "SystemAdmin"
      : identity.canCreateGames === true ? "ServerAdmin" : "GameAdmin";
  return {
    ...identity,
    id: identity.id || `session:${userName}`,
    userName,
    displayName: identity.displayName || userName,
    role,
    gameKeys: Array.isArray(identity.gameKeys) ? identity.gameKeys : [],
    canManageSystem: identity.canManageSystem ?? role === "SystemAdmin",
    canCreateGames: identity.canCreateGames ?? role !== "GameAdmin",
    legacyServer: false
  };
}

async function initializeConsole(identity, authenticatedUserName) {
  identity = normalizeConsoleIdentity(identity, authenticatedUserName);
  state.identity = identity;
  state.section = "dashboard";
  state.accounts = [];
  state.systemDirty = false;
  const canCreate = identity?.canCreateGames === true;
  byId("createGameButton").hidden = !canCreate;
  byId("galleryCreateButton").hidden = !canCreate;
  byId("removeGameSection").hidden = !canCreate;
  byId("systemNavigation").disabled = !identity?.canManageSystem;
  byId("systemNavigation").title = identity?.canManageSystem
    ? "Server identity and web accounts" : "Server settings require System admin access";
  byId("sidebarScope").textContent = roleLabel(identity?.role) + (canCreate
    ? " · all games" : " · assigned games only");
  for (const button of document.querySelectorAll("[data-console-route]")) {
    button.addEventListener("click", () => setConsoleSection(button.dataset.consoleRoute));
  }
  byId("galleryCreateButton").addEventListener("click", () => byId("createGameButton").click());
  byId("generalSettingsTab").addEventListener("click", () => switchSystemTab("general"));
  byId("accountSettingsTab").addEventListener("click", () => switchSystemTab("accounts"));
  byId("serverSettingsForm").addEventListener("submit", saveServerSettings);
  byId("serverShutdownForm").addEventListener("submit", event => {
    event.preventDefault();
    changeShutdown("schedule");
  });
  byId("abortShutdown").addEventListener("click", () => changeShutdown("abort"));
  byId("shutdownNow").addEventListener("click", () => changeShutdown("now"));
  clearInterval(state.shutdownRefreshTimer);
  state.shutdownRefreshTimer = setInterval(() => {
    if (state.section === "system" && state.identity?.canManageSystem &&
        document.body.classList.contains("authenticated") && !document.hidden)
      refreshShutdown();
  }, 1000);
  byId("reloadServerSettingsButton").addEventListener("click", () => {
    if (state.systemDirty && !window.confirm("Discard your unsaved server settings and reload the saved values?")) return;
    state.systemDirty = false;
    loadSystemSettings();
  });
  byId("serverSettingsForm").addEventListener("input", () => {
    state.systemDirty = true;
    byId("serverSettingsStatus").textContent = "Unsaved server settings";
  });
  byId("addAccountButton").addEventListener("click", () => editAccount());
  byId("accountRole").addEventListener("change", updateAccountRole);
  byId("accountForm").addEventListener("submit", saveAccount);
  byId("observerEligibilityForm").addEventListener("submit", addObserverEligibility);
  await refreshServerIdentity();
  setConsoleSection("dashboard");
}

async function refreshServerIdentity() {
  if (state.identity?.legacyServer) {
    state.serverIdentity = { serverName: "OpenTW" };
    byId("dashboardServerName").textContent = state.serverIdentity.serverName;
    byId("dashboardWelcome").textContent = "Your games, players and operations at a glance.";
    renderConsoleHeader();
    return;
  }
  try {
    const response = await api("/admin/api/system/summary", { json: false });
    state.serverIdentity = await readJson(response, "Server identity");
    byId("dashboardServerName").textContent = state.serverIdentity.serverName;
    byId("dashboardWelcome").textContent = state.identity?.canCreateGames
      ? "Your games, players and operations at a glance."
      : "Your assigned games, players and operations at a glance.";
    renderConsoleHeader();
  } catch (error) { showToast(error.message, true); }
}

function renderConsoleHeader() {
  if (state.section === "game" && selectedGame()) {
    const game = selectedGame();
    byId("gameTitle").textContent = game.name;
    byId("gameMeta").textContent = `Games / ${game.key} · ${game.sectorCount.toLocaleString()} sectors`;
    renderScheduledRebangIndicator();
    return;
  }
  byId("gameTitle").textContent = { dashboard: "Dashboard", live: "Live games", games: "Games", system: "Settings" }[state.section] || "Dashboard";
  byId("gameMeta").textContent = (state.serverIdentity?.serverName || "OpenTW") + " / " +
    ({ dashboard: "Overview", live: "Players and events", games: "Game slots", system: "Server administration" }[state.section] || "Overview");
  renderScheduledRebangIndicator();
}

function setConsoleSection(section) {
  if (section === "system" && !state.identity?.canManageSystem) return;
  if (section === "game" && !state.selectedKey) section = "games";
  state.section = section;
  for (const [name, id] of Object.entries({ dashboard: "dashboardPage", live: "livePage", games: "gamesPage", system: "systemPage", game: "gameWorkspace" })) {
    byId(id).hidden = name !== section;
  }
  for (const button of document.querySelectorAll(".primary-nav-item")) {
    const active = button.dataset.consoleRoute === (section === "game" ? "games" : section === "live" ? "dashboard" : section);
    button.classList.toggle("active", active);
    if (active) button.setAttribute("aria-current", "page");
    else button.removeAttribute("aria-current");
  }
  renderConsoleHeader();
  renderGameList();
  document.body.classList.remove("sidebar-open");
  window.scrollTo(0, 0);
  if (section === "system") loadSystemSettings();
  if (section === "dashboard") refreshOperations().catch(error => showToast(error.message, true));
  setDashboardRankingsActive(section === "dashboard");
  setLiveViewActive(section === "live");
  syncLiveGamePolling();
}

function openConsoleGame(key) {
  const previous = state.selectedKey;
  if (previous !== key) selectGame(key);
  if (state.selectedKey !== key) return; // The operator declined to discard their draft.
  setConsoleSection("game");
  if (previous !== key) selectSettingsCategory("essentials");
  switchTab("overview");
  byId("importKey").value = key;
  byId("replaceImport").checked = true;
  byId("importKey").readOnly = !state.identity?.canCreateGames;
  byId("replaceImport").disabled = !state.identity?.canCreateGames;
  refreshDashboard().catch(error => showToast(error.message, true));
  loadObserverEligibility().catch(error => showToast(error.message, true));
}

async function loadObserverEligibility() {
  const game = selectedGame();
  if (!game) return;
  const response = await api(`/admin/api/v2/games/${encodeURIComponent(game.key)}/observer-eligibility`, { json: false });
  const result = await readJson(response, "Observer eligibility");
  renderObserverEligibility(result.accountNames || []);
}

function renderObserverEligibility(accountNames) {
  const list = byId("observerEligibilityList");
  list.replaceChildren();
  if (!accountNames.length) {
    list.className = "admin-data-list empty-state";
    list.textContent = "No Observer accounts authorized.";
    return;
  }

  list.className = "admin-data-list";
  for (const accountName of accountNames) {
    const row = document.createElement("div");
    row.className = "account-row";
    const label = document.createElement("div");
    label.innerHTML = `<strong>${escapeHtml(accountName)}</strong><small>Eligible at first character creation</small>`;
    const remove = document.createElement("button");
    remove.type = "button";
    remove.className = "secondary";
    remove.textContent = "Revoke";
    remove.addEventListener("click", () => setObserverEligibility(accountName, false));
    row.append(label, remove);
    list.append(row);
  }
}

async function addObserverEligibility(event) {
  event.preventDefault();
  const accountName = byId("observerAccountName").value.trim();
  if (!accountName) return;
  await setObserverEligibility(accountName, true);
  byId("observerAccountName").value = "";
}

async function setObserverEligibility(accountName, enabled) {
  const game = selectedGame();
  if (!game) return;
  const button = byId("addObserverEligibility");
  button.disabled = true;
  try {
    const response = await api(
      `/admin/api/v2/games/${encodeURIComponent(game.key)}/observer-eligibility/${encodeURIComponent(accountName)}`,
      { method: "PUT", body: JSON.stringify({ enabled }) });
    const result = await readJson(response, "Observer eligibility");
    renderObserverEligibility(result.accountNames || []);
    showToast(enabled ? "Observer eligibility granted" : "Observer eligibility revoked");
  } catch (error) {
    showToast(error.message, true);
  } finally {
    button.disabled = false;
  }
}

function renderConsoleGames() {
  byId("dashboardGames").textContent = state.games.length;
  byId("dashboardPlayers").textContent = state.games.reduce((sum, game) => sum + game.onlinePlayers, 0).toLocaleString();
  byId("dashboardScope").textContent = state.identity?.canCreateGames ? "All games on this server" : "Games assigned to you";
  const rows = byId("dashboardGameList");
  const gallery = byId("gameGallery");
  rows.replaceChildren();
  gallery.replaceChildren();
  if (!state.games.length) {
    const message = state.identity?.canCreateGames ? "No games yet. Create your first game from Games." : "No games assigned. Ask a System admin to grant game access.";
    rows.textContent = message;
    gallery.textContent = message;
    return;
  }
  for (const game of state.games) {
    const row = document.createElement("button");
    row.type = "button";
    row.className = "dashboard-game";
    row.innerHTML = `<span class="game-key">${escapeHtml(game.key)}</span><span><strong>${escapeHtml(game.name)}</strong><small>Revision ${game.revision}</small></span><span class="dashboard-sectors">${game.sectorCount.toLocaleString()}<small>sectors</small></span><span>${game.onlinePlayers} online</span><span class="open-game-label">Configure →</span>`;
    row.addEventListener("click", () => openConsoleGame(game.key));
    rows.append(row);
    const card = document.createElement("button");
    card.type = "button";
    card.className = "gallery-game";
    card.innerHTML = `<span class="gallery-title"><span class="game-key">${escapeHtml(game.key)}</span><strong>${escapeHtml(game.name)}</strong></span><small>${game.sectorCount.toLocaleString()} sectors<br>${game.onlinePlayers} players online · revision ${game.revision}</small><span class="open-game-label">Open configuration →</span>`;
    card.addEventListener("click", () => openConsoleGame(game.key));
    gallery.append(card);
  }
}

const rankingMetricDefinitions = {
  credits: { property: "totalCredits", label: "Credits" },
  fighters: { property: "totalFighters", label: "Fighters" },
  colonists: { property: "totalColonists", label: "Colonists" },
  experience: { property: "experience", label: "Experience" }
};

function setDashboardRankingsActive(active) {
  clearTimeout(state.rankingsRefreshTimer);
  state.rankingsRefreshTimer = null;
  if (active) refreshDashboardRankings();
}

async function refreshDashboardRankings() {
  if (state.rankingsLoading || state.section !== "dashboard") return;
  state.rankingsLoading = true;
  const status = byId("dashboardRankingsStatus");
  status.textContent = state.rankings.length ? "Updating…" : "Loading…";
  try {
    const response = await api("/admin/api/v2/rankings", { json: false });
    state.rankings = await readJson(response, "Game rankings");
    renderDashboardRankings();
    status.textContent = `Updated ${new Date().toLocaleTimeString([], { hour: "numeric", minute: "2-digit", second: "2-digit" })}`;
  } catch (error) {
    status.textContent = "Update unavailable";
    console.warn("Unable to refresh game rankings", error);
  } finally {
    state.rankingsLoading = false;
    if (state.section === "dashboard") {
      state.rankingsRefreshTimer = setTimeout(refreshDashboardRankings, 15000);
    }
  }
}

function renderDashboardRankings() {
  const container = byId("dashboardRankings");
  container.replaceChildren();
  if (!state.rankings.length) {
    container.className = "game-rankings empty-state";
    container.textContent = "No open games with registered players.";
    return;
  }
  container.className = "game-rankings";
  for (const game of state.rankings) {
    const metric = state.rankingMetrics[game.key] || "credits";
    const card = document.createElement("article");
    card.className = "game-ranking-card";

    const header = document.createElement("header");
    header.className = "game-ranking-header";
    header.innerHTML =
      `<div class="ranking-game-identity"><span class="game-key">${escapeHtml(game.key)}</span>` +
      `<div><h3>${escapeHtml(game.name)}</h3><small>${escapeHtml(formatAccessMode(game.accessMode))} · ${game.players.length.toLocaleString()} player${game.players.length === 1 ? "" : "s"}</small></div></div>`;
    const controls = document.createElement("div");
    controls.className = "ranking-metric-tabs";
    controls.setAttribute("role", "group");
    controls.setAttribute("aria-label", `Rank ${game.name} by`);
    for (const [name, definition] of Object.entries(rankingMetricDefinitions)) {
      const button = document.createElement("button");
      button.type = "button";
      button.className = name === metric ? "active" : "";
      button.textContent = definition.label;
      button.setAttribute("aria-pressed", String(name === metric));
      button.addEventListener("click", () => {
        state.rankingMetrics[game.key] = name;
        renderDashboardRankings();
      });
      controls.append(button);
    }
    header.append(controls);

    const columns = document.createElement("div");
    columns.className = "ranking-columns";
    columns.append(
      renderRankingTable("Player rankings", game.players, metric, "player"),
      renderRankingTable("Corporation rankings", game.corporations, metric, "corporation")
    );
    card.append(header, columns);
    container.append(card);
  }
}

function renderRankingTable(title, entries, metric, kind) {
  const panel = document.createElement("section");
  panel.className = "ranking-table-panel";
  const heading = document.createElement("div");
  heading.className = "ranking-table-heading";
  heading.innerHTML = `<h4>${escapeHtml(title)}</h4><span>Ranked by ${escapeHtml(rankingMetricDefinitions[metric].label)}</span>`;
  panel.append(heading);
  if (!entries.length) {
    const empty = document.createElement("p");
    empty.className = "ranking-empty";
    empty.textContent = kind === "corporation"
      ? "No corporations have registered members."
      : "No registered players.";
    panel.append(empty);
    return panel;
  }

  const property = rankingMetricDefinitions[metric].property;
  const sorted = [...entries].sort((left, right) => {
    const difference = Number(right[property] || 0) - Number(left[property] || 0);
    if (difference) return difference;
    const leftName = kind === "player" ? left.playerName : left.corporationName;
    const rightName = kind === "player" ? right.playerName : right.corporationName;
    return leftName.localeCompare(rightName, undefined, { sensitivity: "base" });
  });
  const list = document.createElement("ol");
  list.className = "ranking-list";
  for (const [index, entry] of sorted.entries()) {
    const item = document.createElement("li");
    item.className = "ranking-row";
    const name = kind === "player" ? entry.playerName : entry.corporationName;
    const secondary = kind === "player"
      ? entry.corporationNumber > 0
        ? `Corp ${entry.corporationNumber} · ${entry.corporationName}`
        : "Independent trader"
      : `${entry.memberNames.length} member${entry.memberNames.length === 1 ? "" : "s"} · ${entry.memberNames.join(", ")}`;
    item.innerHTML =
      `<span class="ranking-position">${index + 1}</span>` +
      `<span class="ranking-name"><strong>${escapeHtml(name)}${kind === "player" && entry.isShipDestroyed ? ' <span class="ranking-dead">Ship destroyed</span>' : kind === "player" && entry.isOnline ? '<i class="ranking-online" title="Online now" aria-label="Online now"></i>' : ""}</strong><small>${escapeHtml(secondary)}</small></span>` +
      renderRankingMetrics(entry, metric);
    list.append(item);
  }
  panel.append(list);
  return panel;
}

function renderRankingMetrics(entry, activeMetric) {
  return `<span class="ranking-values">${Object.entries(rankingMetricDefinitions).map(([name, definition]) =>
    `<span class="ranking-value${name === activeMetric ? " active" : ""}"><small>${escapeHtml(definition.label)}</small><strong>${formatRankingNumber(entry[definition.property])}</strong></span>`
  ).join("")}</span>`;
}

function formatRankingNumber(value) {
  return Number(value || 0).toLocaleString();
}

function formatAccessMode(mode) {
  return {
    Multiplayer: "Multiplayer open",
    SinglePlayer: "Single-player open",
    SingleCorporation: "Single-corporation open"
  }[mode] || "Open";
}

function renderConsoleOperations() {
  const terminal = ["Completed", "Failed", "Canceled"];
  byId("dashboardJobs").textContent = state.operations.filter(o => !terminal.includes(o.status)).length;
  byId("dashboardAttention").textContent = state.operations.filter(o => o.status === "Failed").length;
  renderOperations(byId("dashboardOperationList"), state.operations.slice(0, 5));
}

function switchSystemTab(tab) {
  byId("generalSettingsPanel").hidden = tab !== "general";
  byId("accountSettingsPanel").hidden = tab !== "accounts";
  for (const [name, id] of [["general", "generalSettingsTab"], ["accounts", "accountSettingsTab"]]) {
    byId(id).classList.toggle("active", name === tab);
    byId(id).setAttribute("aria-selected", String(name === tab));
  }
  if (tab === "accounts") loadAccounts();
}

async function loadSystemSettings() {
  if (state.identity?.canManageSystem && !state.identity?.legacyServer) refreshShutdown();
  if (state.identity?.legacyServer) {
    byId("systemUpgradeNotice").hidden = false;
    byId("systemSettingsContent").hidden = true;
    byId("accountSettingsTab").disabled = true;
    return;
  }
  try {
    if (state.systemDirty) return;
    byId("systemUpgradeNotice").hidden = true;
    byId("systemSettingsContent").hidden = false;
    byId("accountSettingsTab").disabled = false;
    const response = await api("/admin/api/system/settings", { json: false });
    const result = await readJson(response, "Server settings");
    state.serverSettings = result.settings;
    byId("serverName").value = result.settings.serverName;
    byId("serverAdmin").value = result.settings.serverAdmin;
    byId("serverAdminContact").value = result.settings.adminContact;
    byId("publicOnlineNamesVisible").checked = result.settings.publicOnlineNamesVisible !== false;
    byId("serverSettingsStatus").textContent = "All changes saved";
    const items = [
      ["Admin endpoint", result.runtime.binding + ":" + result.runtime.adminPort],
      ["Server timezone", result.runtime.timeZone],
      ["Browser session", result.runtime.sessionHours + " hours; revoked on account changes"],
      ["Authentication", result.runtime.authentication]
    ];
    byId("serverRuntime").innerHTML = items.map(([label, value]) => `<div><dt>${escapeHtml(label)}</dt><dd>${escapeHtml(value)}</dd></div>`).join("");
  } catch (error) { showToast(error.message, true); }
}

function renderShutdown(status) {
  state.shutdown = status;
  byId("shutdownStatus").textContent = status.stopping
    ? "Disconnecting players and saving state"
    : status.pending ? `Shutdown in ${status.secondsRemaining} seconds${status.signalRequested ? " (service stop)" : ""}`
      : "No shutdown pending";
  byId("scheduleShutdown").disabled = status.pending;
  byId("shutdownDelayMinutes").disabled = status.pending;
  byId("shutdownMessage").disabled = status.pending;
  byId("abortShutdown").disabled = !status.canCancel;
  byId("shutdownNow").disabled = !status.pending || status.stopping;
}

async function refreshShutdown() {
  if (state.shutdownLoading || state.shutdownChanging) return;
  state.shutdownLoading = true;
  try {
    const response = await api("/admin/api/system/shutdown", { json: false });
    renderShutdown(await readJson(response, "Server shutdown"));
  } catch (error) {
    byId("shutdownStatus").textContent = state.shutdown?.stopping ? "Server stopped or unavailable" : error.message;
    byId("scheduleShutdown").disabled = true;
    byId("abortShutdown").disabled = true;
    byId("shutdownNow").disabled = true;
  } finally { state.shutdownLoading = false; }
}

async function changeShutdown(action) {
  if (state.shutdownChanging) return;
  if (action !== "abort" && !window.confirm(action === "now"
    ? "Override the countdown and disconnect all players now?"
    : "Shut down the entire server? All connected players will be disconnected after the warning delay.")) return;
  state.shutdownChanging = true;
  for (const id of ["scheduleShutdown", "abortShutdown", "shutdownNow"]) byId(id).disabled = true;
  try {
    const path = "/admin/api/system/shutdown" + (action === "schedule" ? "" : "/" + action);
    const payload = action === "schedule"
      ? { delaySeconds: Number(byId("shutdownDelayMinutes").value) * 60,
          message: byId("shutdownMessage").value, confirmation: "SHUTDOWN" }
      : { confirmation: "SHUTDOWN" };
    const response = await api(path, { method: "POST", body: JSON.stringify(payload) });
    renderShutdown(await readJson(response, "Server shutdown"));
  } catch (error) { showToast(error.message, true); }
  finally { state.shutdownChanging = false; await refreshShutdown(); }
}

async function saveServerSettings(event) {
  event.preventDefault();
  byId("saveServerSettings").disabled = true;
  try {
    const response = await api("/admin/api/system/settings", {
      method: "PUT", body: JSON.stringify({
        serverName: byId("serverName").value,
        serverAdmin: byId("serverAdmin").value,
        adminContact: byId("serverAdminContact").value,
        publicOnlineNamesVisible: byId("publicOnlineNamesVisible").checked,
        revision: state.serverSettings.revision
      })
    });
    state.serverSettings = await readJson(response, "Server settings");
    state.systemDirty = false;
    byId("serverSettingsStatus").textContent = "Server settings saved";
    await refreshServerIdentity();
    showToast("Server settings saved");
  } catch (error) {
    byId("serverSettingsStatus").textContent = error.message;
    showToast(error.message, true);
  } finally { byId("saveServerSettings").disabled = false; }
}

async function loadAccounts() {
  try {
    const response = await api("/admin/api/system/accounts", { json: false });
    state.accounts = await readJson(response, "Web accounts");
    byId("accountList").replaceChildren();
    for (const account of state.accounts) {
      const row = document.createElement("div");
      row.className = "account-row";
      const scope = account.role === "GameAdmin" ? (account.gameKeys.join(", ") || "No games assigned") : "All games";
      row.innerHTML = `<div><strong>${escapeHtml(account.displayName)}</strong><small>${escapeHtml(account.userName)}${account.id === state.identity.id ? " · you" : ""}</small></div><div><span class="badge">${roleLabel(account.role)}</span><small>${account.enabled ? "Enabled" : "Disabled"}</small></div><span class="account-assigned">${escapeHtml(scope)}</span>`;
      const edit = document.createElement("button");
      edit.type = "button";
      edit.className = "secondary";
      edit.textContent = "Edit";
      edit.setAttribute("aria-label", "Edit " + account.userName);
      edit.addEventListener("click", () => editAccount(account));
      row.append(edit);
      byId("accountList").append(row);
    }
  } catch (error) { showToast(error.message, true); }
}

function editAccount(account = null) {
  state.editingAccount = account;
  byId("accountDialogTitle").textContent = account ? "Edit web account" : "Add web account";
  byId("accountLogin").value = account?.userName || "";
  byId("accountDisplayName").value = account?.displayName || "";
  byId("accountRole").value = account?.role || "GameAdmin";
  byId("accountEnabled").checked = account?.enabled ?? true;
  byId("accountPassword").value = "";
  byId("accountPassword").required = !account;
  byId("accountPasswordLabel").textContent = account ? "New password (optional)" : "Password";
  byId("accountPasswordHint").textContent = account ? "Leave the password blank to keep it. New passwords need at least 8 characters." : "Use at least 8 characters.";
  byId("accountError").textContent = "";
  byId("accountGameChoices").replaceChildren();
  for (const game of state.games) {
    const label = document.createElement("label");
    label.className = "check-row";
    const checkbox = document.createElement("input");
    checkbox.type = "checkbox";
    checkbox.value = game.key;
    checkbox.checked = (account?.gameKeys || []).some(k => k.toLowerCase() === game.key.toLowerCase());
    label.append(checkbox, document.createTextNode(game.key + " · " + game.name));
    byId("accountGameChoices").append(label);
  }
  updateAccountRole();
  byId("accountDialog").showModal();
  byId("accountLogin").focus();
}

function updateAccountRole() {
  byId("accountAssignments").hidden = byId("accountRole").value !== "GameAdmin";
}

async function saveAccount(event) {
  event.preventDefault();
  byId("saveAccountButton").disabled = true;
  try {
    const account = state.editingAccount;
    await api("/admin/api/system/accounts" + (account ? "/" + encodeURIComponent(account.id) : ""), {
      method: account ? "PUT" : "POST",
      body: JSON.stringify({
        userName: byId("accountLogin").value.trim(),
        displayName: byId("accountDisplayName").value.trim(),
        role: byId("accountRole").value,
        gameKeys: [...byId("accountGameChoices").querySelectorAll("input:checked")].map(input => input.value),
        enabled: byId("accountEnabled").checked,
        password: byId("accountPassword").value || null,
        version: account?.version || 0
      })
    });
    byId("accountDialog").close();
    if (account?.id === state.identity.id) {
      window.location.reload();
      return;
    }
    await loadAccounts();
    showToast("Web account saved. Existing sessions for that account were revoked.");
  } catch (error) { byId("accountError").textContent = error.message; }
  finally { byId("saveAccountButton").disabled = false; }
}
