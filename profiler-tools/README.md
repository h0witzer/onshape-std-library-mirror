# profiler-tools

Drives the Onshape FeatureScript profiler and pushes source into tabs, over a logged-in browser
session. No API key, nothing metered. Full mechanism and every wrong turn:
`docs/ONSHAPE_PROFILER_SCRAPING.md`.

## The loop

```bash
# edit custom-features/solidSweepUtils.fs, then:
TAG=my-change BASELINE=after-fix node report.mjs --push
```

That single command pushes the local file into the tab, reads it back and refuses to continue
unless it matches byte for byte, opens the FeatureScript notices pane, runs
"Profile Part Studio 1", and prints:

- **what the build reported** — the test's own printlns and its VERDICT line, so a change that
  alters an ANSWER is visible, not just one that alters the clock;
- **the ranked per-function table** with call counts and a diff column against `BASELINE`.

Everything lands in `out/<TAG>.json`. Sessions are short-lived, so expect an assisted login.

## Other entry points

| command | what it does |
| --- | --- |
| `node report.mjs` | profile whatever the tab already holds |
| `node push.mjs [utils\|tester]` | push and verify, no profiling |
| `node sync.mjs` | read-only diff of tab against local file |
| `node verdict.mjs` | what Part Studio 1 contains and how its features are doing |
| `node run-tests.mjs <featureType>...` | the loop for a TEST: push the tester, re-insert the features (which forces the rebuild), profile, print the verdicts |
| `node notices.mjs` | verdicts and printlns without pushing or inserting: watch a Part Studio and read the notices pane |
| `node elements.mjs` | the document's tab inventory and its current microversion |
| `node document-status.mjs` | per-feature regen status for EVERY Part Studio in the document in one session (`ONLY=<featureType>` to show just the studios using one feature) — the after-push check, since every same-document instance rebuilds against new code at once |
| `node new-partstudio.mjs` | create an empty Part Studio tab (`NAME=...`) |
| `node new-featurestudio.mjs` | create an empty Feature Studio tab (`NAME=...`) and print every tab with its element microversion, which is what a same-document import line needs |
| `node fs-annotations.mjs` | every compile error and warning in a Feature Studio with line numbers, read from Ace's own annotation list (`FS_EID=`); no scrolling, no panel click; a screenshot lands in `out/` as well |
| `node commit-tab.mjs` | make an EDITOR commit of a Feature Studio (`FS_EID=`) so Onshape rewrites its same-document import versions to the imported tabs' current element microversions, then print those lines — the API push stores bytes and never rewrites them |
| `node insert-tests.mjs <featureType>...` | insert test features from the tester tab into a Part Studio, replacing stale copies |
| `node set-params.mjs` | change parameters on a feature ALREADY in a Part Studio (`MATCH=` its type, `SET=name=value,...`) — re-inserting to flip one toggle resets every other parameter, so two runs stop being comparable; a parameter the stored feature lacks is added, which is what a newly declared dialog toggle needs before it reads as anything but its default |
| `node solo-insert.mjs <featureType>...` | insert each one ALONE, clearing between, so the status is a per-feature verdict |
| `node status.mjs` | per-feature regen status for a Part Studio |
| `node dump-features.mjs` | a Part Studio's raw feature JSON to a file (`OUT=...`), to clone rather than guess `BTMSketch`/`BTMParameter` shapes when building a feature through the API |
| `node tweep-fixture.mjs` | build Tweep cases in a throwaway tab from own geometry and measure each (`TEMPLATE=` a dumped studio, `ONLY=` a comma list of cases, `KEEP=1` to leave the tab) |
| `node compile-errors.mjs` | opens the FeatureScript notices panel (closed by default) and lists every compile warning with its line — the Ace gutter only marks lines scrolled into view, so gutter counts alone under-report |
| `node dialog-shot.mjs` | open a feature's edit dialog and photograph it (`FEATURE=` its row name) — error entities are drawn red ONLY while the dialog is open, so a plain screenshot shows nothing |

Environment: `FS_EID`, `SOURCE`, `PS_NAME`, `PS_EID`, `TAG`, `BASELINE`, `TOP`, `WAIT_MINUTES`,
`TOOL`, `NAME`, `KEEP_LAST`, `OUT`, `MATCH`, `SET`.

**A Part Studio that is already up to date answers Monitor with silence.** Output routes into a
Feature Studio only while it watches a Part Studio, and only a REGENERATION produces any - so
watching a build that has nothing to rebuild reads as zero notice lines, which looks exactly like a
broken selector. `run-tests.mjs` re-inserts the features first for that reason: the delete is what
forces the rebuild.

**A pushed tester tab reads back as MISMATCH, and that is correct.** The tester's same-document
import carries a `version`, and Onshape REWRITES it to the tab's own latest microversion on commit —
so the read-back differs from the local file on exactly that one line, with the byte count and line
count unchanged. `sync.mjs` shows which line diverged; anything beyond line 13 of the tester is a
real mismatch.

## Reading the output

- Times are **inclusive** — a caller's total contains its callees'. Subtract for self time.
- The table's rows are per **call site**; `report.mjs` aggregates them per function.
- Profiled time runs ~30% slower than a plain regen. It is a **relative** measure and must never
  be quoted as a build time — only Onshape's own compute-time readout counts for that.

## Discovery scripts

`explore.mjs`, `probe-debug.mjs`, `capture.mjs`, `menu.mjs`, `inspect-gutter.mjs`, `expand.mjs`,
`harvest.mjs`, `find-console.mjs`, `notices.mjs`. Kept deliberately: the next time Onshape
restyles this UI, these are what find it again.
