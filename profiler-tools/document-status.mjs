// document-status.mjs — per-feature regen status for EVERY Part Studio in the document, one session.
//
// status.mjs answers for one Part Studio. This is for the moment after a Feature Studio is pushed:
// every same-document instance of its features rebuilds against the new code at once, so the
// question is "which studios went red", and eight logins to ask it eight times is the wrong shape.
// Optionally filter to the studios that use a given feature type, so unrelated tabs stay quiet.
//
//   OS_DID=.. OS_WID=.. node document-status.mjs                    every feature in every Part Studio
//   OS_DID=.. OS_WID=.. ONLY=sheetMetalStart node document-status.mjs   only studios using that feature type
import { openSession, apiGet, DID, WID } from './lib.mjs';

const ONLY = process.env.ONLY;

const { browser, page } = await openSession();
try {
  await page.goto('https://cad.onshape.com/documents', { waitUntil: 'domcontentloaded' });
  await page.waitForTimeout(4000);
  const elements = await apiGet(page, `/api/v14/documents/d/${DID}/w/${WID}/elements`);
  const studios = (elements.body ?? []).filter((e) => e.elementType === 'PARTSTUDIO');
  const tally = { OK: 0, WARNING: 0, ERROR: 0, other: 0 };
  for (const studio of studios) {
    const res = await apiGet(page, `/api/v14/partstudios/d/${DID}/w/${WID}/e/${studio.id}/features`);
    const features = res.body?.features ?? [];
    const states = res.body?.featureStates ?? {};
    const rows = features
      .map((f) => {
        const message = f.message ?? f;
        const state = states[message.featureId] ?? {};
        return { type: message.featureType, name: message.name, id: message.featureId, status: state.featureStatus ?? state.message?.featureStatus ?? '?' };
      })
      .filter((r) => !ONLY || r.type === ONLY);
    if (ONLY && rows.length === 0) continue;
    console.log(`\n${studio.name}  (${studio.id})  features ${res.status}`);
    for (const r of rows) {
      tally[r.status] = (tally[r.status] ?? 0) + 1;
      console.log(`  ${String(r.status).padEnd(8)} ${String(r.type).padEnd(24)} ${JSON.stringify(r.name)}  ${r.id}`);
    }
  }
  console.log(`\ntally ${JSON.stringify(tally)}`);
} finally {
  await browser.close();
}
