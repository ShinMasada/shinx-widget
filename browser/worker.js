"use strict";

const nativeHost = "com.shinxwidget.focus";
const browser = /\bEdg\//.test(navigator.userAgent) ? "msedge" : "chrome";
const alarm = "shinx-reconnect";
let connection;
let revision = 0;
let active;
let activitySupported = false, pageStatusSupported = false;
let replyRetry, retryDelay = 1000;
const chatGptPages = new Set();
const webReplies = new Map();
const webPhases = new Set(["thinking", "searching", "researching", "writing", "approval", "ready", "stopped", "cleared"]);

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
chrome.runtime.onConnect.addListener(connectChatGpt);
chrome.alarms.onAlarm.addListener(event => {
  if (event.name === alarm) refresh();
});

void chrome.alarms.create(alarm, { periodInMinutes: 0.5 });
refresh();

function cancelReplyRetry() {
  if (replyRetry !== undefined) clearTimeout(replyRetry);
  replyRetry = undefined;
}

function retryWhileRepliesActive() {
  if (!webReplies.size || connection || replyRetry !== undefined) return;
  replyRetry = setTimeout(() => {
    replyRetry = undefined;
    if (webReplies.size) refresh();
  }, retryDelay);
  retryDelay = Math.min(5000, retryDelay * 2);
}

function stopRetryIfIdle() {
  if (webReplies.size) return;
  cancelReplyRetry();
  retryDelay = 1000;
}

function openConnection() {
  if (connection) return connection;
  const port = chrome.runtime.connectNative(nativeHost);
  connection = port;
  cancelReplyRetry();
  port.onDisconnect.addListener(() => {
    // Reading lastError also handles the case where the desktop process is off.
    void chrome.runtime.lastError;
    if (connection !== port) return;
    connection = undefined;
    activitySupported = false;
    pageStatusSupported = false;
    active = undefined;
    revision++;
    retryWhileRepliesActive();
  });
  port.onMessage.addListener(request => {
    if (connection !== port) return;
    if (request?.type === "chatgpt-supported") {
      activitySupported = true;
      pageStatusSupported = request.pageStatus === true;
      retryDelay = 1000;
      reportChatGptPages();
      void rediscoverChatGptPages(port);
      for (const [page, reply] of webReplies) {
        sendWebReply(reply);
        try { page.postMessage({ type: "shinx-chatgpt-sync" }); }
        catch { /* The tab may have closed during reconnection. */ }
      }
    } else {
      void closeActive(request).catch(() => {});
    }
  });
  port.postMessage({ type: "hello", browser, chatgpt: true });
  return port;
}

function connectChatGpt(port) {
  const sender = port.sender;
  if (port.name !== "shinx-chatgpt" || sender?.frameId !== 0 ||
      !sender.url?.startsWith("https://chatgpt.com/") || !sender.tab) return;
  chatGptPages.add(port);
  if (!connection && replyRetry === undefined) {
    try { openConnection(); }
    catch { retryWhileRepliesActive(); }
  }
  reportChatGptPages();
  port.onMessage.addListener(message => {
    if (!webPhases.has(message?.phase) || typeof message.id !== "string" ||
        !/^[a-f0-9-]{36}$/i.test(message.id) || !Number.isSafeInteger(message.startedAt)) return;
    const previous = webReplies.get(port);
    const terminal = ["ready", "stopped", "cleared"].includes(message.phase);
    if (terminal && previous?.id !== message.id) return;
    if (!terminal && previous && previous.id !== message.id)
      sendWebReply({ ...previous, phase: "cleared" });
    const reply = { id: message.id, startedAt: message.startedAt, phase: message.phase };
    if (typeof message.title === "string") reply.title = message.title.slice(0, 140);
    if (message.startedLate === true) reply.startedLate = true;
    if (terminal) webReplies.delete(port);
    else webReplies.set(port, reply);
    stopRetryIfIdle();
    try {
      if (!connection && !terminal && replyRetry === undefined) openConnection();
      sendWebReply(reply);
    } catch { retryWhileRepliesActive(); }
  });
  port.onDisconnect.addListener(() => {
    chatGptPages.delete(port);
    const reply = webReplies.get(port);
    webReplies.delete(port);
    stopRetryIfIdle();
    if (reply) sendWebReply({ ...reply, phase: "cleared" });
    reportChatGptPages();
  });
}

function reportChatGptPages() {
  if (!connection || !pageStatusSupported) return;
  const count = new Set(Array.from(chatGptPages, page => page.sender.tab.id)).size;
  try { connection.postMessage({ type: "chatgpt-pages", count }); }
  catch { /* The native port can close between checking and sending. */ }
}

async function rediscoverChatGptPages(nativePort) {
  try {
    const tabs = await chrome.tabs.query({ url: "https://chatgpt.com/*" });
    if (connection !== nativePort) return;
    const watched = new Set(Array.from(chatGptPages, page => page.sender.tab.id));
    for (const tab of tabs) {
      if (Number.isInteger(tab.id) && !watched.has(tab.id)) {
        void chrome.tabs.sendMessage(tab.id, { type: "shinx-chatgpt-sync" }, { frameId: 0 }).catch(() => {});
      }
    }
  } catch { /* The next page connection can still report tab access. */ }
}

function sendWebReply(reply) {
  if (!activitySupported || !connection) return;
  try { connection.postMessage({ type: "chatgpt", ...reply }); }
  catch { /* The native port can close between checking and sending. */ }
}

async function readActive() {
  const window = await chrome.windows.getLastFocused({ populate: true, windowTypes: ["normal"] });
  if (!window?.focused || window.type !== "normal") return {};
  const tab = window.tabs?.find(item => item.active);
  if (tab?.pinned) return { blocked: "pinned" };
  if (!tab || !Number.isInteger(tab.id) || !Number.isInteger(window.id) ||
      (tab.pendingUrl && tab.pendingUrl !== tab.url) || !/^https?:\/\//i.test(tab.url ?? "")) return {};
  const url = new URL(tab.url);
  return { windowId: window.id, tabId: tab.id, url: url.href, host: url.hostname, tabCount: window.tabs.length };
}

function sameTab(first, second) {
  return Boolean(first && second && first.tabId === second.tabId &&
    first.windowId === second.windowId && first.url === second.url);
}

function refresh() {
  const ticket = ++revision;
  void (async () => {
    const port = openConnection();
    const snapshot = await readActive();
    if (ticket !== revision || connection !== port) return;
    if (!snapshot.url) {
      active = undefined;
      port.postMessage({ type: "inactive", browser, reason: snapshot.blocked });
      return;
    }
    if (!sameTab(active, snapshot)) active = { ...snapshot, token: crypto.randomUUID() };
    port.postMessage({
      type: "active", browser, token: active.token,
      host: active.host, tabId: active.tabId, windowId: active.windowId
    });
  })().catch(retryWhileRepliesActive);
}

async function closeActive(request) {
  const original = active;
  if (!original || request?.type !== "close" || original.token !== request.token ||
      original.tabId !== request.tabId || original.windowId !== request.windowId ||
      !Number.isSafeInteger(request.deadline) || Date.now() > request.deadline) return;
  let fresh = await readActive();
  if (!sameTab(original, fresh) || active !== original || Date.now() > request.deadline) return;
  if (fresh.tabCount === 1) {
    await chrome.tabs.create({ windowId: original.windowId, active: false, url: "about:blank" });
    fresh = await readActive();
    if (!sameTab(original, fresh) || active !== original || Date.now() > request.deadline) return;
  }
  active = undefined;
  revision++;
  connection?.postMessage({ type: "inactive", browser });
  await chrome.tabs.remove(original.tabId);
}
