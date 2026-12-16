import puppeteer from 'puppeteer';
import ffmpeg from 'ffmpeg-static';
import { execFileSync } from 'node:child_process';
import { mkdirSync, rmSync } from 'node:fs';

const SRC = 'file:///Users/ashareapp/wasayel-platform/marketing/social-launch/video.html';
const OUT = '/Users/ashareapp/wasayel-platform/marketing/social-launch/out';
const TMP = '/tmp/wasayel-render/frames';
const FPS = 30;

const formats = [
  { f: '9x16', w: 1080, h: 1920 },
  { f: '1x1',  w: 1080, h: 1080 },
  { f: '16x9', w: 1920, h: 1080 },
];

mkdirSync(OUT, { recursive: true });
const browser = await puppeteer.launch({ headless: 'shell' });
const page = await browser.newPage();

for (const { f, w, h } of formats) {
  rmSync(TMP, { recursive: true, force: true });
  mkdirSync(TMP, { recursive: true });

  await page.setViewport({ width: w, height: h, deviceScaleFactor: 1 });
  await page.goto(SRC, { waitUntil: 'networkidle0' });
  await page.evaluate(fmt => { document.body.dataset.f = fmt; window.relayout(); }, f);
  await page.evaluate(() => document.fonts.ready);
  await new Promise(r => setTimeout(r, 300));

  const duration = await page.evaluate(() => window.DURATION);

  // the last frame must land exactly on the approved poster composition
  const final = await page.evaluate(d => {
    window.seek(d);
    const g = s => {
      const el = document.querySelector(s), cs = getComputedStyle(el);
      return { op: +(+cs.opacity).toFixed(3), tf: cs.transform };
    };
    return {
      hero: g('.hero'), word: g('.word'), eyebrow: g('.eyebrow'), h1: g('h1'),
      rule: g('.rule'), sub: g('.sub'), soon: g('.soon'), wordmark: g('.wordmark'),
    };
  }, duration);
  console.log(`\n[${f}] final-frame state:`);
  for (const [k, v] of Object.entries(final)) console.log(`   ${k.padEnd(9)} opacity=${v.op}  ${v.tf}`);

  const frames = Math.round(duration * FPS);
  for (let i = 0; i < frames; i++) {
    await page.evaluate(t => window.seek(t), i / FPS);
    await page.screenshot({ path: `${TMP}/f${String(i).padStart(4, '0')}.png`, captureBeyondViewport: false });
  }
  console.log(`[${f}] captured ${frames} frames`);

  const mp4 = `${OUT}/launch-video-${f}.mp4`;
  execFileSync(ffmpeg, [
    '-y', '-framerate', String(FPS), '-i', `${TMP}/f%04d.png`,
    '-c:v', 'libx264', '-profile:v', 'high', '-pix_fmt', 'yuv420p',
    '-crf', '18', '-movflags', '+faststart', mp4,
  ], { stdio: ['ignore', 'ignore', 'pipe'] });
  console.log(`[${f}] -> ${mp4}`);
}

rmSync(TMP, { recursive: true, force: true });
await browser.close();
