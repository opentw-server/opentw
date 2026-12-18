const liveView = { active: false, controller: null, retry: null, cards: new Map(), viewer: null };

// GET-only SSE transport over the authenticated admin port. No player input API.
async function consumeLiveFeed(path, controller, onEvent) {
  const response = await api(path, { json: false, signal: controller.signal });
  if (!response.headers.get("content-type")?.includes("text/event-stream") || !response.body)
    throw new Error("Live view returned an unexpected server response.");
  const reader = response.body.getReader();
  const decoder = new TextDecoder();
  let buffer = "";
  try {
    while (!controller.signal.aborted) {
      let timeout;
      const read = reader.read();
      const { value, done } = await Promise.race([read, new Promise((_, reject) => {
        timeout = setTimeout(() => reject(new Error("Live stream timed out.")), 20000);
      })]).finally(() => clearTimeout(timeout));
      if (done) throw new Error("Live stream disconnected.");
      buffer += decoder.decode(value, { stream: true });
      if (buffer.length > 2 * 1024 * 1024) throw new Error("Live stream exceeded its frame limit.");
      let boundary;
      while ((boundary = buffer.indexOf("\n\n")) >= 0) {
        const lines = buffer.slice(0, boundary).split("\n");
        buffer = buffer.slice(boundary + 2);
        const type = lines.find(line => line.startsWith("event:"))?.slice(6).trim();
        const data = lines.filter(line => line.startsWith("data:")).map(line => line.slice(5).trimStart()).join("\n");
        if (type && data && !controller.signal.aborted) await onEvent(type, JSON.parse(data));
      }
    }
  } finally {
    await reader.cancel().catch(() => {});
  }
}

function setLiveViewActive(active) {
  if (active === liveView.active) return;
  liveView.active = active;
  clearTimeout(liveView.retry);
  liveView.controller?.abort();
  liveView.controller = null;
  if (active) connectLiveGames();
  else {
    closeSessionViewer();
    liveView.cards.clear();
    byId("liveGameList").replaceChildren();
  }
}

function connectLiveGames() {
  if (!liveView.active) return;
  const controller = new AbortController();
  liveView.controller = controller;
  byId("liveViewStatus").textContent = "Connecting…";
  consumeLiveFeed("/admin/api/v2/live", controller, (type, data) => {
    if (controller !== liveView.controller) return;
    if (type === "access-ended") { showAuthenticationScreen(data.message); return; }
    if (type !== "games") return;
    renderLiveGames(data);
    byId("liveViewStatus").textContent = "● Live · updates every second";
  }).catch(error => {
    if (controller.signal.aborted || !liveView.active) return;
    byId("liveViewStatus").textContent = `${error.message} Reconnecting…`;
    liveView.retry = setTimeout(connectLiveGames, 3000);
  });
}

function renderLiveGames(games) {
  const container = byId("liveGameList");
  byId("dashboardPlayers").textContent = games.reduce((sum, game) => sum + game.players.length, 0).toLocaleString();
  for (const [key, entry] of liveView.cards) {
    if (!games.some(game => game.key === key)) { entry.card.remove(); liveView.cards.delete(key); }
  }
  container.querySelector(".live-empty")?.remove();
  if (!games.length) {
    const empty = document.createElement("p");
    empty.className = "live-empty";
    empty.textContent = "No games are available to this account.";
    container.append(empty);
  }
  for (const game of games) {
    let entry = liveView.cards.get(game.key);
    if (!entry) {
      const card = document.createElement("article");
      card.className = "live-game-card";
      card.innerHTML = '<header><span class="game-key"></span><h3></h3><span class="live-count"></span></header><div class="live-game-columns"><section><h4>Online players</h4><div class="live-player-list"></div></section><section><h4>Latest events</h4><ol class="live-events"></ol></section></div>';
      entry = { card, players: "", events: "" };
      liveView.cards.set(game.key, entry);
      container.append(card);
    }
    entry.card.querySelector(".game-key").textContent = game.key;
    entry.card.querySelector("h3").textContent = game.name;
    entry.card.querySelector(".live-count").textContent = `${game.players.length} online`;
    const players = JSON.stringify(game.players);
    if (entry.players !== players) {
      const list = entry.card.querySelector(".live-player-list");
      list.replaceChildren();
      if (!game.players.length) list.textContent = "No players online";
      for (const player of game.players) {
        const button = document.createElement("button");
        button.type = "button";
        button.className = "live-player";
        const name = document.createElement("strong");
        name.textContent = player.traderName;
        const detail = document.createElement("small");
        detail.textContent = `Online since ${new Date(player.connectedAtUtc).toLocaleTimeString()} · Watch session →`;
        button.append(name, detail);
        button.addEventListener("click", () => openSessionViewer(game, player));
        list.append(button);
      }
      entry.players = players;
    }
    const events = JSON.stringify(game.events);
    if (entry.events !== events) {
      const list = entry.card.querySelector(".live-events");
      list.replaceChildren();
      if (!game.events.length) list.textContent = "No journal events yet";
      for (const event of game.events) {
        const row = document.createElement("li");
        const time = document.createElement("time");
        time.dateTime = event.occurredAtUtc;
        time.textContent = new Date(event.occurredAtUtc).toLocaleTimeString();
        time.title = new Date(event.occurredAtUtc).toLocaleString();
        const text = document.createElement("span");
        text.textContent = event.text;
        row.append(time, text);
        list.append(row);
      }
      entry.events = events;
    }
  }
}

function closeSessionViewer() {
  const viewer = liveView.viewer;
  liveView.viewer = null;
  viewer?.controller.abort();
  viewer?.terminal.dispose();
  const dialog = document.getElementById("sessionViewerDialog");
  if (dialog?.open) dialog.close();
}

function openSessionViewer(game, player) {
  closeSessionViewer();
  const dialog = byId("sessionViewerDialog");
  byId("sessionViewerTitle").textContent = `${player.traderName} · ${game.key} — ${game.name}`;
  byId("sessionViewerStatus").textContent = "Connecting…";
  dialog.showModal();
  const viewer = { game, player, controller: new AbortController(), terminal: createSessionTerminal(byId("sessionTerminal")) };
  liveView.viewer = viewer;
  consumeLiveFeed(`/admin/api/v2/games/${encodeURIComponent(game.key)}/sessions/${encodeURIComponent(player.id)}/output`,
    viewer.controller, async (type, data) => {
      if (liveView.viewer !== viewer) return;
      if (type === "access-ended") { showAuthenticationScreen(data.message); return; }
      if (type === "ended") {
        byId("sessionViewerStatus").textContent = data.message;
        viewer.controller.abort();
        return;
      }
      if (type !== "replay" && type !== "output") return;
      await viewer.terminal.write(data, type === "replay");
      if (liveView.viewer !== viewer) return;
      byId("sessionViewerStatus").textContent = data.truncated
        ? "Live · older output unavailable; display restarted from retained output"
        : "● Live · read only";
    }).catch(error => {
      if (viewer.controller.signal.aborted || liveView.viewer !== viewer) return;
      byId("sessionViewerStatus").textContent = `${error.message} Select Reconnect to resume.`;
    });
}

document.getElementById("closeSessionViewer").addEventListener("click", closeSessionViewer);
document.getElementById("sessionViewerDialog").addEventListener("close", () => {
  // Closing the previous dialog can dispatch after a replacement is already open.
  if (!document.getElementById("sessionViewerDialog").open) closeSessionViewer();
});
document.getElementById("sessionViewerFollow").addEventListener("click", () => liveView.viewer?.terminal.follow());
document.getElementById("sessionViewerReconnect").addEventListener("click", () => {
  const viewer = liveView.viewer;
  if (viewer) openSessionViewer(viewer.game, viewer.player);
});
window.addEventListener("pagehide", () => setLiveViewActive(false));
