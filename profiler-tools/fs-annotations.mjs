// fs-annotations.mjs — every compile error and warning in a Feature Studio, with line numbers,
// read from the Ace editor's own annotation list.
//
// The gutter only paints markers for lines scrolled into view and the notices panel has to be
// opened by a click whose position moves with the layout, so both under-report. Ace keeps the
// full list on the session, and the editor instance hangs off the `.ace_editor` element as
// `env.editor`; reading it needs no scrolling and no clicking. A screenshot lands in out/ as
// well, for when the list is empty and the eye has to settle it.
//
//   OS_DID=.. OS_WID=.. FS_EID=<feature studio> node fs-annotations.mjs
import { mkdir } from 'node:fs/promises';
import { join } from 'node:path';
import { openSession, openNoticePane, OUT_DIR, UTILS_EID, docUrl } from './lib.mjs';

const EID = process.env.FS_EID ?? UTILS_EID;
const WAIT_MS = Number(process.env.WAIT_MS ?? 25_000);

const { browser, page } = await openSession();
try {
  await mkdir(OUT_DIR, { recursive: true });
  await page.setViewportSize({ width: 1920, height: 1200 });
  await page.goto(docUrl(EID), { waitUntil: 'domcontentloaded' });
  await page.waitForTimeout(WAIT_MS);

  const annotations = await page.evaluate(() => {
    const editors = [...document.querySelectorAll('.ace_editor')];
    const out = [];
    for (const el of editors) {
      const editor = el.env?.editor;
      if (!editor) continue;
      const session = editor.getSession();
      for (const a of session.getAnnotations() ?? []) {
        out.push({ row: a.row + 1, column: a.column, type: a.type, text: String(a.text ?? '').slice(0, 400) });
      }
    }
    return { editors: editors.length, annotations: out };
  });

  console.log(`${annotations.editors} editor(s); ${annotations.annotations.length} annotation(s) on ${EID}:`);
  for (const a of annotations.annotations) {
    console.log(`  line ${String(a.row).padStart(4)}:${String(a.column).padEnd(3)} ${a.type.padEnd(7)} ${a.text}`);
  }

  // The FeatureScript notices pane lists precondition-analysis failures that never reach the Ace
  // annotations. Open it through the toggle button the library already knows and print its lines.
  const paneOpened = await openNoticePane(page);
  await page.waitForTimeout(4000);
  const paneLines = await page.evaluate(() => {
    const lines = (document.body.innerText ?? '').split('\n').map((l) => l.trim()).filter(Boolean);
    const start = lines.findIndex((l) => /^FeatureScript notices$/i.test(l));
    return start >= 0 ? lines.slice(start, start + 80) : [];
  });
  console.log(`notices pane ${paneOpened ? 'opened' : 'NOT found'}; ${paneLines.length} line(s):`);
  for (const line of paneLines) console.log(`  ${line}`);

  const shot = join(OUT_DIR, `annotations-${EID}.png`);
  await page.screenshot({ path: shot, fullPage: false });
  console.log(`screenshot: ${shot}`);
} finally {
  await browser.close();
}
