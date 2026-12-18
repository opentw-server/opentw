const state = {
  section: "dashboard",
  identity: null,
  games: [],
  presets: [],
  catalogDefaults: { shipClasses: [], planetClasses: [] },
  catalogModes: { ship: "default", planet: "default" },
  catalogEditors: {
    ship: { definitions: [], selectedIndex: 0 },
    planet: { definitions: [], selectedIndex: 0 }
  },
  alienRaces: [],
  alienBehaviorIndex: 0,
  alienDependenciesNormalized: false,
  generationSeed: 1,
  schema: null,
  schemaByField: new Map(),
  operations: [],
  sessions: [],
  activity: [],
  rankings: [],
  rankingMetrics: {},
  rankingsRefreshTimer: null,
  rankingsLoading: false,
  selectedKey: null,
  activeTab: "overview",
  activeCategory: "essentials",
  baselineConfiguration: null,
  baselineRevision: 1,
  hasUnsavedChanges: false,
  saving: false,
  eventAbortController: null,
  eventRefreshTimer: null,
  lastEventSequence: Number(sessionStorage.getItem("opentwAdminEventSequence") || 0),
  pendingPatch: null,
  conflict: null,
  pendingAction: null,
  gameOpeningRules: { gameOpeningAtUtc: null, truceDurationMinutes: 0, allowLimpetMinesDuringTruce: true },
  scheduledRebangOperation: null,
  toastTimer: null
};

const byId = id => document.getElementById(id);
const numeric = id => Number(byId(id).value);
const hundredths = id => Math.round(Number(byId(id).value) * 100);

function randomUniverseSeed() {
  const value = new Uint32Array(1);
  crypto.getRandomValues(value);
  return value[0] & 0x7fffffff || 1;
}

function formatCombatOdds(times100) {
  return (Number(times100 || 0) / 100).toFixed(2).replace(/0$/, "");
}

function headers(includeJson = true) {
  const result = { "X-OpenTW-Admin": "1" };
  const token = (sessionStorage.getItem("opentwAdminToken") || "").trim();
  if (includeJson) result["Content-Type"] = "application/json";
  if (token) result.Authorization = `Bearer ${token}`;
  return result;
}

async function api(path, options = {}) {
  const response = await fetch(path, {
    ...options,
    credentials: "same-origin",
    headers: { ...headers(options.json !== false), ...(options.headers || {}) }
  });
  if (!response.ok) {
    let message = `${response.status} ${response.statusText}`;
    let payload = null;
    try {
      payload = await response.json();
      if (payload.error) message = payload.error;
    } catch {
      // Preserve the HTTP status when the response is not JSON.
    }
    if (response.status === 401) {
      showAuthenticationScreen("Your administrator session has expired. Sign in again.");
    }
    const error = new Error(message);
    error.status = response.status;
    error.details = payload;
    throw error;
  }
  return response;
}

async function readJson(response, context = "OpenTW administration") {
  const contentType = (response.headers.get("content-type") || "").toLowerCase();
  if (!contentType.includes("application/json") && !contentType.includes("+json")) {
    throw new Error(`${context} returned an unexpected server response. Refresh the page and try again.`);
  }
  try {
    return await response.json();
  } catch {
    throw new Error(`${context} returned malformed configuration data. Refresh the page and try again.`);
  }
}

async function readAuthentication() {
  try {
    const response = await fetch("/admin/auth/session", {
      cache: "no-store",
      credentials: "same-origin",
      headers: headers(false)
    });
    if (!response.ok) return { authenticated: false };
    return readJson(response, "Administrator session");
  } catch {
    return { authenticated: false, unavailable: true };
  }
}

function showAuthenticationScreen(message = "") {
  setLiveViewActive(false);
  document.body.classList.remove("authenticated", "sidebar-open");
  document.body.classList.add("auth-required");
  byId("loginError").textContent = message;
  requestAnimationFrame(() => byId("loginUserName").focus());
}

function showAdministration(userName) {
  for (const name of document.querySelectorAll(".account-name")) {
    name.textContent = userName || "admin";
  }
  document.body.classList.remove("auth-pending", "auth-required");
  document.body.classList.add("authenticated");
}

async function signIn(event) {
  event.preventDefault();
  const button = byId("loginButton");
  button.disabled = true;
  button.textContent = "Signing in…";
  byId("loginError").textContent = "";
  try {
    const response = await fetch("/admin/auth/login", {
      method: "POST",
      credentials: "same-origin",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        userName: byId("loginUserName").value.trim(),
        password: byId("loginPassword").value
      })
    });
    const result = await readJson(response, "Administrator sign-in");
    if (!response.ok) throw new Error(result.error || "Sign in failed.");
    const sessionResponse = await fetch("/admin/auth/session", {
      cache: "no-store",
      credentials: "same-origin"
    });
    const authentication = await readJson(sessionResponse, "Administrator session");
    if (!sessionResponse.ok || !authentication.authenticated) {
      throw new Error(
        "Sign-in succeeded, but this browser did not retain the session cookie. Allow cookies for this site and try again."
      );
    }
    byId("loginPassword").value = "";
    await startAdministration(authentication);
  } catch (error) {
    byId("loginError").textContent = error.message;
    byId("loginPassword").focus();
    byId("loginPassword").select();
    button.disabled = false;
    button.textContent = "Sign in";
  }
}

async function startAdministration(authentication) {
  if (state.identity) {
    window.location.reload();
    return;
  }
  showAdministration(authentication.userName);
  await initializeConsole(authentication.identity, authentication.userName);
  await loadSchema();
  initializeSettingsWorkspace();
  await Promise.all([loadPresets(), loadCatalogDefaults()]);
  await refreshGames();
  connectEventStream();
}

async function signOut() {
  sessionStorage.removeItem("opentwAdminToken");
  try {
    await fetch("/admin/auth/logout", {
      method: "POST",
      credentials: "same-origin"
    });
  } finally {
    window.location.reload();
  }
}

async function refreshGames(preferredKey = state.selectedKey) {
  setConnection("Connecting");
  try {
    const response = await api("/admin/api/games", { json: false });
    state.games = await readJson(response, "Game list");
    renderGameList();
    const selected = state.games.find(game => game.key === preferredKey);
    if (!state.hasUnsavedChanges || selected?.key !== state.selectedKey) {
      selectGame(selected?.key || null);
    } else {
      renderSelectedGameHeader(selected);
    }
    setConnection("Connected");
    setLiveUpdateStatus();
    renderConsoleGames();
    renderConsoleHeader();
    await refreshDashboard();
  } catch (error) {
    setConnection("Authorization required", false);
    showToast(error.message, true);
  }
}

async function loadCatalogDefaults() {
  try {
    const response = await api("/admin/api/catalog-defaults", { json: false });
    state.catalogDefaults = await readJson(response, "Catalog defaults");
  } catch (error) {
    state.catalogDefaults = { shipClasses: [], planetClasses: [] };
    console.warn("OpenTW default catalogs unavailable", error);
  }
}

function renderGameList() {
  const list = byId("gameList");
  list.replaceChildren();
  byId("gameCount").textContent = String(state.games.length);
  for (const game of state.games) {
    const button = document.createElement("button");
    button.type = "button";
    button.className = `game-item${state.section === "game" && game.key === state.selectedKey ? " active" : ""}`;
    button.innerHTML =
      `<span class="game-key">${escapeHtml(game.key)}</span>` +
      `<span><strong>${escapeHtml(game.name)}</strong>` +
      `<span>${game.sectorCount.toLocaleString()} sectors · ${game.onlinePlayers} online · r${game.revision ?? 1}</span></span>`;
    button.addEventListener("click", () => {
      openConsoleGame(game.key);
    });
    list.append(button);
  }
}

function selectGame(key) {
  if (key !== state.selectedKey && !confirmLiveRecordNavigation()) return;
  if (state.hasUnsavedChanges && key !== state.selectedKey &&
      !window.confirm("Discard the unsaved configuration draft?")) return;
  state.selectedKey = key;
  resetLiveGameSelection(key);
  renderGameList();
  const game = selectedGame();
  const disabled = !game;
  for (const element of document.querySelectorAll(
    "#settingsForm input, #settingsForm select, #settingsForm button, " +
    "#rebangButton, #resetButton, #removeGameButton, #exportButton"
  )) {
    element.disabled = disabled;
  }
  if (!game) {
    renderConsoleHeader();
    return;
  }

  renderSelectedGameHeader(game);
  byId("gameKey").value = game.key;
  byId("gameName").value = game.name;
  byId("gameDescription").value = game.description || "";
  const generation = game.generationSettings || {
    sectorCount: game.sectorCount,
    seed: 1,
    averageWarpsTimes100: 350,
    portPercent: 40,
    planetPercent: 20,
    classNinePortCount: 0,
    protectedFedSpaceSectorCount: 10,
    specialPortFirepowerPercent: 100,
    maximumPlanets: 0,
    maximumCourseLength: 20,
    maximumUsers: 200,
    maximumShips: 800,
    allowBuyouts: false,
    maximumShipsPerCorporation: 2000,
    maximumPlanetsPerCorporation: 10000,
    maximumShipsPerUser: 500,
    maximumPlanetsPerUser: 5000,
    initialPortPopulationPercent: 95,
    twoWayWarpDensityPercent: 30,
    oneWayWarpDensityPercent: 3,
    bubbleCount: 0,
    minimumBubbleSize: 100,
    maximumBubbleSize: 900,
    minimumBubbleLinks: 1,
    maximumBubbleLinks: 4,
    minimumLinkTunnelDepth: 0,
    maximumLinkTunnelDepth: 0,
    ferrengalPlacement: "Maybe"
  };
  fillGenerationSettings(generation, game.alienRaces || []);
  const correctedAlienDependencies = state.alienDependenciesNormalized;
  fillGameplayRules(game.gameplayRules);
  byId("undergroundPassword").value = "";
  byId("undergroundPassword").placeholder = game.undergroundPasswordConfigured
    ? "Configured — enter a replacement only"
    : "Enter a password";
  fillRefitPrices(game.refitPrices || defaultRefitPrices());
  byId("configurationRevision").textContent = `Revision ${game.revision ?? 1}`;
  byId("settingsState").textContent = "No changes";
  state.hasUnsavedChanges = false;
  state.baselineConfiguration = readConfiguration();
  if (correctedAlienDependencies) {
    state.baselineConfiguration.generationSettings.alienRaces =
      structuredClone(generation.alienRaces ?? game.alienRaces ?? []);
  }
  state.baselineRevision = game.revision ?? 1;
  updateOverview(game);
  applyDependencies();
  restoreDraftIfAvailable(game.key);
  if (correctedAlienDependencies && !state.hasUnsavedChanges) {
    markSettingsDirty("Corrected inconsistent alien behavior — review and apply");
  }
}

function renderSelectedGameHeader(game) {
  if (!game) return;
  byId("gameTitle").textContent = game.name;
  byId("gameMeta").textContent =
    `${game.key} · ${game.sectorCount.toLocaleString()} sectors`;
  byId("onlineBadge").textContent = `${game.onlinePlayers} online`;
  byId("configurationRevision").textContent = `Revision ${game.revision ?? 1}`;
  renderConsoleHeader();
}

const terminalOperationStatuses = new Set(["Completed", "Failed", "Canceled"]);

function scheduledRebangForGame(key = state.selectedKey) {
  if (!key) return null;
  return state.operations
    .filter(operation =>
      operation.kind === "Rebang" &&
      operation.timing === "MaintenanceWindow" &&
      !terminalOperationStatuses.has(operation.status) &&
      operation.gameKey?.toLowerCase() === key.toLowerCase())
    .sort((left, right) => new Date(left.notBeforeUtc) - new Date(right.notBeforeUtc))[0] || null;
}

function renderScheduledRebangIndicator() {
  const operation = state.section === "game" ? scheduledRebangForGame() : null;
  state.scheduledRebangOperation = operation;
  const button = byId("scheduledRebangButton");
  button.hidden = !operation;
  if (!operation) return;
  const scheduledAt = new Date(operation.notBeforeUtc);
  byId("scheduledRebangTime").textContent = Number.isFinite(scheduledAt.getTime())
    ? scheduledAt.toLocaleString()
    : "Schedule available";
}

function toLocalDateTimeInput(value) {
  const date = new Date(value);
  if (!Number.isFinite(date.getTime())) return "";
  const local = new Date(date.getTime() - date.getTimezoneOffset() * 60_000);
  return local.toISOString().slice(0, 16);
}

function defaultScheduledDateTime() {
  return toLocalDateTimeInput(Date.now() + 60 * 60 * 1000);
}

function openScheduledRebang(operation = scheduledRebangForGame()) {
  if (!operation) return;
  state.scheduledRebangOperation = operation;
  const game = state.games.find(item =>
    item.key.toLowerCase() === operation.gameKey?.toLowerCase());
  byId("scheduledRebangGame").textContent = game
    ? `${game.key} · ${game.name}`
    : operation.gameKey || "Scheduled game";
  byId("scheduledRebangAt").value = toLocalDateTimeInput(operation.notBeforeUtc);
  byId("scheduledRebangDialog").showModal();
  byId("scheduledRebangAt").focus();
}

async function saveScheduledRebang(event) {
  event.preventDefault();
  const operation = state.scheduledRebangOperation;
  if (!operation || !byId("scheduledRebangForm").reportValidity()) return;
  try {
    const response = await api(
      `/admin/api/v2/operations/${encodeURIComponent(operation.id)}/schedule`,
      {
        method: "PUT",
        body: JSON.stringify({
          notBeforeUtc: new Date(byId("scheduledRebangAt").value).toISOString()
        })
      });
    const revised = await readJson(response, "Scheduled rebang update");
    byId("scheduledRebangDialog").close();
    showToast(`Rebang rescheduled for ${new Date(revised.notBeforeUtc).toLocaleString()}`);
    await refreshOperations(revised.id);
  } catch (error) {
    showToast(error.message, true);
  }
}

async function cancelScheduledRebang() {
  const operation = state.scheduledRebangOperation;
  if (!operation) return;
  if (await cancelOperation(operation.id)) byId("scheduledRebangDialog").close();
}

async function loadSchema() {
  try {
    const response = await api("/admin/api/v2/configuration-schema", { json: false });
    state.schema = await readJson(response, "Configuration schema");
    state.schemaByField.clear();
    for (const field of state.schema.fields || []) {
      const id = field.path.split("/").at(-1);
      if (!state.schemaByField.has(id)) state.schemaByField.set(id, field);
    }
    refreshFieldMetadataPresentation();
  } catch (error) {
    console.warn("OpenTW configuration metadata unavailable", error);
  }
}

function refreshFieldMetadataPresentation() {
  const form = byId("settingsForm");
  if (!form || !byId("settingsCategoryContent")?.children.length) return;
  for (const label of form.querySelectorAll("label")) {
    const control = label.querySelector("input, select, textarea");
    if (!control?.id) continue;
    const metadata = state.schemaByField.get(control.id);
    if (metadata?.advanced) label.classList.add("advanced-field");
    const badge = label.querySelector(".impact-badge");
    if (!badge) continue;
    const impact = impactForField(control.id);
    badge.className = `impact-badge impact-${impact.kind}`;
    badge.textContent = impact.label;
    if (metadata?.description) label.title = metadata.description;
  }
  applyAdvancedVisibility();
}

function updateOverview(game = selectedGame()) {
  if (!game) return;
  byId("overviewRevision").textContent = `Revision ${game.revision ?? 1}`;
  byId("overviewPersistence").textContent = "Durable";
  byId("overviewUniverse").textContent = `${game.sectorCount.toLocaleString()} sectors`;
  const planned = game.generationSettings?.sectorCount;
  byId("overviewPlan").textContent = planned && planned !== game.sectorCount
    ? `${planned.toLocaleString()} sectors planned for rebang`
    : "Current universe matches the stored plan";
  byId("overviewSessions").textContent = `${game.onlinePlayers} online`;
  const rules = game.gameplayRules;
  renderGameOpeningSummary(rules);
  byId("overviewExtern").textContent =
    `${String(rules.externHourLocal ?? 0).padStart(2, "0")}:` +
    String(rules.externMinuteLocal ?? 0).padStart(2, "0");
}

function fillGenerationSettings(generation, fallbackAlienRaces = [], catalogModes = null) {
  state.generationSeed = generation.seed ?? 1;
  byId("sectorCount").value = generation.sectorCount;
  byId("protectedFedSpaceSectorCount").value = generation.protectedFedSpaceSectorCount ?? 10;
  byId("classNinePortCount").value = generation.classNinePortCount ?? 0;
  byId("specialPortFirepowerPercent").value = generation.specialPortFirepowerPercent ?? 100;
  byId("stardockAdjacentToTerra").checked = generation.stardockAdjacentToTerra ?? false;
  byId("maximumCourseLength").value = generation.maximumCourseLength ?? 20;
  byId("maximumUsers").value = generation.maximumUsers ?? 200;
  byId("maximumShips").value = generation.maximumShips ?? 800;
  byId("allowBuyouts").checked = generation.allowBuyouts ?? false;
  byId("maximumShipsPerCorporation").value = generation.maximumShipsPerCorporation ?? 2000;
  byId("maximumPlanetsPerCorporation").value = generation.maximumPlanetsPerCorporation ?? 10000;
  byId("maximumShipsPerUser").value = generation.maximumShipsPerUser ?? 500;
  byId("maximumPlanetsPerUser").value = generation.maximumPlanetsPerUser ?? 5000;
  updateCapacityLimitVisibility();
  byId("portPercent").value = generation.portPercent;
  byId("initialPortPopulationPercent").value = generation.initialPortPopulationPercent ?? 95;
  byId("planetPercent").value = generation.planetPercent;
  byId("maximumPlanets").value = generation.maximumPlanets ?? 0;
  byId("twoWayWarpDensityPercent").value = generation.twoWayWarpDensityPercent ?? 30;
  byId("oneWayWarpDensityPercent").value = generation.oneWayWarpDensityPercent ?? 3;
  byId("bubbleCount").value = generation.bubbleCount ?? 0;
  byId("minimumBubbleSize").value = generation.minimumBubbleSize ?? 100;
  byId("maximumBubbleSize").value = generation.maximumBubbleSize ?? 900;
  byId("minimumBubbleLinks").value = generation.minimumBubbleLinks ?? 1;
  byId("maximumBubbleLinks").value = generation.maximumBubbleLinks ?? 4;
  byId("minimumLinkTunnelDepth").value = generation.minimumLinkTunnelDepth ?? 0;
  byId("maximumLinkTunnelDepth").value = generation.maximumLinkTunnelDepth ?? 0;
  byId("ferrengalPlacement").value = generation.ferrengalPlacement ?? "Maybe";
  // An empty edit catalog is authoritative; runtime/default races must not fill it.
  const alienRaces = generation.alienRaces ?? fallbackAlienRaces;
  state.alienRaces = structuredClone(alienRaces);
  state.alienDependenciesNormalized = state.alienRaces
    .map(race => reconcileAlienBehaviorDependencies(race))
    .some(Boolean);
  byId("alienRacesJson").value = JSON.stringify(state.alienRaces, null, 2);
  renderAlienBehaviorEditor();
  state.catalogModes = {
    ship: catalogModes?.ship || (generation.shipClasses?.length ? "custom" : "default"),
    planet: catalogModes?.planet || (generation.planetClasses?.length ? "custom" : "default")
  };
  renderCatalogEditor("ship", generation.shipClasses);
  renderCatalogEditor("planet", generation.planetClasses);
}

function catalogElements(kind) {
  const prefix = kind === "ship" ? "ship" : "planet";
  return {
    textarea: byId(`${prefix}ClassesJson`),
    status: byId(`${prefix}CatalogStatus`),
    detail: byId(`${prefix}CatalogDetail`),
    action: byId(`${prefix}CatalogAction`),
    select: byId(`${prefix}CatalogClassSelect`),
    previous: byId(`${prefix}CatalogPrevious`),
    next: byId(`${prefix}CatalogNext`),
    position: byId(`${prefix}CatalogPosition`),
    form: byId(`${prefix}CatalogClassForm`),
    defaults: state.catalogDefaults[`${prefix}Classes`] || []
  };
}

const catalogFieldGroups = {
  ship: [
    ["identity", "Class & deployment", ["name", "shipMaker", "deploymentMode", "alienRace", "alienRoleMask", "isFunctional", "isAvailable", "isForSale", "isUnique"]],
    ["maximums", "Maximum values", ["maxHolds", "maxFighters", "maxShields", "mineMaximum", "beaconMaximum", "genesisMaximum", "cloakMaximum", "atomicDetonatorMaximum", "corbomiteMaximum", "etherProbeMaximum", "mineDisruptorMaximum", "photonMaximum", "maxFightersPerAttack"]],
    ["initial", "Initial values, movement & requirements", ["startHolds", "turnsPerWarp", "transportRange", "requiredExperience", "requiresFederalCommission", "requiresCorporation", "requiresCeo"]],
    ["systems", "Ship systems & rules", ["longRangeScanner", "hasTransWarp", "hasPlanetScanner", "hasInterdictorGenerator", "hasCombatScanner", "hasFusionDrive", "canLandOnPlanets", "hasEscapePod", "escapePodCategoryNumber", "isEscapePod", "isExchangeable", "isGuardian", "hasPhotonMissiles"]],
    ["combat", "Combat odds", ["offensiveOdds", "defensiveOdds"]],
    ["costs", "Construction costs", ["basicHoldCost", "mainDriveCost", "computerCost", "shipHullCost", "price"]],
    ["presentation", "Description & advanced catalog metadata", ["libramDescription", "key", "categoryNumber", "catalogKey", "catalogPage", "nameMarkup"]]
  ],
  planet: [
    ["identity", "Class & deployment", ["name", "classCode", "general", "restrictedStartingProducts", "atomicDetonatorResistant"]],
    ["maximums", "Maximum values", ["maximumFuelOreColonists", "maximumOrganicsColonists", "maximumEquipmentColonists", "maximumFuelOre", "maximumOrganics", "maximumEquipment", "maximumFighters", "maximumShields"]],
    ["production", "Production & initial values", ["fuelOreProductionRatio", "organicsProductionRatio", "equipmentProductionRatio", "fighterProductionRatio", "startingFuelOre", "startingOrganics", "startingEquipment"]],
    ["citadel", "Citadel construction requirements", ["citadelUpgradeFuelOre", "citadelUpgradeOrganics", "citadelUpgradeEquipment", "citadelUpgradeDays", "citadelUpgradeColonists"]],
    ["treasury", "Citadel treasury", ["treasuryDailyInterestPercent"]],
    ["environment", "Environment & presentation", ["hazardLevel", "habitabilityRating", "description", "ansiAssetName", "textAssetName"]],
    ["metadata", "Advanced catalog metadata", ["key", "catalogPage", "categoryNumber", "baseClass", "maker", "nameMarkup", "displayName"]]
  ]
};

const catalogArrayFields = new Set([
  "citadelUpgradeDays", "citadelUpgradeColonists", "citadelUpgradeFuelOre",
  "citadelUpgradeOrganics", "citadelUpgradeEquipment"
]);

const catalogLongTextFields = new Set(["description", "libramDescription", "nameMarkup"]);
const catalogReadOnlyFields = new Set(["displayName", "price", "hasPhotonMissiles"]);
const catalogAdvancedFields = new Set([
  "key", "categoryNumber", "catalogKey", "catalogPage", "baseClass", "maker",
  "nameMarkup", "displayName", "hasPhotonMissiles"
]);
const catalogFieldLabels = {
  key: "OpenTW catalog key", name: "Class name", categoryNumber: "Legacy record ID",
  catalogKey: "Imported shipyard key", catalogPage: "Catalog page", shipMaker: "Manufacturer",
  deploymentMode: "Deployment mode", alienRace: "Target alien race", alienRoleMask: "Ship ratings",
  isFunctional: "Legacy functional marker", isAvailable: "Legacy availability marker", isForSale: "Sold at Stardock",
  isUnique: "Unique ship", startHolds: "Starting cargo holds", maxHolds: "Cargo holds",
  maxFighters: "Fighters", maxShields: "Shields", maxFightersPerAttack: "Fighter attack force",
  offensiveOdds: "Offensive combat odds", defensiveOdds: "Defensive combat odds",
  basicHoldCost: "Hold-space system", mainDriveCost: "Drive system",
  computerCost: "Computer system", shipHullCost: "Ship hull", price: "Total base cost",
  longRangeScanner: "Allowed long-range scanners", hasPlanetScanner: "Allows planet scanner",
  requiredExperience: "Required experience",
  requiresFederalCommission: "Requires Imperial commission", requiresCorporation: "Requires corporate status",
  requiresCeo: "Requires CEO status", canLandOnPlanets: "Can land on planets",
  hasEscapePod: "Carries an escape pod", isEscapePod: "Used as an escape pod",
  escapePodCategoryNumber: "Escape pod class",
  isExchangeable: "Players may swap into this ship", isGuardian: "Defensive guardian bonus",
  hasPhotonMissiles: "Photon capability", mineMaximum: "Armid / Limpet mines",
  beaconMaximum: "Marker beacons", genesisMaximum: "Genesis torpedoes",
  cloakMaximum: "Cloaking devices", atomicDetonatorMaximum: "Atomic detonators",
  corbomiteMaximum: "Corbomite devices", etherProbeMaximum: "SubSpace Ether probes",
  mineDisruptorMaximum: "Mine disruptors", photonMaximum: "Photon missiles",
  classCode: "Displayed planet class", baseClass: "OpenTW environment family",
  maximumFuelOre: "Fuel ore storage", maximumOrganics: "Organics storage",
  maximumEquipment: "Equipment storage", maximumFuelOreColonists: "Colonists producing fuel ore",
  maximumOrganicsColonists: "Colonists producing organics", maximumEquipmentColonists: "Colonists producing equipment",
  fuelOreProductionRatio: "Colonists per fuel ore unit", organicsProductionRatio: "Colonists per organics unit",
  equipmentProductionRatio: "Colonists per equipment unit", fighterProductionRatio: "Colonist production per fighter",
  startingFuelOre: "Starting fuel ore", startingOrganics: "Starting organics",
  startingEquipment: "Starting equipment", citadelUpgradeDays: "Days to construct",
  citadelUpgradeColonists: "Colonists required (thousands)", citadelUpgradeFuelOre: "Fuel ore required",
  citadelUpgradeOrganics: "Organics required", citadelUpgradeEquipment: "Equipment required",
  treasuryDailyInterestPercent: "Daily interest (%)",
  maximumFighters: "Fighter storage", maximumShields: "Shield storage",
  hazardLevel: "Hazard level", habitabilityRating: "Habitability rating",
  general: "General Genesis deployment", restrictedStartingProducts: "Restrict starting products",
  atomicDetonatorResistant: "Resists atomic detonators", ansiAssetName: "ANSI illustration stem",
  textAssetName: "Text description stem", nameMarkup: "Imported name color markup",
  maker: "Legacy planet maker", displayName: "Effective display name"
};

const catalogFieldHelp = {
  key: "Stable OpenTW identifier. Planet keys must be A-P or R and unique within their catalog page.",
  categoryNumber: "Original TEdit record number. It must remain unique within this catalog.",
  catalogKey: "Import metadata; OpenTW assigns visible shipyard letters from current catalog order.",
  catalogPage: "Page paired with the catalog key. Ship and planet catalogs reuse A-P/R on later pages; zero means a ship is not listed in specifications.",
  deploymentMode: "Automatic/General participates in normal catalog and general alien selection. Alien is limited to the selected race. Manual/Special is never selected automatically.",
  alienRace: "Used only for Alien deployment. Choose None when the class is not tied to a race.",
  alienRoleMask: "The four imported ratings are stored as one legacy bit mask. Each role's I-IV rating selects the matching alien-race availability-day gate; it is not a combat bonus.",
  isFunctional: "Preserves the imported Functional marker. OpenTW uses it only for automatic starter and alien selection, not to decide whether a ship is sold.",
  isAvailable: "Preserves the imported Available marker. OpenTW uses it only for automatic starter and alien selection, not to decide whether a ship is sold.",
  isForSale: "Lists the class in the player shipyard. An active Automatic/General class is sold unless it is marked Pirate or Used as an Escape Pod. This is independent of the two legacy markers.",
  isUnique: "Preserves the imported Unique marker as catalog metadata. OpenTW does not enforce a one-ship limit from this flag.",
  startHolds: "Cargo holds installed when a ship of this class is created.",
  maxHolds: "Maximum cargo holds after upgrades (0-255).",
  maxFightersPerAttack: "Maximum fighters the ship can launch in one attack.",
  offensiveOdds: "Attack multiplier; TEdit stores this in tenths (for example, 1.5:1).",
  defensiveOdds: "Defense multiplier; TEdit stores this in tenths (for example, 2.6:1).",
  requiredExperience: "Minimum trader experience required to use or purchase the ship; zero means none.",
  requiresFederalCommission: "Requires the Imperial commission used by classic ship restrictions.",
  requiresCorporation: "Only corporate traders may use or purchase the class. The classic runtime evaluates this separately from CEO status.",
  requiresCeo: "Only a corporation CEO may use or purchase the class. The classic runtime evaluates this separately from the corporate-status flag.",
  longRangeScanner: "Scanner upgrades this hull can carry: none, density only, or density and holographic. A new hull starts without either scanner; the player buys the upgrade separately.",
  hasPlanetScanner: "Allows the player to buy and install a planet scanner. New ships do not include one.",
  hasEscapePod: "When destroyed, the occupant transfers to the active catalog's escape-pod class.",
  isEscapePod: "Identifies this class as an escape pod. A valid catalog must retain an escape-pod class.",
  isExchangeable: "Matches TEdit's 'Allow players to swap ships' setting.",
  isGuardian: "Applies the legacy defensive guardian bonus.",
  hasPhotonMissiles: "Derived from the Photon missile maximum; set the maximum above to enable or disable it.",
  mineMaximum: "Maximum carried for each Armid/Limpet mine inventory. -1 means not applicable/unlimited where supported.",
  genesisMaximum: "Maximum Genesis torpedoes. -1 means not applicable/unlimited where supported.",
  price: "Calculated from hold-space, drive, computer, and hull costs, matching TEdit's Total base cost.",
  classCode: "Player-visible class code, such as M or M-Volcanic.",
  baseClass: "OpenTW production/environment formula family used by runtime mechanics.",
  general: "Allows this class to be selected for ordinary Genesis planet creation.",
  restrictedStartingProducts: "Prevents normal access to the products initially placed on a new planet.",
  atomicDetonatorResistant: "The planet cannot be destroyed with an Atomic Detonator when enabled.",
  maximumFuelOreColonists: "Maximum colonists assigned to fuel ore production.",
  maximumOrganicsColonists: "Maximum colonists assigned to organics production.",
  maximumEquipmentColonists: "Maximum colonists assigned to equipment production.",
  fuelOreProductionRatio: "Colonists needed to produce one fuel ore unit per production cycle. Blank or 9999 means no production.",
  organicsProductionRatio: "Colonists needed to produce one organics unit per production cycle. Blank or 9999 means no production.",
  equipmentProductionRatio: "Colonists needed to produce one equipment unit per production cycle. Blank or 9999 means no production.",
  fighterProductionRatio: "Divides combined commodity production to determine fighter production. Zero or 9999 disables fighter production.",
  citadelUpgradeDays: "Construction time for Citadel levels 1 through 6.",
  treasuryDailyInterestPercent: "Interest per 24 hours on this class's treasury balance. Negative rates reduce the balance. Default: 2%; 0 disables interest.",
  citadelUpgradeColonists: "Shown in thousands. Enter 1,000 to require 1,000,000 colonists; OpenTW stores the exact count internally.",
  hazardLevel: "Legacy TEdit hazard value (0-255). Higher values describe a more hazardous planet.",
  habitabilityRating: "Legacy TEdit habitability value (0-255). Higher values describe a more habitable planet.",
  ansiAssetName: "Optional legacy .ANS filename stem, limited to eight characters.",
  textAssetName: "Optional legacy .TXT filename stem, limited to eight characters.",
  displayName: "Generated from the displayed class code and class name."
};

const catalogNumericConstraints = {
  categoryNumber: { min: 0, step: 1 }, catalogPage: { min: 0, step: 1 },
  maxHolds: { min: 0, max: 255, step: 1 }, turnsPerWarp: { min: 1, max: 255, step: 1 },
  transportRange: { min: 0, step: 1 }, requiredExperience: { min: 0, step: 1 },
  offensiveOdds: { min: 0.1, step: 0.1 }, defensiveOdds: { min: 0.1, step: 0.1 },
  treasuryDailyInterestPercent: { min: -10, max: 100 },
  hazardLevel: { min: 0, max: 255, step: 1 }, habitabilityRating: { min: 0, max: 255, step: 1 }
};

function renderCatalogEditor(kind, configuredDefinitions = null, preserveSelection = false) {
  const elements = catalogElements(kind);
  const mode = state.catalogModes[kind];
  const definitions = mode === "custom"
    ? (configuredDefinitions?.length ? configuredDefinitions : elements.defaults)
    : elements.defaults;
  const editor = state.catalogEditors[kind];
  editor.definitions = structuredClone(definitions);
  editor.selectedIndex = preserveSelection
    ? Math.min(editor.selectedIndex, Math.max(0, definitions.length - 1))
    : 0;
  elements.textarea.value = JSON.stringify(definitions, null, 2);
  elements.textarea.readOnly = mode === "default";
  elements.textarea.classList.toggle("catalog-readonly", mode === "default");
  const label = kind === "ship" ? "ship" : "planet";
  if (mode === "default") {
    elements.status.textContent = `OpenTW defaults · ${definitions.length} ${label} classes`;
    elements.detail.textContent = "The effective built-in catalog is shown below. Customize it only when this game needs its own definitions.";
    elements.action.textContent = "Customize definitions";
    elements.action.disabled = definitions.length === 0;
  } else {
    elements.status.textContent = `Custom catalog · ${definitions.length} ${label} classes`;
    elements.detail.textContent = "Changes apply to the running catalog and remain the plan for the next rebang.";
    elements.action.textContent = "Use OpenTW defaults";
    elements.action.disabled = false;
  }
  renderCatalogClassNavigation(kind);
  renderCatalogClassForm(kind);
  if (kind === "ship") renderDefaultShipOptions();
}

function renderDefaultShipOptions(selected = byId("defaultShipCategoryNumber").value || "-1") {
  const select = byId("defaultShipCategoryNumber");
  select.replaceChildren(new Option("Legacy defaults (new: class 1; returning: class 2)", "-1"));
  for (const ship of state.catalogEditors.ship.definitions) {
    if (ship.isAvailable === false || ship.isFunctional === false || ship.isEscapePod) continue;
    select.add(new Option(`${ship.name} · Class ${ship.categoryNumber}`, String(ship.categoryNumber)));
  }
  if (![...select.options].some(option => option.value === String(selected))) {
    select.add(new Option(`Class ${selected} — unavailable; choose another default`, String(selected)));
    select.setCustomValidity("Choose an available, functional, non-escape-pod default ship.");
  } else {
    select.setCustomValidity("");
  }
  select.value = String(selected);
}

function toggleCatalogMode(kind) {
  const previousMode = state.catalogModes[kind];
  const currentDefinitions = previousMode === "default"
    ? state.catalogEditors[kind].definitions
    : null;
  state.catalogModes[kind] = previousMode === "default" ? "custom" : "default";
  renderCatalogEditor(kind, currentDefinitions, true);
  markSettingsDirty(state.catalogModes[kind] === "default"
    ? "OpenTW catalog defaults selected"
    : "Custom catalog draft");
}

function renderCatalogClassNavigation(kind) {
  const elements = catalogElements(kind);
  const editor = state.catalogEditors[kind];
  elements.select.replaceChildren();
  editor.definitions.forEach((definition, index) => {
    const option = document.createElement("option");
    option.value = String(index);
    option.textContent = catalogClassLabel(kind, definition, index);
    elements.select.append(option);
  });
  elements.select.value = String(editor.selectedIndex);
  elements.select.disabled = editor.definitions.length === 0;
  elements.previous.disabled = editor.selectedIndex <= 0;
  elements.next.disabled = editor.selectedIndex >= editor.definitions.length - 1;
  elements.position.textContent = editor.definitions.length
    ? `${editor.selectedIndex + 1} of ${editor.definitions.length}`
    : "No definitions";
}

function catalogClassLabel(kind, definition, index) {
  if (!definition) return `${kind === "ship" ? "Ship" : "Planet"} ${index + 1}`;
  const code = kind === "ship"
    ? (definition.catalogKey || definition.key || definition.categoryNumber)
    : (definition.classCode || definition.key || definition.categoryNumber);
  return `${code} · ${definition.name || `${kind} class ${index + 1}`}`;
}

function moveCatalogClass(kind, direction) {
  const editor = state.catalogEditors[kind];
  editor.selectedIndex = Math.max(0, Math.min(
    editor.definitions.length - 1,
    editor.selectedIndex + direction));
  renderCatalogClassNavigation(kind);
  renderCatalogClassForm(kind);
}

function renderCatalogClassForm(kind) {
  const elements = catalogElements(kind);
  const editor = state.catalogEditors[kind];
  const definition = editor.definitions[editor.selectedIndex];
  elements.form.replaceChildren();
  if (!definition) {
    elements.form.textContent = "No class definitions are available.";
    return;
  }
  const used = new Set();
  const groups = [...catalogFieldGroups[kind]];
  const ungrouped = Object.keys(definition).filter(field =>
    !groups.some(([, , fields]) => fields.includes(field)));
  if (ungrouped.length) groups.push(["additional", "Additional settings", ungrouped]);
  groups.forEach(([id, title, fields], groupIndex) => {
    const detail = document.createElement("details");
    detail.className = "catalog-field-group";
    detail.open = groupIndex < 2;
    const summary = document.createElement("summary");
    summary.textContent = title;
    const grid = document.createElement("div");
    grid.className = "catalog-field-grid";
    for (const field of fields) {
      if (!(field in definition) || used.has(field)) continue;
      used.add(field);
      grid.append(createCatalogField(kind, field, definition[field]));
    }
    if (!grid.children.length) return;
    detail.append(summary, grid);
    elements.form.append(detail);
  });
  applyCatalogDependencies(kind);
  updateCatalogFieldGroupVisibility();
}

function createCatalogField(kind, field, value) {
  if (catalogArrayFields.has(field)) return createCatalogArrayField(kind, field, value);
  if (kind === "ship" && field === "alienRoleMask") return createShipRatingsField(value);
  const label = document.createElement("label");
  label.className = "catalog-property";
  if (catalogAdvancedFields.has(field)) label.classList.add("advanced-field");
  const caption = document.createElement("span");
  caption.textContent = catalogFieldLabels[field] || humanize(field);
  const disabled = state.catalogModes[kind] === "default" || catalogReadOnlyFields.has(field);
  let control;
  if (typeof value === "boolean") {
    label.classList.add("catalog-boolean-property");
    control = document.createElement("input");
    control.type = "checkbox";
    control.checked = value;
    label.replaceChildren(control, caption);
  } else if (catalogSelectOptions(kind, field, value)) {
    control = document.createElement("select");
    const options = catalogSelectOptions(kind, field, value);
    for (const { value: optionValue, label: optionLabel } of options) {
      const option = document.createElement("option");
      option.value = String(optionValue);
      option.textContent = optionLabel;
      control.append(option);
    }
    if (![...control.options].some(option => option.value === String(value))) {
      const current = document.createElement("option");
      current.value = String(value ?? "");
      current.textContent = `Current value (${value ?? "None"})`;
      control.append(current);
    }
    control.value = String(value ?? "");
    if (typeof value === "number") control.dataset.catalogValueType = "number";
    label.append(caption, control);
  } else if (typeof value === "number" || value === null && isCatalogNumericField(kind, field)) {
    control = document.createElement("input");
    control.type = "number";
    const constraints = field === "catalogPage" && kind === "planet"
      ? { ...catalogNumericConstraints.catalogPage, min: 1 }
      : catalogNumericConstraints[field] || {};
    control.step = String(constraints.step ?? "any");
    if (constraints.min !== undefined) control.min = String(constraints.min);
    if (constraints.max !== undefined) control.max = String(constraints.max);
    control.value = value ?? "";
    label.append(caption, control);
  } else if (catalogLongTextFields.has(field)) {
    control = document.createElement("textarea");
    control.rows = field === "description" ? 6 : 3;
    control.value = value ?? "";
    label.classList.add("catalog-property-wide");
    label.append(caption, control);
  } else {
    control = document.createElement("input");
    control.type = "text";
    control.value = value ?? "";
    label.append(caption, control);
  }
  control.disabled = disabled;
  control.dataset.catalogKind = kind;
  control.dataset.catalogField = field;
  control.addEventListener("input", () => updateCatalogScalar(kind, field, control));
  appendCatalogFieldHelp(label, field);
  if (catalogAdvancedFields.has(field) && !byId("showAdvanced").checked) label.hidden = true;
  return label;
}

function catalogSelectOptions(kind, field) {
  if (kind === "ship" && field === "escapePodCategoryNumber") {
    return state.catalogEditors.ship.definitions.map(ship => ({
      value: ship.categoryNumber, label: `${ship.name} (Class ${ship.categoryNumber})`
    }));
  }
  if (field === "longRangeScanner") {
    return [
      { value: "None", label: "None" },
      { value: "Density", label: "Density scanner" },
      { value: "Holo", label: "Holographic scanner" }
    ];
  }
  if (kind === "ship" && field === "deploymentMode") {
    return [
      { value: 0, label: "Automatic / General" },
      { value: 1, label: "Alien" },
      { value: 2, label: "Manual / Special" }
    ];
  }
  if (kind === "ship" && field === "alienRace") {
    const options = [{ value: "", label: "None" }];
    const seen = new Set([""]);
    for (const race of state.alienRaces) {
      const value = String(race.singularName || race.raceId || "").trim();
      if (!value || seen.has(value.toLowerCase())) continue;
      seen.add(value.toLowerCase());
      const organization = String(race.pluralName || "").trim();
      options.push({ value, label: organization && organization !== value ? `${value} (${organization})` : value });
    }
    return options;
  }
  if (kind === "planet" && field === "baseClass") {
    return [
      { value: "Earth", label: "Earth type" },
      { value: "Desert", label: "Desert" },
      { value: "Oceanic", label: "Oceanic" },
      { value: "Mountain", label: "Mountainous" },
      { value: "Glacial", label: "Glacial" },
      { value: "Volcanic", label: "Volcanic" },
      { value: "VaporousGasGiant", label: "Vaporous gas giant" }
    ];
  }
  if (kind === "planet" && field === "key") {
    return [..."ABCDEFGHIJKLMNOPR"].map(value => ({ value, label: value }));
  }
  if (kind === "ship" && field === "catalogKey") {
    return [
      { value: "", label: "None" },
      ...[..."ABCDEFGHIJKLMNOPR"].map(value => ({ value, label: value }))
    ];
  }
  return null;
}

function appendCatalogFieldHelp(container, field) {
  const description = catalogFieldHelp[field];
  if (!description) return;
  const help = document.createElement("small");
  help.className = "catalog-field-help";
  help.textContent = description;
  container.append(help);
}

function createShipRatingsField(value) {
  const fieldset = document.createElement("fieldset");
  fieldset.className = "catalog-array-property catalog-property-wide catalog-ratings-property";
  fieldset.dataset.catalogFieldContainer = "alienRoleMask";
  const legend = document.createElement("legend");
  legend.textContent = catalogFieldLabels.alienRoleMask;
  const grid = document.createElement("div");
  grid.className = "catalog-rating-grid";
  const mask = Number(value) || 0;
  const roles = [
    ["Combat", 0], ["Cargo", 4], ["Transport", 8], ["Scout", 12]
  ];
  for (const [name, shift] of roles) {
    const label = document.createElement("label");
    const caption = document.createElement("span");
    caption.textContent = name;
    const select = document.createElement("select");
    select.dataset.catalogRatingShift = String(shift);
    const current = mask >> shift & 0x0f;
    for (const [bits, rating] of [[0, "Unrated / no gate"], [1, "I"], [2, "II"], [4, "III"], [8, "IV"]]) {
      const option = document.createElement("option");
      option.value = String(bits);
      option.textContent = rating;
      select.append(option);
    }
    if (![0, 1, 2, 4, 8].includes(current)) {
      const option = document.createElement("option");
      option.value = String(current);
      option.textContent = `Custom (0x${current.toString(16).toUpperCase()})`;
      select.append(option);
    }
    select.value = String(current);
    select.disabled = state.catalogModes.ship === "default";
    select.addEventListener("input", () => updateShipRatings(grid));
    label.append(caption, select);
    grid.append(label);
  }
  fieldset.append(legend, grid);
  appendCatalogFieldHelp(fieldset, "alienRoleMask");
  return fieldset;
}

function updateShipRatings(grid) {
  const editor = state.catalogEditors.ship;
  const definition = editor.definitions[editor.selectedIndex];
  if (!definition) return;
  let mask = 0;
  for (const select of grid.querySelectorAll("select")) {
    mask |= Number(select.value) << Number(select.dataset.catalogRatingShift);
  }
  definition.alienRoleMask = mask;
  syncCatalogJson("ship");
  markSettingsDirty("Custom ship catalog draft");
}

function createCatalogArrayField(kind, field, value) {
  const fieldset = document.createElement("fieldset");
  fieldset.className = "catalog-array-property catalog-property-wide";
  const legend = document.createElement("legend");
  legend.textContent = catalogFieldLabels[field] || humanize(field);
  const grid = document.createElement("div");
  grid.className = "catalog-level-grid";
  const values = Array.isArray(value) ? value : [];
  const length = Math.max(6, values.length);
  for (let index = 0; index < length; index++) {
    const label = document.createElement("label");
    const caption = document.createElement("span");
    caption.textContent = `Level ${index + 1}`;
    const input = document.createElement("input");
    input.type = "number";
    input.step = "1";
    input.min = "0";
    input.value = catalogArrayDisplayValue(field, values[index]);
    input.disabled = state.catalogModes[kind] === "default";
    input.dataset.catalogArrayIndex = String(index);
    input.addEventListener("input", () => updateCatalogArray(kind, field, grid));
    label.append(caption, input);
    grid.append(label);
  }
  fieldset.append(legend, grid);
  appendCatalogFieldHelp(fieldset, field);
  return fieldset;
}

function catalogArrayDisplayValue(field, value) {
  if (value === null || value === undefined || value === "") return "";
  return field === "citadelUpgradeColonists" ? Number(value) / 1000 : value;
}

function catalogArrayStoredValue(field, value) {
  if (value === "") return 0;
  const numericValue = Number(value);
  return field === "citadelUpgradeColonists"
    ? Math.round(numericValue * 1000)
    : numericValue;
}

function isCatalogNumericField(kind, field) {
  return state.catalogEditors[kind].definitions.some(definition =>
    typeof definition[field] === "number");
}

function updateCatalogScalar(kind, field, control) {
  const editor = state.catalogEditors[kind];
  const definition = editor.definitions[editor.selectedIndex];
  if (!definition) return;
  definition[field] = control.type === "checkbox"
    ? control.checked
    : control.type === "number" || control.dataset.catalogValueType === "number"
      ? (control.value === "" ? null : Number(control.value))
      : control.value;
  updateCatalogDerivedValues(kind, definition, field);
  syncCatalogJson(kind);
  if (["name", "key", "catalogKey", "classCode", "categoryNumber"].includes(field)) {
    const option = catalogElements(kind).select.options[editor.selectedIndex];
    if (option) option.textContent = catalogClassLabel(kind, definition, editor.selectedIndex);
  }
  applyCatalogDependencies(kind);
}

function updateCatalogDerivedValues(kind, definition, changedField) {
  if (kind === "ship") {
    if (changedField === "deploymentMode") {
      if (Number(definition.deploymentMode) !== 1) {
        definition.alienRace = "";
        const race = catalogElements(kind).form.querySelector('[data-catalog-field="alienRace"]');
        if (race) race.value = "";
      }
      if (Number(definition.deploymentMode) !== 0) {
        definition.isForSale = false;
        const forSale = catalogElements(kind).form.querySelector('[data-catalog-field="isForSale"]');
        if (forSale) forSale.checked = false;
      }
    }
    if (["basicHoldCost", "mainDriveCost", "computerCost", "shipHullCost"].includes(changedField)) {
      definition.price = ["basicHoldCost", "mainDriveCost", "computerCost", "shipHullCost"]
        .reduce((total, field) => total + (Number(definition[field]) || 0), 0);
      const price = catalogElements(kind).form.querySelector('[data-catalog-field="price"]');
      if (price) price.value = String(definition.price);
    }
    if (changedField === "photonMaximum") {
      definition.hasPhotonMissiles = Number(definition.photonMaximum) > 0;
      const capability = catalogElements(kind).form.querySelector('[data-catalog-field="hasPhotonMissiles"]');
      if (capability) capability.checked = definition.hasPhotonMissiles;
    }
  }
  if (kind === "planet" && ["name", "classCode"].includes(changedField) && "displayName" in definition) {
    definition.displayName = `Class ${definition.classCode}, ${definition.name}`;
    const displayName = catalogElements(kind).form.querySelector('[data-catalog-field="displayName"]');
    if (displayName) displayName.value = definition.displayName;
  }
}

function applyCatalogDependencies(kind) {
  const form = catalogElements(kind).form;
  const definition = state.catalogEditors[kind].definitions[state.catalogEditors[kind].selectedIndex];
  if (!definition) return;
  const readOnlyCatalog = state.catalogModes[kind] === "default";
  if (kind === "ship") {
    setCatalogFieldApplicability(form, "alienRace", Number(definition.deploymentMode) === 1, readOnlyCatalog);
    setCatalogFieldApplicability(form, "isForSale", Number(definition.deploymentMode) === 0, readOnlyCatalog);
  }
}

function setCatalogFieldApplicability(form, field, applicable, readOnlyCatalog) {
  const control = form.querySelector(`[data-catalog-field="${field}"]`);
  if (!control) return;
  control.disabled = readOnlyCatalog || !applicable || catalogReadOnlyFields.has(field);
  control.closest(".catalog-property")?.classList.toggle("catalog-field-inapplicable", !applicable);
}

function updateCatalogArray(kind, field, grid) {
  const editor = state.catalogEditors[kind];
  const definition = editor.definitions[editor.selectedIndex];
  if (!definition) return;
  const inputs = [...grid.querySelectorAll("input")];
  definition[field] = inputs.every(input => input.value === "")
    ? null
    : inputs.map(input => catalogArrayStoredValue(field, input.value));
  syncCatalogJson(kind);
}

function syncCatalogJson(kind) {
  const elements = catalogElements(kind);
  const definitions = state.catalogEditors[kind].definitions;
  elements.textarea.value = JSON.stringify(definitions, null, 2);
  const label = kind === "ship" ? "ship" : "planet";
  elements.status.textContent = `Custom catalog · ${definitions.length} ${label} classes`;
  if (kind === "ship") renderDefaultShipOptions();
}

function applyRawCatalogEdit(kind) {
  try {
    const definitions = JSON.parse(catalogElements(kind).textarea.value || "[]");
    if (!Array.isArray(definitions)) throw new Error("Definitions must be a JSON array");
    state.catalogModes[kind] = "custom";
    renderCatalogEditor(kind, definitions, true);
  } catch (error) {
    showToast(`Invalid ${kind} catalog JSON: ${error.message}`, true);
  }
}

const settingsCategories = [
  ["essentials", "Essentials", "Name, turns, availability, and capacity"],
  ["universe", "Universe", "Big Bang topology and density"],
  ["access", "Access", "Sessions, schedules, and connections"],
  ["economy", "Economy", "Ports, trading, Terra, and prices"],
  ["combat", "Combat", "Weapons, capture, and defensive odds"],
  ["players", "Players", "Starting assets, corps, and tournaments"],
  ["aliens", "Aliens", "Ferrengi and custom alien behavior"],
  ["timing", "Timing", "Latency, delays, and EXTERN"],
  ["ships", "Ships", "Ship class catalog"],
  ["planets", "Planets", "Planet class catalog"],
  ["advanced", "Advanced", "Logs, legacy compatibility, and internals"]
];

const categoryFields = {
  essentials: new Set([
    "variant", "turnsPerDay", "turnAccumulationDays", "unlimitedTurns",
    "closedGame", "showWhosOnline", "hiddenStardock", "filterMatureContent"
  ]),
  access: new Set([
    "inactivityTimeoutSeconds", "interactiveSubPromptsEnabled", "allowAliases",
    "timeLimitMinutesPerDay", "minimumLoginMinutes", "inputBandwidthBitsPerSecond",
    "outputBandwidthBitsPerSecond"
  ]),
  economy: new Set([
    "crimeFactor", "robFactorPercent", "stealFactorPercent", "stealFromBuyPorts",
    "allowMbbsMegaRobBug", "planetaryTradePercent",
    "portRegenerationRatePercentPerDay", "maximumPortRegenerationPercentPerVisit",
    "portProductionMaximum", "portReportDelayMinutes", "maximumTerraColonists",
    "playerPortMcicMode", "playerPortFixedBuyingMcic", "playerPortFixedSellingMcic",
    "playerPortBuyingMcicMinimum", "playerPortBuyingMcicMaximum",
    "playerPortSellingMcicMinimum", "playerPortSellingMcicMaximum",
    "terraColonistRegenerationMode", "terraColonistRegenerationRate",
    "maximumBankCredits", "portBustClearDays"
  ]),
  combat: new Set([
    "photonWaveDurationSeconds", "fedSpacePhotonsEnabled", "photonsDisablePlayers",
    "multiplePhotonsEnabled", "podlessCaptures", "captureFailPercent",
    "traderFleeThresholdPercent", "sectorQCannonDamageMultiplierPercent",
    "atmosphericQCannonDamageMultiplierPercent", "fighterLockDecayMinutes",
    "planetShieldDefensiveOdds", "planetOffensiveFighterOdds",
    "planetDefensiveFighterOdds", "cloakFailPercent", "mbbsCombatPenaltiesEnabled"
  ]),
  players: new Set([
    "newPlayerPlanetsEnabled", "maximumCorporationMembers",
    "fedSpaceShipLimit", "tournamentMode", "tournamentDaysToEnter",
    "tournamentLockoutMode", "tournamentMaximumDestroyed", "deathDelayEnabled",
    "deathsAllowedPerDay", "startupAssetDropoffDeaths"
  ]),
  aliens: new Set([
    "alienShipDepreciationPercent", "alienSleepWhenNoPlayers",
    "internalAliensEnabled", "internalFerrengiEnabled",
    "ferrengiRegenerationPercent", "invincibleFerrengal",
    "ferrengiMovementChanceDenominator", "alienMovementChanceDenominator",
    "alienGrudgesOverrideFederationProtection",
    "sectorFightersPreventAlienInterdictorHold"
  ]),
  timing: new Set([
    "latencySlider", "externTimeLocal"
  ])
};

const planetCombatFieldIds = new Set([
  "navigationHazardDamagePerPercent", "sectorQCannonDamageMultiplierPercent",
  "atmosphericQCannonDamageMultiplierPercent", "fighterLockDecayMinutes",
  "planetShieldDefensiveOdds", "planetOffensiveFighterOdds",
  "planetDefensiveFighterOdds"
]);

const advancedFieldIds = new Set([
  "undergroundPassword", "allowMbbsMegaRobBug", "robFactorPercent",
  "stealFactorPercent",
  "highScoreUpdateMode",
  "highScoreDisplayType", "rankingsUpdateMode", "rankingsDisplayType",
  "entryLogBlackout", "gameLogBlackout", "triCronInitialChampionName",
  "triCronInitialHighScore", "triCronInitialJackpot", "navigationHazardDamagePerPercent",
  "inputBandwidthBitsPerSecond", "outputBandwidthBitsPerSecond",
  "mixedCorporationPenaltyEnabled", "inactiveTraderDeletionDays",
  "navigationHazardDispersionPercent", "radiationLifetimeDays",
  "alienGrudgesOverrideFederationProtection",
  "sectorFightersPreventAlienInterdictorHold", "alienRacesJson", "shipClassesJson",
  "planetClassesJson", "startupAnnouncement", "startupAnnouncementIsAnsi"
]);

const liveCapacityFieldIds = new Set([
  "maximumUsers", "allowBuyouts", "maximumShips", "maximumPlanets",
  "maximumShipsPerCorporation", "maximumPlanetsPerCorporation",
  "maximumShipsPerUser", "maximumPlanetsPerUser"
]);

const rebangFieldIds = new Set([
  "sectorCount", "seed", "maximumCourseLength", "classNinePortCount",
  "protectedFedSpaceSectorCount", "stardockAdjacentToTerra", "specialPortFirepowerPercent",
  "portPercent", "initialPortPopulationPercent", "planetPercent",
  "twoWayWarpDensityPercent", "oneWayWarpDensityPercent", "bubbleCount",
  "minimumBubbleSize", "maximumBubbleSize", "minimumBubbleLinks",
  "maximumBubbleLinks", "minimumLinkTunnelDepth", "maximumLinkTunnelDepth",
  "ferrengalPlacement"
]);

function initializeSettingsWorkspace() {
  const form = byId("settingsForm");
  const content = byId("settingsCategoryContent");
  const nav = byId("settingsCategoryNav");
  const panels = new Map();
  for (const [id, label, description] of settingsCategories) {
    const button = document.createElement("button");
    button.type = "button";
    button.dataset.category = id;
    button.innerHTML = `<strong>${label}</strong><span>${description}</span>`;
    button.addEventListener("click", () => selectSettingsCategory(id));
    nav.append(button);
    const panel = document.createElement("div");
    panel.className = "settings-category-panel";
    panel.dataset.categoryPanel = id;
    content.append(panel);
    panels.set(id, panel);
  }

  const sections = [...form.children].filter(element =>
    element.classList.contains("form-section"));
  const gameplay = sections.find(section =>
    section.querySelector("h2")?.textContent.trim() === "Gameplay");
  if (gameplay) {
    const labels = [...gameplay.querySelectorAll(":scope > .form-grid > label")];
    for (const [categoryId, categoryLabel, description] of settingsCategories) {
      const matching = labels.filter(label =>
        categoryForField(label.querySelector("input, select, textarea")?.id) === categoryId);
      if (!matching.length) continue;
      if (categoryId === "combat") {
        appendGeneratedSettingsSection(
          panels.get(categoryId),
          "Player Combat",
          "Ship combat, capture, photons, and escape behavior",
          matching.filter(label => !planetCombatFieldIds.has(
            label.querySelector("input, select, textarea")?.id)));
        appendGeneratedSettingsSection(
          panels.get(categoryId),
          "Planet Combat",
          "Planetary fighters, shields, Q-cannons, and hazards",
          matching.filter(label => planetCombatFieldIds.has(
            label.querySelector("input, select, textarea")?.id)));
      } else {
        appendGeneratedSettingsSection(
          panels.get(categoryId), categoryLabel, description, matching);
      }
    }
    gameplay.remove();
  }

  for (const section of sections.filter(section => section !== gameplay)) {
    const heading = section.querySelector("h2")?.textContent.trim() || "";
    const category = heading === "Identity" || heading === "Game Capacity" ? "essentials"
      : heading === "Daily Access" || heading === "Opening & Truce" ? "access"
      : heading === "Big Bang Topology" || heading === "Bubbles" ? "universe"
      : heading === "Delays" ? "timing"
      : heading === "Starting Loadout" ? "players"
      : heading === "Stardock And Refit Prices" ? "economy"
      : heading === "Alien Behavior" ? "aliens"
      : heading === "Ship Classes" ? "ships"
      : heading === "Planet Classes" ? "planets"
      : "advanced";
    panels.get(category).append(section);
  }

  arrangeAdvancedReportSettings();

  for (const label of form.querySelectorAll("label")) {
    if (label.closest(".settings-commandbar")) continue;
    const control = label.querySelector("input, select, textarea");
    if (!control?.id) continue;
    if (advancedFieldIds.has(control.id)) label.classList.add("advanced-field");
    const caption = label.querySelector(":scope > span:first-child");
    if (caption && !caption.querySelector(".impact-badge")) {
      const impact = impactForField(control.id);
      const badge = document.createElement("small");
      badge.className = `impact-badge impact-${impact.kind}`;
      badge.textContent = impact.label;
      caption.append(badge);
    }
  }
  panels.get("advanced").classList.add("advanced-panel");
  selectSettingsCategory(state.activeCategory);
  applyAdvancedVisibility();
}

function appendGeneratedSettingsSection(panel, title, description, labels) {
  if (!labels.length) return;
  const section = document.createElement("section");
  section.className = "form-section generated-section";
  section.innerHTML = `<div class="section-title"><div><h2>${title}</h2><span>${description}</span></div></div><div class="form-grid four-column"></div>`;
  const grid = section.querySelector(".form-grid");
  labels.forEach(label => grid.append(label));
  panel.append(section);
}

function arrangeAdvancedReportSettings() {
  const announcement = byId("startupAnnouncement")?.closest("label");
  const update = byId("highScoreUpdateMode")?.closest("label");
  const display = byId("highScoreDisplayType")?.closest("label");
  const grid = announcement?.parentElement;
  if (!announcement || !update || !display || !grid) return;

  const layout = document.createElement("div");
  layout.className = "advanced-report-layout";
  const scoreStack = document.createElement("div");
  scoreStack.className = "advanced-score-stack";
  grid.insertBefore(layout, announcement);
  scoreStack.append(update, display);
  announcement.classList.remove("full-width");
  layout.append(scoreStack, announcement);
}

function categoryForField(id) {
  for (const [category, fields] of Object.entries(categoryFields)) {
    if (fields.has(id)) return category;
  }
  return "advanced";
}

function impactForField(id) {
  const metadata = state.schemaByField.get(id);
  if (metadata) {
    return {
      kind: metadata.impact === "nextExtern" ? "extern"
        : metadata.impact === "nextLogin" ? "login"
        : metadata.impact,
      label: metadata.impact === "nextExtern" ? "Next EXTERN"
        : metadata.impact === "nextLogin" ? "Next login"
        : metadata.impact === "rebang" ? "Rebang"
        : "Live"
    };
  }
  if (liveCapacityFieldIds.has(id)) return { kind: "live", label: "Live" };
  if (rebangFieldIds.has(id)) return { kind: "rebang", label: "Rebang" };
  if (["externTimeLocal", "portRegenerationRatePercentPerDay",
       "maximumPortRegenerationPercentPerVisit", "portBustClearDays",
       "radiationLifetimeDays", "inactiveTraderDeletionDays"].includes(id)) {
    return { kind: "extern", label: "Next EXTERN" };
  }
  if (["closedGame", "timeLimitMinutesPerDay", "minimumLoginMinutes", "defaultShipCategoryNumber"].includes(id)) {
    return { kind: "login", label: "Next login" };
  }
  return { kind: "live", label: "Live" };
}

function selectSettingsCategory(category) {
  state.activeCategory = category;
  byId("settingsSearch").value = "";
  for (const button of byId("settingsCategoryNav").querySelectorAll("button")) {
    button.classList.toggle("active", button.dataset.category === category);
  }
  filterSettings();
}

function applyAdvancedVisibility() {
  const visible = byId("showAdvanced").checked;
  document.body.classList.toggle("show-advanced-settings", visible);
  const advancedButton = byId("settingsCategoryNav").querySelector('[data-category="advanced"]');
  advancedButton.hidden = !visible;
  if (!visible && state.activeCategory === "advanced") selectSettingsCategory("essentials");
  filterSettings();
}

function filterSettings() {
  const query = byId("settingsSearch").value.trim().toLowerCase();
  const showAdvanced = byId("showAdvanced").checked;
  for (const panel of byId("settingsCategoryContent").children) {
    let matches = false;
    for (const section of panel.querySelectorAll(":scope > .form-section")) {
      const sectionMatches = section.textContent.toLowerCase().includes(query);
      for (const label of section.querySelectorAll("label")) {
        const advancedHidden = label.classList.contains("advanced-field") && !showAdvanced;
        const labelMatches = !query || label.textContent.toLowerCase().includes(query);
        label.hidden = advancedHidden || !labelMatches;
      }
      const visibleLabels = [...section.querySelectorAll("label")].some(label => !label.hidden);
      const visible = (!query && panel.dataset.categoryPanel === state.activeCategory) ||
        (query && sectionMatches && (visibleLabels || !section.querySelector("label")));
      section.hidden = !visible;
      matches ||= visible;
    }
    panel.hidden = query ? !matches : panel.dataset.categoryPanel !== state.activeCategory;
  }
  updateCatalogFieldGroupVisibility();
}

function updateCatalogFieldGroupVisibility() {
  for (const group of document.querySelectorAll(".catalog-field-group")) {
    const visibleLabels = [...group.querySelectorAll("label")].some(label => !label.hidden);
    const visibleFieldsets = [...group.querySelectorAll("fieldset")].some(fieldset => !fieldset.hidden);
    group.hidden = !visibleLabels && !visibleFieldsets;
  }
}

function applyDependencies() {
  const randomMcic = byId("playerPortMcicMode").value === "Random";
  for (const id of ["playerPortFixedBuyingMcic", "playerPortFixedSellingMcic",
    "playerPortBuyingMcicMinimum", "playerPortBuyingMcicMaximum",
    "playerPortSellingMcicMinimum", "playerPortSellingMcicMaximum"]) {
    const disabled = id.startsWith("playerPortFixed") ? randomMcic : !randomMcic;
    byId(id).disabled = disabled;
    byId(id).closest("label").classList.toggle("dependency-muted", disabled);
  }
  const unlimited = byId("unlimitedTurns").checked;
  for (const id of ["turnsPerDay", "turnAccumulationDays"]) {
    byId(id).disabled = unlimited;
    byId(id).closest("label").classList.toggle("dependency-muted", unlimited);
  }

  const tournament = byId("tournamentMode").checked;
  for (const id of [
    "tournamentDaysToEnter", "tournamentLockoutMode",
    "tournamentMaximumDestroyed"
  ]) {
    byId(id).closest("label").classList.toggle("dependency-muted", !tournament);
    byId(id).disabled = !tournament;
  }

  const deathDelay = byId("deathDelayEnabled").checked;
  byId("deathsAllowedPerDay").disabled = !deathDelay;
  byId("deathsAllowedPerDay").closest("label")
    .classList.toggle("dependency-muted", !deathDelay);

  const bubbles = numeric("bubbleCount") > 0;
  for (const id of [
    "minimumBubbleSize", "maximumBubbleSize", "ferrengalPlacement",
    "minimumBubbleLinks", "maximumBubbleLinks", "minimumLinkTunnelDepth",
    "maximumLinkTunnelDepth"
  ]) {
    byId(id).disabled = !bubbles;
    byId(id).closest("label").classList.toggle("dependency-muted", !bubbles);
  }

  const terraMode = byId("terraColonistRegenerationMode").value;
  const terraCaption = byId("terraColonistRegenerationRate")
    .closest("label").querySelector(":scope > span:first-child");
  if (terraCaption?.firstChild) {
    terraCaption.firstChild.textContent = terraMode === "FixedColonistsPerDay"
      ? "Terra regeneration (colonists/day) "
      : "Terra regeneration (%/day) ";
  }

  const dynamicPricing = byId("useDynamicClassZeroPrices").checked;
  for (const id of ["fighterUnitPrice", "shieldUnitPrice"]) {
    byId(id).disabled = dynamicPricing;
    byId(id).closest("label").classList.toggle("dependency-muted", dynamicPricing);
  }

  const maintenanceWindow = byId("operationTiming").value === "MaintenanceWindow";
  byId("operationNotBeforeLabel").hidden = !maintenanceWindow;
  byId("operationNotBefore").required = maintenanceWindow;
  byId("operationNotBeforeCaption").textContent = state.pendingAction === "rebang"
    ? "Rebang at"
    : "Not before";
}

let draftSaveTimer;
function persistDraft() {
  if (!state.selectedKey || !state.hasUnsavedChanges) return;
  clearTimeout(draftSaveTimer);
  draftSaveTimer = setTimeout(() => {
    try {
      const configuration = readConfiguration();
      delete configuration.undergroundPassword;
      sessionStorage.setItem(`opentwDraft:${state.identity?.id}:${state.selectedKey}`, JSON.stringify({
        draftVersion: 2,
        revision: state.baselineRevision,
        catalogModes: state.catalogModes,
        configuration
      }));
    } catch {
      // Invalid JSON editors remain an in-memory draft until corrected.
    }
  }, 120);
}

function clearDraft(key = state.selectedKey) {
  clearTimeout(draftSaveTimer);
  if (key) sessionStorage.removeItem(`opentwDraft:${state.identity?.id}:${key}`);
}

function restoreDraftIfAvailable(key) {
  const raw = sessionStorage.getItem(`opentwDraft:${state.identity?.id}:${key}`);
  if (!raw) return;
  try {
    const draft = JSON.parse(raw);
    if (draft.draftVersion !== 2 || draft.revision !== state.baselineRevision) {
      clearDraft(key);
      return;
    }
    applyConfigurationToForm(draft.configuration, draft.catalogModes);
    state.hasUnsavedChanges = true;
    byId("settingsState").textContent = "Restored unsaved draft";
  } catch {
    clearDraft(key);
  }
}

function applyConfigurationToForm(configuration, catalogModes = null) {
  byId("gameName").value = configuration.name;
  byId("gameDescription").value = configuration.description || "";
  fillGenerationSettings(configuration.generationSettings, [], catalogModes);
  fillGameplayRules(configuration.gameplayRules);
  fillRefitPrices(configuration.refitPrices);
  byId("undergroundPassword").value = "";
  applyDependencies();
}

const alienFormulaDefinitions = [
  ["fighterFormula", "Fighters"],
  ["shieldFormula", "Shields"],
  ["holdFormula", "Cargo holds"],
  ["experienceFormula", "Experience"],
  ["corbomiteFormula", "Corbomite"],
  ["alignmentFormula", "Alignment"],
  ["creditFormula", "Credits"]
];

const alienFormulaModes = [
  ["Experience", "Linear 1 · Experience"],
  ["AgeScaled", "Linear 2 · Age scaled"],
  ["Holds", "Linear 3 · Holds"],
  ["Corbomite", "Linear 4 · Corbomite"],
  ["Credits", "Linear 5 · Credits"],
  ["FixedRange", "Static range"],
  ["Exponent", "Exponent"]
];

const alienIdentityFields = [
  { path: "raceId", label: "Race ID", required: true, help: "Stable XNOND identifier used by ship and race references." },
  { path: "singularName", label: "Singular name", required: true },
  { path: "pluralName", label: "Plural / organization name", required: true },
  { path: "actionLatencyMilliseconds", label: "Response latency (ms)", type: "number", min: 0, max: 60000, help: "Delay before this race performs a scheduled action. Applies immediately." },
  { path: "showsRank", label: "Show alien rank", type: "boolean" },
  { path: "maximumRankDay", label: "Maximum-rank day", type: "number", min: 0, max: 65535, help: "Required for exponent formulas; zero disables day-based rank capping." },
  { path: "nameFile", label: "Legacy name file", maxLength: 8 },
  { path: "goodRankFile", label: "Good rank file", maxLength: 8 },
  { path: "evilRankFile", label: "Evil rank file", maxLength: 8 },
  { path: "goodRankTitles", label: "Good rank titles", type: "lines", nullable: true, wide: true, help: "One title per line, up to 255 titles." },
  { path: "evilRankTitles", label: "Evil rank titles", type: "lines", nullable: true, wide: true, help: "One title per line, up to 255 titles." },
  { path: "libramDescription", label: "Libram description", type: "textarea", wide: true }
];

const alienPopulationFields = [
  { path: "behavior.startingPopulation", label: "Starting population", type: "number", min: 0 },
  { path: "behavior.maximumPopulation", label: "Maximum population", type: "number", min: 0 },
  { path: "behavior.startingPopulationDay", label: "Population start day", type: "number", min: 0 },
  { path: "behavior.maximumPopulationDay", label: "Maximum population day", type: "number", min: 0 },
  { path: "behavior.movementChanceDenominator", label: "Movement chance (1 in N)", type: "number", min: 1 },
  { path: "behavior.anomalyChanceDenominator", label: "Anomaly chance (1 in N)", type: "number", min: 1 },
  { path: "behavior.explorationProbabilityPercent", label: "Exploration chance (%)", type: "number", min: 0, max: 100 },
  { path: "behavior.retreatFighterThreshold", label: "Retreat fighter threshold", type: "number", min: 0 },
  { path: "behavior.robProfitPercent", label: "Rob profit (%)", type: "number", min: 0, max: 100 },
  { path: "behavior.fleetSize", label: "Fleet size", type: "number", min: 1 },
  { path: "behavior.assaultSize", label: "Planet assault size (%)", type: "number", min: 0, max: 100 },
  { path: "behavior.minimumPortPairCapacityPercent", label: "Minimum port-pair capacity (%)", type: "number", min: 0, max: 100 },
  { path: "behavior.portDepletionPercent", label: "Port depletion target (%)", type: "number", min: 0, max: 100 },
  { path: "behavior.holdUpgradeUnits", label: "Hold upgrade units", type: "number", min: 0 },
  { path: "behavior.fighterUpgradeUnits", label: "Fighter upgrade units", type: "number", min: 0 }
];

const alienHomeworldPolicyChildren = new Set([
  "recapturesHomeworld", "fortifiesHomeworld"
]);

const alienHomeSpacePolicyChildren = new Set([
  "staysHome", "fortifiesHomeSpace", "restrictWeakToHomeSpace"
]);

const alienPolicyFields = [
  ["protective", "Protective"], ["organized", "Organized"],
  ["formsFleets", "Forms fleets"], ["anomalous", "Creates anomalies"],
  ["aggressive", "Aggressive"], ["shy", "Shy"],
  ["federationShy", "Avoids Federation space"], ["trades", "Trades"],
  ["robs", "Robs and steals"], ["hasHomeSector", "Maintains HomeSpace"],
  ["staysHome", "Stays in HomeSpace"], ["hasHomeworld", "Has a homeworld"],
  ["unforgiving", "Unforgiving"], ["regenerates", "Regenerates (legacy metadata)"],
  ["recapturesHomeworld", "Recaptures homeworld"], ["fortifiesHomeworld", "Fortifies homeworld"],
  ["fortifiesHomeSpace", "Fortifies HomeSpace"], ["xenophobic", "Xenophobic"],
  ["restrictWeakToHomeSpace", "Restricts weak ships to HomeSpace"],
  ["tradesPortPairs", "Trades port pairs"],
  ["ignoresOtherAlienRaces", "Ignores other alien races"],
  ["limitsAggressionByAlignment", "Limits aggression by alignment"],
  ["ignoresRacesByAlignment", "Ignores races by alignment"],
  ["awardsKillBounty", "Awards kill bounty"]
].map(([field, label]) => ({
  path: `behavior.${field}`,
  label,
  type: "boolean",
  dependsOn: alienHomeworldPolicyChildren.has(field)
    ? "behavior.hasHomeworld"
    : alienHomeSpacePolicyChildren.has(field)
      ? "behavior.hasHomeSector"
      : null,
  dependencyLabel: alienHomeworldPolicyChildren.has(field)
    ? "Has a homeworld"
    : alienHomeSpacePolicyChildren.has(field)
      ? "Maintains HomeSpace"
      : null
}));

const alienShipFields = [
  { path: "shipSelection.generalShips", label: "Use general ships", type: "boolean" },
  { path: "shipSelection.alienShips", label: "Use race-deployed alien ships", type: "boolean" },
  { path: "shipSelection.specificShips", label: "Use specific ship categories", type: "boolean" },
  { path: "shipSelection.shipRaceId", label: "Ship race ID", maxLength: 25 },
  { path: "shipSelection.shipFile", label: "Legacy ship file", maxLength: 8 },
  { path: "shipSelection.fallbackShipType", label: "Fallback ship class", required: true },
  { path: "shipSelection.specificShipCategoryNumbers", label: "Specific SHIPD category numbers", type: "integerList", nullable: true, wide: true, help: "Comma- or space-separated category numbers, up to 28 entries." }
];

const alienEligibilityFields = [
  ["combat2", "Combat II"], ["combat3", "Combat III"], ["combat4", "Combat IV"],
  ["cargo2", "Cargo II"], ["cargo3", "Cargo III"], ["cargo4", "Cargo IV"],
  ["transport2", "Transport II"], ["transport3", "Transport III"], ["transport4", "Transport IV"],
  ["scout2", "Scout II"], ["scout3", "Scout III"], ["scout4", "Scout IV"]
].map(([field, label]) => ({
  path: `shipSelection.eligibilityDays.${field}`,
  label: `${label} available day`,
  type: "number",
  min: 0
}));

const alienHomeworldFields = [
  { path: "homeworld.name", label: "Homeworld name", required: true },
  { path: "homeworld.planetClass", label: "Planet class", type: "select", options: [
    ["Earth", "Earth type"], ["Desert", "Desert"], ["Oceanic", "Oceanic"],
    ["Mountain", "Mountainous"], ["Glacial", "Glacial"], ["Volcanic", "Volcanic"],
    ["VaporousGasGiant", "Vaporous gas giant"]
  ] },
  { path: "homeworld.startingCitadelLevel", label: "Starting Citadel level", type: "number", min: 0, max: 6 },
  { path: "homeworld.minimumOuterSector", label: "Minimum outer sector", type: "number", min: 1 },
  { path: "homeworld.startsWithPlanetaryShields", label: "Starts with planetary shields", type: "boolean" },
  { path: "homeworld.startsWithInterdictor", label: "Starts with Interdictor", type: "boolean" }
];

const alienNameGeneratorFieldTemplates = [
  { field: "buildName", label: "Build names from fragments", type: "boolean" },
  { field: "names", label: "Name parts", type: "number", min: 1, max: 3 },
  { field: "title", label: "Name title" },
  { field: "titleSpace", label: "Space after title", type: "boolean" },
  { field: "middlePercent", label: "Middle-part chance (%)", type: "number", min: 0, max: 100 },
  { field: "endPercent", label: "End-part chance (%)", type: "number", min: 0, max: 100 },
  { field: "repeats", label: "Allow repeats", type: "boolean" },
  { field: "repeatPercent", label: "Repeat chance (%)", type: "number", min: 0, max: 100 },
  { field: "start", label: "Start fragments", type: "lines", wide: true },
  { field: "middle", label: "Middle fragments / names", type: "lines", wide: true },
  { field: "end", label: "End fragments", type: "lines", wide: true },
  { field: "first", label: "First names", type: "lines", wide: true },
  { field: "last", label: "Last names", type: "lines", wide: true }
];

function alienValue(race, path) {
  return path.split(".").reduce((value, field) => value?.[field], race);
}

function setAlienValue(race, path, value) {
  const fields = path.split(".");
  let parent = race;
  for (const field of fields.slice(0, -1)) {
    parent[field] ??= {};
    parent = parent[field];
  }
  parent[fields.at(-1)] = value;
}

function reconcileAlienBehaviorDependencies(race, changedPath = null) {
  const behavior = race.behavior ??= {};
  let changed = false;
  const setPolicy = (field, value) => {
    if (behavior[field] === value) return;
    behavior[field] = value;
    changed = true;
  };

  if (changedPath === "behavior.hasHomeworld" && !behavior.hasHomeworld) {
    for (const field of alienHomeworldPolicyChildren) setPolicy(field, false);
  } else if ([...alienHomeworldPolicyChildren].some(field => behavior[field])) {
    setPolicy("hasHomeworld", true);
  }

  if (changedPath === "behavior.hasHomeSector" && !behavior.hasHomeSector) {
    for (const field of alienHomeSpacePolicyChildren) setPolicy(field, false);
  } else if ([...alienHomeSpacePolicyChildren].some(field => behavior[field])) {
    setPolicy("hasHomeSector", true);
  }

  return changed;
}

function renderAlienBehaviorEditor(preserveSelection = false) {
  state.alienBehaviorIndex = preserveSelection
    ? Math.min(state.alienBehaviorIndex || 0, Math.max(0, state.alienRaces.length - 1))
    : 0;
  renderAlienBehaviorNavigation();
  renderAlienBehaviorForm();
}

function renderAlienBehaviorNavigation() {
  const select = byId("alienBehaviorRaceSelect");
  select.replaceChildren();
  state.alienRaces.forEach((race, index) => {
    const option = document.createElement("option");
    option.value = String(index);
    option.textContent = `${race.raceId || index + 1} · ${race.singularName || "Unnamed race"}`;
    select.append(option);
  });
  const index = state.alienBehaviorIndex || 0;
  select.value = String(index);
  select.disabled = state.alienRaces.length === 0;
  byId("alienBehaviorPrevious").disabled = index <= 0;
  byId("alienBehaviorNext").disabled = index >= state.alienRaces.length - 1;
  byId("alienBehaviorPosition").textContent = state.alienRaces.length
    ? `${index + 1} of ${state.alienRaces.length}`
    : "No XNOND races configured";
}

function moveAlienBehaviorRace(direction) {
  state.alienBehaviorIndex = Math.max(0, Math.min(
    state.alienRaces.length - 1,
    (state.alienBehaviorIndex || 0) + direction));
  renderAlienBehaviorNavigation();
  renderAlienBehaviorForm();
}

function appendAlienFieldGroup(container, title, fields, open = false) {
  const detail = document.createElement("details");
  detail.className = "catalog-field-group";
  detail.open = open;
  const summary = document.createElement("summary");
  summary.textContent = title;
  const grid = document.createElement("div");
  grid.className = "catalog-field-grid";
  fields.forEach(field => grid.append(createAlienBehaviorField(field)));
  detail.append(summary, grid);
  container.append(detail);
  return grid;
}

function createAlienBehaviorField(field) {
  const race = state.alienRaces[state.alienBehaviorIndex || 0];
  const value = alienValue(race, field.path);
  const label = document.createElement("label");
  label.className = "catalog-property";
  if (field.wide) label.classList.add("catalog-property-wide");
  const caption = document.createElement("span");
  caption.textContent = field.label;
  let control;
  if (field.type === "boolean") {
    label.classList.add("catalog-boolean-property");
    control = document.createElement("input");
    control.type = "checkbox";
    control.checked = Boolean(value);
    label.append(control, caption);
  } else if (field.type === "select") {
    control = document.createElement("select");
    for (const [optionValue, optionLabel] of field.options) {
      const option = document.createElement("option");
      option.value = optionValue;
      option.textContent = optionLabel;
      control.append(option);
    }
    control.value = String(value ?? "");
    label.append(caption, control);
  } else if (field.type === "textarea" || field.type === "lines" || field.type === "integerList") {
    control = document.createElement("textarea");
    control.rows = field.type === "textarea" ? 5 : 3;
    control.value = field.type === "integerList"
      ? (Array.isArray(value) ? value.join(", ") : "")
      : field.type === "lines"
        ? (Array.isArray(value) ? value.join("\n") : "")
        : value ?? "";
    label.append(caption, control);
  } else {
    control = document.createElement("input");
    control.type = field.type === "number" ? "number" : "text";
    control.value = value ?? "";
    if (field.min !== undefined) control.min = String(field.min);
    if (field.max !== undefined) control.max = String(field.max);
    if (field.step !== undefined) control.step = String(field.step);
    if (field.maxLength !== undefined) control.maxLength = field.maxLength;
    label.append(caption, control);
  }
  control.required = Boolean(field.required);
  control.dataset.alienBehaviorPath = field.path;
  if (field.dependsOn) {
    const available = Boolean(alienValue(race, field.dependsOn));
    control.disabled = !available;
    label.classList.toggle("dependency-muted", !available);
  }
  control.addEventListener("input", () => {
    let revised;
    if (field.type === "boolean") {
      revised = control.checked;
    } else if (field.type === "number") {
      revised = Number(control.value);
    } else if (field.type === "lines") {
      const lines = control.value.split(/\r?\n/).map(item => item.trim()).filter(Boolean);
      revised = field.nullable && lines.length === 0 ? null : lines;
    } else if (field.type === "integerList") {
      const entries = control.value.split(/[\s,]+/).filter(Boolean).map(Number);
      revised = field.nullable && entries.length === 0 ? null : entries;
    } else {
      revised = control.value;
    }
    setAlienValue(race, field.path, revised);
    if (field.path === "behavior.hasHomeworld" && revised && !race.homeworld) {
      race.homeworld = defaultAlienHomeworld(race);
    }
    const dependencyChanged = reconcileAlienBehaviorDependencies(race, field.path);
    syncAlienBehaviorJson();
    if (["raceId", "singularName"].includes(field.path)) renderAlienBehaviorNavigation();
    markSettingsDirty("Custom alien behavior draft");
    if (field.type === "boolean" &&
        (dependencyChanged || field.path === "behavior.hasHomeworld" ||
         field.path === "behavior.hasHomeSector")) {
      renderAlienBehaviorForm();
    }
  });
  const helpText = field.help || (field.dependsOn
    ? `Requires ${field.dependencyLabel}.`
    : null);
  if (helpText) {
    const help = document.createElement("small");
    help.className = "catalog-field-help";
    help.textContent = helpText;
    label.append(help);
  }
  return label;
}

function appendAlienOptionalObject(
  grid,
  path,
  labelText,
  defaultValue,
  onChanged = null) {
  const race = state.alienRaces[state.alienBehaviorIndex || 0];
  const label = document.createElement("label");
  label.className = "catalog-property catalog-boolean-property catalog-property-wide alien-object-toggle";
  const control = document.createElement("input");
  control.type = "checkbox";
  control.checked = alienValue(race, path) !== null && alienValue(race, path) !== undefined;
  const caption = document.createElement("span");
  caption.textContent = labelText;
  label.append(control, caption);
  control.addEventListener("input", () => {
    setAlienValue(race, path, control.checked ? structuredClone(defaultValue) : null);
    onChanged?.(race, control.checked);
    syncAlienBehaviorJson();
    renderAlienBehaviorForm();
    markSettingsDirty("Custom alien behavior draft");
  });
  grid.prepend(label);
}

function renderAlienFormulaGroup(container) {
  const detail = document.createElement("details");
  detail.className = "catalog-field-group";
  const summary = document.createElement("summary");
  summary.textContent = "Actor formulas";
  const formulas = document.createElement("div");
  formulas.className = "alien-formulas-grid";
  for (const [path, label] of alienFormulaDefinitions) {
    const fieldset = document.createElement("fieldset");
    fieldset.className = "alien-formula-editor";
    const legend = document.createElement("legend");
    legend.textContent = label;
    const grid = document.createElement("div");
    grid.className = "alien-formula-fields";
    grid.append(
      createAlienBehaviorField({ path: `${path}.mode`, label: "Formula", type: "select", options: alienFormulaModes }),
      createAlienBehaviorField({ path: `${path}.multiplier`, label: "Multiplier", type: "number" }),
      createAlienBehaviorField({ path: `${path}.firstAdd`, label: "First add / divisor", type: "number" }),
      createAlienBehaviorField({ path: `${path}.secondAdd`, label: "Second add", type: "number" })
    );
    fieldset.append(legend, grid);
    formulas.append(fieldset);
  }
  detail.append(summary, formulas);
  container.append(detail);
}

function nameGeneratorFields(path) {
  return alienNameGeneratorFieldTemplates.map(field => ({
    ...field,
    path: `${path}.${field.field}`
  }));
}

function defaultAlienNameGenerator() {
  return {
    buildName: true,
    names: 2,
    title: "",
    titleSpace: true,
    middlePercent: 25,
    endPercent: 100,
    repeats: false,
    repeatPercent: 25,
    start: ["Xa"],
    middle: ["ra"],
    end: ["n"],
    first: ["Xa"],
    last: ["n"]
  };
}

function defaultAlienHomeworld(race) {
  return {
    name: `${race.singularName || "Alien"} Homeworld`,
    planetClass: "Earth",
    startingCitadelLevel: 0,
    minimumOuterSector: 11,
    startsWithPlanetaryShields: false,
    startsWithInterdictor: false
  };
}

function renderAlienBehaviorForm() {
  const form = byId("alienBehaviorForm");
  form.replaceChildren();
  const race = state.alienRaces[state.alienBehaviorIndex || 0];
  if (!race) {
    form.textContent = "No XNOND alien races are configured for this game.";
    return;
  }
  appendAlienFieldGroup(form, "Identity, ranks & latency", alienIdentityFields, true);
  appendAlienFieldGroup(form, "Population, movement & economy", alienPopulationFields, true);
  appendAlienFieldGroup(form, "Behavior policies", alienPolicyFields);
  renderAlienFormulaGroup(form);

  const shipGrid = appendAlienFieldGroup(form, "Ship selection & availability", alienShipFields);
  appendAlienOptionalObject(
    shipGrid,
    "shipSelection.eligibilityDays",
    "Use custom ship eligibility days",
    {
      combat2: 0, combat3: 0, combat4: 0,
      cargo2: 0, cargo3: 0, cargo4: 0,
      transport2: 0, transport3: 0, transport4: 0,
      scout2: 0, scout3: 0, scout4: 0
    });
  if (race.shipSelection?.eligibilityDays) {
    alienEligibilityFields.forEach(field => shipGrid.append(createAlienBehaviorField(field)));
  }

  const homeworldGrid = appendAlienFieldGroup(
    form,
    "Homeworld",
    race.homeworld ? alienHomeworldFields : []);
  appendAlienOptionalObject(
    homeworldGrid,
    "homeworld",
    "Store a homeworld definition",
    defaultAlienHomeworld(race),
    (currentRace, enabled) => {
      if (!enabled && currentRace.behavior?.hasHomeworld) {
        currentRace.behavior.hasHomeworld = false;
        reconcileAlienBehaviorDependencies(currentRace, "behavior.hasHomeworld");
      }
    });

  const nameGrid = appendAlienFieldGroup(
    form,
    "Trader name generator",
    race.nameGenerator ? nameGeneratorFields("nameGenerator") : []);
  appendAlienOptionalObject(
    nameGrid,
    "nameGenerator",
    "Configure trader name generation",
    defaultAlienNameGenerator());

  const shipNameGrid = appendAlienFieldGroup(
    form,
    "Ship name generator",
    race.shipNameGenerator ? nameGeneratorFields("shipNameGenerator") : []);
  appendAlienOptionalObject(
    shipNameGrid,
    "shipNameGenerator",
    "Configure ship name generation",
    defaultAlienNameGenerator());
  updateCatalogFieldGroupVisibility();
}

function syncAlienBehaviorJson() {
  byId("alienRacesJson").value = JSON.stringify(state.alienRaces, null, 2);
}

function applyRawAlienBehaviorEdit() {
  try {
    const races = JSON.parse(byId("alienRacesJson").value || "[]");
    if (!Array.isArray(races)) throw new Error("Definitions must be a JSON array");
    state.alienRaces = structuredClone(races);
    state.alienRaces.forEach(race => reconcileAlienBehaviorDependencies(race));
    syncAlienBehaviorJson();
    renderAlienBehaviorEditor(true);
    markSettingsDirty("Expert alien behavior draft");
  } catch (error) {
    showToast(`Invalid XNOND definitions: ${error.message}`, true);
  }
}

const actionDelayFields = [
  ["planetMovement", "Planet movement"],
  ["otherAttack", "Other attacks"],
  ["crime", "Robbery and theft"],
  ["photonLaunch", "Photon launch"],
  ["photonWave", "Photon wave"],
  ["shipInterdictorPowerUp", "Ship interdictor power-up"],
  ["planetInterdictorPowerUp", "Planet interdictor power-up"],
  ["portDockDepart", "Port docking and departure"],
  ["planetLandTakeoff", "Planet landing and takeoff"],
  ["mineTransfer", "Mine drop and take"],
  ["fighterTransfer", "Fighter drop and take"],
  ["planetTransporter", "Planet transporter"],
  ["shipTransporter", "Ship transporter"],
  ["etherProbe", "EtherProbe"],
  ["genesisTorpedo", "Genesis torpedo"]
];

const commonActionDelayFields = new Set([
  "planetMovement", "crime"
]);

function renderActionDelayRows(delays) {
  const list = byId("actionDelayRows");
  list.replaceChildren();
  for (const [field, label] of actionDelayFields) {
    const fallback = { mode: "None", milliseconds: 0 };
    const rule = delays?.[field] || fallback;
    const resolved = resolveDelayMilliseconds(rule);
    const row = document.createElement("div");
    row.className = "action-delay-row";
    if (!commonActionDelayFields.has(field)) row.classList.add("advanced-field");
    row.dataset.actionDelay = field;
    const name = document.createElement("span");
    name.textContent = label;
    const range = document.createElement("div");
    range.className = "action-delay-range";
    const slider = document.createElement("input");
    slider.className = "action-delay-slider";
    slider.type = "range";
    slider.min = "0";
    slider.max = "250";
    slider.step = "1";
    slider.value = String(resolved);
    slider.setAttribute("aria-label", `${label} delay`);
    const output = document.createElement("output");
    output.className = "delay-output";
    range.append(slider, output);
    const refresh = () => {
      output.textContent = delayLabel(Number(slider.value));
    };
    slider.addEventListener("input", refresh);
    refresh();
    row.append(name, range);
    list.append(row);
  }
}

function resolveDelayMilliseconds(rule) {
  const value = Number(rule?.milliseconds) || 0;
  return Math.min(250, Math.max(0, Math.round(({
    Normal: 1000,
    Quarter: 250,
    Third: 1000 / 3,
    Half: 500,
    Double: 2000,
    Constant: value,
    Linear: value
  })[rule?.mode] || 0)));
}

function delayLabel(milliseconds) {
  return `${milliseconds} ms`;
}

function readActionDelays() {
  return Object.fromEntries(
    [...document.querySelectorAll("#actionDelayRows .action-delay-row")]
      .map(row => {
        const milliseconds = Number(row.querySelector(".action-delay-slider").value);
        return [row.dataset.actionDelay, {
          mode: milliseconds > 0 ? "Constant" : "None",
          milliseconds
        }];
      })
  );
}

function crimeFactorPosition(rob, steal) {
  return Math.max(0, Math.min(100, Math.round((Number(rob) + 1.4 * Number(steal)) / 2.96)));
}

function refreshCrimeFactor() {
  const position = crimeFactorPosition(numeric("robFactorPercent"), numeric("stealFactorPercent"));
  byId("crimeFactor").value = String(position);
  const description = position < 34 ? "Easy" : position > 66 ? "Hard" : "Balanced";
  byId("crimeFactorOutput").textContent = description;
}

function applyCrimeFactor() {
  const position = Number(byId("crimeFactor").value);
  byId("robFactorPercent").value = Math.max(1, Math.round(position));
  byId("stealFactorPercent").value = Math.max(1, Math.round(position * 1.4));
  refreshCrimeFactor();
}

function refreshTimingSlider(sliderId, outputId, value = numeric(sliderId)) {
  const milliseconds = Math.min(250, Math.max(0, Number(value) || 0));
  byId(sliderId).value = String(milliseconds);
  byId(outputId).textContent = delayLabel(milliseconds);
}

function refreshNumberSlider(sliderId, outputId, formatter, value = numeric(sliderId)) {
  const slider = byId(sliderId);
  const minimum = Number(slider.min);
  const maximum = Number(slider.max);
  const bounded = Math.min(maximum, Math.max(minimum, Number(value) || 0));
  slider.value = String(bounded);
  byId(outputId).textContent = formatter(bounded);
}

function refreshPortSizeSlider(value = numeric("portProductionMaximum")) {
  refreshNumberSlider(
    "portProductionMaximum",
    "portProductionMaximumOutput",
    amount => amount.toLocaleString(),
    value);
}

function refreshQCannonSlider(sliderId, outputId, value = numeric(sliderId)) {
  refreshNumberSlider(sliderId, outputId, amount => `${amount.toLocaleString()}%`, value);
}

function refreshMovementChanceSlider(sliderId, outputId, value = numeric(sliderId)) {
  refreshNumberSlider(sliderId, outputId, denominator => `1 in ${denominator}`, value);
}

function fillGameplayRules(rules) {
  state.gameOpeningRules = {
    gameOpeningAtUtc: rules.gameOpeningAtUtc ?? null,
    truceDurationMinutes: rules.truceDurationMinutes ?? 0,
    allowLimpetMinesDuringTruce: rules.allowLimpetMinesDuringTruce ?? true
  };
  renderGameOpeningSummary(rules);
  byId("variant").value = rules.variant;
  byId("robFactorPercent").value = rules.robFactorPercent;
  byId("stealFactorPercent").value = rules.stealFactorPercent;
  refreshCrimeFactor();
  byId("allowMbbsMegaRobBug").checked = rules.allowMbbsMegaRobBug ?? false;
  byId("photonWaveDurationSeconds").value =
    rules.photonWaveDurationSeconds ?? 30;
  byId("fedSpacePhotonsEnabled").checked =
    rules.fedSpacePhotonsEnabled ?? false;
  byId("photonsDisablePlayers").checked =
    rules.photonsDisablePlayers ?? true;
  byId("multiplePhotonsEnabled").checked =
    rules.multiplePhotonsEnabled ?? false;
  byId("cloakFailPercent").value = rules.cloakFailPercent ?? 3;
  byId("planetaryTradePercent").value = rules.planetaryTradePercent ?? 100;
  byId("portRegenerationRatePercentPerDay").value =
    rules.portRegenerationRatePercentPerDay ?? 5;
  byId("maximumPortRegenerationPercentPerVisit").value =
    rules.maximumPortRegenerationPercentPerVisit ?? 100;
  refreshPortSizeSlider(rules.portProductionMaximum ?? 65530);
  byId("portReportDelayMinutes").value =
    rules.portReportDelayMinutes ?? 0;
  byId("playerPortMcicMode").value = rules.playerPortMcicMode ?? "Fixed";
  byId("playerPortFixedBuyingMcic").value = rules.playerPortFixedBuyingMcic ?? -60;
  byId("playerPortFixedSellingMcic").value = rules.playerPortFixedSellingMcic ?? 50;
  byId("playerPortBuyingMcicMinimum").value = rules.playerPortBuyingMcicMinimum ?? -60;
  byId("playerPortBuyingMcicMaximum").value = rules.playerPortBuyingMcicMaximum ?? -20;
  byId("playerPortSellingMcicMinimum").value = rules.playerPortSellingMcicMinimum ?? 20;
  byId("playerPortSellingMcicMaximum").value = rules.playerPortSellingMcicMaximum ?? 60;
  byId("stealFromBuyPorts").checked =
    rules.stealFromBuyPorts ?? true;
  byId("maximumTerraColonists").value =
    rules.maximumTerraColonists ?? 100000;
  byId("terraColonistRegenerationMode").value =
    rules.terraColonistRegenerationMode ?? "PercentOfMaximum";
  byId("terraColonistRegenerationRate").value =
    rules.terraColonistRegenerationRate ?? 75;
  byId("newPlayerPlanetsEnabled").checked =
    rules.newPlayerPlanetsEnabled ?? true;
  byId("turnsPerDay").value = rules.turnsPerDay;
  byId("turnAccumulationDays").value = rules.turnAccumulationDays;
  byId("unlimitedTurns").checked = rules.unlimitedTurns;
  byId("closedGame").checked = rules.closedGame ?? false;
  byId("showWhosOnline").checked = rules.showWhosOnline ?? true;
  byId("hiddenStardock").checked = rules.hiddenStardock ?? false;
  byId("startupAnnouncement").value = rules.startupAnnouncement ?? "";
  byId("startupAnnouncementIsAnsi").checked =
    rules.startupAnnouncementIsAnsi ?? false;
  byId("alienShipDepreciationPercent").value =
    rules.alienShipDepreciationPercent ?? 100;
  byId("filterMatureContent").checked = rules.filterMatureContent ?? false;
  byId("mbbsCombatPenaltiesEnabled").checked =
    rules.mbbsCombatPenaltiesEnabled ?? false;
  byId("inactivityTimeoutSeconds").value =
    rules.inactivityTimeoutSeconds ?? 300;
  byId("interactiveSubPromptsEnabled").checked =
    rules.interactiveSubPromptsEnabled ?? false;
  byId("allowAliases").checked = rules.allowAliases ?? true;
  byId("alienSleepWhenNoPlayers").checked =
    rules.alienSleepWhenNoPlayers ?? false;
  byId("internalAliensEnabled").checked =
    rules.internalAliensEnabled ?? false;
  byId("internalFerrengiEnabled").checked =
    rules.internalFerrengiEnabled ?? false;
  byId("highScoreUpdateMode").value =
    rules.highScoreUpdateMode ?? "OnDemand";
  byId("highScoreDisplayType").value =
    rules.highScoreDisplayType ?? "Values";
  byId("rankingsUpdateMode").value =
    rules.rankingsUpdateMode ?? "OnDemand";
  byId("rankingsDisplayType").value =
    rules.rankingsDisplayType ?? "ValuesAndTitles";
  byId("entryLogBlackout").value = rules.entryLogBlackout ?? "None";
  byId("gameLogBlackout").value = rules.gameLogBlackout ?? "None";
  byId("triCronInitialChampionName").value =
    rules.triCronInitialChampionName ?? "Kal Durak";
  byId("triCronInitialHighScore").value =
    rules.triCronInitialHighScore ?? 5000;
  byId("triCronInitialJackpot").value =
    rules.triCronInitialJackpot ?? 5000;
  byId("tournamentMode").checked = rules.tournamentMode ?? false;
  byId("tournamentDaysToEnter").value = rules.tournamentDaysToEnter ?? 0;
  byId("tournamentLockoutMode").value = rules.tournamentLockoutMode ?? "None";
  byId("tournamentMaximumDestroyed").value = rules.tournamentMaximumDestroyed ?? 1;
  byId("deathDelayEnabled").checked = rules.deathDelayEnabled ?? false;
  byId("deathsAllowedPerDay").value = rules.deathsAllowedPerDay ?? 0;
  byId("podlessCaptures").value = rules.podlessCaptures ?? "Always";
  byId("captureFailPercent").value = rules.captureFailPercent ?? 0;
  byId("traderFleeThresholdPercent").value = rules.traderFleeThresholdPercent;
  byId("navigationHazardDamagePerPercent").value =
    rules.navigationHazardDamagePerPercent;
  refreshQCannonSlider(
    "sectorQCannonDamageMultiplierPercent",
    "sectorQCannonDamageOutput",
    rules.sectorQCannonDamageMultiplierPercent ?? 100);
  refreshQCannonSlider(
    "atmosphericQCannonDamageMultiplierPercent",
    "atmosphericQCannonDamageOutput",
    rules.atmosphericQCannonDamageMultiplierPercent ??
      (rules.variant === "Mbbs" ? 200 : 50));
  byId("fighterLockDecayMinutes").value = rules.fighterLockDecayMinutes ?? 1440;
  byId("planetShieldDefensiveOdds").value =
    formatCombatOdds(rules.planetShieldDefensiveOddsTimes100);
  byId("planetOffensiveFighterOdds").value =
    formatCombatOdds(rules.planetOffensiveFighterOddsTimes100);
  byId("planetDefensiveFighterOdds").value =
    formatCombatOdds(rules.planetDefensiveFighterOddsTimes100);
  byId("initialCredits").value = rules.initialCredits;
  renderDefaultShipOptions(rules.defaultShipCategoryNumber ?? -1);
  byId("initialHolds").value = rules.initialHolds;
  byId("initialFighters").value = rules.initialFighters;
  byId("startupAssetDropoffDeaths").value =
    rules.startupAssetDropoffDeaths ?? 0;
  byId("maximumPlanetsPerSector").value = rules.maximumPlanetsPerSector;
  byId("maximumCorporationMembers").value = rules.maximumCorporationMembers ?? 5;
  byId("maximumBankCredits").value = rules.maximumBankCredits ?? 500000;
  byId("fedSpaceShipLimit").value = rules.fedSpaceShipLimit ?? 5;
  refreshTimingSlider("latencySlider", "latencySliderOutput", rules.latencyMilliseconds ?? 50);
  const importedShipDelay = resolveDelayMilliseconds(rules.actionDelays?.shipMovement);
  refreshTimingSlider(
    "moveDelaySlider",
    "moveDelaySliderOutput",
    importedShipDelay || rules.moveDelayMilliseconds || 0);
  byId("timeLimitMinutesPerDay").value = rules.timeLimitMinutesPerDay ?? 0;
  byId("minimumLoginMinutes").value = rules.minimumLoginMinutes ?? 0;
  byId("inputBandwidthBitsPerSecond").value =
    rules.inputBandwidthBitsPerSecond ?? 1048576;
  byId("outputBandwidthBitsPerSecond").value =
    rules.outputBandwidthBitsPerSecond ?? 1048576;
  renderActionDelayRows(rules.actionDelays);
  byId("externTimeLocal").value =
    `${String(rules.externHourLocal ?? 0).padStart(2, "0")}:` +
    String(rules.externMinuteLocal ?? 0).padStart(2, "0");
  byId("mixedCorporationPenaltyEnabled").checked =
    rules.mixedCorporationPenaltyEnabled ?? true;
  byId("portBustClearDays").value = rules.portBustClearDays ?? 14;
  byId("ferrengiRegenerationPercent").value =
    rules.ferrengiRegenerationPercent ?? 20;
  byId("invincibleFerrengal").checked = rules.invincibleFerrengal ?? true;
  byId("inactiveTraderDeletionDays").value =
    rules.inactiveTraderDeletionDays ?? 30;
  byId("navigationHazardDispersionPercent").value =
    rules.navigationHazardDispersionPercent ?? 3;
  byId("radiationLifetimeDays").value = rules.radiationLifetimeDays ?? 14;
  refreshMovementChanceSlider(
    "ferrengiMovementChanceDenominator",
    "ferrengiMovementChanceOutput",
    rules.ferrengiMovementChanceDenominator ?? 20);
  refreshMovementChanceSlider(
    "alienMovementChanceDenominator",
    "alienMovementChanceOutput",
    rules.alienMovementChanceDenominator ?? 20);
  byId("alienGrudgesOverrideFederationProtection").checked =
    rules.alienGrudgesOverrideFederationProtection ?? true;
  byId("sectorFightersPreventAlienInterdictorHold").checked =
    rules.sectorFightersPreventAlienInterdictorHold ?? true;
  renderAccessSchedule(rules.accessSchedule || [
    { startMinute: 0, mode: "Multiplayer" }
  ]);
}

function fillRefitPrices(prices) {
  for (const [field, value] of Object.entries(prices)) {
    const input = byId(field);
    if (!input) continue;
    if (input.type === "checkbox") input.checked = value;
    else input.value = value;
  }
}

function renderAccessSchedule(entries) {
  const container = byId("accessSchedule");
  container.replaceChildren();
  const ordered = [...entries].sort((left, right) => left.startMinute - right.startMinute);
  for (const entry of ordered) addAccessScheduleRow(entry);
  updateAccessScheduleControls();
}

function addAccessScheduleRow(entry = null) {
  const container = byId("accessSchedule");
  if (container.children.length >= 10) return;
  const previousMinute = [...container.querySelectorAll(".access-time")]
    .map(input => timeToMinute(input.value))
    .filter(Number.isFinite)
    .at(-1) ?? -60;
  const startMinute = entry?.startMinute ?? ((previousMinute + 60) % (24 * 60));
  const row = document.createElement("div");
  row.className = "access-schedule-row";
  row.innerHTML =
    `<input class="access-time" type="time" required value="${minuteToTime(startMinute)}" aria-label="Access mode start time">` +
    `<select class="access-mode" aria-label="Access mode">` +
      `<option value="Multiplayer">Multiplayer access</option>` +
      `<option value="SinglePlayer">Single player access</option>` +
      `<option value="SingleCorporation">Single corporation access</option>` +
      `<option value="Closed">Game closed</option>` +
    `</select>` +
    `<button class="icon-button remove-access-interval" type="button" title="Remove access interval" aria-label="Remove access interval">&times;</button>`;
  row.querySelector(".access-mode").value = entry?.mode ?? "Multiplayer";
  row.querySelector(".remove-access-interval").addEventListener("click", () => {
    row.remove();
    updateAccessScheduleControls();
    markSettingsDirty();
  });
  container.append(row);
  updateAccessScheduleControls();
}

function updateAccessScheduleControls() {
  const rows = [...byId("accessSchedule").children];
  byId("addAccessInterval").disabled = !state.selectedKey || rows.length >= 10;
  for (const button of document.querySelectorAll(".remove-access-interval")) {
    button.disabled = rows.length <= 1;
  }
}

function minuteToTime(minute) {
  const normalized = ((Number(minute) % (24 * 60)) + (24 * 60)) % (24 * 60);
  return `${String(Math.floor(normalized / 60)).padStart(2, "0")}:${String(normalized % 60).padStart(2, "0")}`;
}

function timeToMinute(value) {
  const [hour, minute] = String(value).split(":").map(Number);
  return hour * 60 + minute;
}

function readAccessSchedule() {
  return [...document.querySelectorAll(".access-schedule-row")]
    .map(row => ({
      startMinute: timeToMinute(row.querySelector(".access-time").value),
      mode: row.querySelector(".access-mode").value
    }))
    .sort((left, right) => left.startMinute - right.startMinute);
}

function readGenerationSettings() {
  const alienRacesText = byId("alienRacesJson").value.trim();
  const shipClassesText = byId("shipClassesJson").value.trim();
  const planetClassesText = byId("planetClassesJson").value.trim();
  let alienRaces = [];
  let shipClasses = null;
  let planetClasses = null;
  if (alienRacesText) {
    alienRaces = JSON.parse(alienRacesText);
    if (!Array.isArray(alienRaces)) {
      throw new Error("Alien race definitions must be a JSON array");
    }
  }
  if (state.catalogModes.ship === "custom" && shipClassesText && shipClassesText !== "[]") {
    shipClasses = JSON.parse(shipClassesText);
    if (!Array.isArray(shipClasses)) {
      throw new Error("Ship class definitions must be a JSON array");
    }
  }
  if (state.catalogModes.planet === "custom" && planetClassesText && planetClassesText !== "[]") {
    planetClasses = JSON.parse(planetClassesText);
    if (!Array.isArray(planetClasses)) {
      throw new Error("Planet class definitions must be a JSON array");
    }
  }

  return {
    sectorCount: numeric("sectorCount"),
    protectedFedSpaceSectorCount: numeric("protectedFedSpaceSectorCount"),
    classNinePortCount: numeric("classNinePortCount"),
    specialPortFirepowerPercent: numeric("specialPortFirepowerPercent"),
    stardockAdjacentToTerra: byId("stardockAdjacentToTerra").checked,
    seed: state.generationSeed,
    averageWarpsTimes100: 350,
    portPercent: numeric("portPercent"),
    planetPercent: numeric("planetPercent"),
    maximumPlanets: numeric("maximumPlanets"),
    maximumCourseLength: numeric("maximumCourseLength"),
    maximumUsers: numeric("maximumUsers"),
    maximumShips: numeric("maximumShips"),
    allowBuyouts: byId("allowBuyouts").checked,
    maximumShipsPerCorporation: numeric("maximumShipsPerCorporation"),
    maximumPlanetsPerCorporation: numeric("maximumPlanetsPerCorporation"),
    maximumShipsPerUser: numeric("maximumShipsPerUser"),
    maximumPlanetsPerUser: numeric("maximumPlanetsPerUser"),
    initialPortPopulationPercent: numeric("initialPortPopulationPercent"),
    twoWayWarpDensityPercent: numeric("twoWayWarpDensityPercent"),
    oneWayWarpDensityPercent: numeric("oneWayWarpDensityPercent"),
    bubbleCount: numeric("bubbleCount"),
    minimumBubbleSize: numeric("minimumBubbleSize"),
    maximumBubbleSize: numeric("maximumBubbleSize"),
    minimumBubbleLinks: numeric("minimumBubbleLinks"),
    maximumBubbleLinks: numeric("maximumBubbleLinks"),
    minimumLinkTunnelDepth: numeric("minimumLinkTunnelDepth"),
    maximumLinkTunnelDepth: numeric("maximumLinkTunnelDepth"),
    ferrengalPlacement: byId("ferrengalPlacement").value,
    alienRaces,
    shipClasses,
    planetClasses
  };
}

function updateCapacityLimitVisibility() {
  const allowBuyouts = byId("allowBuyouts").checked;
  byId("buyoutCapacityLimits").hidden = !allowBuyouts;
  byId("ownerCapacityLimits").hidden = allowBuyouts;
}

function renderGameOpeningSummary(rules = selectedGame()?.gameplayRules) {
  if (!rules) return;
  const start = rules.gameOpeningAtUtc ? new Date(rules.gameOpeningAtUtc) : null;
  const minutes = Number(rules.truceDurationMinutes || 0);
  const end = start && minutes ? new Date(start.getTime() + minutes * 60_000) : null;
  const now = Date.now();
  const dailyClosed = rules.accessSchedule?.every(entry => entry.mode === "Closed");
  byId("gameOpeningSummary").textContent = start && start.getTime() > now
    ? `Scheduled to open ${start.toLocaleString()}`
    : dailyClosed ? "Closed · use Open game to admit players"
      : rules.closedGame ? "Existing traders only · new registration is closed"
        : "Open to players";
  byId("gameTruceSummary").textContent = !end ? "Truce is off."
    : end.getTime() <= now ? `Truce ended ${end.toLocaleString()}.`
      : `${start.getTime() > now ? "Truce starts when the game opens" : "Truce is active"} · ends ${end.toLocaleString()}. ` +
        `Limpet deployment is ${rules.allowLimpetMinesDuringTruce === false ? "blocked" : "allowed"}; limpets do not attach during truce.`;
  byId("overviewOpeningSummary").textContent = byId("gameOpeningSummary").textContent;
  byId("overviewTruceSummary").textContent = byId("gameTruceSummary").textContent;
}

function showOpenGameDialog() {
  const game = selectedGame();
  if (!game) return;
  byId("openingGameName").textContent = `${game.key} · ${game.name}`;
  const rules = game.gameplayRules;
  const futureOpening = rules.gameOpeningAtUtc && new Date(rules.gameOpeningAtUtc).getTime() > Date.now();
  byId("openingMode").value = futureOpening ? "Scheduled" : "Now";
  byId("openingAt").value = futureOpening ? toLocalDateTimeInput(rules.gameOpeningAtUtc) : defaultScheduledDateTime();
  const minutes = rules.truceDurationMinutes || 0;
  const days = minutes > 0 && minutes % 1440 === 0;
  byId("openingTruceEnabled").checked = minutes > 0;
  byId("openingTruceUnit").value = days ? "days" : "hours";
  byId("openingTruceDuration").value = minutes ? minutes / (days ? 1440 : 60) : 24;
  byId("openingAllowLimpets").checked = rules.allowLimpetMinesDuringTruce ?? true;
  byId("openingError").textContent = "";
  updateOpeningPreview();
  byId("openGameDialog").showModal();
}

function updateOpeningPreview() {
  const scheduled = byId("openingMode").value === "Scheduled";
  const truce = byId("openingTruceEnabled").checked;
  byId("openingAtLabel").hidden = !scheduled;
  byId("openingAt").disabled = !scheduled;
  byId("openingAt").required = scheduled;
  for (const id of ["openingTruceDuration", "openingTruceUnit", "openingAllowLimpets"]) {
    byId(id).disabled = !truce;
    byId(id).closest("label").classList.toggle("dependency-muted", !truce);
  }
  byId("openingTruceDuration").max = byId("openingTruceUnit").value === "days" ? "3650" : "87600";
  byId("openingTruceDuration").required = truce;
  const start = scheduled ? new Date(byId("openingAt").value) : new Date();
  const multiplier = byId("openingTruceUnit").value === "days" ? 1440 : 60;
  const duration = Number(byId("openingTruceDuration").value) * multiplier;
  byId("openingPreview").textContent = !Number.isFinite(start.getTime()) ? "Choose an opening date and time."
    : `${scheduled ? "Opens" : "Open immediately"}${scheduled ? ` ${start.toLocaleString()}` : ""}. ` +
      (truce ? `Truce ends ${new Date(start.getTime() + duration * 60_000).toLocaleString()}.` : "No truce; normal gameplay begins when the game opens.");
  byId("confirmOpenGameButton").textContent = scheduled ? "Schedule opening" : "Open game";
}

async function openConfiguredGame(event) {
  event.preventDefault();
  if (!byId("openGameForm").reportValidity()) return;
  const game = selectedGame();
  if (!game) return;
  if (state.hasUnsavedChanges) {
    byId("openingError").textContent = "Apply or discard your configuration draft before opening the game.";
    return;
  }
  const scheduled = byId("openingMode").value === "Scheduled";
  const opening = scheduled ? new Date(byId("openingAt").value) : null;
  if (scheduled && (!Number.isFinite(opening.getTime()) || opening.getTime() <= Date.now())) {
    byId("openingError").textContent = "Choose an opening date and time in the future.";
    return;
  }
  const button = byId("confirmOpenGameButton");
  button.disabled = true;
  try {
    const response = await api(`/admin/api/v2/games/${encodeURIComponent(game.key)}/open`, {
      method: "POST", headers: { "If-Match": `"${state.baselineRevision}"` },
      body: JSON.stringify({
        gameOpeningAtUtc: opening?.toISOString() ?? null,
        truceDurationMinutes: byId("openingTruceEnabled").checked
          ? Number(byId("openingTruceDuration").value) * (byId("openingTruceUnit").value === "days" ? 1440 : 60) : 0,
        allowLimpetMinesDuringTruce: byId("openingAllowLimpets").checked
      })
    });
    const updated = await readJson(response, "Game opening");
    byId("openGameDialog").close();
    showToast(scheduled ? "Game opening scheduled" : "Game is now open");
    await refreshGames(updated.key);
  } catch (error) {
    byId("openingError").textContent = error.message;
  } finally { button.disabled = false; }
}

function readGameplayRules() {
  const [externHourLocal, externMinuteLocal] =
    byId("externTimeLocal").value.split(":").map(Number);
  return {
    schemaVersion: 51,
    ...state.gameOpeningRules,
    variant: byId("variant").value,
    robFactorPercent: numeric("robFactorPercent"),
    stealFactorPercent: numeric("stealFactorPercent"),
    stealFromBuyPorts: byId("stealFromBuyPorts").checked,
    allowMbbsMegaRobBug: byId("allowMbbsMegaRobBug").checked,
    photonWaveDurationSeconds: numeric("photonWaveDurationSeconds"),
    fedSpacePhotonsEnabled: byId("fedSpacePhotonsEnabled").checked,
    photonsDisablePlayers: byId("photonsDisablePlayers").checked,
    multiplePhotonsEnabled: byId("multiplePhotonsEnabled").checked,
    cloakFailPercent: numeric("cloakFailPercent"),
    planetaryTradePercent: numeric("planetaryTradePercent"),
    portRegenerationRatePercentPerDay:
      numeric("portRegenerationRatePercentPerDay"),
    maximumPortRegenerationPercentPerVisit:
      numeric("maximumPortRegenerationPercentPerVisit"),
    portProductionMaximum: numeric("portProductionMaximum"),
    portReportDelayMinutes: numeric("portReportDelayMinutes"),
    playerPortMcicMode: byId("playerPortMcicMode").value,
    playerPortFixedBuyingMcic: numeric("playerPortFixedBuyingMcic"),
    playerPortFixedSellingMcic: numeric("playerPortFixedSellingMcic"),
    playerPortBuyingMcicMinimum: numeric("playerPortBuyingMcicMinimum"),
    playerPortBuyingMcicMaximum: numeric("playerPortBuyingMcicMaximum"),
    playerPortSellingMcicMinimum: numeric("playerPortSellingMcicMinimum"),
    playerPortSellingMcicMaximum: numeric("playerPortSellingMcicMaximum"),
    maximumTerraColonists: numeric("maximumTerraColonists"),
    terraColonistRegenerationMode:
      byId("terraColonistRegenerationMode").value,
    terraColonistRegenerationRate: numeric("terraColonistRegenerationRate"),
    newPlayerPlanetsEnabled: byId("newPlayerPlanetsEnabled").checked,
    turnsPerDay: numeric("turnsPerDay"),
    turnAccumulationDays: numeric("turnAccumulationDays"),
    unlimitedTurns: byId("unlimitedTurns").checked,
    closedGame: byId("closedGame").checked,
    showWhosOnline: byId("showWhosOnline").checked,
    hiddenStardock: byId("hiddenStardock").checked,
    startupAnnouncement: byId("startupAnnouncement").value,
    startupAnnouncementIsAnsi: byId("startupAnnouncementIsAnsi").checked,
    alienShipDepreciationPercent: numeric("alienShipDepreciationPercent"),
    filterMatureContent: byId("filterMatureContent").checked,
    mbbsCombatPenaltiesEnabled: byId("mbbsCombatPenaltiesEnabled").checked,
    inactivityTimeoutSeconds: numeric("inactivityTimeoutSeconds"),
    interactiveSubPromptsEnabled: byId("interactiveSubPromptsEnabled").checked,
    allowAliases: byId("allowAliases").checked,
    alienSleepWhenNoPlayers: byId("alienSleepWhenNoPlayers").checked,
    internalAliensEnabled: byId("internalAliensEnabled").checked,
    internalFerrengiEnabled: byId("internalFerrengiEnabled").checked,
    highScoreUpdateMode: byId("highScoreUpdateMode").value,
    highScoreDisplayType: byId("highScoreDisplayType").value,
    rankingsUpdateMode: byId("rankingsUpdateMode").value,
    rankingsDisplayType: byId("rankingsDisplayType").value,
    entryLogBlackout: byId("entryLogBlackout").value,
    gameLogBlackout: byId("gameLogBlackout").value,
    triCronInitialChampionName: byId("triCronInitialChampionName").value.trim(),
    triCronInitialHighScore: numeric("triCronInitialHighScore"),
    triCronInitialJackpot: numeric("triCronInitialJackpot"),
    tournamentMode: byId("tournamentMode").checked,
    tournamentDaysToEnter: numeric("tournamentDaysToEnter"),
    tournamentLockoutMode: byId("tournamentLockoutMode").value,
    tournamentMaximumDestroyed: numeric("tournamentMaximumDestroyed"),
    deathDelayEnabled: byId("deathDelayEnabled").checked,
    deathsAllowedPerDay: numeric("deathsAllowedPerDay"),
    podlessCaptures: byId("podlessCaptures").value,
    captureFailPercent: numeric("captureFailPercent"),
    traderFleeThresholdPercent: numeric("traderFleeThresholdPercent"),
    navigationHazardDamagePerPercent: numeric("navigationHazardDamagePerPercent"),
    sectorQCannonDamageMultiplierPercent:
      numeric("sectorQCannonDamageMultiplierPercent"),
    atmosphericQCannonDamageMultiplierPercent:
      numeric("atmosphericQCannonDamageMultiplierPercent"),
    fighterLockDecayMinutes: numeric("fighterLockDecayMinutes"),
    planetShieldDefensiveOddsTimes100: hundredths("planetShieldDefensiveOdds"),
    planetOffensiveFighterOddsTimes100: hundredths("planetOffensiveFighterOdds"),
    planetDefensiveFighterOddsTimes100: hundredths("planetDefensiveFighterOdds"),
    initialCredits: numeric("initialCredits"),
    defaultShipCategoryNumber: numeric("defaultShipCategoryNumber"),
    initialHolds: numeric("initialHolds"),
    initialFighters: numeric("initialFighters"),
    startupAssetDropoffDeaths: numeric("startupAssetDropoffDeaths"),
    maximumPlanetsPerSector: numeric("maximumPlanetsPerSector"),
    maximumCorporationMembers: numeric("maximumCorporationMembers"),
    maximumBankCredits: numeric("maximumBankCredits"),
    fedSpaceShipLimit: numeric("fedSpaceShipLimit"),
    latencyMilliseconds: numeric("latencySlider"),
    moveDelayMilliseconds: numeric("moveDelaySlider"),
    timeLimitMinutesPerDay: numeric("timeLimitMinutesPerDay"),
    minimumLoginMinutes: numeric("minimumLoginMinutes"),
    inputBandwidthBitsPerSecond: numeric("inputBandwidthBitsPerSecond"),
    outputBandwidthBitsPerSecond: numeric("outputBandwidthBitsPerSecond"),
    actionDelays: readActionDelays(),
    externHourLocal,
    externMinuteLocal,
    mixedCorporationPenaltyEnabled:
      byId("mixedCorporationPenaltyEnabled").checked,
    portBustClearDays: numeric("portBustClearDays"),
    ferrengiRegenerationPercent: numeric("ferrengiRegenerationPercent"),
    invincibleFerrengal: byId("invincibleFerrengal").checked,
    inactiveTraderDeletionDays: numeric("inactiveTraderDeletionDays"),
    navigationHazardDispersionPercent:
      numeric("navigationHazardDispersionPercent"),
    radiationLifetimeDays: numeric("radiationLifetimeDays"),
    ferrengiMovementChanceDenominator:
      numeric("ferrengiMovementChanceDenominator"),
    alienMovementChanceDenominator: numeric("alienMovementChanceDenominator"),
    alienGrudgesOverrideFederationProtection:
      byId("alienGrudgesOverrideFederationProtection").checked,
    sectorFightersPreventAlienInterdictorHold:
      byId("sectorFightersPreventAlienInterdictorHold").checked,
    accessSchedule: readAccessSchedule()
  };
}

function readRefitPrices() {
  return {
    baseHoldCost: numeric("baseHoldCost"),
    fighterUnitPrice: numeric("fighterUnitPrice"),
    shieldUnitPrice: numeric("shieldUnitPrice"),
    useDynamicClassZeroPrices: byId("useDynamicClassZeroPrices").checked,
    tavernAnnouncementPrice: numeric("tavernAnnouncementPrice"),
    limpetRemovalPrice: numeric("limpetRemovalPrice"),
    shipReregistrationPrice: numeric("shipReregistrationPrice"),
    planetTransportUnitPrice: numeric("planetTransportUnitPrice"),
    planetTransportUpgradePrice: numeric("planetTransportUpgradePrice"),
    armidMineUnitPrice: numeric("armidMineUnitPrice"),
    genesisTorpedoUnitPrice: numeric("genesisTorpedoUnitPrice"),
    limpetMineUnitPrice: numeric("limpetMineUnitPrice"),
    beaconUnitPrice: numeric("beaconUnitPrice"),
    type1TransWarpDrivePrice: numeric("type1TransWarpDrivePrice"),
    type2TransWarpDrivePrice: numeric("type2TransWarpDrivePrice"),
    transWarpUpgradePrice: numeric("transWarpUpgradePrice"),
    psychicProbePrice: numeric("psychicProbePrice"),
    planetScannerPrice: numeric("planetScannerPrice"),
    atomicDetonatorUnitPrice: numeric("atomicDetonatorUnitPrice"),
    corbomiteUnitPrice: numeric("corbomiteUnitPrice"),
    etherProbeUnitPrice: numeric("etherProbeUnitPrice"),
    photonMissileUnitPrice: numeric("photonMissileUnitPrice"),
    cloakingDeviceUnitPrice: numeric("cloakingDeviceUnitPrice"),
    mineDisruptorUnitPrice: numeric("mineDisruptorUnitPrice"),
    holographicScannerPrice: numeric("holographicScannerPrice"),
    densityScannerPrice: numeric("densityScannerPrice")
  };
}

function readConfiguration() {
  const configuration = {
    key: state.selectedKey,
    name: byId("gameName").value.trim(),
    description: byId("gameDescription").value.trim(),
    generationSettings: readGenerationSettings(),
    gameplayRules: readGameplayRules(),
    refitPrices: readRefitPrices()
  };
  const password = byId("undergroundPassword").value.trim();
  if (password) configuration.undergroundPassword = password;
  return configuration;
}

async function saveSettings(event) {
  event.preventDefault();
  if (!state.selectedKey || state.saving || !byId("settingsForm").reportValidity()) return;
  let configuration;
  try {
    configuration = readConfiguration();
  } catch (error) {
    showToast(error.message, true);
    return;
  }

  const changes = configurationChanges(state.baselineConfiguration, configuration);
  if (!changes.length) {
    state.hasUnsavedChanges = false;
    clearDraft();
    byId("settingsState").textContent = "No changes";
    showToast("There are no configuration changes to apply.");
    return;
  }
  const patch = patchFromChanges(changes, configuration);
  state.pendingPatch = patch;
  state.saving = true;
  byId("saveSettingsButton").disabled = true;
  byId("saveSettingsButton").textContent = "Reviewing…";
  try {
    const validationResponse = await api(
      `/admin/api/v2/games/${encodeURIComponent(state.selectedKey)}/configuration:validate`,
      { method: "POST", body: JSON.stringify({ changes: patch }) });
    const validation = await readJson(validationResponse, "Configuration validation");
    if (!validation.valid) {
      throw new Error(validation.errors.join("\n"));
    }
    byId("saveSettingsButton").textContent = "Saving…";
    const key = state.selectedKey;
    const response = await api(
      `/admin/api/v2/games/${encodeURIComponent(key)}/configuration`,
      {
        method: "PATCH",
        headers: { "If-Match": `"${state.baselineRevision}"` },
        body: JSON.stringify({ changes: state.pendingPatch })
      });
    const updated = await readJson(response, "Configuration update");
    state.hasUnsavedChanges = false;
    state.pendingPatch = null;
    state.baselineRevision = updated.revision;
    clearDraft(key);
    showToast(`Saved revision ${updated.revision} for ${updated.configuration.name}`);
    await refreshGames(updated.key);
  } catch (error) {
    if (error.status === 412 && error.details) {
      state.conflict = error.details;
      renderConflict(error.details);
      return;
    }
    showToast(`Could not save changes: ${error.message}`, true);
  } finally {
    state.saving = false;
    byId("saveSettingsButton").disabled = false;
    byId("saveSettingsButton").textContent = "Save changes";
    if (!state.hasUnsavedChanges) setLiveUpdateStatus();
  }
}

async function createGame(event) {
  event.preventDefault();
  if (!byId("createForm").reportValidity()) return;
  const preset = selectedPreset(byId("createPreset").value);
  if (!preset) {
    showToast("Select a packaged game configuration.", true);
    return;
  }
  const configuration = {
    key: byId("createKey").value.trim(),
    name: byId("createName").value.trim(),
    description: byId("createDescription").value.trim(),
    generationSettings: {
      ...structuredClone(preset.generationSettings),
      sectorCount: Number(byId("createSectors").value),
      seed: randomUniverseSeed()
    },
    gameplayRules: {
      ...structuredClone(preset.gameplayRules), schemaVersion: 51,
      closedGame: true, accessSchedule: [{ startMinute: 0, mode: "Closed" }],
      gameOpeningAtUtc: null, truceDurationMinutes: 0, allowLimpetMinesDuringTruce: true
    },
    refitPrices: structuredClone(preset.refitPrices)
  };
  try {
    const response = await api("/admin/api/v2/operations/create", {
      method: "POST",
      body: JSON.stringify({
        configuration,
        options: { timing: "Now", disconnectTargetSessions: false }
      })
    });
    const operation = await readJson(response, "Game creation");
    byId("createDialog").close();
    showToast(`Creation queued as operation ${operation.id.slice(0, 8)}`);
    setConsoleSection("dashboard");
    await refreshOperations();
  } catch (error) {
    showToast(error.message, true);
  }
}

function patchFromChanges(changes, configuration) {
  const patch = {};
  let actionDelaysChanged = false;
  for (const change of changes) {
    if (change.path.startsWith("gameplayRules.actionDelays.")) {
      actionDelaysChanged = true;
      continue;
    }
    patch["/" + change.path.split(".").join("/")] = change.after;
  }
  // Legacy/default delay entries can be null on the server even though the
  // editor presents them as explicit zeroes. Replacing the aggregate avoids
  // trying to traverse through a null entry when the slider first changes it.
  if (actionDelaysChanged) {
    patch["/gameplayRules/actionDelays"] =
      structuredClone(configuration.gameplayRules.actionDelays);
  }
  return patch;
}

function renderConflict(conflict) {
  byId("conflictMessage").textContent =
    `This draft began at revision ${conflict.expectedRevision}; the server is now revision ${conflict.currentRevision}.`;
  const list = byId("conflictPaths");
  list.replaceChildren();
  const paths = conflict.changedPaths?.length ? conflict.changedPaths : ["Configuration changed"];
  for (const path of paths) {
    const item = document.createElement("code");
    item.textContent = path;
    list.append(item);
  }
  byId("conflictDialog").showModal();
}

async function reloadConflict() {
  byId("conflictDialog").close();
  state.hasUnsavedChanges = false;
  state.pendingPatch = null;
  clearDraft();
  await refreshGames(state.selectedKey);
  showToast("Reloaded the current server configuration.");
}

async function keepNonconflictingEdits() {
  const conflictPaths = new Set(state.conflict?.changedPaths || []);
  const retained = Object.fromEntries(Object.entries(state.pendingPatch || {})
    .filter(([path]) => ![...conflictPaths].some(conflictPath =>
      path === conflictPath || path.startsWith(conflictPath + "/") ||
      conflictPath.startsWith(path + "/"))));
  const key = state.selectedKey;
  byId("conflictDialog").close();
  state.hasUnsavedChanges = false;
  await refreshGames(key);
  if (!Object.keys(retained).length) {
    showToast("All draft fields conflicted; the server version was loaded.");
    return;
  }
  const latest = readConfiguration();
  for (const [path, value] of Object.entries(retained)) {
    setConfigurationValue(latest, path, value);
  }
  applyConfigurationToForm(latest);
  markSettingsDirty("Kept non-conflicting edits");
  showToast("Non-conflicting edits were reapplied to the latest revision.");
}

function setConfigurationValue(configuration, path, value) {
  const parts = path.split("/").filter(Boolean);
  let target = configuration;
  for (const part of parts.slice(0, -1)) target = target[part];
  target[parts.at(-1)] = structuredClone(value);
}

function configurationChanges(before, after, path = "") {
  if (Object.is(before, after)) return [];
  const currentPath = path || "configuration";
  if (Array.isArray(before) || Array.isArray(after)) {
    return JSON.stringify(before) === JSON.stringify(after)
      ? [] : [{ path: currentPath, before, after }];
  }
  if (before && after && typeof before === "object" && typeof after === "object") {
    const keys = new Set([...Object.keys(before), ...Object.keys(after)]);
    return [...keys].flatMap(key =>
      key === "key" ? [] : configurationChanges(before[key], after[key], path ? `${path}.${key}` : key));
  }
  return [{ path: currentPath, before, after }];
}

function impactForConfigurationPath(path) {
  const field = path.split(".").at(-1);
  if (liveCapacityFieldIds.has(field)) {
    return { kind: "live", label: "Live" };
  }
  if (path.startsWith("generationSettings.") &&
      !["alienRaces", "shipClasses", "planetClasses"].includes(field)) {
    return { kind: "rebang", label: "Rebang" };
  }
  return impactForField(field);
}

function humanize(value) {
  return value.replace(/([a-z0-9])([A-Z])/g, "$1 $2")
    .replace(/^./, character => character.toUpperCase());
}

function humanizeConfigurationPath(path) {
  const fields = path.split(".");
  if (fields.includes("actionDelays") && fields.length >= 2) {
    return `${humanize(fields.at(-2))} ${humanize(fields.at(-1))}`;
  }
  return humanize(fields.at(-1));
}

function formatChangeValue(value) {
  if (Array.isArray(value)) return `${value.length} configured item${value.length === 1 ? "" : "s"}`;
  if (value && typeof value === "object") return "Configuration block";
  if (value === undefined || value === null || value === "") return "Not set";
  if (typeof value === "boolean") return value ? "Enabled" : "Disabled";
  return String(value);
}

async function loadPresets() {
  try {
    const response = await api("/admin/api/presets", { json: false });
    state.presets = await readJson(response, "Game presets");
    const options = state.presets.map(preset =>
      `<option value="${escapeHtml(preset.id)}">${escapeHtml(preset.name)}</option>`).join("");
    byId("createPreset").innerHTML = options;
    byId("replacementPreset").innerHTML = options;
    updateCreatePresetPreview();
  } catch (error) {
    showToast(`Unable to load game presets: ${error.message}`, true);
  }
}

function selectedPreset(id) {
  return state.presets.find(preset => preset.id === id);
}

function updateCreatePresetPreview() {
  const preset = selectedPreset(byId("createPreset").value);
  if (!preset) return;
  byId("createPresetDescription").textContent = preset.description;
  byId("createName").value = preset.name;
  byId("createDescription").value = "";
  byId("createSectors").value = preset.generationSettings.sectorCount;
}

function loadReplacementPreset() {
  const preset = selectedPreset(byId("replacementPreset").value);
  if (!preset || !state.selectedKey) return;
  const generation = structuredClone(preset.generationSettings);
  byId("gameName").value = preset.name;
  fillGenerationSettings(generation);
  fillGameplayRules(preset.gameplayRules);
  fillRefitPrices(preset.refitPrices);
  applyDependencies();
  markSettingsDirty(`Loaded ${preset.name} as an editable draft`);
  switchTab("settings");
  selectSettingsCategory("essentials");
  showToast("Preset loaded. Review, customize, and apply it when ready.");
}

function defaultRules() {
  return {
    schemaVersion: 51,
    variant: "Gold",
    robFactorPercent: 50,
    stealFactorPercent: 70,
    stealFromBuyPorts: true,
    photonWaveDurationSeconds: 30,
    fedSpacePhotonsEnabled: false,
    photonsDisablePlayers: true,
    multiplePhotonsEnabled: false,
    cloakFailPercent: 3,
    planetaryTradePercent: 100,
    portRegenerationRatePercentPerDay: 5,
    maximumPortRegenerationPercentPerVisit: 100,
    portProductionMaximum: 65530,
    playerPortMcicMode: "Fixed",
    playerPortFixedBuyingMcic: -60,
    playerPortFixedSellingMcic: 50,
    playerPortBuyingMcicMinimum: -60,
    playerPortBuyingMcicMaximum: -20,
    playerPortSellingMcicMinimum: 20,
    playerPortSellingMcicMaximum: 60,
    maximumTerraColonists: 100000,
    terraColonistRegenerationMode: "PercentOfMaximum",
    terraColonistRegenerationRate: 75,
    newPlayerPlanetsEnabled: true,
    turnsPerDay: 250,
    turnAccumulationDays: 0,
    unlimitedTurns: false,
    closedGame: false,
    showWhosOnline: true,
    hiddenStardock: false,
    startupAnnouncement: "",
    startupAnnouncementIsAnsi: false,
    alienShipDepreciationPercent: 100,
    filterMatureContent: false,
    mbbsCombatPenaltiesEnabled: false,
    inactivityTimeoutSeconds: 300,
    interactiveSubPromptsEnabled: false,
    allowAliases: true,
    alienSleepWhenNoPlayers: false,
    internalAliensEnabled: false,
    internalFerrengiEnabled: false,
    highScoreUpdateMode: "OnDemand",
    highScoreDisplayType: "Values",
    rankingsUpdateMode: "OnDemand",
    rankingsDisplayType: "ValuesAndTitles",
    entryLogBlackout: "None",
    gameLogBlackout: "None",
    triCronInitialChampionName: "Kal Durak",
    triCronInitialHighScore: 5000,
    triCronInitialJackpot: 5000,
    tournamentMode: false,
    tournamentDaysToEnter: 0,
    tournamentLockoutMode: "None",
    tournamentMaximumDestroyed: 1,
    deathDelayEnabled: false,
    deathsAllowedPerDay: 0,
    podlessCaptures: "Always",
    captureFailPercent: 0,
    traderFleeThresholdPercent: 125,
    navigationHazardDamagePerPercent: 10,
    sectorQCannonDamageMultiplierPercent: 100,
    atmosphericQCannonDamageMultiplierPercent: 50,
    planetShieldDefensiveOddsTimes100: 2000,
    planetOffensiveFighterOddsTimes100: 200,
    planetDefensiveFighterOddsTimes100: 300,
    initialCredits: 1000000,
    defaultShipCategoryNumber: -1,
    initialHolds: 20,
    initialFighters: 100,
    startupAssetDropoffDeaths: 0,
    maximumPlanetsPerSector: 5,
    maximumCorporationMembers: 5,
    maximumBankCredits: 500000,
    portReportDelayMinutes: 0,
    ferrengiMovementChanceDenominator: 20,
    alienMovementChanceDenominator: 20,
    alienGrudgesOverrideFederationProtection: true,
    sectorFightersPreventAlienInterdictorHold: true,
    fighterLockDecayMinutes: 1440,
    fedSpaceShipLimit: 5,
    latencyMilliseconds: 50,
    moveDelayMilliseconds: 0,
    timeLimitMinutesPerDay: 0,
    minimumLoginMinutes: 0,
    inputBandwidthBitsPerSecond: 1048576,
    outputBandwidthBitsPerSecond: 1048576,
    actionDelays: Object.fromEntries(
      actionDelayFields.map(([field]) => [field, { mode: "None", milliseconds: 0 }])
    ),
    externHourLocal: 0,
    externMinuteLocal: 0,
    mixedCorporationPenaltyEnabled: true,
    portBustClearDays: 14,
    ferrengiRegenerationPercent: 20,
    invincibleFerrengal: true,
    inactiveTraderDeletionDays: 30,
    navigationHazardDispersionPercent: 3,
    radiationLifetimeDays: 14,
    accessSchedule: [{ startMinute: 0, mode: "Multiplayer" }]
  };
}

function defaultRefitPrices() {
  return {
    baseHoldCost: 169,
    fighterUnitPrice: 227,
    shieldUnitPrice: 122,
    useDynamicClassZeroPrices: true,
    tavernAnnouncementPrice: 100,
    limpetRemovalPrice: 5000,
    shipReregistrationPrice: 5000,
    planetTransportUnitPrice: 50000,
    planetTransportUpgradePrice: 25000,
    armidMineUnitPrice: 1000,
    genesisTorpedoUnitPrice: 20000,
    limpetMineUnitPrice: 10000,
    beaconUnitPrice: 100,
    type1TransWarpDrivePrice: 50000,
    type2TransWarpDrivePrice: 80000,
    transWarpUpgradePrice: 10000,
    psychicProbePrice: 10000,
    planetScannerPrice: 30000,
    atomicDetonatorUnitPrice: 15000,
    corbomiteUnitPrice: 2500,
    etherProbeUnitPrice: 3000,
    photonMissileUnitPrice: 40000,
    cloakingDeviceUnitPrice: 25000,
    mineDisruptorUnitPrice: 2000,
    holographicScannerPrice: 25000,
    densityScannerPrice: 2000
  };
}

async function requestConfirmation(action) {
  if (!state.selectedKey) return;
  const game = selectedGame();
  if (!game) return;
  const actions = {
    rebang: {
      title: "Rebang game",
      message: "This replaces the universe, removes all player progress, and leaves the game closed until you explicitly open it.",
      button: "Rebang"
    },
    reset: {
      title: "Start game over",
      message: "This recreates the stored universe and removes all player progress.",
      button: "Start over"
    },
    remove: {
      title: "Remove game slot",
      message: "This permanently removes the selected game slot, universe, and all player progress from the active server. A verified restorable snapshot is created first.",
      button: "Remove game"
    }
  };
  const details = actions[action];
  if (!details) return;
  state.pendingAction = action;
  byId("confirmTitle").textContent = details.title;
  byId("confirmMessage").textContent = details.message;
  byId("confirmActionButton").textContent = details.button;
  byId("confirmationKey").value = game.key;
  byId("confirmationName").value = game.name;
  byId("confirmationGameSummary").textContent = `${game.key} · ${game.name}`;
  byId("operationTiming").value = "Now";
  byId("operationNotBefore").value = "";
  byId("disconnectTargetSessions").checked = false;
  byId("operationPreflight").textContent = "Running safety preflight…";
  applyDependencies();
  byId("confirmDialog").showModal();
  byId("confirmActionButton").focus();
  try {
    const response = await api(
      `/admin/api/v2/games/${encodeURIComponent(state.selectedKey)}/operations:preflight`,
      { json: false }
    );
    const preflight = await readJson(response, "Operation preflight");
    byId("operationPreflight").innerHTML =
      `<strong>${preflight.configurationValid && preflight.persistenceReady ? "Ready" : "Attention required"}</strong>` +
      `<span>${preflight.onlineSessions} active target-game session${preflight.onlineSessions === 1 ? "" : "s"}</span>` +
      `<span>${Number(preflight.estimatedSectors).toLocaleString()} sectors · ${escapeHtml(preflight.protection)}</span>`;
  } catch (error) {
    byId("operationPreflight").textContent = `Preflight failed: ${error.message}`;
  }
}

async function clearTavernWall() {
  const game = selectedGame();
  if (!game || !window.confirm("Erase the Bathroom wall?")) return;
  try {
    const response = await api(
      `/admin/api/v2/games/${encodeURIComponent(game.key)}/tavern-wall:clear`,
      {
        method: "POST",
        body: JSON.stringify({ confirmation: game.key })
      });
    const result = await readJson(response, "Bathroom wall erase");
    const suffix = result.removedPosts === 1 ? "post" : "posts";
    showToast(`Bathroom wall erased: ${result.removedPosts} ${suffix} removed`);
    await refreshActivity();
  } catch (error) {
    showToast(error.message, true);
  }
}

async function confirmLifecycle(event) {
  event.preventDefault();
  if (!byId("confirmForm").reportValidity() || !state.pendingAction) return;
  const key = state.selectedKey;
  const confirmation = byId("confirmationKey").value.trim();
  try {
    const operationPath = {
      rebang: "rebang",
      reset: "start-over",
      remove: "remove"
    }[state.pendingAction];
    const path = `/admin/api/v2/games/${encodeURIComponent(key)}/operations/${operationPath}`;
    const timing = byId("operationTiming").value;
    const localNotBefore = byId("operationNotBefore").value;
    const options = {
      timing,
      notBeforeUtc: timing === "MaintenanceWindow" && localNotBefore
        ? new Date(localNotBefore).toISOString()
        : null,
      disconnectTargetSessions: byId("disconnectTargetSessions").checked
    };
    const configuration = state.pendingAction === "rebang"
      ? readConfiguration()
      : null;
    if (configuration) {
      configuration.generationSettings.seed = randomUniverseSeed();
      configuration.gameplayRules.closedGame = true;
    }
    const body = state.pendingAction === "rebang"
      ? {
          configuration,
          confirmation,
          confirmName: byId("confirmationName").value.trim(),
          options
        }
      : {
          confirmation,
          confirmName: byId("confirmationName").value.trim(),
          options
        };
    const response = await api(path, {
      method: "POST",
      body: JSON.stringify(body)
    });
    const operation = await readJson(response, "Game lifecycle operation");
    byId("confirmDialog").close();
    const operationLabel = {
      rebang: "Rebang",
      reset: "Start-over",
      remove: "Remove-game"
    }[state.pendingAction];
    showToast(timing === "MaintenanceWindow" && state.pendingAction === "rebang"
      ? `Rebang scheduled for ${new Date(options.notBeforeUtc).toLocaleString()}`
      : `${operationLabel} operation queued`);
    state.pendingAction = null;
    switchTab("operations");
    await refreshOperations(operation.id);
  } catch (error) {
    showToast(error.message, true);
  }
}

async function exportGame() {
  if (!state.selectedKey) return;
  try {
    const response = await api(
      `/admin/api/games/${encodeURIComponent(state.selectedKey)}/export`,
      { json: false }
    );
    const blob = await response.blob();
    const url = URL.createObjectURL(blob);
    const anchor = document.createElement("a");
    anchor.href = url;
    anchor.download = `opentw-${state.selectedKey}-edit.otw`;
    anchor.click();
    URL.revokeObjectURL(url);
    showToast(`Exported edit ${state.selectedKey}`);
  } catch (error) {
    showToast(error.message, true);
  }
}

async function importGame() {
  const file = byId("importFile").files[0];
  if (!file) {
    showToast("Select an OpenTW edit package or TWA archive.", true);
    return;
  }
  const isTwa = /\.twa$/i.test(file.name);
  const fileStem = file.name.replace(/\.[^.]+$/, "");
  const query = new URLSearchParams();
  const key = byId("importKey").value.trim() ||
    (isTwa ? (fileStem.match(/[a-z0-9]/i)?.[0] || "").toUpperCase() : "");
  const name = byId("importName").value.trim() ||
    (isTwa ? fileStem.replaceAll("_", " ").replaceAll("-", " ") : "");
  const replace = byId("replaceImport").checked;
  if (!key) {
    showToast("Enter an explicit target game key for a durable import operation.", true);
    return;
  }
  query.set("key", key);
  if (name) query.set("name", name);
  query.set("timing", "Now");
  if (replace) {
    query.set("replace", "true");
    query.set("confirmation", key || state.selectedKey || "");
    const existing = state.games.find(game => game.key.toLowerCase() === key.toLowerCase());
    if (!existing) {
      showToast(`Game ${key} does not exist to replace. Clear Replace to import it as a new slot.`, true);
      return;
    }
    const typedName = window.prompt(`Type the exact game name to replace ${key}:`, "");
    if (typedName === null) return;
    query.set("confirmName", typedName);
  }
  try {
    const response = await api(`/admin/api/v2/operations/import?${query}`, {
      method: "POST",
      body: file,
      json: false,
      headers: {
        "Content-Type": isTwa
          ? "application/vnd.opentw.twa"
          : "application/vnd.opentw.edit+zip"
      }
    });
    const operation = await readJson(response, "Game import");
    showToast(`Import operation queued${isTwa ? " for TWA conversion" : ""}`);
    switchTab("operations");
    await refreshOperations(operation.id);
  } catch (error) {
    showToast(error.message, true);
  }
}

async function refreshDashboard(focusOperationId = null) {
  await Promise.allSettled([
    refreshSessions(),
    refreshOperations(focusOperationId),
    refreshActivity()
  ]);
}

async function refreshSessions() {
  if (!state.selectedKey) return;
  const response = await api(
    `/admin/api/v2/games/${encodeURIComponent(state.selectedKey)}/sessions`,
    { json: false }
  );
  state.sessions = await readJson(response, "Live sessions");
  byId("overviewSessions").textContent = `${state.sessions.length} online`;
  const list = byId("sessionList");
  list.replaceChildren();
  if (!state.sessions.length) {
    list.className = "admin-data-list empty-state";
    list.textContent = "No active sessions for this game.";
    return;
  }
  list.className = "admin-data-list";
  for (const session of state.sessions) {
    const row = document.createElement("article");
    row.className = "admin-data-row";
    row.innerHTML =
      `<div><strong>${escapeHtml(session.traderName || "Connecting trader")}</strong>` +
      `<span>${escapeHtml(session.remoteAddress || "Unknown endpoint")} · ${escapeHtml(session.state || "Connected")}</span></div>` +
      `<time>${formatRelativeTime(session.connectedAtUtc)}</time>`;
    list.append(row);
  }
}

async function refreshOperations(focusOperationId = null) {
  const response = await api("/admin/api/v2/operations?limit=200", { json: false });
  state.operations = await readJson(response, "Operations");
  renderScheduledRebangIndicator();
  renderConsoleOperations();
  const selected = state.operations.filter(operation =>
    operation.gameKey?.toLowerCase() === state.selectedKey?.toLowerCase() ||
    operation.resultGameKey?.toLowerCase() === state.selectedKey?.toLowerCase());
  renderOperations(byId("operationList"), selected, focusOperationId);
  renderOperations(byId("overviewOperationList"), selected.slice(0, 5), focusOperationId);
}

function renderOperations(container, operations, focusOperationId = null) {
  container.replaceChildren();
  if (!operations.length) {
    container.className = "admin-data-list empty-state";
    container.textContent = "No operations yet.";
    return;
  }
  container.className = "admin-data-list";
  for (const operation of operations) {
    const row = document.createElement("article");
    row.className = `admin-data-row operation-row${operation.id === focusOperationId ? " focused" : ""}`;
    const details = document.createElement("div");
    details.className = "operation-details";
    details.innerHTML =
      `<div class="operation-heading"><strong>${escapeHtml(humanize(operation.kind))}</strong>` +
      `<span class="operation-status status-${String(operation.status).toLowerCase()}">${escapeHtml(operation.status)}</span></div>` +
      `<span>${escapeHtml(operation.statusMessage)} · ${operation.progressPercent}%</span>` +
      `<progress max="100" value="${Number(operation.progressPercent)}"></progress>` +
      (operation.error ? `<small class="operation-error">${escapeHtml(operation.error)}</small>` : "") +
      (operation.protectionArtifactSha256
        ? `<small>Protected snapshot ${escapeHtml(operation.protectionArtifactSha256.slice(0, 12))}…</small>`
        : "") +
      (operation.timing === "MaintenanceWindow" && operation.notBeforeUtc
        ? `<small>Scheduled for ${escapeHtml(new Date(operation.notBeforeUtc).toLocaleString())}</small>`
        : "");
    row.append(details);
    if (operation.canCancel && !operation.pointOfNoReturn) {
      const actions = document.createElement("div");
      actions.className = "operation-actions";
      if (operation.kind === "Rebang" && operation.timing === "MaintenanceWindow" &&
          ["Queued", "WaitingForSchedule"].includes(operation.status)) {
        const edit = document.createElement("button");
        edit.type = "button";
        edit.className = "secondary compact";
        edit.textContent = "Edit schedule";
        edit.addEventListener("click", () => openScheduledRebang(operation));
        actions.append(edit);
      }
      const cancel = document.createElement("button");
      cancel.type = "button";
      cancel.className = "secondary compact";
      cancel.textContent = "Cancel";
      cancel.addEventListener("click", () => cancelOperation(operation.id));
      actions.append(cancel);
      row.append(actions);
    } else {
      const time = document.createElement("time");
      time.textContent = formatRelativeTime(operation.updatedAtUtc);
      row.append(time);
    }
    container.append(row);
  }
}

async function cancelOperation(id) {
  try {
    await api(`/admin/api/v2/operations/${encodeURIComponent(id)}:cancel`, {
      method: "POST",
      body: "{}"
    });
    showToast("Operation canceled");
    await refreshOperations(id);
    return true;
  } catch (error) {
    showToast(error.message, true);
    return false;
  }
}

async function refreshActivity() {
  if (!state.selectedKey) return;
  const response = await api(
    `/admin/api/v2/games/${encodeURIComponent(state.selectedKey)}/activity?limit=200`,
    { json: false }
  );
  state.activity = await readJson(response, "Configuration activity");
  const list = byId("activityList");
  list.replaceChildren();
  if (!state.activity.length) {
    list.className = "admin-data-list empty-state";
    list.textContent = "No configuration activity yet.";
    return;
  }
  list.className = "admin-data-list";
  for (const entry of state.activity) {
    const row = document.createElement("article");
    row.className = "admin-data-row activity-row";
    const paths = (entry.changedPaths || []).map(humanizeConfigurationPath).join(", ");
    row.innerHTML =
      `<div><div class="operation-heading"><strong>${escapeHtml(humanize(entry.action))}</strong>` +
      `<span class="operation-status status-${escapeHtml(String(entry.outcome).toLowerCase())}">${escapeHtml(entry.outcome)}</span></div>` +
      `<span>Revision ${entry.revision} · ${escapeHtml(entry.actor)}</span>` +
      (paths ? `<small>${escapeHtml(paths)}</small>` : "") +
      (entry.message ? `<small>${escapeHtml(entry.message)}</small>` : "") +
      `</div><time>${formatRelativeTime(entry.occurredAtUtc)}</time>`;
    list.append(row);
  }
}

function formatRelativeTime(value) {
  const date = new Date(value);
  if (!Number.isFinite(date.getTime())) return "";
  const seconds = Math.round((date.getTime() - Date.now()) / 1000);
  const formatter = new Intl.RelativeTimeFormat(undefined, { numeric: "auto" });
  if (Math.abs(seconds) < 60) return formatter.format(seconds, "second");
  const minutes = Math.round(seconds / 60);
  if (Math.abs(minutes) < 60) return formatter.format(minutes, "minute");
  const hours = Math.round(minutes / 60);
  if (Math.abs(hours) < 24) return formatter.format(hours, "hour");
  return date.toLocaleString();
}

async function convertTwa() {
  const file = byId("importFile").files[0];
  if (!file || !/\.twa$/i.test(file.name)) {
    showToast("Select a TWA archive to convert.", true);
    return;
  }

  const fileStem = file.name.replace(/\.[^.]+$/, "");
  const key = byId("importKey").value.trim() ||
    (fileStem.match(/[a-z0-9]/i)?.[0] || "").toUpperCase();
  const name = byId("importName").value.trim() ||
    fileStem.replaceAll("_", " ").replaceAll("-", " ");
  if (!key) {
    showToast("Enter a game key for the converted edit.", true);
    return;
  }

  const query = new URLSearchParams({ key, name });
  try {
    const response = await api(`/admin/api/convert/twa?${query}`, {
      method: "POST",
      body: file,
      json: false,
      headers: { "Content-Type": "application/vnd.opentw.twa" }
    });
    const blob = await response.blob();
    const url = URL.createObjectURL(blob);
    const anchor = document.createElement("a");
    anchor.href = url;
    anchor.download = `opentw-${key}-edit.otw`;
    anchor.click();
    URL.revokeObjectURL(url);
    showToast(`Converted ${file.name} to OpenTW edit format`);
  } catch (error) {
    showToast(error.message, true);
  }
}

function switchTab(tab) {
  state.activeTab = tab;
  window.scrollTo(0, 0);
  for (const button of document.querySelectorAll(".tab")) {
    button.classList.toggle("active", button.dataset.tab === tab);
    button.setAttribute("aria-selected", String(button.dataset.tab === tab));
  }
  for (const view of document.querySelectorAll(".content-view")) {
    view.classList.toggle("active", view.dataset.view === tab);
  }
  if (tab === "overview") refreshDashboard();
  if (tab === "operations") refreshOperations();
  if (tab === "activity") refreshActivity();
  syncLiveGamePolling();
}

function markSettingsDirty(message = "Unsaved changes") {
  if (!state.selectedKey) return;
  state.hasUnsavedChanges = true;
  byId("settingsState").textContent = message;
  persistDraft();
}

function setLiveUpdateStatus() {
  byId("liveUpdateStatus").innerHTML = '<span class="status-dot"></span> Live';
}

function connectEventStream() {
  state.eventAbortController?.abort();
  const controller = new AbortController();
  state.eventAbortController = controller;
  consumeEventStream(controller).catch(error => {
    if (controller.signal.aborted) return;
    if (!document.body.classList.contains("authenticated")) return;
    byId("liveUpdateStatus").textContent = "Reconnecting…";
    setTimeout(() => {
      if (state.eventAbortController === controller) connectEventStream();
    }, 3000);
    console.warn("OpenTW admin event stream disconnected", error);
  });
}

async function consumeEventStream(controller) {
  const after = state.lastEventSequence > 0
    ? `?after=${encodeURIComponent(state.lastEventSequence)}`
    : "";
  const response = await fetch(`/admin/api/v2/events${after}`, {
    credentials: "same-origin",
    headers: headers(false),
    signal: controller.signal
  });
  if (response.status === 401) {
    showAuthenticationScreen("Your administrator session has expired. Sign in again.");
  }
  if (!response.ok || !response.body) {
    throw new Error(`Event stream returned ${response.status}`);
  }
  const reader = response.body.getReader();
  const decoder = new TextDecoder();
  let buffer = "";
  setLiveUpdateStatus();
  while (true) {
    const { value, done } = await reader.read();
    if (done) throw new Error("Event stream closed");
    buffer += decoder.decode(value, { stream: true });
    let boundary;
    while ((boundary = buffer.search(/\r?\n\r?\n/)) >= 0) {
      const block = buffer.slice(0, boundary);
      const separatorLength = buffer.slice(boundary).startsWith("\r\n\r\n") ? 4 : 2;
      buffer = buffer.slice(boundary + separatorLength);
      handleRuntimeEvent(block);
    }
  }
}

function handleRuntimeEvent(block) {
  const lines = block.split(/\r?\n/);
  const sequence = Number(lines.find(line => line.startsWith("id:"))?.slice(3).trim());
  const eventType = lines.find(line => line.startsWith("event:"))?.slice(6).trim();
  const data = lines
    .filter(line => line.startsWith("data:"))
    .map(line => line.slice(5).trimStart())
    .join("\n");
  if (!data) return;
  let event;
  try {
    event = JSON.parse(data);
  } catch {
    return;
  }
  if (Number.isFinite(sequence) && sequence > state.lastEventSequence) {
    state.lastEventSequence = sequence;
    sessionStorage.setItem("opentwAdminEventSequence", String(sequence));
  }
  const type = eventType || event.type || "message";
  if (type === "ready") return;
  if (type === "stream.gap") {
    state.lastEventSequence = Number(event.oldestAvailableSequence || 0) - 1;
    sessionStorage.setItem("opentwAdminEventSequence", String(Math.max(0, state.lastEventSequence)));
    refreshGames(state.selectedKey);
    return;
  }
  if (type.startsWith("operation.")) {
    refreshOperations(event.operationId || null);
    if (type === "operation.completed") {
      showToast("Operation completed");
      refreshGames(state.selectedKey);
    }
    if (type === "operation.failed") showToast("Operation failed. Review its details.", true);
  }
  if (type.startsWith("session.") || type === "game.online-count.changed") {
    if (!event.gameKey || event.gameKey === state.selectedKey) refreshSessions();
    if (type === "game.online-count.changed") {
      clearTimeout(state.eventRefreshTimer);
      state.eventRefreshTimer = setTimeout(() => refreshGames(state.selectedKey), 180);
    }
    return;
  }
  if (type.startsWith("persistence.")) {
    byId("overviewPersistence").textContent = type.endsWith("failed")
      ? "Persistence issue"
      : "Durable";
    return;
  }
  if (!event.gameKey) return;
  if (event.gameKey === state.selectedKey && event.revision) {
    byId("configurationRevision").textContent = `Revision ${event.revision}`;
    byId("overviewRevision").textContent = `Revision ${event.revision}`;
  }
  if (state.hasUnsavedChanges || state.saving) {
    byId("liveUpdateStatus").textContent = "Update available";
    return;
  }
  clearTimeout(state.eventRefreshTimer);
  state.eventRefreshTimer = setTimeout(() => {
    refreshGames(state.selectedKey);
    refreshActivity();
  }, 180);
}

function selectedGame() {
  return state.games.find(game => game.key === state.selectedKey);
}

function setConnection(text, connected = true) {
  byId("connectionStatus").textContent = text;
  document.querySelector(".status-dot").style.background =
    connected ? "#37c7a5" : "#d94b3d";
}

function showToast(message, error = false) {
  const toast = byId("toast");
  toast.textContent = message;
  toast.classList.toggle("error", error);
  toast.classList.add("visible");
  clearTimeout(state.toastTimer);
  state.toastTimer = setTimeout(() => toast.classList.remove("visible"), 3600);
}

function escapeHtml(value) {
  return String(value)
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;")
    .replaceAll('"', "&quot;")
    .replaceAll("'", "&#039;");
}

byId("refreshButton").addEventListener("click", () => {
  refreshGames();
  refreshServerIdentity();
  if (state.section === "system") { loadSystemSettings(); loadAccounts(); }
});
byId("menuButton").addEventListener("click", () =>
  document.body.classList.toggle("sidebar-open")
);
byId("loginForm").addEventListener("submit", signIn);
byId("signOutButton").addEventListener("click", signOut);
byId("signOutMobileButton").addEventListener("click", signOut);
byId("createGameButton").addEventListener("click", () => {
  byId("createDialog").showModal();
  byId("createKey").focus();
});
byId("createForm").addEventListener("submit", createGame);
byId("openGameButton").addEventListener("click", showOpenGameDialog);
byId("openGameForm").addEventListener("submit", openConfiguredGame);
byId("overviewOpenGameButton").addEventListener("click", showOpenGameDialog);
byId("openGameForm").addEventListener("input", updateOpeningPreview);
// Opening/truce transitions depend on time, even if no runtime event occurs.
setInterval(() => {
  if (state.section === "game" && !document.hidden) renderGameOpeningSummary();
}, 1000);
byId("createPreset").addEventListener("change", updateCreatePresetPreview);
byId("settingsForm").addEventListener("submit", saveSettings);
byId("allowBuyouts").addEventListener("change", updateCapacityLimitVisibility);
byId("defaultShipCategoryNumber").addEventListener("change", () => renderDefaultShipOptions());
byId("settingsForm").addEventListener("input", event => {
  if (!event.target.closest(".settings-commandbar, .catalog-class-navigation")) {
    markSettingsDirty();
    applyDependencies();
  }
});
byId("settingsSearch").addEventListener("input", filterSettings);
byId("showAdvanced").addEventListener("change", applyAdvancedVisibility);
byId("alienBehaviorRaceSelect").addEventListener("change", event => {
  state.alienBehaviorIndex = Number(event.target.value);
  renderAlienBehaviorNavigation();
  renderAlienBehaviorForm();
});
byId("alienBehaviorPrevious").addEventListener("click", () => moveAlienBehaviorRace(-1));
byId("alienBehaviorNext").addEventListener("click", () => moveAlienBehaviorRace(1));
byId("alienRacesJson").addEventListener("change", applyRawAlienBehaviorEdit);
byId("shipCatalogAction").addEventListener("click", () => toggleCatalogMode("ship"));
byId("planetCatalogAction").addEventListener("click", () => toggleCatalogMode("planet"));
for (const kind of ["ship", "planet"]) {
  const elements = catalogElements(kind);
  elements.select.addEventListener("change", event => {
    state.catalogEditors[kind].selectedIndex = Number(event.target.value);
    renderCatalogClassNavigation(kind);
    renderCatalogClassForm(kind);
  });
  elements.previous.addEventListener("click", () => moveCatalogClass(kind, -1));
  elements.next.addEventListener("click", () => moveCatalogClass(kind, 1));
  elements.textarea.addEventListener("change", () => applyRawCatalogEdit(kind));
}
byId("crimeFactor").addEventListener("input", applyCrimeFactor);
byId("robFactorPercent").addEventListener("input", refreshCrimeFactor);
byId("stealFactorPercent").addEventListener("input", refreshCrimeFactor);
byId("latencySlider").addEventListener("input", () =>
  refreshTimingSlider("latencySlider", "latencySliderOutput"));
byId("moveDelaySlider").addEventListener("input", () =>
  refreshTimingSlider("moveDelaySlider", "moveDelaySliderOutput"));
byId("portProductionMaximum").addEventListener("input", () =>
  refreshPortSizeSlider());
byId("sectorQCannonDamageMultiplierPercent").addEventListener("input", () =>
  refreshQCannonSlider("sectorQCannonDamageMultiplierPercent", "sectorQCannonDamageOutput"));
byId("atmosphericQCannonDamageMultiplierPercent").addEventListener("input", () =>
  refreshQCannonSlider("atmosphericQCannonDamageMultiplierPercent", "atmosphericQCannonDamageOutput"));
byId("ferrengiMovementChanceDenominator").addEventListener("input", () =>
  refreshMovementChanceSlider("ferrengiMovementChanceDenominator", "ferrengiMovementChanceOutput"));
byId("alienMovementChanceDenominator").addEventListener("input", () =>
  refreshMovementChanceSlider("alienMovementChanceDenominator", "alienMovementChanceOutput"));
byId("addAccessInterval").addEventListener("click", () => {
  addAccessScheduleRow();
  markSettingsDirty();
});
byId("loadPresetButton").addEventListener("click", loadReplacementPreset);
byId("clearTavernWallButton").addEventListener("click", clearTavernWall);
byId("rebangButton").addEventListener("click", () => requestConfirmation("rebang"));
byId("resetButton").addEventListener("click", () => requestConfirmation("reset"));
byId("removeGameButton").addEventListener("click", () => requestConfirmation("remove"));
byId("confirmForm").addEventListener("submit", confirmLifecycle);
byId("operationTiming").addEventListener("change", () => {
  if (byId("operationTiming").value === "MaintenanceWindow" &&
      !byId("operationNotBefore").value) {
    byId("operationNotBefore").value = defaultScheduledDateTime();
  }
  applyDependencies();
});
byId("scheduledRebangButton").addEventListener("click", () => openScheduledRebang());
byId("scheduledRebangForm").addEventListener("submit", saveScheduledRebang);
byId("cancelScheduledRebangButton").addEventListener("click", cancelScheduledRebang);
byId("exportButton").addEventListener("click", exportGame);
byId("importButton").addEventListener("click", importGame);
byId("convertTwaButton").addEventListener("click", convertTwa);
byId("overviewOpenOperations").addEventListener("click", () => switchTab("operations"));
byId("refreshActivityButton").addEventListener("click", refreshActivity);
byId("reloadConflictButton").addEventListener("click", reloadConflict);
byId("keepNonconflictingButton").addEventListener("click", keepNonconflictingEdits);
for (const tab of document.querySelectorAll(".tab")) {
  tab.addEventListener("click", () => switchTab(tab.dataset.tab));
}
for (const closeButton of document.querySelectorAll("[data-close-dialog]")) {
  closeButton.addEventListener("click", () => byId(closeButton.dataset.closeDialog).close());
}

async function bootstrap() {
  const authentication = await readAuthentication();
  if (!authentication.authenticated) {
    showAuthenticationScreen(
      authentication.unavailable ? "The OpenTW server is unavailable." : "");
    return;
  }
  await startAdministration(authentication);
}

bootstrap();
