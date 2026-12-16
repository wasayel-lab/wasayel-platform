import puppeteer from 'puppeteer';
import { mkdirSync } from 'node:fs';

const SRC = 'file:///Users/ashareapp/wasayel-platform/marketing/social-launch/poster.html';
const OUT = '/Users/ashareapp/wasayel-platform/marketing/social-launch/out';
mkdirSync(OUT, { recursive: true });

const formats = [
  { f: '1x1',  w: 1080, h: 1080 },
  { f: '9x16', w: 1080, h: 1920 },
  { f: '16x9', w: 1920, h: 1080 },
];

const browser = await puppeteer.launch({ headless: 'shell' });
const page = await browser.newPage();

for (const { f, w, h } of formats) {
  await page.setViewport({ width: w, height: h, deviceScaleFactor: 2 });
  await page.goto(SRC, { waitUntil: 'networkidle0' });
  await page.evaluate(fmt => { document.body.dataset.f = fmt; }, f);
  await page.evaluate(() => document.fonts.ready);
  await new Promise(r => setTimeout(r, 400));

  const box = await page.evaluate(() => {
    const r = document.querySelector('.stage').getBoundingClientRect();
    return { x: r.x, y: r.y, width: r.width, height: r.height };
  });
  if (Math.round(box.width) !== w || Math.round(box.height) !== h) {
    throw new Error(`${f}: stage ${box.width}x${box.height} != ${w}x${h}`);
  }

  const file = `${OUT}/launch-${f}.png`;
  await page.screenshot({ path: file, clip: box, captureBeyondViewport: false });
  console.log(`${f} -> ${file}  (${w}x${h} @2x)`);
}

await browser.close();
