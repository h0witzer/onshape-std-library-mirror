// build.mjs — build a configurable Part Studio from a model file, then check it.
//
//   MODEL=deskware/hokConnector node build.mjs            create or reuse the tab named by the model
//   MODEL=deskware/hokConnector FRESH=1 node build.mjs    delete the tab's features first
//   MODEL=deskware/hokConnector PS_EID=<eid> node build.mjs
//   MODEL=deskware/hokConnector CHECK_ONLY=1 node build.mjs    measure an already built studio
//
// Selections are FeatureScript query strings. Where one is worth reading in the UI, a model gives
// it a `queryVariable` step and the features that use it select `q.variable(name)`; see the note
// on `queryVariable` in features.mjs for why a named query beats freezing deterministic ids.
//
// A model exports `model = { name, configuration, steps, checks }`. Steps run in order; each
// `make(ids)` receives the featureIds Onshape returned for every earlier step, keyed by step name,
// because the server may rename a feature on insert and every query must use the id it chose.
// Checks evaluate the studio at a configuration through the FeatureScript endpoint (no watcher,
// nothing modified) and compare the bodies found against the model's expectations.
import { mkdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { renderScad, mergeCoplanar, compareFaces, describeFace, dropFacetRuns, openscadAvailable, OPENSCAD } from './reference.mjs';
import {
  openSession, docUrl, OUT_DIR, listElements, findOrCreatePartStudio, clearFeatures, addFeature, featureStates, getFeatures,
  setConfiguration, getConfiguration, evalFeatureScript, partsList, partBoundingBox, setPartName,
} from './lib.mjs';

const MODEL = process.env.MODEL;
if (!MODEL) throw new Error('MODEL=<models/... path without extension> is required');
const { model } = await import(`./models/${MODEL}.mjs`);
const FRESH = process.env.FRESH === '1';
const CHECK_ONLY = process.env.CHECK_ONLY === '1';

/** Solid bodies with volume (mm^3) and bounding box (mm), for every check. */
const MEASURE = `function(context is Context, queries)
{
    const solids = evaluateQuery(context, qBodyType(qEverything(EntityType.BODY), BodyType.SOLID));
    var report = [];
    for (var body in solids)
    {
        const bounds = evBox3d(context, { "topology" : body });
        report = append(report, {
                    "volume" : evVolume(context, { "entities" : body }) / (millimeter * millimeter * millimeter),
                    "min" : [bounds.minCorner[0] / millimeter, bounds.minCorner[1] / millimeter, bounds.minCorner[2] / millimeter],
                    "max" : [bounds.maxCorner[0] / millimeter, bounds.maxCorner[1] / millimeter, bounds.maxCorner[2] / millimeter]
                });
    }
    return report;
}`;

/** Every face of every solid: [nx, ny, nz, offset, area, min..., max...] in mm, or "curved". */
const FACES = `function(context is Context, queries)
{
    var report = [];
    for (var face in evaluateQuery(context, qOwnedByBody(qBodyType(qEverything(EntityType.BODY), BodyType.SOLID), EntityType.FACE)))
    {
        var facePlane = undefined;
        try { facePlane = evPlane(context, { "face" : face }); }
        if (facePlane == undefined)
        {
            report = append(report, "curved");
            continue;
        }
        const bounds = evBox3d(context, { "topology" : face });
        report = append(report, [facePlane.normal[0], facePlane.normal[1], facePlane.normal[2],
                    dot(facePlane.normal, facePlane.origin) / millimeter,
                    evArea(context, { "entities" : face }) / (millimeter * millimeter),
                    bounds.minCorner[0] / millimeter, bounds.minCorner[1] / millimeter, bounds.minCorner[2] / millimeter,
                    bounds.maxCorner[0] / millimeter, bounds.maxCorner[1] / millimeter, bounds.maxCorner[2] / millimeter]);
    }
    return report;
}`;

/** Turn the evaluation endpoint's BTFSValue tree into plain JavaScript values. */
export function decodeValue(node) {
  if (node === null || node === undefined || typeof node !== 'object') return node;
  const type = node.btType ?? '';
  if (type.includes('Array')) return (node.value ?? []).map(decodeValue);
  if (type.includes('Map')) {
    const out = {};
    for (const entry of node.value ?? []) out[decodeValue(entry.key)] = decodeValue(entry.value);
    return out;
  }
  if ('value' in node) return decodeValue(node.value);
  return node;
}

const { browser, page } = await openSession();
try {
  const { eid, created } = process.env.PS_EID ? { eid: process.env.PS_EID, created: false } : await findOrCreatePartStudio(page, model.name);
  console.log(`${created ? 'created' : 'using'} tab ${eid}  ${docUrl(eid)}`);
  await page.goto(docUrl(eid), { waitUntil: 'domcontentloaded' });
  await page.waitForTimeout(5000);

  const ids = {};
  const report = { model: MODEL, eid, steps: [], checks: [] };

  // Other tabs a model derives from: `references = { key: 'Tab name' }` resolves to
  // { eid, microversion, namespace } for each, read fresh because the microversion moves with
  // every edit of that tab. Passed to every step as its second argument.
  const refs = {};
  for (const [key, tabName] of Object.entries(model.references ?? {})) {
    const element = (await listElements(page)).find((e) => e.name === tabName);
    if (!element) throw new Error(`reference "${tabName}" is not a tab in this document`);
    // The source's features by name, so a part query can say "the body this extrude made".
    const features = {};
    for (const f of (await getFeatures(page, element.id)).features ?? []) features[f.name] = f.featureId;
    refs[key] = { eid: element.id, microversion: element.microversionId, namespace: `e${element.id}::m${element.microversionId}`, features };
    console.log(`reference ${key}: ${refs[key].namespace}`);
  }

  if (!CHECK_ONLY) {
    if (FRESH) console.log(`cleared ${await clearFeatures(page, eid)} feature(s)`);

    const cfg = await setConfiguration(page, eid, model.configuration);
    console.log(`configuration: ${cfg.status}${cfg.status !== 200 ? ' ' + JSON.stringify(cfg.body).slice(0, 400) : ''}`);
    const back = await getConfiguration(page, eid);
    console.log(`  inputs now: ${(back.configurationParameters ?? []).map((p) => p.parameterId).join(', ')}`);

    for (const step of model.steps) {
      const featureJson = step.make(ids, refs);
      const res = await addFeature(page, eid, featureJson);
      ids[step.key] = res.featureId;
      const state = res.body?.featureState?.featureStatus ?? '';
      console.log(`  ${step.key.padEnd(16)} ${res.status}  ${res.featureId ?? '-'}  ${state}`);
      report.steps.push({ key: step.key, status: res.status, featureId: res.featureId, state });
      if (res.status !== 200 || !res.featureId) {
        console.log(`    ${JSON.stringify(res.body).slice(0, 1200)}`);
        break;
      }
      await page.waitForTimeout(800);
    }

    const states = await featureStates(page, eid);
    for (const [fid, st] of Object.entries(states)) {
      if (st.featureType === 'defaultPlane' || st.featureType === 'origin') continue;
      console.log(`  state ${st.state.padEnd(8)} ${fid}  ${st.name}`);
    }
    report.states = states;
  }

  for (const check of model.checks ?? []) {
    // A check may bring its own script (the studio is a scratch copy there, so it may cut and
    // measure freely); the default reports every solid body.
    const run = await evalFeatureScript(page, eid, check.measure ?? MEASURE, { configuration: check.configuration });
    const bodies = decodeValue(run.result);
    const entry = { label: check.label, configuration: check.configuration, status: run.status, bodies, notices: run.notices, results: [] };
    console.log(`\ncheck: ${check.label}  (${run.status})`);
    if (run.status !== 200 || !Array.isArray(bodies)) {
      console.log(`  ${JSON.stringify(run).slice(0, 800)}`);
      report.checks.push(entry);
      continue;
    }
    for (const b of bodies) {
      const size = b.max.map((v, i) => v - b.min[i]);
      console.log(`  body volume ${b.volume.toFixed(3)} mm3  size ${size.map((v) => v.toFixed(3)).join(' x ')}  min ${b.min.map((v) => v.toFixed(3)).join(', ')}`);
    }
    for (const r of check.expect(bodies)) {
      entry.results.push(r);
      console.log(`  ${r.ok ? 'PASS' : 'FAIL'}  ${r.name}  ${r.detail}`);
    }
    // Face positions against the OpenSCAD render: every planar face of the render must have a
    // counterpart in the Onshape body at the same plane and extent, and the other way round.
    if (check.scad) {
      if (!openscadAvailable()) {
        console.log(`  SKIP  faces against OpenSCAD  (${OPENSCAD} not found)`);
      } else {
        // One render per body: OpenSCAD unions everything at a file's top level, so two bodies that
        // overlap in space (the connector and its cutout tool, both on the origin) must be rendered
        // apart. A render the SCAD re-centres (the half connector moves by side1depth/2) is shifted
        // back onto the studio's frame with `translate` in millimetres.
        const minArea = check.minFaceArea ?? 1;
        let reference = [];
        for (const spec of Array.isArray(check.scad) ? check.scad : [check.scad]) {
          try {
            const rendered = renderScad(spec, { minArea });
            // A model may hand the translation over as a function, for a frame it has to ask
            // OpenSCAD's own evaluation about rather than state (scad-csg.mjs `frameShift`).
            const t = typeof spec.translate === 'function' ? spec.translate() : (spec.translate ?? [0, 0, 0]);
            for (const f of rendered.faces) {
              f.min = f.min.map((v, k) => v + t[k]);
              f.max = f.max.map((v, k) => v + t[k]);
              f.d += f.n[0] * t[0] + f.n[1] * t[1] + f.n[2] * t[2];
            }
            reference.push(...rendered.faces);
          } catch (error) {
            const r = { name: 'faces against OpenSCAD', ok: false, detail: `render failed: ${String(error.stderr ?? error.message).trim().split('\n').slice(-3).join(' | ')}` };
            entry.results.push(r);
            console.log(`  FAIL  ${r.name}  ${r.detail}`);
            reference = null;
            break;
          }
        }
        // A part swept round an axis renders its curved surfaces as rings of facets; a check that
        // names the axis has those rings taken out of the render's inventory before it is compared.
        if (reference && check.facetedAbout) reference = dropFacetRuns(reference, { axis: check.facetedAbout });
        if (reference) {
        const facesRun = await evalFeatureScript(page, eid, FACES, { configuration: check.configuration });
        const onshape = mergeCoplanar((decodeValue(facesRun.result) ?? []).filter((f) => f !== 'curved').map((f) => ({ n: f.slice(0, 3), d: f[3], area: f[4], min: f.slice(5, 8), max: f.slice(8, 11) })), { minArea: 0 });
        const cmp = compareFaces(reference, onshape, { minArea });
        // A model may DECLARE a face it means to place differently from the render, with the
        // reason. Anything else unmatched is a defect; a declared one is reported and allowed, so
        // a deliberate departure never has to be bought by loosening a tolerance for everything.
        const declared = check.knownDeviations ?? [];
        const sift = (faces) => {
          const unexplained = [];
          const excused = [];
          for (const f of faces) {
            const match = declared.find((d) => d.matches(f));
            if (match) excused.push([match, f]);
            else unexplained.push(f);
          }
          return { unexplained, excused };
        };
        const ref = sift(cmp.unmatchedReference);
        const cand = sift(cmp.unmatchedCandidate);
        const excused = [...ref.excused, ...cand.excused];
        const ok = ref.unexplained.length === 0 && cand.unexplained.length === 0;
        const r = { name: 'faces against OpenSCAD', ok, detail: `${cmp.matched.length} matched, ${cmp.extentDiffers.length} on the same plane with a different extent, ${cmp.gapArtifacts.length} sides of sliver gaps in the render, ${excused.length} declared deviations, ${ref.unexplained.length} render faces and ${cand.unexplained.length} Onshape faces with no counterpart` };
        entry.results.push(r);
        console.log(`  ${ok ? 'PASS' : 'FAIL'}  ${r.name}  ${r.detail}`);
        for (const reason of new Set(excused.map(([d]) => d.reason))) console.log(`        declared:     ${reason}`);
        for (const f of ref.unexplained.slice(0, 8)) console.log(`        render only:  ${describeFace(f)}`);
        for (const f of cand.unexplained.slice(0, 8)) console.log(`        Onshape only: ${describeFace(f)}`);
        if (process.env.SHOW_EXTENTS === '1') for (const [ref, cand] of cmp.extentDiffers.slice(0, 12)) console.log(`        extent:  render ${ref ? describeFace(ref) : '-'}\n                 Onshape ${describeFace(cand)}`);
        entry.faces = { extentDiffers: cmp.extentDiffers, declaredDeviations: excused.map(([d, f]) => ({ reason: d.reason, face: f })), unmatchedReference: ref.unexplained, unmatchedCandidate: cand.unexplained };
        }
      }
    }
    report.checks.push(entry);
  }

  // Part names: a model may export `partName(bbox) -> string | null`, judged on each body's
  // bounding box in millimetres, so the derived parts read as what they are rather than "Part 1".
  if (model.partName) {
    for (const part of await partsList(page, eid)) {
      const bb = await partBoundingBox(page, eid, part.partId);
      if (!bb) continue;
      const wanted = model.partName(bb);
      if (!wanted || wanted === part.name) continue;
      const res = await setPartName(page, eid, part.partId, wanted);
      console.log(`  part ${part.partId} "${part.name}" -> "${wanted}": ${res.status}${res.status !== 200 ? ' ' + JSON.stringify(res.body).slice(0, 300) : ''}`);
    }
  }

  mkdirSync(OUT_DIR, { recursive: true });
  const out = join(OUT_DIR, `${MODEL.replace(/[\\/]/g, '-')}.json`);
  writeFileSync(out, JSON.stringify(report, null, 2));
  console.log(`\nreport: ${out}`);
} finally {
  await browser.close();
}
