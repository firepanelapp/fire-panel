/* The live display and the fire behind the page. It works like the program: the fire is heat that gets its color from a table,
   the numbers change once a second and melt into the new ones, and the embers follow the same tracks.
   The files in the folder "live" are made by the program itself, with example readings. */
(() => {
const W = 480, H = 320, S = 112, TOP = H - S, T = 16, COLS = W / T;
const calm = matchMedia('(prefers-reduced-motion:reduce)').matches;
const dir = document.currentScript.src.replace(/live\.js.*$/, 'live/');
const picture = file => new Promise((yes, no) => { const i = new Image(); i.onload = () => yes(i); i.onerror = no; i.src = dir + file; });
const drawer = (w, h, often) => { const c = document.createElement('canvas'); c.width = w; c.height = h; return c.getContext('2d', { willReadFrequently: often }); };
const smooth = v => { v = Math.max(0, Math.min(1, v)); return v * v * (3 - 2 * v); };
/* 256 heats to colors, as numbers the canvas takes directly */
const table = hex => { const t = new Uint32Array(256); for (let n = 0; n < 256; n++) { const c = parseInt(hex.substr(n * 6, 6), 16); t[n] = 0xff000000 | (c & 255) << 16 | c & 0xff00 | c >> 16; } return t; };

/* the same colors as light: the darker, the more of the page is seen through them, so a flame never has a dark edge */
const glow = t => t.map(c => { const r = c & 255, g = c >> 8 & 255, b = c >> 16 & 255, m = Math.max(r, g, b); return m ? (m << 24 | (b * 255 / m | 0) << 16 | (g * 255 / m | 0) << 8 | r * 255 / m | 0) >>> 0 : 0; });

/* a sheet of heat pictures, 20 a second */
class Film {
  constructor(sheet, w, h, cols, many) { this.sheet = sheet; this.w = w; this.h = h; this.cols = cols; this.many = many; this.c = drawer(w, h, true); this.at = -1; }
  heat(t) { const n = Math.floor(t / 50) % this.many; if (n !== this.at) { this.at = n; this.c.drawImage(this.sheet, n % this.cols * this.w, Math.floor(n / this.cols) * this.h, this.w, this.h, 0, 0, this.w, this.h); this.data = this.c.getImageData(0, 0, this.w, this.h).data; } return this.data; }
}

/* the tracks of the embers, the same as in the program */
const chance = s => { s = Math.imul(s ^ s >>> 16, 0x7feb352d); s = Math.imul(s ^ s >>> 15, 0x846ca68b); return ((s ^ s >>> 16) >>> 0) / 4294967296; };
const embers = (sec, w, h, count, salt, each) => {
  for (let i = 0; i < count; i++) {
    const big = i % 2 === 0, track = (salt ^ Math.imul(i + 1, 0x9e3779b1)) >>> 0, clock = sec / (((h - 20) / 27 + chance(track) * 2.4) * (big ? 1 : .8)) + chance(track ^ 593), turn = Math.floor(clock), age = clock - turn;
    const id = track + Math.imul(turn, 0x85ebca77) | 0, p = 6.2831853 * chance(id ^ 1), q = 6.2831853 * chance(id ^ 2), r = big ? .62 + .38 * chance(id ^ 3) : .3 * chance(id ^ 3);
    const from = h - 2 - 20 * chance(id ^ 4), to = big ? -.1 * h : h * (.12 + .33 * chance(id ^ 5));
    each(28 + (w - 56) * chance(id ^ 6) + 12 * Math.sin(7 * age + p) + 5 * Math.sin(14 * age + q) + 7 * Math.sin(.88 * sec + .005 * from),
      from + (to - from) * age * (1.16 - .16 * age) + 2 * Math.sin(12 * age + p), 1 + .97 * r * (big ? 1 : 1 - .23 * age),
      (155 + 90 * r) * smooth((age - .02) * 18) * (big ? smooth((.99 - age) * 20) : smooth((.97 - age) * 2.6)) * (.89 + .074 * Math.sin(6.4 * sec + p) + .036 * Math.sin(11.2 * sec + q)));
  }
};

let looks, fire, wide;
const known = {}, view = id => known[id] = known[id] || Promise.all([picture(id + '.png'), fetch(dir + id + '.json').then(r => { if (!r.ok) throw r.status; return r.json(); })]).then(([sheet, plan]) => {
  const c = drawer(sheet.width, sheet.height, true); c.drawImage(sheet, 0, 0); const p = c.getImageData(0, 0, sheet.width, sheet.height).data, row = sheet.width / T;
  const tile = n => { const o = new Uint8Array(T * T * 4), x = n % row * T, y = Math.floor(n / row) * T; for (let k = 0; k < T; k++) o.set(p.subarray(((y + k) * sheet.width + x) * 4, ((y + k) * sheet.width + x + T) * 4), k * T * 4); return o; };
  const all = Array.from({ length: row * sheet.height / T }, (_, n) => tile(n)); return { plan, all, lut: table(looks[id].lut), gap: table(looks[id].gap), flames: looks[id].flames };
}).catch(e => { delete known[id]; throw e; });

/* one screen with Fire Panel on it */
class Panel {
  constructor(canvas) {
    this.c = canvas.getContext('2d'); this.out = this.c.createImageData(W, H); this.o = new Uint32Array(this.out.data.buffer); this.now = new Uint8Array(W * H * 4); this.base = new Uint32Array(W * H); this.jobs = []; this.phase = 1000 * Math.random(); this.seen = false; this.v = null;
    new IntersectionObserver(e => this.seen = e[0].isIntersecting, { rootMargin: '80px' }).observe(canvas);
  }
  async show(id) { this.want = id; const v = await view(id); if (this.want !== id) return false; this.v = v; this.ground = v.lut[0]; this.between = v.gap[0]; this.jobs = []; this.n = 0; this.second = null; v.plan.first.forEach((t, place) => this.put(place, v.all[t])); return true; }
  put(place, tile) {
    const x = place % COLS * T, y = Math.floor(place / COLS) * T; for (let k = 0; k < T; k++) { const at = (y + k) * W + x; this.now.set(tile.subarray(k * T * 4, (k + 1) * T * 4), at * 4);
      for (let i = at; i < at + T; i++) { const j = i * 4, p = this.now; this.base[i] = p[j + 3] === 255 ? 0xff000000 | p[j + 2] << 16 | p[j + 1] << 8 | p[j] : p[j + 1] > 127 ? this.between : this.ground; } }
  }
  take(place) { const o = new Uint8Array(T * T * 4), x = place % COLS * T, y = Math.floor(place / COLS) * T; for (let k = 0; k < T; k++) { const at = ((y + k) * W + x) * 4; o.set(this.now.subarray(at, at + T * 4), k * T * 4); } return o; }
  /* once a second new numbers; each melts into the next within 150 ms, however many pictures a second the browser draws */
  numbers(t) {
    const s = Math.floor((t + this.phase) / 1000); if (this.second === null) this.second = s;
    if (s !== this.second) { this.second = s; for (const j of this.jobs) this.put(j.place, j.to); const list = this.v.plan.then[this.n]; this.n = (this.n + 1) % this.v.plan.then.length; this.jobs = []; for (let k = 0; k < list.length; k += 2) this.jobs.push({ place: list[k], from: this.take(list[k]), to: this.v.all[list[k + 1]] }); }
    if (!this.jobs.length) return; const f = t - this.last > 200 ? 1 : (t + this.phase - s * 1000) / 150; for (const j of this.jobs) { if (f >= 1) { this.put(j.place, j.to); continue; } this.put(j.place, this.mix(j.from, j.to, f)); } if (f >= 1) this.jobs = [];
  }
  /* a letter that comes or goes melts with the ground behind it; where there was and is no letter only the strength of the flames changes */
  mix(a, b, f) {
    const m = new Uint8Array(a.length), of = (p, k, c) => p[k + 3] === 255 ? p[k + c] : (p[k + 1] > 127 ? this.between : this.ground) >> 8 * c & 255;
    for (let k = 0; k < m.length; k += 4) { const solid = a[k + 3] === 255 || b[k + 3] === 255; for (let c = 0; c < 4; c++) { if (solid && c === 3) { m[k + 3] = 255; continue; } const p = solid ? of(a, k, c) : a[k + c], q = solid ? of(b, k, c) : b[k + c]; m[k + c] = p + (q - p) * f; } } return m;
  }
  paint(t) {
    const v = this.v; if (!v) return; if (!calm || playing) this.numbers(t); this.last = t; const o = this.o, now = this.now, lut = v.lut, gap = v.gap; o.set(this.base);
    if (v.flames) {
      const heat = fire.heat(t); for (let i = TOP * W, j = 0; i < W * H; i++, j += 4) { const a = now[i * 4 + 3]; if (a < 254) o[i] = (now[i * 4 + 1] > 127 ? gap : lut)[Math.min(255, heat[j] * (254 - a) / 200) | 0]; }
      embers(t / 1000, W, H, 35, 7, (x, y, size, hot) => {
        if (hot < 40) return; const r = Math.max(1.3, Math.min(2.4, size * 1.2)), reach = Math.ceil(r * 1.4), tail = Math.ceil(r * 3); hot = Math.min(255, hot * (y > TOP + 6 ? 1.35 : 1.15));
        for (let b = Math.max(0, Math.floor(y) - reach); b <= Math.min(H - 1, Math.floor(y) + tail + 1); b++) for (let a = Math.max(0, Math.floor(x) - reach); a <= Math.min(W - 1, Math.floor(x) + reach + 1); a++) {
          const i = b * W + a, k = now[i * 4 + 3]; if (k === 255) continue; const dx = (a - x) / r, dy = (b - y) / r, h = hot * Math.exp(-.9 * (dx * dx + dy * dy * (dy < 0 ? 1 : .16))) * (255 - now[i * 4]) / 255; if (h < 45) continue;
          const c = (now[i * 4 + 1] > 127 ? gap : lut)[h | 0]; if ((c & 255) + (c >> 8 & 255) > (o[i] & 255) + (o[i] >> 8 & 255)) o[i] = c;
        }
      });
    }
    this.c.putImageData(this.out, 0, 0);
  }
}

/* the fire at the foot of the window and the embers over the whole page */
class Back {
  constructor() {
    const box = document.createElement('div'); box.id = 'back'; box.setAttribute('aria-hidden', 'true'); this.band = document.createElement('canvas'); this.band.width = 960; this.band.height = 180; this.sky = document.createElement('canvas'); box.append(this.sky, this.band); document.body.prepend(box);
    this.c = this.band.getContext('2d'); this.out = this.c.createImageData(960, 180); this.o = new Uint32Array(this.out.data.buffer); this.s = this.sky.getContext('2d'); this.dot = drawer(32, 52);
    const size = () => { this.sky.width = innerWidth; this.sky.height = innerHeight; }; size(); addEventListener('resize', size); this.color('main');
  }
  /* full light at the top of the home page and at the end of every page, and dimmer behind the text in between */
  light() { const d = document.documentElement, on = !!document.querySelector('.hero,.lost') && scrollY < innerHeight * .2 || scrollY + innerHeight > d.scrollHeight - 160 && d.scrollHeight > innerHeight * 1.3; if (on !== this.on) { this.on = on; document.getElementById('back').classList.toggle('bright', on); } }
  color(id) {
    const c = table(looks[id].fire)[105], m = Math.max(c & 255, c >> 8 & 255, c >> 16 & 255), dim = n => 'rgb(' + [c & 255, c >> 8 & 255, c >> 16 & 255].map(v => Math.round(v * n / m)) + ')', box = document.getElementById('back').style; for (const [k, n] of [['--near', 92], ['--mid', 42], ['--far', 11]]) if (id === 'main') box.removeProperty(k); else box.setProperty(k, dim(n));
    this.lut = glow(table(looks[id].fire)); const p = this.dot.createImageData(32, 52), o = new Uint32Array(p.data.buffer); for (let y = 0; y < 52; y++) for (let x = 0; x < 32; x++) { const u = (x - 15.5) / 8, v = (y - 13) / 8, k = Math.exp(-.9 * (u * u + v * v * (v < 0 ? 1 : .16))) * Math.min(1, (51 - y) / 8); o[y * 32 + x] = this.lut[245 * k | 0]; } this.dot.putImageData(p, 0, 0);
  }
  paint(t) {
    if (wide) { const heat = wide.heat(t), o = this.o, lut = this.lut; for (let i = 0, j = 0; i < o.length; i++, j += 4) o[i] = lut[heat[j]]; this.c.putImageData(this.out, 0, 0); }
    const c = this.s, w = this.sky.width, h = this.sky.height; c.clearRect(0, 0, w, h); const scale = Math.max(1, Math.min(2.2, w / 900)); embers(t / 1000, w / scale, h / scale, Math.min(60, Math.round(w / scale * h / scale / 8000)), 21, (x, y, size, hot) => { if (hot < 40) return; c.globalAlpha = Math.min(1, hot / 235); const z = size * scale / 7.5; c.drawImage(this.dot.canvas, x * scale - 15.5 * z, y * scale - 13 * z, 32 * z, 52 * z); });
  }
}

let playing = !calm, back; const panels = new Map();
const ready = Promise.all([fetch(dir + 'looks.json').then(r => r.json()), picture('heat.jpg')]).then(([l, h]) => {
  looks = l; fire = new Film(h, W, S, 10, 80); back = new Back(); let last = -1; picture('band.jpg').then(b => wide = new Film(b, 960, 180, 8, 64), () => { });
  document.querySelectorAll('canvas[data-view]').forEach(c => { const p = new Panel(c); panels.set(c, p); const first = () => { if (!p.v) p.show(p.want || c.dataset.view).catch(() => setTimeout(first, 4000)); }; first(); });
  const go = t => { if (playing) requestAnimationFrame(go); else setTimeout(() => requestAnimationFrame(go), 500); const step = Math.floor(t / 50); if (step === last) return; last = step; back.light(); const at = playing ? t : 4300; back.paint(at); for (const p of panels.values()) if (p.seen) p.paint(at); }; requestAnimationFrame(go);
  /* Windows can be told not to move things. Then everything stands still until this button is pressed. */
  if (calm) { const b = document.createElement('button'); b.type = 'button'; b.className = 'btn play'; b.textContent = 'Play the fire'; b.onclick = () => { playing = !playing; b.textContent = playing ? 'Stop the fire' : 'Play the fire'; }; document.body.append(b); }
});
/* for the page with the looks: another page or color on one screen, and the fire behind the page in the same color */
window.firePanel = { show: (canvas, id) => ready.then(() => panels.get(canvas).show(id)).then(shown => { if (shown) back.color(looks[id].flames ? id : 'main'); return shown; }) };
})();
