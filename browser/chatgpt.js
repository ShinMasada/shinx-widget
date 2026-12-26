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
  const sendSelector = '[data-testid="send-button"], button[aria-label="Send prompt" i], #composer-submit-button';
  const editorSelector = '#prompt-textarea, textarea[name="prompt-textarea"]';
  const turnSelector = '[data-testid^="conversation-turn-"], [data-turn="user"], [data-turn="assistant"]';
  const messageSelector = '[data-message-author-role="user"], [data-message-author-role="assistant"]';
  const answerSelector = '.markdown, .prose, [data-testid="message-content"]';
  const streamingSelector = '[data-is-streaming="true"], [data-streaming="true"], [aria-busy="true"], .result-streaming';
  const completedSelector = '[data-testid="copy-turn-action-button"], [data-testid="good-response-turn-action-button"], ' +
    'button[aria-label="Copy response" i], button[aria-label="Good response" i]';
  let port;
  let request;
  let scheduled, settle, settleAt;
  let path = location.pathname;
  let lastUser, latestAnswer, answerChanged = false;
  const recentUsers = new Set();
  const respondingToApproval = new WeakMap();

  function conversation() {
    const root = document.querySelector("main") ?? document;
    const messages = Array.from(root.querySelectorAll(messageSelector));
    const turns = Array.from(root.querySelectorAll(turnSelector));
    const items = messages.length ? messages : turns;
    const author = item => item?.getAttribute("data-message-author-role") ?? item?.getAttribute("data-turn");
    const last = items.at(-1);
    const user = items.findLast(item => author(item) === "user");
    const reply = author(last) === "assistant" ? last : undefined;
    const userTurn = user?.closest(turnSelector);
    const answer = reply?.querySelector(answerSelector) ?? (reply?.matches(answerSelector) ? reply : undefined);
    return {
      user: user?.getAttribute("data-message-id") || userTurn?.getAttribute("data-turn-id") ||
        userTurn?.getAttribute("data-testid") || user,
      turn: last?.closest(turnSelector) ?? turns.at(-1) ?? last,
      reply: reply?.closest(turnSelector) ?? reply,
      answer: answer?.firstChild ? answer : undefined
    };
  }

  function visible(element) {
    return element.getClientRects().length > 0 && getComputedStyle(element).visibility === "visible";
  }

  function visibleStop() {
    return Array.from(document.querySelectorAll(stopSelector)).find(visible);
  }

  function labelFor(button) {
    return (button.getAttribute("aria-label") || button.textContent).trim();
  }

  function approvalAction(button) {
    const label = labelFor(button);
    if (/^(approve|allow|allow once|always allow|approve once|grant access)$/i.test(label)) return "allow";
    if (/^(deny|decline|reject|don['’]t allow|do not allow)$/i.test(label)) return "reject";
    if (/^cancel$/i.test(label)) return "cancel";
    if (/^confirm(?: action)?$/i.test(label)) return "confirm";
  }

  function approvalGroups(turn) {
    const now = Date.now();
    const dialogs = request ? Array.from(document.querySelectorAll('dialog[open], [role="dialog"][aria-modal="true"]')) : [];
    const areas = turn && !dialogs.includes(turn) ? [...dialogs, turn] : dialogs;
    return areas.flatMap(area => {
      const choices = Array.from(area.querySelectorAll(buttonSelector)).flatMap(button => {
        if ((area === turn && dialogs.some(dialog => dialog !== turn && dialog.contains(button))) ||
            !visible(button) || button.disabled || button.matches(":disabled") ||
            button.closest('[hidden], [inert], [aria-hidden="true"], [aria-disabled="true"]') ||
            (respondingToApproval.get(button) ?? 0) > now) return [];
        const action = approvalAction(button);
        return action ? [{ button, action }] : [];
      });
      const actions = new Set(choices.map(choice => choice.action));
      const pending = (actions.has("allow") && (actions.has("reject") || actions.has("cancel"))) ||
        (actions.has("confirm") && actions.has("reject"));
      return pending ? [choices.map(choice => choice.button)] : [];
    });
  }

  function submittedApproval(button) {
    if (request?.phase !== "approval" || !button) return false;
    const group = approvalGroups(conversation().turn).find(buttons => buttons.includes(button));
    if (!group) return false;
    const grace = 1500, id = request.id;
    const until = Date.now() + grace;
    for (const choice of group) respondingToApproval.set(choice, until);
    const recheck = () => { if (request?.id === id) inspect(); };
    setTimeout(recheck, 0);
    setTimeout(recheck, grace);
    return true;
  }

  function visiblePhase(turn) {
    const indicators = turn?.querySelectorAll('[role="status"], [aria-live="polite"], button[aria-label]') ?? [];
    for (const indicator of indicators) {
      if (!indicator.getClientRects().length || indicator.closest(answerSelector)) continue;
      const label = indicator.getAttribute("aria-label")?.trim() ||
        (indicator.childElementCount === 0 ? indicator.textContent.trim() : "");
      if (/^researching(?:\s+[^.]{1,32})?[.…]*$/i.test(label)) return "researching";
      if (/^searching(?: the web)?[.…]*$/i.test(label)) return "searching";
      if (/^(thinking|reasoning)[.…]*$/i.test(label)) return "thinking";
    }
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
        if (port !== channel) return;
        if (message?.type === "shinx-chatgpt-sync") inspect(true);
        if (message?.type === "shinx-chatgpt-request") observeRequest(message);
      });
    } catch { port = undefined; }
  }

  function send(status) {
    connectPage();
    try {
      port?.postMessage({ id: request.id, startedAt: request.startedAt, startedLate: request.startedLate,
        phase: status, title: request.title, path: location.pathname });
    }
    catch { port = undefined; }
  }

  function finish(status) {
    clearTimeout(settle);
    settle = settleAt = undefined;
    send(status);
    request = undefined;
  }

  function begin(now, initial, baseline) {
    request = { id: crypto.randomUUID(), startedAt: now, startedLate: initial, baseline, lastChange: now };
  }

  function checkAt(deadline) {
    if (settleAt === deadline) return;
    clearTimeout(settle);
    settleAt = deadline;
    settle = setTimeout(() => {
      settle = settleAt = undefined;
      inspect();
    }, Math.max(0, deadline - Date.now()));
  }

  function observeRequest(message) {
    if (message.phase === "started") {
      if (!request) {
        const view = conversation();
        begin(message.startedAt, false, view.answer);
        lastUser = view.user;
      }
      if (request.networkId === message.id) return;
      request.networkId = message.id;
      request.networkOpen = true;
      request.networkEnd = undefined;
      request.networkFailed = false;
    } else {
      if (request?.networkId !== message.id) return;
      request.networkOpen = false;
      request.networkEnd = Date.now();
      request.networkFailed = message.phase === "failed";
    }
    inspect(true);
  }

  function inspect(heartbeat = false, initial = false) {
    const nextPath = location.pathname;
    const switchingChat = path !== nextPath && request && (/\/c\//.test(path) || !/\/c\//.test(nextPath));
    const pathChanged = path !== nextPath;
    path = nextPath;
    const view = conversation();
    const newUser = Boolean(view.user && !recentUsers.has(view.user) &&
      (request || (!pathChanged && lastUser && !view.reply)));
    if (view.user) {
      recentUsers.add(view.user);
      if (recentUsers.size > 64) recentUsers.delete(recentUsers.values().next().value);
    }
    lastUser = view.user;
    const previousAnswer = latestAnswer;
    const answerUpdated = answerChanged || (view.answer && latestAnswer !== view.answer);
    latestAnswer = view.answer;
    answerChanged = false;
    if (switchingChat) {
      finish("cleared");
      return;
    }

    const now = Date.now();
    const stop = visibleStop();
    const streaming = Boolean(view.reply?.matches(streamingSelector) || view.reply?.querySelector(streamingSelector));
    const answerComplete = view.answer && view.reply && Array.from(view.reply.querySelectorAll(completedSelector)).some(visible);
    const settledAnswer = answerComplete && !stop && !streaming && (!request || view.answer !== request.baseline);
    const needsApproval = !settledAnswer && approvalGroups(view.turn).length > 0;
    const pagePhase = !answerComplete || stop || streaming ? visiblePhase(view.turn) : undefined;
    const pageBusy = needsApproval || stop || streaming || pagePhase;
    if (newUser && request?.user && request.user !== view.user)
      finish(request.stopped ? "stopped" : (request.wrote ? "ready" : "cleared"));
    if (!request && (pageBusy || newUser)) {
      const baseline = answerComplete ? view.answer : (streaming || initial ? undefined : previousAnswer);
      begin(now, initial, baseline);
    }
    if (!request) return;

    const writing = Boolean(view.answer && view.answer !== request.baseline);
    const busy = pageBusy || (request.networkOpen && !request.stopped && !(writing && answerComplete));
    request.accepted ||= Boolean(busy || newUser);
    if (writing || busy) request.accepted = true;
    if (view.user && (newUser || request.startedLate || writing)) request.user ??= view.user;
    request.wrote ||= writing;
    if (writing && answerUpdated) request.lastChange = now;
    const complete = writing && answerComplete;
    const networkOnly = request.networkEnd !== undefined && !writing && !request.lastBusy;
    const waitingForSignals = !request.accepted || (!writing && !request.lastBusy && !networkOnly);
    if (busy) {
      request.sawStop ||= Boolean(stop);
      if (pageBusy) request.lastBusy = now;
      request.quietSince = undefined;
      clearTimeout(settle);
      settle = settleAt = undefined;
    } else {
      request.quietSince ??= now;
      const limit = request.stopped || complete || request.sawStop ? 850 : 4500;
      const deadline = networkOnly ? request.networkEnd + (request.networkFailed ? 850 : 4500)
        : waitingForSignals && !request.stopped
        ? request.startedAt + (request.accepted ? 180000 : 6000)
        : Math.max(request.quietSince, request.lastChange) + limit;
      if (now >= deadline) {
        finish(request.stopped ? "stopped" : (waitingForSignals || request.networkFailed && !writing ? "cleared" : "ready"));
        return;
      }
      checkAt(deadline);
    }

    const nextPhase = needsApproval ? "approval" : pagePhase ?? (writing ? "writing" : "thinking");
    const title = document.title === "ChatGPT" ? undefined : document.title.trim().slice(0, 140) || undefined;
    const titleChanged = request.title !== title;
    request.title = title;
    if (heartbeat || nextPhase !== request.phase || titleChanged || pathChanged || !port) send(nextPhase);
    request.phase = nextPhase;
  }

  new MutationObserver(records => {
    if (latestAnswer && records.some(record => latestAnswer.contains(record.target))) answerChanged = true;
    if (scheduled !== undefined) return;
    scheduled = setTimeout(() => {
      scheduled = undefined;
      inspect();
    }, 80);
  }).observe(document.documentElement, {
    subtree: true, childList: true, characterData: true, attributes: true,
    attributeFilter: ["aria-label", "aria-hidden", "aria-disabled", "aria-busy", "data-testid", "data-is-streaming",
      "data-streaming", "class", "hidden", "title", "open", "disabled", "inert", "style"]
  });
  function submitted() {
    if (request) return;
    const view = conversation();
    lastUser = view.user;
    if (view.user) recentUsers.add(view.user);
    begin(Date.now(), false, view.answer);
    inspect();
  }

  function hasDraft(editor) {
    return Boolean(editor && (editor.value ?? editor.textContent).trim());
  }

  document.addEventListener("click", event => {
    if (submittedApproval(event.target.closest?.(buttonSelector))) return;
    if (event.target.closest?.(stopSelector)) {
      if (request) request.stopped = true;
      return;
    }
    const button = event.target.closest?.(sendSelector);
    if (button && !button.disabled &&
        (button.matches('[data-testid="send-button"]') || hasDraft(document.querySelector(editorSelector)))) submitted();
  }, true);
  document.addEventListener("keydown", event => {
    if (event.key === "Enter" && !event.shiftKey && !event.ctrlKey && !event.altKey && !event.metaKey &&
        !event.isComposing && hasDraft(event.target.closest?.(editorSelector))) submitted();
  }, true);
  document.addEventListener("submit", event => {
    if (event.target.querySelector?.(editorSelector)) submitted();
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
