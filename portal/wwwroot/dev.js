// Developer view: the timeline, saved cases, and replay. Uses $, add and pretty from index.html.
// Everything from the server goes in with textContent, never as HTML.
(() => {
  const COLORS = { member: ["#a4452a", "#1f6560", "#8a5a12", "#7b2f4a", "#4f6b2a"], model: ["#3f4a7a", "#6b3f2a", "#5c2f5e", "#23566b", "#5a5030"] };
  const color = (kind, name) => COLORS[kind][[...name].reduce((n, ch) => (n * 31 + ch.charCodeAt(0)) >>> 0, 7) % COLORS[kind].length];
  const cap = s => s ? s[0].toUpperCase() + s.slice(1) : s;
  const short = model => model.replace(/-\d{4}-\d\d-\d\d$/, "");
  const pill = (kind, name, parent) => { const p = add("span", kind === "model" ? short(name) : cap(name), "pill " + kind, parent); p.style.setProperty("--c", color(kind, kind === "model" ? short(name) : cap(name))); p.title = name; return p; };
  const fold = (title, parent) => { const d = add("details", null, null, parent); add("summary", title, null, d); return d; };
  const button = (text, parent, onclick, cls) => { const b = add("button", text, cls || "small", parent); b.type = "button"; b.onclick = onclick; return b; };
  const api = async (path, body) => {
    const r = await fetch("/api/dev/" + path, body ? { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(body) } : {});
    const data = await r.json().catch(() => null);
    if (!r.ok) throw new Error(data?.error || "The portal returned " + r.status);
    return data;
  };

  let member = "alice", busy = false, view = { turns: [], splits: [] }, cases = [], models = [], litFamily = null;
  let original = null;   // after replaying one step: the turn it replaced, for comparison
  const model = () => $("model").value;
  const fail = (e, parent) => add("div", e.message, "card err", parent || $("after"));
  const discard = () => !view.unsaved || confirm("This conversation has unsaved turns. Throw them away?");

  // ---------- which sections show (remembered in this browser) ----------
  const SECTIONS = { trace: "What the platform did", reasoning: "Model's reasoning", call: "Tool calls and results", given: "What the model was given", usage: "Tokens and cost" };
  const hidden = new Set(JSON.parse(localStorage.getItem("devHidden") || "[]"));
  for (const [key, label] of Object.entries(SECTIONS)) {
    document.body.classList.toggle("hide-" + key, hidden.has(key));
    const l = add("label", null, null, $("sections")), c = add("input", null, null, l);
    c.type = "checkbox"; c.checked = !hidden.has(key);
    c.onchange = () => {
      c.checked ? hidden.delete(key) : hidden.add(key);
      document.body.classList.toggle("hide-" + key, !c.checked);
      localStorage.setItem("devHidden", JSON.stringify([...hidden]));
    };
    add("span", " " + label, null, l);
  }

  // ---------- one turn ----------
  function trace(t, parent) {
    const box = fold("What the platform did (" + t.durationMs + " ms)", parent);
    box.open = true; box.classList.add("x-trace");
    const name = id => t.pipeline?.names?.[id] || id;
    const line = (text, cls) => add("div", text, cls, box);
    line("Caller: " + t.partnerId + ", member " + t.member + (!t.pipeline ? "" : t.personalized ? ", personalized" + (t.tier ? " (" + t.tier + ")" : "") : ", not personalized"), "dim");
    if (t.rules) line("Partner rules v" + t.rules.version + ": banned " + (t.rules.bannedTerms.join(", ") || "nothing") + "; limit " + (t.rules.cap ?? "none"), "dim");
    if (t.errorCode) line("Refused: " + t.errorCode + (t.errorDetail ? ". " + t.errorDetail : ""), "bad");
    if (!t.pipeline) return;
    line("Started with " + t.pipeline.considered.length + " offers");
    const step = s => {
      const title = s.name + ": " + s.before + " → " + s.after;
      if (!s.dropped.length) { line(title, "dim"); return; }
      const list = add("ul", null, "plain", fold(title, box));
      for (const d of s.dropped) add("li", name(d.id) + ": " + d.why, null, list);
    };
    // Shown in the order it happens: the filters, then the ranking, and only then the cap, which cuts from the bottom of the ranking.
    t.pipeline.steps.filter(s => s.name !== "cap").forEach(step);
    const ranking = add("ul", null, "plain", fold("Ranking", box));
    for (const r of t.pipeline.ranking) {
      const shown = t.pipeline.shown.includes(r.id);
      add("li", (shown ? "✓ " : "✗ cut: ") + name(r.id) + " — " + r.points + " pts (" + r.reasons.join("; ") + ")", shown ? "shown" : "dim", ranking);
    }
    t.pipeline.steps.filter(s => s.name === "cap").forEach(step);
    line("Returned: " + (t.pipeline.shown.map(name).join(", ") || "nothing"), "shown");
  }

  const returned = text => { try { return JSON.parse(text).recommendations.map(r => r.id).join(", ") || "nothing"; } catch { return text; } };

  function rerun(call, parent) {
    const out = add("div", null, null, parent);
    button("Rerun this search on the platform (free, no model)", parent, async e => {
      e.target.disabled = true; out.textContent = "";
      try {
        const r = await api("rerun", { member, arguments: call.arguments });
        const box = add("div", null, "notice", out);
        add("div", "Now: " + returned(r.result), "shown", box);
        add("div", "Then: " + returned(call.result ?? call.error), "dim", box);
        if (r.trace) trace(r.trace, box);
      } catch (error) { fail(error, out); }
      e.target.disabled = false;
    });
  }

  /** live = part of the current conversation, so it gets the buttons; the others are records for comparison. */
  function draw(turn, number, parent, live) {
    const box = add("div", null, "turn", parent);
    const meta = add("div", null, "meta dim", box);
    add("span", "#" + number + " · " + new Date(turn.at).toLocaleString([], { month: "short", day: "numeric", hour: "numeric", minute: "2-digit" }) + " · run " + turn.run.slice(0, 4), null, meta);
    pill("member", member, meta);
    add("div", turn.message, "card me", box);
    for (const s of turn.steps) {
      if (s.kind === "reply") { add("div", s.text, "card", box); continue; }
      const step = add("div", null, "step " + s.kind, box);
      if (s.kind === "reasoning") { step.classList.add("x-reasoning"); add("h3", "Model's reasoning summary", null, step); add("div", s.text.replaceAll("**", ""), null, step); continue; }
      add("h3", "Tool call: " + s.call.name, "x-call", step);
      add("div", "Asked: " + s.call.arguments, "x-call", step);
      if (s.call.error) add("div", "The tool returned an error; the model was told what went wrong (below).", "bad x-call", step);
      const searchesOffers = s.call.name === "get_recommendations";   // only this tool has an X-ray; the others show what was asked and what came back
      if (s.trace) trace(s.trace, step); else if (searchesOffers) add("div", "No platform trace matched this call.", "dim", step);
      else add("div", "This tool has no step-by-step trace; what it was asked and what it returned are shown here.", "dim x-trace", step);
      const got = fold("What the model got back", step); got.classList.add("x-call");
      add("pre", pretty(s.call.result ?? s.call.error), null, got);
      if (live && searchesOffers) rerun(s.call, step);
    }
    if (!turn.steps.some(s => s.kind === "tool")) add("div", "No search was made for this answer.", "dim", box);
    for (const t of turn.otherTraces) trace(t, add("div", "A platform call that could not be matched to a tool call:", "step tool", box));

    const u = turn.usage, foot = add("div", null, "meta dim x-usage", box);
    pill("model", turn.model, foot);
    add("span", (turn.ms / 1000).toFixed(1) + " s · " + u.input + " in (" + u.cached + " cached) · " + u.output + " out (" + u.reasoning + " reasoning) · about $" + Number(turn.costUsd).toFixed(5), null, foot);
    const given = fold("What the model was given", box); given.className = "dim x-given";
    add("div", turn.pastTurnsSent + " earlier turn(s), searches and results included, plus this message. " + turn.settings, null, given);
    add("pre", turn.instructions, null, given);
    if (turn.toolDefinitions) add("pre", JSON.stringify(turn.toolDefinitions, null, 2), null, given);

    const why = add("div", null, null, box);
    const show = text => { why.textContent = ""; const w = add("div", null, "step why", why); add("h3", "The model's own account (a self-report, not a record)", null, w); add("div", text, null, w); };
    if (turn.why) show(turn.why);
    else if (live) {
      button("Why did you?", why, async e => {
        e.target.disabled = true; e.target.textContent = "Asking…";
        try { show((await api("why", { member, turnId: turn.id })).why); view.turns.find(t => t.id === turn.id).why = why.textContent; }
        catch (error) { e.target.disabled = false; e.target.textContent = "Why did you?"; fail(error, why); }
      });
    }
    if (live) {
      button("Replay this step", box, () => replayStep(number, turn));
      button("Try another message from here", box, async () => { if (await rewind(number - 1)) { $("devtext").focus(); $("devtext").scrollIntoView({ block: "center" }); } });
    }
    return box;
  }

  /** What was different about the setup, since old versions are not restored. */
  function differences(a, b) {
    const rules = t => t.steps.map(s => s.trace?.rules?.version).find(v => v) ?? null;
    const list = [];
    if (a.model !== b.model) list.push("model " + short(a.model) + " → " + short(b.model));
    if (rules(a) && rules(b) && rules(a) !== rules(b)) list.push("partner rules v" + rules(a) + " → v" + rules(b));
    if (a.instructions !== b.instructions) list.push("the instructions changed");
    if (JSON.stringify(a.toolDefinitions) !== JSON.stringify(b.toolDefinitions)) list.push("the tool definition changed");
    return list.length ? "Setup differs: " + list.join("; ") + "." : "Same model, instructions, tool definition and rules version.";
  }

  // ---------- the conversation ----------
  function divider(after) {
    if (!view.splits.includes(after)) return;
    button("⑂ the family branches " + (after ? "after turn " + after : "from the start") + ": show it", $("timeline"), () => showSaved(view.caseId), "divider");
  }

  function paint() {
    $("timeline").textContent = ""; $("banner").textContent = ""; $("after").textContent = "";
    document.querySelectorAll("button[data-member]").forEach(b => b.classList.toggle("on", b.dataset.member === member));
    $("modelpill").textContent = ""; pill("model", model(), $("modelpill"));
    document.body.classList.toggle("wide", !!view.replayOf && !$("dev").hidden);
    if (view.storageProblem) fail(new Error(view.storageProblem), $("banner"));
    const source = cases.find(c => c.id === view.caseId);
    if (view.caseTitle) add("div", (view.stub ? "Rerunning: " : "Case: ") + view.caseTitle + (view.unsaved ? " (with unsaved turns)" : ""), "shown", $("banner"));

    if (view.replayOf) paintReplay();
    else {
      divider(0);
      view.turns.forEach((turn, i) => {
        const box = draw(turn, i + 1, $("timeline"), true);
        if (original && original.index === i && original.turn.id !== turn.id) {
          const old = fold("Originally, for comparison", box);
          add("div", differences(original.turn, turn), "dim", old);
          draw(original.turn, i + 1, old, false);
        }
        divider(i + 1);
      });
    }

    if (view.stub) paintStub();
    else if (source && !view.replayOf && source.model !== model() && !source.stub) {
      const n = add("div", null, "notice", $("banner"));
      add("div", "This case ran on " + short(source.model) + "; you have " + short(model()) + " selected.", null, n);
      button("Replay all " + source.turns + " message(s) with " + short(model()), n, () => startReplay(source.id));
    }
    $("savebox").hidden = !view.turns.length || !view.unsaved;
    $("savenote").textContent = view.replayOf ? "Saving replaces the old family in the list. It is archived, not deleted, and its other cases come back as “needs rerun”."
      : view.stub ? "Saving fills in this “needs rerun” case." : view.caseId ? "Saved as a branch of the case you started from." : "";
    if (view.stub && !$("title").value) { $("title").value = view.stub.title; $("description").value = view.stub.description; }
  }

  function paintStub() {
    const stub = view.stub, n = add("div", null, "notice", $("banner"));
    add("div", "This case needs a rerun on the new model. Pick where to send its message from.", null, n);
    const where = add("select", null, null, n);
    for (let k = 0; k <= view.turns.length; k++) { const o = add("option", k ? "after turn " + k : "as the first message", null, where); o.value = k; }
    where.value = Math.min(stub.forkTurn, view.turns.length);
    add("div", "“" + stub.sendMessage + "”", "dim", n);
    button("Send it", n, async () => { const keep = Number(where.value); if (await rewind(keep, true)) send(stub.sendMessage); });
  }

  function paintReplay() {
    const old = view.replayOf, done = view.turns.length, total = old.turns.length;
    const n = add("div", null, "notice", $("banner"));
    add("div", "Replaying “" + old.title + "” on " + short(view.turns[0]?.model || model()) + ", attempt " + old.attempt + ". Old on the left (or above), new on the right (or below). "
      + "Later messages may stop making sense against new answers: that is for you to judge.", null, n);
    if (done < total && !busy) button(done ? "Continue the replay (" + done + " of " + total + " done)" : "Start sending", n, () => runReplay(old.turns.map(t => t.message)));
    if (done >= total && !busy) button("Replay again", n, () => startReplay(old.id));
    for (let i = 0; i < Math.max(total, done); i++) {
      const pair = add("div", null, "pair", $("timeline"));
      const left = add("div", null, null, pair), right = add("div", null, null, pair);
      add("h4", "Saved", null, left); add("h4", "Replay", null, right);
      if (old.turns[i]) draw(old.turns[i], i + 1, left, false);
      if (view.turns[i]) { if (old.turns[i]) add("div", differences(old.turns[i], view.turns[i]), "dim", right); draw(view.turns[i], i + 1, right, false); }
      else add("div", "not sent yet", "dim", right);
    }
  }

  // Every action that changes what is on screen takes a new number. A slow answer that is no longer the latest is dropped,
  // so an old conversation cannot come back after "New conversation".
  let latest = 0;
  async function load() {
    const shown = member, mine = ++latest;
    try {
      const [v, list] = await Promise.all([api("conversation?member=" + shown), api("cases").catch(e => { fail(e); return []; })]);
      if (shown !== member || mine !== latest) return;
      view = v; cases = list; fillFinder(); paint();
    } catch (e) { fail(e, $("banner")); }
  }

  const lock = on => { busy = on; document.querySelectorAll("#dev button, #dev select").forEach(b => { if (!b.closest(".tabs")) b.disabled = on; }); };

  /** Sends one message into the current conversation. Returns whether it worked. */
  async function send(message) {
    if (busy) return false;
    lock(true);
    const pending = add("div", null, null, $("after"));
    add("div", message, "card me", pending);
    add("div", "Thinking… (the first answer can take up to two minutes if things were asleep)", "dim", pending);
    let problem = null;
    try { await api("chat", { member, message, model: model(), useEventData: $("events").checked }); view = await api("conversation?member=" + member); }
    catch (e) { problem = e; }
    lock(false);
    paint();
    if (problem) fail(problem);
    return !problem;
  }

  async function rewind(keep, quiet) {
    if (busy) return false;
    const losing = view.unsaved && keep < view.turns.length;
    if (!quiet && losing && !confirm("Go back? The turns after this point are not saved and will be lost.")) return false;
    latest++;
    try { view = await api("rewind", { member, keep }); paint(); return true; }
    catch (e) { fail(e); return false; }
  }

  async function replayStep(number, turn) {
    if (await rewind(number - 1)) { original = { index: number - 1, turn }; send(turn.message); }
  }

  async function startReplay(caseId) {
    if (busy || !discard()) return;
    try {
      const r = await api("cases/replay", { caseId, model: model() });
      member = r.member; original = null;
      view = await api("conversation?member=" + member);
      await runReplay(r.messages);
    } catch (e) { fail(e); }
  }

  async function runReplay(messages) {
    for (let i = view.turns.length; i < messages.length; i++) if (!await send(messages[i])) return;
  }

  // ---------- saved cases ----------
  function fillFinder() {
    $("caselist").textContent = "";
    for (const c of cases.filter(c => !c.hidden && !c.archived))
      add("option", null, null, $("caselist")).value = c.title + " · " + cap(c.member) + " · " + c.id;
  }

  async function open(id) {
    if (busy || !discard()) return;
    try {
      const r = await api("cases/open", { caseId: id });
      member = r.member; original = null;
      if (models.includes(r.model)) $("model").value = r.model;
      $("title").value = ""; $("description").value = "";
      tab("talk"); await load();
    } catch (e) { fail(e); tab("talk"); }
  }

  function paintTree() {
    const tree = $("tree"); tree.textContent = "";
    const gone = $("showgone").checked, q = $("filter").value.trim().toLowerCase();
    const matches = c => (gone || (!c.hidden && !c.archived)) && (!q || (c.title + " " + c.description).toLowerCase().includes(q));
    const kids = id => cases.filter(c => c.parentId === id).sort((a, b) => a.createdAt.localeCompare(b.createdAt));
    const visible = c => matches(c) || kids(c.id).some(visible);   // keep the line up to the root so the tree still makes sense
    const node = (c, parent) => {
      const box = add("div", null, "case" + (litFamily && c.rootId === litFamily ? " lit" : "") + (c.hidden || c.archived ? " gone" : ""), parent);
      const head = add("div", null, "meta", box);
      add("strong", c.title, null, head);
      pill("member", c.member, head); pill("model", c.model, head);
      if (c.stub) add("span", "needs rerun", "badge", head);
      if (c.hidden) add("span", "deleted", "dim", head); else if (c.archived) add("span", "archived", "dim", head);
      if (c.description) add("div", c.description, null, box);
      add("div", (c.stub ? "to send: “" + c.sendMessage + "”" : c.turns + " turn(s)" + (c.parentId ? ", branched after turn " + c.forkTurn : ""))
        + (c.attempts ? " · kept attempt " + c.attempt + " of " + c.attempts : "") + " · " + new Date(c.createdAt).toLocaleDateString(), "dim", box);
      const change = async (path, value) => { try { await api(path, { caseId: c.id, value }); await showSaved(); } catch (e) { fail(e, box); } };
      if (!c.hidden && !c.archived) { button("Open", box, () => open(c.id)); button("Delete", box, () => change("cases/hide", true)); }
      if (c.hidden) button("Restore", box, () => change("cases/hide", false));
      if (c.archived) button("Bring this family back", box, () => change("cases/archive", false));
      const children = kids(c.id).filter(visible);
      if (children.length) { const under = add("div", null, "kids", parent); children.forEach(k => node(k, under)); }
    };
    const roots = cases.filter(c => !c.parentId || !cases.some(p => p.id === c.parentId)).filter(visible);
    roots.forEach(c => node(c, tree));
    if (!roots.length) add("div", "Nothing saved yet.", "dim", tree);
    tree.querySelector(".lit")?.scrollIntoView({ block: "center" });
  }

  async function showSaved(highlight) {
    tab("saved");
    if (!cases.length) { $("tree").textContent = ""; add("div", "Loading saved cases… (the first read after a sleep can take a few seconds)", "dim", $("tree")); }
    try {
      cases = await api("cases"); fillFinder();
      if (highlight !== undefined) litFamily = cases.find(c => c.id === highlight)?.rootId ?? null;
      paintTree();
    } catch (e) { $("tree").textContent = ""; fail(e, $("tree")); }
  }

  function tab(name) {
    document.querySelectorAll(".tabs button").forEach(b => b.classList.toggle("on", b.dataset.tab === name));
    $("talk").hidden = name !== "talk"; $("saved").hidden = name !== "saved";
  }

  // ---------- wiring ----------
  document.querySelectorAll("button[data-member]").forEach(b => {
    b.style.setProperty("--c", color("member", b.textContent));
    b.onclick = () => { member = b.dataset.member; original = null; $("title").value = ""; $("description").value = ""; load(); };
  });
  document.querySelectorAll(".tabs button").forEach(b => b.onclick = () => b.dataset.tab === "saved" ? showSaved(null) : (tab("talk"), load()));
  document.querySelectorAll("#mode button").forEach(b => b.onclick = async () => {
    const dev = b.dataset.mode === "dev";
    document.querySelectorAll("#mode button").forEach(x => x.classList.toggle("on", x === b));
    $("live").hidden = dev; $("dev").hidden = !dev;
    document.body.classList.toggle("wide", dev && !!view.replayOf);
    history.replaceState(null, "", dev ? "#dev" : location.pathname);
    if (!dev || busy) return;
    if (!models.length) {
      const m = await api("models"); models = m.models;
      for (const id of models) add("option", short(id), null, $("model")).value = id;
      $("model").value = models.includes(m.default) ? m.default : models[0];
    }
    load();
  });
  $("model").onchange = paint;
  $("events").onchange = () => { $("eventsnote").hidden = $("events").checked; };
  $("find").oninput = e => { const hit = cases.find(c => e.target.value.endsWith(" · " + c.id)); if (hit) { e.target.value = ""; open(hit.id); } };
  $("filter").oninput = paintTree;
  $("showgone").onchange = paintTree;
  $("fresh").onclick = async () => {
    if (!discard()) return;
    original = null; $("title").value = ""; $("description").value = "";
    latest++;
    try { view = await api("clear", { member }); paint(); } catch (e) { fail(e); }
  };
  $("save").addEventListener("submit", async e => {
    e.preventDefault();
    if (busy) return;
    try {
      view = await api("cases/save", { member, title: $("title").value, description: $("description").value });
      cases = await api("cases"); fillFinder();
      $("title").value = ""; $("description").value = ""; $("savebox").open = false; original = null;
      paint(); add("div", "Saved.", "shown", $("after"));
    } catch (error) { fail(error); }
  });
  $("devask").addEventListener("submit", e => { e.preventDefault(); const t = $("devtext").value.trim(); if (t && !busy) { $("devtext").value = ""; send(t); } });
  document.querySelectorAll("#dev .chips button").forEach(b => b.onclick = () => send(b.textContent));
  if (location.hash === "#dev") document.querySelector('#mode button[data-mode="dev"]').click();
})();
