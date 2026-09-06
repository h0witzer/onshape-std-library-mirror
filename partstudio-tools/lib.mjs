// lib.mjs — the Part Studio builders' entry to Onshape.
//
// Session machinery is shared with `drawing-tools/lib.mjs` (Playwright, session cookie, no API
// key, nothing metered) exactly as `profiler-tools/lib.mjs` shares it. This file adds the calls a
// configurable Part Studio is built from: create a tab, add and delete features, read feature
// states, write the configuration inputs, evaluate FeatureScript against the studio, and read
// mass properties at a chosen configuration.
export { openSession, apiGet, apiPost } from '../drawing-tools/lib.mjs';
import { apiGet, apiPost } from '../drawing-tools/lib.mjs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';

const HERE = dirname(fileURLToPath(import.meta.url));
export const OUT_DIR = join(HERE, 'out');

// The Deskware port document (owner, 2026-09-05) is the default. OS_DID / OS_WID point the same
// tooling at any other document.
export const DID = process.env.OS_DID ?? 'd09e75d5b9534b801a533938';
export const WID = process.env.OS_WID ?? 'fa336e4768970e8b13c6e96e';

export const docUrl = (eid) => `https://cad.onshape.com/documents/${DID}/w/${WID}/e/${eid}`;

const xsrfHeader = () => {
  const raw = document.cookie.split('; ').find((c) => c.startsWith('XSRF-TOKEN=')) ?? '';
  return raw.slice(raw.indexOf('=') + 1);
};

/** DELETE with the CSRF header, the same way `apiPost` sends one. */
export const apiDelete = (page, path) => page.evaluate(async (p) => {
  const raw = document.cookie.split('; ').find((c) => c.startsWith('XSRF-TOKEN=')) ?? '';
  const r = await fetch(p, {
    method: 'DELETE',
    credentials: 'same-origin',
    headers: { accept: 'application/json', 'x-xsrf-token': raw.slice(raw.indexOf('=') + 1) },
  });
  const text = await r.text();
  let body = null;
  try { body = JSON.parse(text); } catch { body = text; }
  return { status: r.status, body };
}, path);

/** The document's tabs: [{ id, name, elementType }]. */
export async function listElements(page) {
  const res = await apiGet(page, `/api/v14/documents/d/${DID}/w/${WID}/elements?withThumbnails=false`);
  if (res.status !== 200) throw new Error(`elements: ${res.status}`);
  return res.body;
}

/** Create an empty Part Studio tab and return its element id. */
export async function createPartStudio(page, name) {
  const res = await apiPost(page, `/api/v14/partstudios/d/${DID}/w/${WID}`, { name });
  if (!res.body?.id) throw new Error(`create Part Studio: ${res.status} ${JSON.stringify(res.body).slice(0, 300)}`);
  return res.body.id;
}

/** Find a Part Studio tab by name, or create it. Returns { eid, created }. */
export async function findOrCreatePartStudio(page, name) {
  const existing = (await listElements(page)).find((e) => e.elementType === 'PARTSTUDIO' && e.name === name);
  if (existing) return { eid: existing.id, created: false };
  return { eid: await createPartStudio(page, name), created: true };
}

const featuresPath = (eid) => `/api/v14/partstudios/d/${DID}/w/${WID}/e/${eid}/features`;

/** The feature list response: { features, featureStates, ... }. */
export async function getFeatures(page, eid) {
  const res = await apiGet(page, featuresPath(eid));
  if (res.status !== 200) throw new Error(`features: ${res.status} ${JSON.stringify(res.body).slice(0, 300)}`);
  return res.body;
}

/**
 * Add one feature. Returns { status, featureId, feature, body }.
 *
 * The server may hand back a different featureId than the one sent; every later query has to use
 * the returned one, so callers must read it from here rather than from what they sent.
 */
export async function addFeature(page, eid, feature) {
  const res = await apiPost(page, featuresPath(eid), { btType: 'BTFeatureDefinitionCall-1406', feature });
  return { status: res.status, featureId: res.body?.feature?.featureId ?? null, feature: res.body?.feature ?? null, body: res.body };
}

/** Replace an existing feature's definition. */
export async function updateFeature(page, eid, featureId, feature) {
  const res = await apiPost(page, `${featuresPath(eid)}/featureid/${encodeURIComponent(featureId)}`,
    { btType: 'BTFeatureDefinitionCall-1406', feature: { ...feature, featureId } });
  return { status: res.status, body: res.body };
}

export async function deleteFeature(page, eid, featureId) {
  return apiDelete(page, `${featuresPath(eid)}/featureid/${encodeURIComponent(featureId)}`);
}

/** Delete every user feature in the studio, leaving the default planes and origin. */
export async function clearFeatures(page, eid) {
  const list = await getFeatures(page, eid);
  const user = (list.features ?? []).filter((f) => f.featureType !== 'defaultPlane' && f.featureType !== 'origin');
  // Delete from the end so no feature is removed while a later one still references it.
  for (const f of user.reverse()) {
    const res = await deleteFeature(page, eid, f.featureId);
    if (res.status >= 300) console.log(`  delete ${f.featureId} (${f.name}): ${res.status}`);
  }
  return user.length;
}

/** { featureId: { name, featureType, state, message } } read from the feature list. */
export async function featureStates(page, eid) {
  const list = await getFeatures(page, eid);
  const out = {};
  for (const f of list.features ?? []) {
    const st = list.featureStates?.[f.featureId];
    out[f.featureId] = { name: f.name, featureType: f.featureType, state: st?.featureStatus ?? '?', message: st?.inactive ? 'inactive' : '' };
  }
  return out;
}

const configPath = (eid) => `/api/v14/elements/d/${DID}/w/${WID}/e/${eid}/configuration`;

export async function getConfiguration(page, eid) {
  const res = await apiGet(page, configPath(eid));
  if (res.status !== 200) throw new Error(`configuration: ${res.status}`);
  return res.body;
}

/**
 * Configuration input declarations, in the form the model files use.
 *   quantityInput('sideDepth', 'Side depth', 15, [5, 60])   millimetres
 *   booleanInput('half', 'Half connector', false)
 */
export const quantityInput = (id, name, defaultMm, [minMm, maxMm]) => ({
  btType: 'BTMConfigurationParameterQuantity-1826',
  parameterId: id,
  parameterName: name,
  quantityType: 'LENGTH',
  rangeAndDefault: { btType: 'BTQuantityRange-181', defaultValue: defaultMm, minValue: minMm, maxValue: maxMm, units: 'millimeter' },
});
/** An angle input, in degrees. A check passes one as a string: `{ flankAngle: '45+degree' }`. */
export const angleInput = (id, name, defaultDegrees, [minDegrees, maxDegrees]) => ({
  btType: 'BTMConfigurationParameterQuantity-1826',
  parameterId: id,
  parameterName: name,
  quantityType: 'ANGLE',
  rangeAndDefault: { btType: 'BTQuantityRange-181', defaultValue: defaultDegrees, minValue: minDegrees, maxValue: maxDegrees, units: 'degree' },
});
/** A unitless integer input (a tile count, say). */
export const integerInput = (id, name, defaultValue, [min, max]) => ({
  btType: 'BTMConfigurationParameterQuantity-1826',
  parameterId: id,
  parameterName: name,
  quantityType: 'INTEGER',
  rangeAndDefault: { btType: 'BTQuantityRange-181', defaultValue, minValue: min, maxValue: max, units: '' },
});
export const booleanInput = (id, name, defaultValue) => ({
  btType: 'BTMConfigurationParameterBoolean-2550', parameterId: id, parameterName: name, defaultValue,
});
export const enumInput = (id, name, options, defaultValue) => ({
  btType: 'BTMConfigurationParameterEnum-105',
  parameterId: id,
  parameterName: name,
  enumName: `${id}_conf`,
  defaultValue,
  options: options.map((o) => ({ btType: 'BTMEnumOption-592', option: o.id, optionName: o.name })),
});

/** The current-value entry that pairs with each declaration, at its default. */
const currentValueFor = (p) => {
  if (p.btType === 'BTMConfigurationParameterBoolean-2550') return { btType: 'BTMParameterBoolean-144', parameterId: p.parameterId, value: p.defaultValue };
  if (p.btType === 'BTMConfigurationParameterEnum-105') return { btType: 'BTMParameterEnum-145', parameterId: p.parameterId, enumName: p.enumName, value: p.defaultValue };
  return { btType: 'BTMParameterQuantity-147', parameterId: p.parameterId, isInteger: false, value: 0, units: '', expression: `${p.rangeAndDefault.defaultValue} ${p.rangeAndDefault.units}` };
};

/** Replace the studio's configuration inputs with `parameters`. */
export async function setConfiguration(page, eid, parameters) {
  const res = await apiPost(page, configPath(eid), {
    btType: 'BTConfigurationUpdateCall-2933',
    configurationParameters: parameters,
    currentConfiguration: parameters.map(currentValueFor),
  });
  return { status: res.status, body: res.body };
}

/**
 * Encode a configuration for the `configuration=` query parameter.
 *   configurationString({ sideDepth: 15, half: true, boardWidth: '3' })
 * Numbers are millimetres; booleans and enum ids pass through; an integer input's value is given
 * as a STRING so it is not taken for a length.
 */
export function configurationString(values) {
  return Object.entries(values)
    .map(([k, v]) => `${k}=${typeof v === 'number' ? `${v / 1000}+meter` : String(v)}`)
    .join(';');
}

/**
 * Run a FeatureScript function against the studio (the evaluation endpoint - no watcher, the
 * studio is not modified). `script` is ONE bare function expression taking (context, queries).
 * Returns { status, result, console, notices }.
 */
export async function evalFeatureScript(page, eid, script, { configuration = null } = {}) {
  const query = configuration ? `?configuration=${encodeURIComponent(configurationString(configuration))}` : '';
  const res = await apiPost(page, `/api/v14/partstudios/d/${DID}/w/${WID}/e/${eid}/featurescript${query}`, { script, queries: {} });
  return { status: res.status, result: res.body?.result ?? null, console: res.body?.console ?? '', notices: res.body?.notices ?? [] };
}

/** Per-body mass properties at a configuration: { partId: { volumeMm3, centroidMm } }. */
export async function massProperties(page, eid, { configuration = null } = {}) {
  const query = configuration ? `&configuration=${encodeURIComponent(configurationString(configuration))}` : '';
  const res = await apiGet(page, `/api/v14/partstudios/d/${DID}/w/${WID}/e/${eid}/massproperties?massAsGroup=false${query}`);
  const out = {};
  for (const [id, b] of Object.entries(res.body?.bodies ?? {})) {
    out[id] = { volumeMm3: b.volume[0] * 1e9, centroidMm: b.centroid.slice(0, 3).map((v) => v * 1000) };
  }
  return { status: res.status, bodies: out };
}

export async function partsList(page, eid) {
  const res = await apiGet(page, `/api/v14/parts/d/${DID}/w/${WID}/e/${eid}?withThumbnails=false`);
  return res.body ?? [];
}

/** A part's bounding box in millimetres: { min: [x, y, z], max: [x, y, z] }, or null. */
export async function partBoundingBox(page, eid, partId) {
  const res = await apiGet(page, `/api/v14/parts/d/${DID}/w/${WID}/e/${eid}/partid/${encodeURIComponent(partId)}/boundingboxes`);
  const b = res.body;
  if (res.status !== 200 || !b || b.lowX === undefined) return null;
  return { min: [b.lowX, b.lowY, b.lowZ].map((v) => v * 1000), max: [b.highX, b.highY, b.highZ].map((v) => v * 1000) };
}

/**
 * Rename a part. The metadata endpoint wants the part item's own href and the id of its Name
 * property, both of which come from reading the studio's metadata first.
 */
export async function setPartName(page, eid, partId, name) {
  // Part items live under the element's `/p` listing; the element endpoint itself lists none.
  const meta = await apiGet(page, `/api/v14/metadata/d/${DID}/w/${WID}/e/${eid}/p?includeComputedProperties=false`);
  const item = (meta.body?.items ?? []).find((it) => it.partId === partId);
  const nameProperty = (item?.properties ?? []).find((p) => p.name === 'Name');
  if (!item || !nameProperty) return { status: 0, body: `no metadata item for part ${partId}` };
  // The href goes back exactly as listed, host and configuration query included; a trimmed one is refused.
  return apiPost(page, `/api/v14/metadata/d/${DID}/w/${WID}/e/${eid}`, {
    items: [{ href: item.href, properties: [{ propertyId: nameProperty.propertyId, value: name }] }],
  });
}
