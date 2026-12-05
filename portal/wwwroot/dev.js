// Developer view: draws each turn as a timeline. Uses $, add and pretty from index.html. Everything goes in with textContent, never as HTML.
(() => {
  const COLORS = { member: ["#a4452a", "#1f6560", "#8a5a12", "#7b2f4a", "#4f6b2a"], model: ["#3f4a7a", "#6b3f2a", "#5c2f5e", "#23566b", "#5a5030"] };
  const color = (kind, name) => COLORS[kind][[...name].reduce((n, ch) => (n * 31 + ch.charCodeAt(0)) >>> 0, 7) % COLORS[kind].length];
  const pill = (kind, name, parent) => { const p = add("span", name, "pill " + kind, parent); p.style.setProperty("--c", color(kind, name)); return p; };
  const fold = (title, parent) => { const d = add("details", null, null, parent); add("summary", title, null, d); return d; };
  const api = async (path, body) => {
    const r = await fetch("/api/dev/" + path, body ? { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(body) } : {});
    const data = await r.json().catch(() => null);
    if (!r.ok) throw new Error(data?.error || "The portal returned " + r.status);
    return data;
  };
  let member = "alice", busy = false;

  function trace(t, parent) {
    const box = fold("What the platform did (" + t.durationMs + " ms)", parent);
    box.open = true;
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

  function draw(turn) {
    const box = add("div", null, "turn", $("timeline"));
    const meta = add("div", null, "meta dim", box);
    add("span", "#" + turn.number + " · " + new Date(turn.at).toLocaleTimeString(), null, meta);
    pill("member", member === "alice" ? "Alice" : "Bob", meta);
    add("div", turn.message, "card me", box);
    for (const s of turn.steps) {
      if (s.kind === "reply") { add("div", s.text, "card", box); continue; }
      const step = add("div", null, "step " + s.kind, box);
      if (s.kind === "reasoning") { add("h3", "Model's reasoning summary", null, step); add("div", s.text.replaceAll("**", ""), null, step); continue; }
      add("h3", "Tool call: " + s.call.name, null, step);
      add("div", "Asked: " + s.call.arguments, null, step);
      if (s.call.error) add("div", "The tool returned an error; the model was told what went wrong (below).", "bad", step);
      if (s.trace) trace(s.trace, step); else add("div", "No platform trace matched this call.", "dim", step);
      add("pre", pretty(s.call.result ?? s.call.error), null, fold("What the model got back", step));
    }
    if (!turn.steps.some(s => s.kind === "tool")) add("div", "No search was made for this answer.", "dim", box);
    for (const t of turn.otherTraces) trace(t, add("div", "A platform call that could not be matched to a tool call:", "step tool", box));

    const u = turn.usage, foot = add("div", null, "meta dim", box);
    pill("model", turn.model, foot);
    add("span", (turn.ms / 1000).toFixed(1) + " s · " + u.input + " in (" + u.cached + " cached) · " + u.output + " out (" + u.reasoning + " reasoning) · about $" + Number(turn.costUsd).toFixed(5), null, foot);
    const given = fold("What the model was given", box); given.className = "dim";
    add("div", turn.pastTurnsSent + " earlier turn(s), searches and results included, plus this message.", null, given);
    add("pre", turn.instructions, null, given);
    if (turn.toolDefinitions) add("pre", JSON.stringify(turn.toolDefinitions, null, 2), null, given);

    const why = add("div", null, null, box);
    const show = text => { why.textContent = ""; const w = add("div", null, "step why", why); add("h3", "The model's own account (a self-report, not a record)", null, w); add("div", text, null, w); };
    if (turn.why) return show(turn.why);
    const ask = add("button", "Why did you?", null, why);
    ask.onclick = async () => {
      ask.disabled = true; ask.textContent = "Asking…";
      try { show((await api("why", { member, turn: turn.number })).why); }
      catch (e) { ask.disabled = false; ask.textContent = "Why did you?"; add("div", e.message, "bad", why); }
    };
  }

  async function load() {
    document.querySelectorAll("button[data-member]").forEach(b => b.classList.toggle("on", b.dataset.member === member));
    const shown = member;
    $("timeline").textContent = "";
    try {
      const turns = await api("conversation?member=" + shown);
      if (shown !== member) return;
      $("timeline").textContent = "";
      turns.forEach(draw);
    } catch (e) { add("div", e.message, "card err", $("timeline")); }
  }

  const lock = on => { busy = on; document.querySelectorAll("#dev .ask button, #dev .who button, #dev .chips button").forEach(b => b.disabled = on); };

  async function send(message) {
    if (busy) return;
    lock(true);
    const pending = add("div", null, null, $("timeline"));
    add("div", message, "card me", pending);
    add("div", "Thinking… (the first answer can take a while if things were asleep)", "dim", pending);
    try { const turn = await api("chat", { member, message }); pending.remove(); draw(turn); }
    catch (e) { pending.lastChild.remove(); add("div", e.message, "card err", pending); }
    lock(false);
  }

  document.querySelectorAll("button[data-member]").forEach(b => { b.style.setProperty("--c", color("member", b.textContent)); b.onclick = () => { member = b.dataset.member; load(); }; });
  document.querySelectorAll("#mode button").forEach(b => b.onclick = () => {
    const dev = b.dataset.mode === "dev";
    document.querySelectorAll("#mode button").forEach(x => x.classList.toggle("on", x === b));
    $("live").hidden = dev; $("dev").hidden = !dev;
    history.replaceState(null, "", dev ? "#dev" : location.pathname);
    if (dev && !busy) load();
  });
  if (location.hash === "#dev") document.querySelector('#mode button[data-mode="dev"]').click();
  $("fresh").onclick = async () => { await api("clear", { member }); load(); };
  $("devask").addEventListener("submit", e => { e.preventDefault(); const t = $("devtext").value.trim(); if (t && !busy) { $("devtext").value = ""; send(t); } });
  document.querySelectorAll("#dev .chips button").forEach(b => b.onclick = () => send(b.textContent));
})();
