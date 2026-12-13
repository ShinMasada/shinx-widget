"use strict";

const nativeHost = "com.shinxwidget.focus";
const browser = /\bEdg\//.test(navigator.userAgent) ? "msedge" : "chrome";
const alarm = "shinx-reconnect";
let connection;
let revision = 0;
let active;

chrome.windows.onFocusChanged.addListener(refresh);
chrome.tabs.onActivated.addListener(refresh);
chrome.tabs.onAttached.addListener(refresh);
chrome.tabs.onDetached.addListener(refresh);
chrome.tabs.onRemoved.addListener(refresh);
chrome.tabs.onReplaced.addListener(refresh);
chrome.tabs.onUpdated.addListener((id, change, tab) => {
  if ((id === active?.tabId || tab.active) &&
      ("url" in change || change.status === "loading" ||
       (change.status === "complete" && !active) || "pinned" in change)) {
    refresh();
  }
});
chrome.action.onClicked.addListener(refresh);
chrome.alarms.onAlarm.addListener(event => {
  if (event.name === alarm && !connection) refresh();
});

void chrome.alarms.create(alarm, { periodInMinutes: 0.5 });
refresh();

function openConnection() {
  if (connection) return connection;
  const port = chrome.runtime.connectNative(nativeHost);
  connection = port;
  port.onDisconnect.addListener(() => {
    // Reading lastError also handles the case where the desktop process is off.
    void chrome.runtime.lastError;
    if (connection !== port) return;
    connection = undefined;
    active = undefined;
    revision++;
  });
  port.onMessage.addListener(request => {
    if (connection === port) void closeActive(request).catch(() => {});
  });
  return port;
}

async function readActive() {
  const window = await chrome.windows.getLastFocused({ populate: true, windowTypes: ["normal"] });
  if (!window.focused || window.type !== "normal" || (window.tabs?.length ?? 0) < 2) return;
  const tab = window.tabs.find(item => item.active);
  if (!tab || tab.pinned || !Number.isInteger(tab.id) || !Number.isInteger(window.id) ||
      (tab.pendingUrl && tab.pendingUrl !== tab.url) || !/^https?:\/\//i.test(tab.url ?? "")) return;
  const url = new URL(tab.url);
  return { windowId: window.id, tabId: tab.id, url: url.href, host: url.hostname };
}

function refresh() {
  const ticket = ++revision;
  const hadActive = Boolean(active);
  active = undefined;
  void (async () => {
    const port = openConnection();
    if (hadActive) port.postMessage({ type: "inactive" });
    const snapshot = await readActive();
    if (!snapshot || ticket !== revision || connection !== port) return;
    const token = crypto.randomUUID();
    active = { ...snapshot, token };
    port.postMessage({
      type: "active", browser, token,
      host: snapshot.host, tabId: snapshot.tabId, windowId: snapshot.windowId
    });
  })().catch(() => {});
}

async function closeActive(request) {
  const original = active;
  if (!original || request?.type !== "close" || original.token !== request.token ||
      original.tabId !== request.tabId || original.windowId !== request.windowId ||
      !Number.isSafeInteger(request.deadline) || Date.now() > request.deadline) return;
  const fresh = await readActive();
  if (!fresh || active !== original || fresh.tabId !== original.tabId ||
      fresh.windowId !== original.windowId || fresh.url !== original.url || Date.now() > request.deadline) return;
  active = undefined;
  revision++;
  connection?.postMessage({ type: "inactive" });
  await chrome.tabs.remove(original.tabId);
}
