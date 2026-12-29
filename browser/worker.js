"use strict";

const nativeHost = "com.shinxwidget.focus";
const browser = /\bEdg\//.test(navigator.userAgent) ? "msedge" : "chrome";
const alarm = "shinx-reconnect";
let connection;
let revision = 0;
let active;
let activitySupported = false, pageStatusSupported = false;
let replyRetry, retryDelay = 1000;
let chatWindowAction = Promise.resolve();
const shownChats = new Map();
const chatGptPages = new Set();
const webReplies = new Map();
const recentReplies = new Map();
const webPhases = new Set(["thinking", "searching", "researching", "writing", "approval", "ready", "stopped", "cleared"]);
const chatRequests = new Map();
const replyEndpoints = [
  "/backend-api/conversation", "/backend-api/f/conversation",
  "/backend-anon/conversation", "/backend-anon/f/conversation"
];
const replyFilter = { urls: replyEndpoints.map(path => "https://chatgpt.com" + path + "*"), types: ["xmlhttprequest"] };

// Observe the request lifecycle only. The tab still supplies visible reply phases.
chrome.webRequest.onBeforeRequest.addListener(details => {
  if (details.tabId < 0 || details.frameId !== 0 || details.method !== "POST" ||
      details.initiator !== "https://chatgpt.com" || !replyEndpoints.includes(new URL(details.url).pathname)) return;
  const request = { tabId: details.tabId, documentId: details.documentId,
    requestId: details.requestId, startedAt: Math.round(details.timeStamp) };
  chatRequests.set(details.requestId, request);
  sendChatRequest(request, "started");
}, replyFilter);
chrome.webRequest.onCompleted.addListener(details => {
  endChatRequest(details.requestId, details.statusCode < 400 ? "completed" : "failed");
}, replyFilter);
chrome.webRequest.onErrorOccurred.addListener(details => endChatRequest(details.requestId, "failed"), replyFilter);
chrome.webRequest.onBeforeRedirect.addListener(details => endChatRequest(details.requestId, "failed"), replyFilter);

chrome.windows.onFocusChanged.addListener(refresh);
chrome.windows.onRemoved.addListener(windowId => shownChats.delete(windowId));
chrome.tabs.onActivated.addListener(refresh);
chrome.tabs.onAttached.addListener(refresh);
chrome.tabs.onDetached.addListener(refresh);
chrome.tabs.onRemoved.addListener(tabId => {
  for (const request of chatRequests.values()) if (request.tabId === tabId) chatRequests.delete(request.requestId);
  refresh();
});
chrome.tabs.onReplaced.addListener(refresh);
chrome.tabs.onUpdated.addListener((id, change, tab) => {
  if ("url" in change) {
    for (const [replyId, recent] of recentReplies) {
      if (recent.page.sender.tab.id === id && !sameChatPath(change.url, recent.reply.path)) forgetRecentReply(replyId);
    }
  }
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
    } else if (request?.type === "open-chat" || request?.type === "open-approval") {
      chatWindowAction = chatWindowAction.then(() => {
        if (connection === port) return openChat(request.id, request.type === "open-approval", request.toggle === true);
      }).catch(() => {});
    } else {
      void closeActive(request).catch(() => {});
    }
  });
  port.postMessage({ type: "hello", browser, chatgpt: true, openChat: true, openApproval: true });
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
    const path = typeof message.path === "string" && message.path.startsWith("/") && message.path.length <= 1024
      ? message.path : new URL(sender.url).pathname;
    const reply = { id: message.id, startedAt: message.startedAt, phase: message.phase, path };
    if (typeof message.title === "string") reply.title = message.title.slice(0, 140);
    if (message.startedLate === true) reply.startedLate = true;
    if (terminal) {
      webReplies.delete(port);
      if (message.phase !== "cleared") rememberRecentReply(port, reply);
    } else webReplies.set(port, reply);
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
    for (const [id, recent] of recentReplies) {
      if (recent.page === port) forgetRecentReply(id);
    }
    stopRetryIfIdle();
    if (reply) sendWebReply({ ...reply, phase: "cleared" });
    reportChatGptPages();
  });
  for (const request of chatRequests.values()) {
    if (request.tabId === sender.tab.id) sendChatRequest(request, "started");
  }
}

function endChatRequest(requestId, phase) {
  const request = chatRequests.get(requestId);
  if (!request) return;
  chatRequests.delete(requestId);
  sendChatRequest(request, phase);
}

function sendChatRequest(request, phase) {
  for (const page of chatGptPages) {
    if (page.sender.tab.id !== request.tabId) continue;
    if (request.documentId && page.sender.documentId && page.sender.documentId !== request.documentId) continue;
    try {
      page.postMessage({ type: "shinx-chatgpt-request", id: request.requestId, startedAt: request.startedAt, phase });
    } catch { /* The tab may have navigated away. */ }
  }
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

function sendWebReply({ path, ...reply }) {
  if (!activitySupported || !connection) return;
  try { connection.postMessage({ type: "chatgpt", ...reply }); }
  catch { /* The native port can close between checking and sending. */ }
}

function rememberRecentReply(page, reply) {
  // Leave room for transport delay around the ten-second desktop notice.
  const lifetime = reply.phase === "ready" ? 15000 : 10000;
  recentReplies.set(reply.id, { page, reply, expiresAt: Date.now() + lifetime });
  setTimeout(() => forgetRecentReply(reply.id), lifetime);
  if (recentReplies.size > 64) forgetRecentReply(recentReplies.keys().next().value);
}

function forgetRecentReply(id) {
  const recent = recentReplies.get(id);
  if (!recent) return;
  recentReplies.delete(id);
  sendWebReply({ ...recent.reply, phase: "cleared" });
}

function sameChatPath(url, path) {
  if (!url?.startsWith("https://chatgpt.com/")) return false;
  return new URL(url).pathname === path;
}

function chatTarget(id, approvalOnly) {
  for (const [page, reply] of webReplies) {
    if (reply.id === id && (!approvalOnly || reply.phase === "approval")) return { page, reply };
  }
  const recent = recentReplies.get(id);
  if (!approvalOnly && recent?.expiresAt > Date.now()) return recent;
}

async function openChat(id, approvalOnly, toggle) {
  const target = chatTarget(id, approvalOnly);
  if (!target) return;
  const tab = await chrome.tabs.get(target.page.sender.tab.id);
  const window = await chrome.windows.get(tab.windowId);
  const live = chatTarget(id, approvalOnly);
  if (live?.page !== target.page || !sameChatPath(tab.url, live.reply.path)) return;
  const shown = shownChats.get(window.id);
  if (toggle && shown?.id === id && tab.active && window.state !== "minimized") {
    await chrome.windows.update(window.id, { state: "minimized" });
    shown.restoreState = window.state;
    return;
  }

  const updated = await chrome.tabs.update(tab.id, { active: true });
  const destination = updated.windowId === window.id ? window : await chrome.windows.get(updated.windowId);
  const focused = chatTarget(id, approvalOnly);
  if (focused?.page !== target.page || !sameChatPath(updated.url, focused.reply.path)) return;
  const restoreState = shownChats.get(destination.id)?.restoreState || "normal";
  await chrome.windows.update(destination.id, destination.state === "minimized"
    ? { state: restoreState, focused: true } : { focused: true });
  shownChats.set(destination.id, { id });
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
