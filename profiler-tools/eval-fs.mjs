// eval-fs.mjs — evaluate FeatureScript against a Part Studio and print what it RETURNED and
// what it PRINTED, over the same unmetered browser session as the rest of these tools.
//
// Why this exists next to run-tests.mjs: printlns only reach the FeatureScript notices pane
// while a Feature Studio WATCHES a Part Studio, and a workspace has a hard cap on watchers -
// "Failed to watch Part Studio. Possibly too many clients watching Part Studios in this
// workspace" is a real refusal, and the owner's own open browser tab is enough to trigger it.
// This endpoint runs a script against a scratch copy of the Part Studio's context and hands
// back `console` and `result` directly, so nothing has to be watched, nothing has to be
// inserted, and the Part Studio is not modified.
//
// Two ways to use it:
//
//   * SCRIPT_FILE - a file holding one BARE function expression. Note the endpoint's two hard
//     limits: a `FeatureScript <version>;` header is a parse error, and so is an `import(...)`
//     statement. Standard library functions are all in scope regardless.
//
//       PS_EID=<eid> SCRIPT_FILE=./audit.fs node eval-fs.mjs
//
//   * MODULE_EID + CALL - reach code that lives in another tab. With imports unavailable, the
//     way in is the NAMESPACE an inserted feature uses: `e<elementId>::m<microversion>::name`.
//     The microversion is the ELEMENT's (elements list -> microversionId), not the document's;
//     the document's current microversion resolves to "<eid>@<mv> not found".
//
//       PS_EID=<eid> MODULE_EID=<tab eid> CALL='runAllFixtures(context, makeId("run"))' node eval-fs.mjs
//
//   * MODULE_EID + SCRIPT_FILE - a script file that references the tab's exports as
//     `__MODULE__::name`; the placeholder is replaced with the resolved namespace before the run.
//     This is how a script builds fixtures, calls a feature from the tab with a full definition
//     map, and measures what it left behind.
//
//     Two things about calling a feature this way: `newId()` here is the EMPTY id, which
//     defineFeature refuses ("Empty id not allowed"), so build ids with makeId("name"); and a
//     defineFeature-wrapped feature does not throw on failure - it rolls its geometry back and
//     records the error, so read getFeatureError(context, featureId) after the call.
//
// Output is written to out/<TAG>.json as well as printed.
import { readFile, writeFile, mkdir } from 'node:fs/promises';
import { join } from 'node:path';
import { openSession, apiGet, apiPost, OUT_DIR, DID, WID, docUrl } from './lib.mjs';

const PS_EID = process.env.PS_EID;
const SCRIPT_FILE = process.env.SCRIPT_FILE;
const MODULE_EID = process.env.MODULE_EID;
const CALL = process.env.CALL;
const TAG = process.env.TAG ?? 'eval-fs';
const LIBRARY_VERSION = Number(process.env.LIBRARY_VERSION ?? 3070);

if (!PS_EID) throw new Error('PS_EID names the Part Studio to evaluate against');
if (!SCRIPT_FILE && !(MODULE_EID && CALL)) {
  throw new Error('give SCRIPT_FILE, or MODULE_EID together with CALL');
}

const { browser, page } = await openSession();
try {
  await page.goto(docUrl(PS_EID), { waitUntil: 'domcontentloaded' });
  await page.waitForTimeout(10000);

  // With MODULE_EID, the namespace of that tab is resolved fresh: a script file may reference the tab's
  // exports as `__MODULE__::name`, and without a script file CALL is wrapped in a one-line function.
  let namespace;
  if (MODULE_EID) {
    const elements = await apiGet(page, `/api/v14/documents/d/${DID}/w/${WID}/elements?elementId=${MODULE_EID}`);
    const microversion = elements.body?.[0]?.microversionId;
    if (!microversion) throw new Error(`no microversionId for ${MODULE_EID}: ${JSON.stringify(elements.body).slice(0, 300)}`);
    namespace = `e${MODULE_EID}::m${microversion}`;
    console.log(`namespace ${namespace}`);
  }

  let script;
  if (SCRIPT_FILE) {
    script = await readFile(SCRIPT_FILE, 'utf8');
    if (namespace) script = script.replaceAll('__MODULE__', namespace);
  } else {
    script = `function(context is Context, queries is map)\n{\n    return ${namespace}::${CALL};\n}\n`;
  }

  const res = await apiPost(page, `/api/v14/partstudios/d/${DID}/w/${WID}/e/${PS_EID}/featurescript`, {
    script,
    // A map, not an array: an array is rejected by the deserializer before the script runs.
    queries: {},
    libraryVersion: LIBRARY_VERSION,
    microversionSkew: false,
    rejectMicroversionSkew: false,
  });

  await mkdir(OUT_DIR, { recursive: true });
  await writeFile(join(OUT_DIR, `${TAG}.json`), JSON.stringify(res, null, 2));
  console.log(`status ${res.status}`);

  const body = res.body ?? {};
  if (body.console) {
    console.log('\n--- console ---');
    console.log(body.console);
  }
  for (const notice of body.notices ?? []) {
    console.log(`[notice ${notice.level ?? '?'}] ${notice.message ?? JSON.stringify(notice).slice(0, 400)}`);
  }
  if (!body.console && !(body.notices ?? []).length) {
    console.log('\n--- raw ---');
    console.log(JSON.stringify(body).slice(0, 4000));
  }
  const verdicts = (body.console ?? '').split('\n').filter((l) => /VERDICT/.test(l));
  if (verdicts.length) {
    console.log('\n--- verdicts ---');
    for (const v of verdicts) console.log(v);
  }
} finally {
  await browser.close();
}
