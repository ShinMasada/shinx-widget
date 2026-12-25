"use strict";

(() => {
  const stopSelector = 'button[data-testid="stop-button"], button[aria-label="Stop generating" i], button[aria-label="Stop streaming" i]';
  const sendSelector = 'button[data-testid="send-button"], button[aria-label="Send prompt" i]';
  const replySelector = '[data-message-author-role="assistant"]';
  const answerSelector = '.markdown, [data-testid="message-content"]';
  let port;
  let request;
  let scheduled;
  let path = location.pathname;
  let previousAnswer = lastAnswer();

  function lastAnswer() {
    const reply = document.querySelectorAll(replySelector);
    const message = reply[reply.length - 1];
    return message?.querySelector(answerSelector)?.firstChild ?? null;
  }

  function visibleStop() {
    return Array.from(document.querySelectorAll(stopSelector)).find(element =>
      element.getClientRects().length > 0 && getComputedStyle(element).visibility === "visible");
  }

  function phase() {
    const turns = document.querySelectorAll('[data-testid^="conversation-turn-"]');
    const turn = turns[turns.length - 1];
    const indicators = turn?.querySelectorAll('[role="status"], [aria-live="polite"], button[aria-label]') ?? [];
    for (const indicator of indicators) {
      if (!indicator.getClientRects().length || indicator.closest(answerSelector)) continue;
      const label = indicator.getAttribute("aria-label")?.trim() ||
        (indicator.childElementCount === 0 ? indicator.textContent.trim() : "");
      if (/^researching(?:\s+[^.]{1,32})?[.…]*$/i.test(label)) return "researching";
      if (/^searching(?: the web)?[.…]*$/i.test(label)) return "searching";
    }
    const answer = lastAnswer();
    return (answer && answer !== previousAnswer) || request.phase === "writing" ? "writing" : "thinking";
  }

  function send(status) {
    if (!port) {
      try {
        const channel = chrome.runtime.connect({ name: "shinx-chatgpt" });
        port = channel;
        channel.onDisconnect.addListener(() => {
          void chrome.runtime.lastError;
          if (port === channel) port = undefined;
        });
      } catch { return; }
    }
    try { port.postMessage({ id: request.id, startedAt: request.startedAt, phase: status, title: request.title }); }
    catch { port = undefined; }
  }

  function finish(status) {
    send(status);
    request = undefined;
    previousAnswer = lastAnswer();
  }

  function inspect(heartbeat = false) {
    const nextPath = location.pathname;
    const switchingChat = path !== nextPath && request && (/\/c\//.test(path) || !/\/c\//.test(nextPath));
    path = nextPath;
    if (switchingChat) {
      finish("cleared");
      setTimeout(inspect, 250);
      return;
    }

    if (visibleStop()) {
      if (!request) request = { id: crypto.randomUUID(), startedAt: Date.now() };
      request.missingSince = undefined;
      const nextPhase = phase();
      const title = document.title === "ChatGPT" ? undefined : document.title.trim().slice(0, 140) || undefined;
      const titleChanged = request.title !== title;
      request.title = title;
      if (heartbeat || nextPhase !== request.phase || titleChanged || !port) send(nextPhase);
      request.phase = nextPhase;
    } else if (request) {
      if (request.missingSince === undefined) {
        request.missingSince = Date.now();
        setTimeout(inspect, 850);
      } else if (Date.now() - request.missingSince >= 850) {
        finish(request.stopped ? "stopped" : "ready");
      }
    } else previousAnswer = lastAnswer();
  }

  new MutationObserver(() => {
    if (scheduled !== undefined) return;
    scheduled = setTimeout(() => {
      scheduled = undefined;
      inspect();
    }, 80);
  }).observe(document.documentElement, {
    subtree: true, childList: true, attributes: true,
    attributeFilter: ["aria-label", "aria-hidden", "data-testid", "class", "hidden"]
  });
  document.addEventListener("click", event => {
    if (!request) return;
    if (event.target.closest?.(stopSelector)) request.stopped = true;
    else if (event.target.closest?.(sendSelector) && !visibleStop())
      finish(request.stopped ? "stopped" : "ready");
  }, true);
  document.addEventListener("visibilitychange", () => inspect(true));
  window.addEventListener("pagehide", () => { if (request) finish("cleared"); });
  window.addEventListener("pageshow", () => inspect(true));
  setInterval(() => { if (request) inspect(true); }, 8000);
  inspect();
})();
