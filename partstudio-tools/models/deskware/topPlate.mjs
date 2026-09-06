// topPlate.mjs — the Deskware core Top Plate as a configurable Part Studio.
//
// Source: QuackWorks `Deskware/Deskware_Main.scad`, module topPlateBuilderPath with arc = 0. A
// twelve-sided profile swept along a straight path, which is an extrude of that profile: a 6 mm
// 45-degree chamfer up from the bottom face, a short vertical side, a 2 mm 45-degree chamfer in to
// the top, a narrow lip, and a recess sunk into the top between the lips. Because the profile is
// swept, the recess runs the full width and is open at both ends; the end plates close it.
//
// Two pockets in the bottom face take the tabs that stand up from the riser and the baseplate.
// Their tool is the SCAD's own TopPlateTab delete tool: a cuboid grown by the clearance on every
// side and chamfered on its top face and its four vertical edges, but not at its mouth.
//
// Inputs mirror the SCAD customizer's Core Section Dimensions and Top Plate sections. Deskware's
// fixed numbers stay literal: the plate is 8.5 mm thick before the recess is added to it, sits
// 14.5 mm deeper than the core section, and loses a clearance off each end of its width.
import { SketchBuilder } from '../../sketch.mjs';
import { extrude, chamfer, translateBodies, booleanBodies, queryVariable, q } from '../../features.mjs';
import { quantityInput } from '../../lib.mjs';

const DEFAULTS = { coreSectionWidth: 196, coreSectionDepth: 196.5, topPlateRecess: 1, topPlateLipWidth: 0.5 };

// Deskware constants (Deskware_Main.scad, hidden section).
const CLEARANCE = 0.15;
const PLATE_THICKNESS = 8.5; // Top_Plate_Thickness, before the recess is added on top of it
const BOTTOM_CHAMFER = 6; // Top_Bot_Plates_Interface_Chamfer * 2
const TOP_CHAMFER = 2; // topChamfer
// Top_Plate_Depth = (Core_Section_Depth + 10.5) + Top_Bot_Plates_Interface_Chamfer*2 - Top_Plate_Clearance*2
const DEPTH_OVER_CORE = 10.5 + 6 - 2;
const TAB_WIDTH = 3;
const TAB_ACROSS = 20;
const TAB_HEIGHT = 4;
const TAB_FROM_END = 6;
const TAB_CHAMFER = 0.5;
const POCKET_DEPTH = TAB_HEIGHT + CLEARANCE;

const WIDTH = `#coreSectionWidth - ${2 * CLEARANCE} mm`;
const DEPTH = `#coreSectionDepth + ${DEPTH_OVER_CORE} mm`;
const HEIGHT = `${PLATE_THICKNESS} mm + #topPlateRecess`;
// The vertical section between the two chamfers: what is left of the height once both are taken off.
const MIDDLE = `#topPlateRecess + ${PLATE_THICKNESS - BOTTOM_CHAMFER - TOP_CHAMFER} mm`;

const nominal = {
  width: DEFAULTS.coreSectionWidth - 2 * CLEARANCE,
  depth: DEFAULTS.coreSectionDepth + DEPTH_OVER_CORE,
  height: PLATE_THICKNESS + DEFAULTS.topPlateRecess,
  middle: DEFAULTS.topPlateRecess + PLATE_THICKNESS - BOTTOM_CHAMFER - TOP_CHAMFER,
  recess: DEFAULTS.topPlateRecess,
  lip: DEFAULTS.topPlateLipWidth,
};

/**
 * The swept profile, on the Right plane so that its own x runs along the plate's depth and its y
 * up. Traced clockwise from the bottom front corner, up the front chamfer and over the top.
 */
function profileSketch() {
  const sketch = new SketchBuilder({ name: 'Plate profile', plane: 'Right' });
  const { depth, middle, recess, lip } = nominal;
  const bottomDiagonal = `(${BOTTOM_CHAMFER} mm)*sqrt(2)`;
  const topDiagonal = `(${TOP_CHAMFER} mm)*sqrt(2)`;
  const floorWidth = `(${DEPTH}) - ${2 * TOP_CHAMFER} mm - 2*#topPlateLipWidth`;
  sketch.loop('profile', {
    start: [-depth / 2 + BOTTOM_CHAMFER, 0], heading: 135,
    anchor: { x: `(${DEPTH})/2 - ${BOTTOM_CHAMFER} mm` },
  }).run([
    ['move', BOTTOM_CHAMFER * Math.SQRT2, bottomDiagonal],
    ['right', 45], ['move', middle, MIDDLE],
    ['right', 45], ['move', TOP_CHAMFER * Math.SQRT2, topDiagonal],
    ['right', 45], ['move', lip, '#topPlateLipWidth'],
    ['right', 90], ['move', recess, '#topPlateRecess'],
    ['left', 90], ['move', depth - 2 * TOP_CHAMFER - 2 * lip, floorWidth],
    ['left', 90], ['move', recess, '#topPlateRecess'],
    ['right', 90], ['move', lip, '#topPlateLipWidth'],
    ['right', 45], ['move', TOP_CHAMFER * Math.SQRT2, topDiagonal],
    ['right', 45], ['move', middle, MIDDLE],
    ['right', 45], ['move', BOTTOM_CHAMFER * Math.SQRT2, bottomDiagonal],
    ['right', 45], ['move', depth - 2 * BOTTOM_CHAMFER, `(${DEPTH}) - ${2 * BOTTOM_CHAMFER} mm`],
  ]).close();
  return sketch;
}

/**
 * The two tab-pocket tools as one sketch on the Top plane, each a clearance larger than the tab all
 * round, centred TAB_FROM_END plus half a tab in from its end of the plate.
 */
function tabToolSketch() {
  const sketch = new SketchBuilder({ name: 'Tab pocket tools', plane: 'Top' });
  const across = TAB_WIDTH + 2 * CLEARANCE;
  const along = TAB_ACROSS + 2 * CLEARANCE;
  const centre = nominal.width / 2 - (TAB_FROM_END + TAB_WIDTH / 2);
  const centreExpr = `(${WIDTH})/2 - ${TAB_FROM_END + TAB_WIDTH / 2} mm`;
  for (const [id, sign] of [['tabRight', 1], ['tabLeft', -1]]) {
    sketch.rectangle(id, {
      center: [sign * centre, 0], size: [across, along],
      exprs: { cx: sign > 0 ? centreExpr : `-(${centreExpr})`, cy: '0 mm', w: `${across} mm`, h: `${along} mm` },
    });
  }
  return sketch;
}

// OpenSCAD renders of topPlateBuilderPath (snapshot 2026.09.03, --enable=roof). The SCAD sinks its
// tab tool 0.01 mm below the bottom face to avoid a coincident face, which leaves its pockets 4.14
// deep; this studio cuts the design depth of 4.15, about 1.3 mm3 more.
const REFERENCE = {
  defaults: { volume: 343599.046, size: [195.7, 211, 9.5] },
  width280: { volume: 491313.046, size: [279.7, 211, 9.5] },
  depth280: { volume: 483328.846, size: [195.7, 295, 9.5] },
  recess3: { volume: 345556.046, size: [195.7, 211, 11.5] },
  lip2: { volume: 344186.146, size: [195.7, 211, 9.5] },
};

const near = (a, b, tol) => Math.abs(a - b) <= tol;
const expectPlate = (ref) => (bodies) => {
  const results = [{ name: 'one solid body', ok: bodies.length === 1, detail: `${bodies.length} found` }];
  const body = bodies[0];
  if (!body) return results;
  const size = body.max.map((v, i) => v - body.min[i]);
  results.push({
    name: 'size',
    ok: size.every((v, i) => near(v, ref.size[i], 0.02)) && near(body.min[2], 0, 0.02),
    detail: `${size.map((v) => v.toFixed(3)).join(' x ')} from z = ${body.min[2].toFixed(3)}`,
  });
  const err = (body.volume - ref.volume) / ref.volume;
  results.push({
    name: 'volume against OpenSCAD',
    ok: Math.abs(err) < 0.002,
    detail: `${body.volume.toFixed(3)} mm3 vs ${ref.volume} (${(err * 100).toFixed(3)}%)`,
  });
  return results;
};

/** The OpenSCAD render of the straight top plate with the given customizer overrides. */
function scad(assignments) {
  return {
    include: 'Deskware/Deskware_Main.scad',
    assignments: { Show_Plate: 99, MakerWorld_Render_Mode: true, ...assignments },
    call: 'topPlateBuilderPath(depth = Top_Plate_Depth, width = Core_Section_Width, totalHeight = Top_Plate_Thickness + topLipHeight, bottomChamfer = Top_Bot_Plates_Interface_Chamfer*2, topChamfer = topChamfer, topInset = topLipWidth, topRecess = topLipHeight, anchor=BOT);',
  };
}

export const model = {
  name: 'Top Plate',
  configuration: [
    quantityInput('coreSectionWidth', 'Core section width', DEFAULTS.coreSectionWidth, [112, 952]),
    quantityInput('coreSectionDepth', 'Core section depth', DEFAULTS.coreSectionDepth, [112.5, 840.5]),
    quantityInput('topPlateRecess', 'Top plate recess', DEFAULTS.topPlateRecess, [0.1, 20]),
    quantityInput('topPlateLipWidth', 'Top plate lip width', DEFAULTS.topPlateLipWidth, [0.1, 10]),
  ],
  steps: [
    { key: 'profile', make: () => profileSketch().build() },
    { key: 'body', make: (ids) => extrude({ name: 'Plate body', regions: q.sketchRegions(ids.profile), depth: WIDTH, symmetric: true }) },
    { key: 'tabTools', make: () => tabToolSketch().build() },
    { key: 'tabToolBodies', make: (ids) => extrude({ name: 'Tab pocket tool bodies', regions: q.sketchRegions(ids.tabTools), depth: `${POCKET_DEPTH} mm`, symmetric: true }) },
    // TopPlateTab's delete tool is chamfered on every edge but its base: here the top cap's edges
    // and the four running up the sides. The mouth stays sharp, so the pocket opens at full size.
    {
      key: 'tabToolEdges',
      make: (ids) => queryVariable({
        name: 'tabToolEdges', description: 'Every edge of the tab tools but their mouths',
        query: `query=qUnion([qCoincidesWithPlane(qCreatedBy(makeId("${ids.tabToolBodies}"), EntityType.EDGE), plane(vector(0, 0, ${POCKET_DEPTH / 2}) * millimeter, vector(0, 0, 1))), qParallelEdges(qCreatedBy(makeId("${ids.tabToolBodies}"), EntityType.EDGE), vector(0, 0, 1))]);`,
      }),
    },
    { key: 'tabToolChamfer', make: () => chamfer({ name: 'Tab pocket tool chamfer', edges: q.variable('tabToolEdges'), width: `${TAB_CHAMFER} mm` }) },
    { key: 'tabToolPlace', make: (ids) => translateBodies({ name: 'Seat tab tools in bottom face', bodies: q.bodiesOf(ids.tabToolBodies), dz: `${POCKET_DEPTH / 2} mm` }) },
    { key: 'tabPockets', make: (ids) => booleanBodies({ name: 'Tab pockets', operation: 'SUBTRACTION', tools: q.bodiesOf(ids.tabToolBodies), targets: q.bodiesOf(ids.body) }) },
  ],
  partName: () => 'Top Plate',
  checks: [
    { label: 'defaults', configuration: null, expect: expectPlate(REFERENCE.defaults), scad: scad({}) },
    { label: 'coreSectionWidth 280', configuration: { coreSectionWidth: 280 }, expect: expectPlate(REFERENCE.width280), scad: scad({ Core_Section_Width: 280 }) },
    { label: 'coreSectionDepth 280.5', configuration: { coreSectionDepth: 280.5 }, expect: expectPlate(REFERENCE.depth280), scad: scad({ Core_Section_Depth: 280.5 }) },
    { label: 'topPlateRecess 3', configuration: { topPlateRecess: 3 }, expect: expectPlate(REFERENCE.recess3), scad: scad({ Top_Plate_Recess: 3 }) },
    { label: 'topPlateLipWidth 2', configuration: { topPlateLipWidth: 2 }, expect: expectPlate(REFERENCE.lip2), scad: scad({ Top_Plate_Lip_Width: 2 }) },
  ],
};
