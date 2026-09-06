// commit-tab.mjs — make an EDITOR commit of a Feature Studio, the way a person does, and print
// the same-document import lines afterwards.
//
// The API push (push.mjs) stores bytes; it does not run the editor's commit step, and that step
// is what rewrites a same-document `import(path : "<tab id>", version : "...")` to a version
// Onshape can link. A tab pushed with any other version compiles for feature specs but cannot be
// loaded by the FeatureScript evaluation endpoint ("<eid>@<mv> not found"). This appends one
// newline to the source in Ace, clicks Commit, waits, and reads the stored source back so the
// rewritten import line can be copied into the local file.
//
//   OS_DID=.. OS_WID=.. FS_EID=<feature studio> node commit-tab.mjs
import { openSession, apiGet, DID, WID, UTILS_EID, docUrl } from './lib.mjs';

const EID = process.env.FS_EID ?? UTILS_EID;
const WAIT_MS = Number(process.env.WAIT_MS ?? 25_000);

const { browser, page } = await openSession();
try {
  await page.setViewportSize({ width: 1920, height: 1200 });
  await page.goto(docUrl(EID), { waitUntil: 'domcontentloaded' });
  await page.waitForTimeout(WAIT_MS);

  const dirtied = await page.evaluate(() => {
    const el = document.querySelector('.ace_editor');
    const editor = el?.env?.editor;
    if (!editor) return false;
    const session = editor.getSession();
    const lastRow = session.getLength() - 1;
    session.insert({ row: lastRow, column: session.getLine(lastRow).length }, '\n');
    return true;
  });
  console.log(`editor edited: ${dirtied}`);
  await page.waitForTimeout(2000);

  const clicked = await page.evaluate(() => {
    const candidates = [...document.querySelectorAll('button, [role="button"], div, span')]
      .filter((el) => el.childElementCount === 0 && (el.textContent ?? '').trim() === 'Commit');
    const target = candidates.map((el) => el.closest('button') ?? el).find(Boolean);
    if (!target) return false;
    target.click();
    return true;
  });
  console.log(`commit clicked: ${clicked}`);
  await page.waitForTimeout(12_000);

  const fs = await apiGet(page, `/api/v14/featurestudios/d/${DID}/w/${WID}/e/${EID}`);
  const lines = String(fs.body?.contents ?? '').split('\n');
  console.log(`stored source: ${lines.length} lines`);
  for (const line of lines) {
    if (/^import\(path : "[0-9a-f]{24}"/.test(line)) console.log(`  ${line}`);
  }
  const els = await apiGet(page, `/api/v14/documents/d/${DID}/w/${WID}/elements?elementId=${EID}`);
  console.log(`element microversion now ${els.body?.[0]?.microversionId}`);
} finally {
  await browser.close();
}
