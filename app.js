/* Values Tracker: static web app that keeps its data in data.json in a private GitHub repo.
   Every change is queued as a small operation, then replayed onto the latest file and committed,
   so the phone, the PC and the Windows widget can all write without overwriting each other. */
(() => {
'use strict';
const DEFAULT_REPO = 'Teenug097/guneetgoaltracker-data';
const PATH = 'data.json', BRANCH = 'main';
const DOM = { me: 'Me', kj: 'K + J', fr: 'Friends', wk: 'Work' };
const LS = { tok: 'vt-token', repo: 'vt-repo', base: 'vt-base', sha: 'vt-sha', pend: 'vt-pending', open: 'vt-open' };

const $ = id => document.getElementById(id);
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const clone = o => JSON.parse(JSON.stringify(o));
const uid = () => Math.random().toString(36).slice(2, 9);
const pad = n => String(n).padStart(2, '0');
const sunday = d => { const x = new Date(d); x.setHours(0, 0, 0, 0); x.setDate(x.getDate() - x.getDay()); return x; };
const keyOf = d => d.getFullYear() + '-' + pad(d.getMonth() + 1) + '-' + pad(d.getDate());
const addDays = (d, n) => { const x = new Date(d); x.setDate(x.getDate() + n); return x; };
const fmt = d => d.toLocaleDateString(undefined, { month: 'short', day: 'numeric' });
const ls = {
  get(k, j) { try { const v = localStorage.getItem(k); return j ? (v ? JSON.parse(v) : null) : v; } catch (e) { return null; } },
  set(k, v) { try { localStorage.setItem(k, typeof v === 'string' ? v : JSON.stringify(v)); } catch (e) {} },
  del(k) { try { localStorage.removeItem(k); } catch (e) {} }
};

/* ---------- data model ---------- */
function norm(o) {
  const s = Object.assign({ v: 2, goals: [], checks: {}, big: [] }, o || {});
  if (!Array.isArray(s.goals)) s.goals = [];
  if (!Array.isArray(s.big)) s.big = [];
  if (!s.checks || typeof s.checks !== 'object') s.checks = {};
  s.big.forEach(b => { if (!Array.isArray(b.steps)) b.steps = []; });
  return s;
}
// Pure: apply one operation to a document (mutates and returns it).
function apply(doc, op) {
  const big = id => doc.big.find(b => b.id === id);
  switch (op.k) {
    case 'day': {
      const w = doc.checks[op.w] || (doc.checks[op.w] = {});
      const a = w[op.g] || (w[op.g] = []);
      const p = a.indexOf(op.i);
      if (op.on && p < 0) a.push(op.i);
      if (!op.on && p >= 0) a.splice(p, 1);
      break;
    }
    case 'step': {
      const b = big(op.b); if (!b) break;
      let s = b.steps[op.s];
      if (!s || s.t !== op.t) s = b.steps.find(x => x.t === op.t);
      if (s) s.on = op.on;
      break;
    }
    case 'addstep': { const b = big(op.b); if (b) b.steps.push({ t: op.t, on: false }); break; }
    case 'bigone': { const i = doc.big.findIndex(b => b.id === op.goal.id); if (i >= 0) doc.big[i] = op.goal; break; }
    case 'bigadd': doc.big.push(op.goal); break;
    case 'bigdel': doc.big = doc.big.filter(b => b.id !== op.id); break;
    case 'goal': { const g = doc.goals.find(x => x.id === op.id); if (g) Object.assign(g, op.patch); break; }
    case 'goaladd': doc.goals.push(op.goal); break;
    case 'goaldel': doc.goals = doc.goals.filter(g => g.id !== op.id); break;
  }
  return doc;
}

/* ---------- GitHub sync ---------- */
let token = ls.get(LS.tok), repo = ls.get(LS.repo) || DEFAULT_REPO;
let base = ls.get(LS.base, true), sha = ls.get(LS.sha), pending = ls.get(LS.pend, true) || [];
let busy = false, again = false, flushT = null;

const API_ROOT = window.VT_API_ROOT || 'https://api.github.com';
const api = () => `${API_ROOT}/repos/${repo}/contents/${PATH}`;
const hdr = () => ({ Authorization: 'Bearer ' + token, Accept: 'application/vnd.github+json', 'X-GitHub-Api-Version': '2022-11-28' });
const b64dec = s => { const bin = atob(s.replace(/\s/g, '')); const u = new Uint8Array(bin.length); for (let i = 0; i < bin.length; i++) u[i] = bin.charCodeAt(i); return new TextDecoder().decode(u); };
const b64enc = str => { const u = new TextEncoder().encode(str); let bin = ''; for (let i = 0; i < u.length; i += 0x8000) bin += String.fromCharCode.apply(null, u.subarray(i, i + 0x8000)); return btoa(bin); };

class SyncError extends Error { constructor(kind, msg) { super(msg); this.kind = kind; } }
async function fetchRemote() {
  let r;
  try { r = await fetch(api() + '?ref=' + BRANCH + '&t=' + Date.now(), { headers: hdr(), cache: 'no-store' }); }
  catch (e) { throw new SyncError('offline', 'Offline'); }
  if (r.status === 404) return { doc: null, sha: null };
  if (r.status === 401 || r.status === 403) throw new SyncError('auth', 'Token was refused');
  if (!r.ok) throw new SyncError('http', 'GitHub error ' + r.status);
  const j = await r.json();
  return { doc: norm(JSON.parse(b64dec(j.content))), sha: j.sha };
}
async function putRemote(doc, prevSha, msg) {
  const body = { message: msg, content: b64enc(JSON.stringify(doc, null, 1) + '\n'), branch: BRANCH };
  if (prevSha) body.sha = prevSha;
  let r;
  try { r = await fetch(api(), { method: 'PUT', headers: Object.assign({ 'Content-Type': 'application/json' }, hdr()), body: JSON.stringify(body) }); }
  catch (e) { throw new SyncError('offline', 'Offline'); }
  if (r.status === 409 || r.status === 422) throw new SyncError('conflict', 'Changed elsewhere');
  if (r.status === 401 || r.status === 403) throw new SyncError('auth', 'Token was refused');
  if (!r.ok) throw new SyncError('http', 'GitHub error ' + r.status);
  return (await r.json()).content.sha;
}
function persist() { ls.set(LS.base, base); ls.set(LS.sha, sha || ''); ls.set(LS.pend, pending); }

async function pull() {
  if (!token || busy || pending.length) return;
  busy = true;
  try {
    const r = await fetchRemote();
    if (r.doc) { base = r.doc; sha = r.sha; persist(); render(); status('Synced'); }
    else status('No data file yet');
  } catch (e) { handleErr(e); }
  busy = false;
}
function queue(op) {
  pending.push(op); persist(); render();
  status('Saving…');
  clearTimeout(flushT); flushT = setTimeout(flush, 800);
}
async function flush() {
  flushT = null;
  if (!token || !pending.length) return;
  if (busy) { again = true; return; }
  busy = true;
  try {
    for (let attempt = 0; attempt < 4; attempt++) {
      const r = await fetchRemote();
      const n = pending.length;
      const next = pending.slice(0, n).reduce(apply, clone(r.doc || norm({})));
      try {
        const newSha = await putRemote(next, r.sha, 'Update from ' + deviceName());
        base = next; sha = newSha; pending = pending.slice(n); persist();
        status(pending.length ? 'Saving…' : 'Synced');
        break;
      } catch (e) { if (e.kind !== 'conflict' || attempt === 3) throw e; }
    }
  } catch (e) { handleErr(e); }
  busy = false;
  render();
  if (again || pending.length) { again = false; if (pending.length) flushT = setTimeout(flush, 1500); }
}
function handleErr(e) {
  if (e.kind === 'auth') { status('Token refused. Open Sync settings'); }
  else if (e.kind === 'offline') status(pending.length ? 'Offline, changes saved here' : 'Offline');
  else status((e.message || 'Sync error') + (pending.length ? ', will retry' : ''));
}
const deviceName = () => /iPhone|iPad/.test(navigator.userAgent) ? 'iPhone' : /Windows/.test(navigator.userAgent) ? 'Windows' : 'web';
const status = t => { $('status').textContent = t; };

/* ---------- view state ---------- */
const THIS = sunday(new Date());
let view = new Date(THIS);
let tab = location.hash === '#big' ? 'big' : 'week';
let editing = null, draft = null;
let openSet = new Set(ls.get(LS.open, true) || []);
const doc = () => pending.reduce(apply, clone(base || norm({})));
const keepOpen = () => ls.set(LS.open, [...openSet]);

function render() {
  if (!token) return;
  const d = doc();
  const cur = +view === +THIS, ti = new Date().getDay(), L = ['S', 'M', 'T', 'W', 'T', 'F', 'S'];
  const wk = keyOf(view);
  let got = 0, need = 0;
  $('board').innerHTML = d.goals.map(g => {
    const h = ((d.checks[wk] || {})[g.id] || []), met = h.length >= g.n;
    got += Math.min(h.length, g.n); need += g.n;
    const days = L.map((l, i) => {
      const on = h.includes(i), fut = cur && i > ti;
      const nm = addDays(view, i).toLocaleDateString(undefined, { weekday: 'long' });
      return `<button class="day${on ? ' on' : ''}${cur && i === ti ? ' today' : ''}" data-act="day" data-g="${esc(g.id)}" data-i="${i}" aria-pressed="${on}" aria-label="${esc(g.t)}, ${nm}"${fut ? ' disabled' : ''}>${l}</button>`;
    }).join('');
    return `<div class="row" style="--c:var(--${esc(g.d)})"><div class="gname"><i></i>${esc(g.t)}</div><div class="count${met ? ' met' : ''}">${met ? '✓ ' : ''}${h.length}/${g.n}</div><div class="days">${days}</div></div>`;
  }).join('') || '<p style="color:var(--mute);padding:16px 0">No weekly goals yet. Add one below.</p>';
  $('wtitle').textContent = tab === 'big' ? 'Big goals' : cur ? 'This week' : 'Week of ' + fmt(view);
  $('range').textContent = fmt(view) + ' – ' + fmt(addDays(view, 6));
  $('nav').style.visibility = tab === 'big' ? 'hidden' : 'visible';
  $('nextBtn').disabled = cur;
  if (tab === 'big') { const all = d.big.flatMap(b => b.steps); $('score').innerHTML = `${all.filter(x => x.on).length}/${all.length}<small>steps done</small>`; }
  else $('score').innerHTML = `${got}/${need}<small>${cur ? 'this week' : 'that week'}</small>`;
  $('v-week').hidden = tab !== 'week'; $('v-big').hidden = tab !== 'big';
  $('t-week').setAttribute('aria-selected', tab === 'week'); $('t-big').setAttribute('aria-selected', tab === 'big');
  renderBig(d);
  if (!document.activeElement || !document.activeElement.closest('#edit,#bedit')) renderEdit(d);
}
function renderBig(d) {
  const allOpen = d.big.length && d.big.every(b => openSet.has(b.id));
  $('expAll').textContent = allOpen ? 'Collapse all' : 'Expand all';
  $('big').innerHTML = d.big.map(b0 => {
    const ed = b0.id === editing && draft, b = ed ? draft : b0;
    const n = b.steps.length, dn = b.steps.filter(x => x.on).length, op = ed || openSet.has(b.id);
    const id = esc(b.id);
    const head = ed
      ? `<div class="gt" style="grid-template-columns:minmax(0,1fr) auto"><input type="text" value="${esc(b.t)}" data-live="bt" aria-label="Goal name"><span class="frac">${dn}/${n}</span></div>`
      : `<button class="gt" data-act="toggle" data-id="${id}" aria-expanded="${!!op}"><h3><i></i>${esc(b.t)}</h3><span class="frac">${dn}/${n}</span><span class="chev" aria-hidden="true">›</span></button>`;
    let out = `<article class="goal${ed ? ' editing' : ''}${op ? ' open' : ''}" style="--c:var(--${esc(b.d)})"><div class="ghead">${head}${op ? `<button class="edit" data-act="bedit" data-id="${id}">${ed ? 'Done' : 'Edit'}</button>` : ''}<div class="bar"><b style="width:${n ? dn / n * 100 : 0}%"></b></div></div>`;
    if (op) {
      if (b.note && !ed) out += `<div style="margin-top:6px;font-size:14px;color:var(--mute)">${esc(b.note)}</div>`;
      out += `<ul class="steps">${b.steps.map((x, k) => ed
        ? `<li><button class="tick${x.on ? ' on' : ''}" data-act="dstep" data-k="${k}" aria-pressed="${x.on}" aria-label="Done: ${esc(x.t)}">${x.on ? '✓' : ''}</button><input type="text" value="${esc(x.t)}" data-live="st" data-k="${k}" aria-label="Step name"><button class="x" data-act="dsdel" data-k="${k}" aria-label="Remove ${esc(x.t)}">×</button></li>`
        : `<li class="${x.on ? 'on' : ''}"><button class="tick${x.on ? ' on' : ''}" data-act="step" data-b="${id}" data-k="${k}" aria-pressed="${x.on}" aria-label="Done: ${esc(x.t)}">${x.on ? '✓' : ''}</button><span>${esc(x.t)}</span><span></span></li>`).join('')}</ul>`;
      if (n && dn === n && !ed) out += '<p class="allset">All done.</p>';
      out += `<form class="addstep" data-b="${id}"><input type="text" placeholder="Add a step" aria-label="Add a step to ${esc(b.t)}"><button class="add" style="margin:0">Add</button></form>`;
    }
    return out + '</article>';
  }).join('') || '<p style="color:var(--mute);padding:16px 0">No big goals yet. Add one below.</p>';
}
function renderEdit(d) {
  const areas = g => Object.keys(DOM).map(k => `<option value="${k}"${g.d === k ? ' selected' : ''}>${DOM[k]}</option>`).join('');
  $('edit').innerHTML = `<div class="lbl">Weekly goals (name, times a week, area, widget name)</div>` + d.goals.map(g => `<div class="erow" style="grid-template-columns:minmax(0,1fr) 64px 44px"><input type="text" value="${esc(g.t)}" data-ch="gt" data-id="${esc(g.id)}" aria-label="Goal name"><select data-ch="gn" data-id="${esc(g.id)}" aria-label="Times a week">${[1, 2, 3, 4, 5, 6, 7].map(n => `<option${n == g.n ? ' selected' : ''}>${n}</option>`).join('')}</select><button class="x" data-act="gdel" data-id="${esc(g.id)}" aria-label="Remove ${esc(g.t)}">×</button><select data-ch="gd" data-id="${esc(g.id)}" aria-label="Area" style="grid-column:1/-1">${areas(g)}</select><input type="text" value="${esc(g.s || '')}" placeholder="Short name for the widget (optional)" data-ch="gs" data-id="${esc(g.id)}" aria-label="Short name for the widget" style="grid-column:1/-1"></div>`).join('') + `<button class="add" data-act="gadd" style="margin-top:8px">Add weekly goal</button>`;
  $('bedit').innerHTML = `<div class="lbl">Big goals</div>` + d.big.map(b => `<div class="erow" style="grid-template-columns:minmax(0,1fr) 110px 44px"><span style="align-self:center;color:var(--ink)">${esc(b.t)}</span><select data-ch="bd" data-id="${esc(b.id)}" aria-label="Area">${areas(b)}</select><button class="x" data-act="bdel" data-id="${esc(b.id)}" aria-label="Remove ${esc(b.t)}">×</button></div>`).join('') + `<button class="add" data-act="badd" style="margin-top:8px">Add big goal</button>`;
}

/* ---------- events ---------- */
document.addEventListener('click', e => {
  const b = e.target.closest('[data-act]'); if (!b) return;
  const a = b.dataset.act, d = doc();
  if (a === 'tab') { tab = b.dataset.v; try { history.replaceState(null, '', '#' + tab); } catch (err) {} render(); scrollTo(0, 0); return; }
  if (a === 'wk') { view = addDays(view, 7 * +b.dataset.d); if (view > THIS) view = new Date(THIS); render(); return; }
  if (a === 'settings') { showSetup(true); return; }
  if (a === 'toggle') { const id = b.dataset.id; openSet.has(id) ? openSet.delete(id) : openSet.add(id); keepOpen(); render(); return; }
  if (a === 'expall') { const all = d.big.every(g => openSet.has(g.id)); openSet = all ? new Set() : new Set(d.big.map(g => g.id)); keepOpen(); render(); return; }
  if (a === 'bedit') {
    const id = b.dataset.id;
    if (editing === id && draft) {
      draft.t = draft.t.trim() || 'Untitled';
      draft.steps = draft.steps.filter(x => (x.t = x.t.trim()));
      const g = draft; editing = null; draft = null; queue({ k: 'bigone', goal: g });
    } else { editing = id; draft = clone(d.big.find(x => x.id === id)); render(); }
    return;
  }
  if (a === 'dstep') { const s = draft.steps[+b.dataset.k]; s.on = !s.on; render(); return; }
  if (a === 'dsdel') { draft.steps.splice(+b.dataset.k, 1); render(); return; }
  if (a === 'day') {
    const w = keyOf(view), g = b.dataset.g, i = +b.dataset.i;
    const on = !(((d.checks[w] || {})[g] || []).includes(i));
    queue({ k: 'day', w, g, i, on }); return;
  }
  if (a === 'step') { const bg = d.big.find(x => x.id === b.dataset.id || x.id === b.dataset.b), k = +b.dataset.k, s = bg.steps[k]; queue({ k: 'step', b: bg.id, s: k, t: s.t, on: !s.on }); return; }
  if (a === 'gdel') { queue({ k: 'goaldel', id: b.dataset.id }); return; }
  if (a === 'gadd') { queue({ k: 'goaladd', goal: { id: uid(), t: 'New goal', n: 1, d: 'me', s: '' } }); return; }
  if (a === 'bdel') { queue({ k: 'bigdel', id: b.dataset.id }); return; }
  if (a === 'badd') { const g = { id: uid(), t: 'New big goal', d: 'me', steps: [] }; openSet.add(g.id); keepOpen(); editing = g.id; draft = clone(g); queue({ k: 'bigadd', goal: g }); return; }
});
document.addEventListener('input', e => {
  const t = e.target, c = t.dataset.live; if (!c || !draft) return;
  if (c === 'bt') draft.t = t.value;
  if (c === 'st') draft.steps[+t.dataset.k].t = t.value;
});
document.addEventListener('change', e => {
  const t = e.target, c = t.dataset.ch; if (!c) return;
  const id = t.dataset.id;
  if (c === 'gt') queue({ k: 'goal', id, patch: { t: t.value.trim() || 'Untitled' } });
  if (c === 'gn') queue({ k: 'goal', id, patch: { n: +t.value } });
  if (c === 'gd') queue({ k: 'goal', id, patch: { d: t.value } });
  if (c === 'gs') queue({ k: 'goal', id, patch: { s: t.value.trim() } });
  if (c === 'bd') queue({ k: 'bigone', goal: Object.assign(clone(doc().big.find(x => x.id === id)), { d: t.value }) });
});
document.addEventListener('submit', e => {
  const f = e.target.closest('form.addstep'); if (!f) return; e.preventDefault();
  const inp = f.querySelector('input'), v = inp.value.trim(); if (!v) return;
  const bid = f.dataset.b;
  if (draft && editing === bid) { draft.steps.push({ t: v, on: false }); render(); }
  else queue({ k: 'addstep', b: bid, t: v });
  const nf = document.querySelector(`form.addstep[data-b="${CSS.escape(bid)}"] input`); if (nf) nf.focus();
});
window.addEventListener('hashchange', () => { tab = location.hash === '#big' ? 'big' : 'week'; render(); });
document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'visible') { pending.length ? flush() : pull(); } });
window.addEventListener('online', () => { pending.length ? flush() : pull(); });
setInterval(() => { if (document.visibilityState === 'visible' && !editing) pull(); }, 60000);

/* ---------- setup ---------- */
function showSetup(fromSettings) {
  $('setup').hidden = false; $('main').hidden = true;
  $('nav').style.visibility = 'hidden'; $('score').innerHTML = ''; $('wtitle').textContent = 'Values Tracker';
  $('repoIn').value = repo; $('repoName').textContent = repo; $('tokIn').value = '';
  $('cancelSetup').hidden = !fromSettings; $('forget').hidden = !token;
  $('setupErr').hidden = true;
  status(token ? 'Sync settings' : 'Not connected');
}
function showMain() { $('setup').hidden = true; $('main').hidden = false; render(); }
$('repoIn').addEventListener('input', () => { $('repoName').textContent = $('repoIn').value.trim() || DEFAULT_REPO; });
$('connect').addEventListener('click', async () => {
  const t = $('tokIn').value.trim(), r = $('repoIn').value.trim() || DEFAULT_REPO;
  const err = m => { $('setupErr').textContent = m; $('setupErr').hidden = false; };
  if (!t && !token) return err('Paste your token first.');
  if (!/^[\w.-]+\/[\w.-]+$/.test(r)) return err('Repo should look like owner/name.');
  const prev = { token, repo };
  token = t || token; repo = r;
  $('connect').disabled = true; status('Connecting…');
  try {
    const res = await fetchRemote();
    ls.set(LS.tok, token); ls.set(LS.repo, repo);
    if (prev.repo !== repo) pending = [];
    base = res.doc || norm({}); sha = res.sha; persist();
    status(res.doc ? 'Synced' : 'Connected. No data file yet, it will be created on your first change');
    showMain();
  } catch (e) {
    token = prev.token; repo = prev.repo;
    err(e.kind === 'auth' ? 'GitHub refused that token. Check it has Contents read and write on this repo.' : e.kind === 'offline' ? 'Can’t reach GitHub. Check your connection.' : 'Couldn’t open that repo (' + e.message + ').');
    status('Not connected');
  }
  $('connect').disabled = false;
});
$('cancelSetup').addEventListener('click', showMain);
$('forget').addEventListener('click', () => {
  [LS.tok, LS.base, LS.sha, LS.pend].forEach(ls.del);
  token = null; base = null; sha = null; pending = [];
  showSetup(false);
});

/* ---------- start ---------- */
if ('serviceWorker' in navigator) navigator.serviceWorker.register('sw.js').catch(() => {});
if (!token) showSetup(false);
else { showMain(); status(pending.length ? 'Saving…' : 'Checking for changes…'); pending.length ? flush() : pull(); }
})();
