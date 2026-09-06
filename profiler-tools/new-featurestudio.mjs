// new-featurestudio.mjs — create an empty Feature Studio tab and print the tab inventory with
// each element's microversion.
//
// A tester tab imports its feature tab by element id and microversion, so the inventory printed
// here is what the import line needs; the microversion is the ELEMENT's, not the document's.
//
//   OS_DID=.. OS_WID=.. NAME="Wallpaper Pattern Tests" node new-featurestudio.mjs
import { openSession, apiPost, apiGet, DID, WID } from './lib.mjs';

const NAME = process.env.NAME ?? 'Scratch Feature Studio';

const { browser, page } = await openSession();
try {
  await page.goto('https://cad.onshape.com/documents', { waitUntil: 'domcontentloaded' });
  await page.waitForTimeout(4000);
  const res = await apiPost(page, `/api/v14/featurestudios/d/${DID}/w/${WID}`, { name: NAME });
  console.log(`create: ${res.status}  ${JSON.stringify(res.body).slice(0, 300)}`);
  const els = await apiGet(page, `/api/v14/documents/d/${DID}/w/${WID}/elements`);
  for (const e of els.body ?? []) {
    console.log(`  ${e.elementType.padEnd(14)} ${e.id}  mv ${e.microversionId}  ${JSON.stringify(e.name)}`);
  }
} finally {
  await browser.close();
}
