import puppeteer from 'puppeteer';

const SRC = 'file:///Users/ashareapp/wasayel-platform/marketing/social-launch/poster.html';
const formats = [
  { f: '1x1',  w: 1080, h: 1080 },
  { f: '9x16', w: 1080, h: 1920 },
  { f: '16x9', w: 1920, h: 1080 },
];

const browser = await puppeteer.launch({ headless: 'shell' });
const page = await browser.newPage();

for (const { f, w, h } of formats) {
  await page.setViewport({ width: w, height: h, deviceScaleFactor: 1 });
  await page.goto(SRC, { waitUntil: 'networkidle0' });
  await page.evaluate(fmt => { document.body.dataset.f = fmt; }, f);
  await page.evaluate(() => document.fonts.ready);
  await new Promise(r => setTimeout(r, 300));

  const report = await page.evaluate(() => {
    const stage = document.querySelector('.stage').getBoundingClientRect();
    const sel = ['.lockup', '.eyebrow', 'h1', '.rule', '.sub', '.soon', '.wordmark'];
    const rows = sel.map(s => {
      const el = document.querySelector(s);
      const r = el.getBoundingClientRect();
      const out = [];
      if (r.left < stage.left - 0.5) out.push('overflow-left');
      if (r.right > stage.right + 0.5) out.push('overflow-right');
      if (r.top < stage.top - 0.5) out.push('overflow-top');
      if (r.bottom > stage.bottom + 0.5) out.push('overflow-bottom');
      if (el.scrollHeight > el.clientHeight + 1 && getComputedStyle(el).overflow !== 'visible') out.push('clipped');
      const cs = getComputedStyle(el);
      return {
        sel: s,
        box: [Math.round(r.width), Math.round(r.height)],
        pos: [Math.round(r.left - stage.left), Math.round(r.top - stage.top)],
        font: cs.fontSize,
        family: cs.fontFamily.split(',')[0],
        text: (el.textContent || '').trim().slice(0, 40),
        issues: out,
      };
    });
    // vertical collision check between stacked blocks
    const order = ['.lockup', '.eyebrow', 'h1', '.rule', '.sub', '.soon'];
    const collisions = [];
    for (let i = 0; i < order.length - 1; i++) {
      const a = document.querySelector(order[i]).getBoundingClientRect();
      const b = document.querySelector(order[i + 1]).getBoundingClientRect();
      if (b.top < a.bottom - 0.5) collisions.push(`${order[i]} <-> ${order[i + 1]}`);
    }
    return { rows, collisions, bottomGap: Math.round(stage.bottom - document.querySelector('footer').getBoundingClientRect().bottom) };
  });

  console.log(`\n=== ${f} (${w}x${h}) ===`);
  for (const r of report.rows) {
    console.log(`  ${r.sel.padEnd(10)} ${String(r.box).padEnd(12)} at ${String(r.pos).padEnd(12)} ${r.font.padEnd(8)} ${r.family.padEnd(8)} ${r.issues.length ? '!! ' + r.issues.join(',') : 'ok'}  "${r.text}"`);
  }
  console.log('  collisions:', report.collisions.length ? report.collisions : 'none', '| bottom gap:', report.bottomGap);
}

await browser.close();
