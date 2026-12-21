/**
 * Renders PNG app icons from the brand SVG (public/favicon.svg) with Playwright's preinstalled Chromium.
 *
 *   node scripts/build-app-icons.cjs            # writes public/icon-maskable-192.png
 *   node scripts/build-app-icons.cjs --check    # also renders 512 to the temp dir to compare with public/icon-maskable-512.png
 *
 * Maskable icons are full-bleed (no rounded corners: the launcher applies its own mask) and keep the mark inside the 80 % safe
 * circle. Geometry matches the existing icon-maskable-512.png: mark at translate(113.1 150.1) scale(1.857) on a 512 canvas.
 * No browser download: requires `playwright` to be resolvable (it is preinstalled in the dev container).
 */
const { readFileSync, writeFileSync } = require('node:fs');
const { join } = require('node:path');
const { tmpdir } = require('node:os');
const { chromium } = require('playwright');

const pub = join(__dirname, '..', 'public');
const brand = readFileSync(join(pub, 'favicon.svg'), 'utf8');

/** Full-bleed maskable variant of the brand SVG on a 512 × 512 canvas. */
function maskableSvg() {
  const defs = brand.match(/<defs>[\s\S]*<\/defs>/)[0];
  const mark = brand.match(/<g transform="[^"]*">([\s\S]*)<\/g><\/svg>/)[1];
  return (
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 512 512" width="512" height="512">${defs}` +
    `<rect width="512" height="512" fill="url(#bg)"/>` +
    `<g transform="translate(113.1 150.1) scale(1.857)">${mark}</g></svg>`
  );
}

async function render(page, svg, size) {
  await page.setViewportSize({ width: size, height: size });
  const html = `<!doctype html><html><body style="margin:0;background:transparent">${svg.replace(
    /width="512" height="512"/,
    `width="${size}" height="${size}"`,
  )}<style>svg{display:block}</style></body></html>`;
  await page.setContent(html);
  return page.screenshot({ omitBackground: true, clip: { x: 0, y: 0, width: size, height: size } });
}

(async () => {
  const browser = await chromium.launch();
  try {
    const page = await browser.newPage({ deviceScaleFactor: 1 });
    const svg = maskableSvg();
    writeFileSync(join(pub, 'icon-maskable-192.png'), await render(page, svg, 192));
    console.log('icon-maskable-192.png written');
    if (process.argv.includes('--check')) {
      const out = process.env.ICON_CHECK_OUT || join(tmpdir(), 'landcore-icon-check-512.png');
      writeFileSync(out, await render(page, svg, 512));
      console.log(`512 check render written to ${out} – compare it with public/icon-maskable-512.png`);
    }
  } finally {
    await browser.close();
  }
})();
