// shot.mjs — photograph a Part Studio, optionally with one feature's dialog open.
//
//   MODEL=deskware/topPlateEnd FEATURE="Bottom chamfer" node shot.mjs
//   MODEL=deskware/baseplateEndSquared CONFIG='{"cornerRadius":50}' node shot.mjs
//   TAB="Top Plate End" SHOT=out/end.png node shot.mjs
//
// What a selection looks like in the dialog is the reason this exists: a query sent as a plain
// FeatureScript string reads as "Unknown of ...", which is alarming to anyone opening the studio,
// and the only way to know which form Onshape draws properly is to look.
//
// Onshape signals its own readiness, so nothing here sleeps on a guess: the feature list header
// appears when the tree has loaded and the parts list header when regeneration has produced
// something, both around five seconds in against the half minute a fixed wait would have cost.
import { mkdirSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { openSession, listElements, docUrl, configurationString, OUT_DIR } from './lib.mjs';

const TAB = process.env.TAB ?? (process.env.MODEL ? (await import(`./models/${process.env.MODEL}.mjs`)).model.name : null);
if (!TAB) throw new Error('TAB=<tab name> or MODEL=<models/... path> is required');
const FEATURE = process.env.FEATURE ?? '';
const SHOT = process.env.SHOT ?? join(OUT_DIR, `${TAB.replace(/\W+/g, '-').toLowerCase()}.png`);

const { browser, page } = await openSession();
const eid = process.env.PS_EID ?? (await listElements(page)).find((e) => e.name === TAB)?.id;
if (!eid) throw new Error(`no tab named "${TAB}"`);

// CONFIG='{"cornerRadius":50}' photographs the studio at that configuration.
const CONFIG = process.env.CONFIG ? JSON.parse(process.env.CONFIG) : null;
const url = docUrl(eid) + (CONFIG ? `?configuration=${encodeURIComponent(configurationString(CONFIG))}` : '');
await page.goto(url, { waitUntil: 'domcontentloaded' });
await page.getByText('Features (', { exact: false }).first().waitFor({ timeout: 120000 });
await page.locator('canvas').first().waitFor({ timeout: 120000 });
await page.getByText('Parts (', { exact: false }).first().waitFor({ timeout: 120000 });

if (FEATURE) {
  // Long names are truncated with an ellipsis in the tree, so match on a substring.
  await page.getByText(FEATURE, { exact: false }).first().dblclick({ timeout: 30000 });
  // The dialog is up once its first field is drawn; which field depends on the feature, so this
  // waits for the panel that holds them rather than naming one.
  await page.locator('[class*="dialog"], [class*="parameter"]').first().waitFor({ timeout: 30000 });
}
mkdirSync(dirname(SHOT), { recursive: true });
await page.screenshot({ path: SHOT });
console.log(`${TAB}${FEATURE ? ` / ${FEATURE}` : ''} -> ${SHOT}`);
await browser.close();
