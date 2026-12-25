"use strict";

(() => {
  const buttonSelector = 'button, [role="button"]';
  const stopSelector = [
    '[data-testid="stop-button"]',
    '[data-testid="composer-stop-button"]',
    '[data-testid="fruit-juice-stop-button"]',
    '#composer-submit-button[aria-label^="Stop" i]',
    'button[aria-label="Stop generating" i]',
    'button[aria-label="Stop streaming" i]',
    'button[aria-label="Stop response" i]',
    'button[aria-label="Stop generating response" i]',
    'button[title="Stop generating" i]'
  ].join(", ");
  const sendSelector = 'button[data-testid="send-button"], button[aria-label="Send prompt" i]';
  const replySelector = '[data-message-author-role="assistant"]';
  const answerSelector = '.markdown, [data-testid="message-content"]';
  const streamingSelector = '[data-is-streaming="true"], [data-streaming="true"], .result-streaming';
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

  function visible(element) {
    return element.getClientRects().length > 0 && getComputedStyle(element).visibility === "visible";
  }

  function visibleStop() {
    return Array.from(document.querySelectorAll(stopSelector)).find(visible);
  }

  function currentTurn() {
    const turns = document.querySelectorAll('[data-testid^="conversation-turn-"]');
    return turns[turns.length - 1];
  }

  function labelFor(button) {
    return (button.getAttribute("aria-label") || button.textContent).trim();
  }

  function waitingForApproval(turn) {
    const areas = turn ? [turn] : [];
    if (request) areas.push(...document.querySelectorAll('dialog[open], [role="dialog"][aria-modal="true"]'));
    return areas.some(area => {
      const labels = Array.from(area.querySelectorAll(buttonSelector)).filter(button =>
        visible(button) && !button.disabled && button.getAttribute("aria-disabled") !== "true").map(labelFor);
      const canReject = labels.some(label => /^(deny|decline|reject|don['’]t allow|do not allow)$/i.test(label));
      const canCancel = canReject || labels.some(label => /^cancel$/i.test(label));
      const canAllow = labels.some(label => /^(approve|allow|allow once|always allow|approve once|grant access)$/i.test(label));
      return (canAllow && canCancel) || (canReject && labels.some(label => /^confirm(?: action)?$/i.test(label)));
    });
  }

  function phase(turn) {
    const indicators = turn?.querySelectorAll('[role="status"], [aria-live="polite"], button[aria-label]') ?? [];
    for (const indicator of indicators) {
      if (!indicator.getClientRects().length || indicator.closest(answerSelector)) continue;
      const label = indicator.getAttribute("aria-label")?.trim() ||
        (indicator.childElementCount === 0 ? indicator.textContent.trim() : "");
      if (/^researching(?:\s+[^.]{1,32})?[.…]*$/i.test(label)) return "researching";
      if (/^searching(?: the web)?[.…]*$/i.test(label)) return "searching";
    }
    const answer = lastAnswer();
    const writing = answer && (answer !== previousAnswer || (request.startedLate && turn?.contains(answer)));
    return writing || request.phase === "writing" ? "writing" : "thinking";
  }

  function connectPage() {
    if (port) return;
    try {
      const channel = chrome.runtime.connect({ name: "shinx-chatgpt" });
      port = channel;
      channel.onDisconnect.addListener(() => {
        void chrome.runtime.lastError;
        if (port !== channel) return;
        port = undefined;
        if (request) setTimeout(() => inspect(true), 1000);
      });
      channel.onMessage.addListener(message => {
        if (port === channel && message?.type === "shinx-chatgpt-sync") inspect(true);
      });
    } catch { port = undefined; }
  }

  function send(status) {
    connectPage();
    try {
      port?.postMessage({ id: request.id, startedAt: request.startedAt, startedLate: request.startedLate,
        phase: status, title: request.title });
    }
    catch { port = undefined; }
  }

  function finish(status) {
    send(status);
    request = undefined;
    previousAnswer = lastAnswer();
  }

  function inspect(heartbeat = false, initial = false) {
    const nextPath = location.pathname;
    const switchingChat = path !== nextPath && request && (/\/c\//.test(path) || !/\/c\//.test(nextPath));
    path = nextPath;
    if (switchingChat) {
      finish("cleared");
      setTimeout(inspect, 250);
      return;
    }

    const turn = currentTurn();
    const needsApproval = waitingForApproval(turn);
    const isStreaming = turn && (turn.matches(streamingSelector) || turn.querySelector(streamingSelector));
    if (needsApproval || visibleStop() || isStreaming) {
      if (!request) request = { id: crypto.randomUUID(), startedAt: Date.now(), startedLate: initial };
      request.missingSince = undefined;
      const nextPhase = needsApproval ? "approval" : phase(turn);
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
    attributeFilter: ["aria-label", "aria-hidden", "aria-disabled", "data-testid", "data-is-streaming",
      "data-streaming", "class", "hidden", "title", "open", "disabled"]
  });
  document.addEventListener("click", event => {
    if (!request) return;
    if (event.target.closest?.(stopSelector)) request.stopped = true;
    else if (event.target.closest?.(sendSelector) && !visibleStop() && !waitingForApproval(currentTurn()))
      finish(request.stopped ? "stopped" : "ready");
  }, true);
  function sync() {
    connectPage();
    inspect(true);
  }

  chrome.runtime.onMessage.addListener(message => {
    if (message?.type === "shinx-chatgpt-sync") sync();
  });
  document.addEventListener("visibilitychange", sync);
  window.addEventListener("pagehide", () => { if (request) finish("cleared"); });
  window.addEventListener("pageshow", sync);
  setInterval(() => { if (request) inspect(true); }, 8000);
  connectPage();
  inspect(false, true);
})();
