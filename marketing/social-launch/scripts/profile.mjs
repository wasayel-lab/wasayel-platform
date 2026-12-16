import puppeteer from 'puppeteer';
import { mkdirSync } from 'node:fs';

const SRC = 'file:///Users/ashareapp/wasayel-platform/marketing/social-launch/profile.html';
const OUT = '/Users/ashareapp/wasayel-platform/marketing/social-launch/out';
mkdirSync(OUT, { recursive: true });

const formats = [
  { f: 'avatar',      w: 1000, h: 1000, dsf: 1 },
  { f: 'x-header',    w: 1500, h: 500,  dsf: 2 },
  { f: 'li-cover',    w: 1128, h: 191,  dsf: 2 },
  { f: 'li-cover-lg', w: 1584, h: 396,  dsf: 2 },
  { f: 'fb-cover',    w: 1640, h: 624,  dsf: 2 },
  { f: 'yt-banner',   w: 2560, h: 1440, dsf: 1 },
];

const browser = await puppeteer.launch({ headless: 'shell' });
const page = await browser.newPage();

for (const { f, w, h, dsf } of formats) {
  await page.setViewport({ width: w, height: h, deviceScaleFactor: dsf });
  await page.goto(SRC, { waitUntil: 'networkidle0' });
  await page.evaluate(fmt => window.setFormat(fmt), f);
  await page.evaluate(() => document.fonts.ready);
  await new Promise(r => setTimeout(r, 300));

  const chk = await page.evaluate(() => {
    const cls = e => e.className.baseVal ?? e.className;
    const fits = (el, box, label) => {
      const r = el.getBoundingClientRect(), o = [];
      if (r.left < box.left - .5 || r.right > box.right + .5) o.push(`${cls(el)} overflow-x-of-${label}`);
      if (r.top < box.top - .5 || r.bottom > box.bottom + .5) o.push(`${cls(el)} overflow-y-of-${label}`);
      return o;
    };
    const st = document.querySelector('.stage').getBoundingClientRect();
    const vis = [...document.querySelectorAll('.avatar-mark, .safe')]
      .filter(e => getComputedStyle(e).display !== 'none');
    const bad = vis.flatMap(e => fits(e, st, 'stage'));

    // banner children must stay inside the safe area, not just the stage
    const safe = document.querySelector('.safe');
    if (getComputedStyle(safe).display !== 'none') {
      const sb = safe.getBoundingClientRect();
      for (const sel of ['.lockup', '.side']) bad.push(...fits(document.querySelector(sel), sb, 'safe'));
      const lk = document.querySelector('.lockup').getBoundingClientRect();
      const sd = document.querySelector('.side').getBoundingClientRect();
      if (sd.right > lk.left - 20) bad.push('side/lockup collision');
    }
    return { stage: [Math.round(st.width), Math.round(st.height)], shown: vis.length, bad };
  });
  if (chk.stage[0] !== w || chk.stage[1] !== h) throw new Error(`${f}: stage ${chk.stage} != ${w}x${h}`);
  if (chk.bad.length) throw new Error(`${f}: ${chk.bad.join(' ')}`);

  const file = `${OUT}/${f}.png`;
  await page.screenshot({ path: file, clip: { x: 0, y: 0, width: w, height: h }, captureBeyondViewport: false });
  console.log(`${f.padEnd(12)} ${w}x${h} @${dsf}x  ok -> ${file}`);
}

await browser.close();
