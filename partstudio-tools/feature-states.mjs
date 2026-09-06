// feature-states.mjs — report every feature's regeneration state at one configuration.
//
//   MODEL=deskware/topPlateEnd CONFIG='{"endStyle":"ROUNDED"}' node feature-states.mjs
//
// build.mjs reports states at the studio's defaults only, so a feature that regenerates there and
// fails at some other configuration shows up in the checks as a body that is quietly missing its
// last few operations. The features endpoint takes a configuration, which this asks it for.
import { openSession, apiGet, listElements, DID, WID, configurationString } from './lib.mjs';

const MODEL = process.env.MODEL;
if (!MODEL) throw new Error('MODEL=<models/... path without extension> is required');
const { model } = await import(`./models/${MODEL}.mjs`);
const config = JSON.parse(process.env.CONFIG ?? '{}');

const { browser, page } = await openSession();
const eid = process.env.PS_EID ?? (await listElements(page)).find((e) => e.name === model.name)?.id;
if (!eid) throw new Error(`no tab named "${model.name}"`);

const query = Object.keys(config).length ? `?configuration=${encodeURIComponent(configurationString(config))}` : '';
const res = await apiGet(page, `/api/v14/partstudios/d/${DID}/w/${WID}/e/${eid}/features${query}`);
if (res.status !== 200) throw new Error(`features: ${res.status} ${JSON.stringify(res.body).slice(0, 400)}`);

console.log(`${model.name} (${eid}) at ${JSON.stringify(config)}`);
for (const f of res.body.features ?? []) {
  const state = res.body.featureStates?.[f.featureId] ?? {};
  const notices = (state.featureNotices ?? []).map((n) => `${n.level ?? ''} ${n.message ?? n.messageId ?? ''}`.trim()).join(' | ');
  const flag = state.featureStatus === 'OK' ? '    ' : '>>> ';
  console.log(`${flag}${(state.featureStatus ?? '?').padEnd(8)} ${f.name.padEnd(30)} ${state.inactive ? '(inactive) ' : ''}${notices}`);
}
await browser.close();
