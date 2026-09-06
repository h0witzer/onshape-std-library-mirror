// arcBaseplate.mjs — the Deskware Arc Series Baseplate as a configurable Part Studio.
//
// Source: QuackWorks `Deskware/Deskware_Main.scad`, module basePlateBuilderPath with arc != 0. The
// straight baseplate's profile swept along an arc — radius the riser's half depth plus Core_Radius,
// angle Degrees_of_Arc — with, at each end: a tab standing up into the top plate's pocket, a support
// block for the top plate's end carrying two dovetail keyways that open on the end face, and two
// HOK connector cutouts in the end face. What the arc branch does NOT have is the straight plate's
// grid pocket and openGrid board, or its back-wall cutouts; OpenSCAD's own evaluation of the module
// (scad-csg.mjs) places nothing of the kind, and the source's arc branch never asks for them.
//
// FRAME AND CONSTRUCTION are the Arc Top Plate's: the arc centre on the origin, the plate bulging
// toward +y, symmetric about x = 0; half of it built and mirrored. Everything the source attaches
// to an end cap is drawn as if that cap were the arc's midpoint — on the Right plane at y = R, the
// part lying toward -x — and turned through half the arc about the axis to reach the real cap. The
// numbers that go with each piece were read off the evaluation rather than the source, and each
// one matched: the support block's chamfered edges at R +/- 48.5 (56 less a 7.5 chamfer), its
// bottom corners 18 apart along the path, the keyways at R +/- 20 dead on the cap, the cutouts at
// R +/- 42 and 4.35 in.
//
// Inputs: Core_Section_Depth, Degrees_of_Arc and Core_Radius. Core_Section_Width only moves the
// source's anchoring, and the arc branch fixes the support at 18 by four grid units rather than
// reading Additional_Top_Plate_Support.
import { SketchBuilder } from '../../sketch.mjs';
import {
  revolve, extrude, chamfer, rotateBodies, mirrorParts, booleanBodies,
  mateConnector, derivePartStudio, amalgamate, queryVariable, q,
} from '../../features.mjs';
import { quantityInput, angleInput } from '../../lib.mjs';
import { DOVETAIL_SPACING } from './dovetail.mjs';
import { frameShift } from '../../scad-csg.mjs';

const DEFAULTS = { coreSectionDepth: 196.5, arc: 45, coreRadius: 50 };

// Deskware constants (Deskware_Main.scad, hidden section).
const CLEARANCE = 0.15;
const THICKNESS = 19; // Base_Plate_Thickness
const BOTTOM_CHAMFER = 5; // Baseplate_Bottom_Chamfer, on the inner edge only
const INTERFACE_CHAMFER = 3; // Top_Bot_Plates_Interface_Chamfer
const RESTING_SURFACE = 7.5; // Minimum_Flat_Resting_Surface
const TILE_THICKNESS = 11.5;
const TRAY_CHAMFER = THICKNESS - TILE_THICKNESS; // the 45-degree run from the shelf down to the tray
const TRAY_INSET = INTERFACE_CHAMFER + RESTING_SURFACE + TRAY_CHAMFER; // 18, inner face to tray floor
const GRID_UNIT = 28; // openGridSize
const DEPTH_OVER_CORE = 10.5; // Base_Plate_Depth over Core_Section_Depth
const RISER_DEPTH_UNDER_CORE = 7.5; // Riser_Depth = Core_Section_Depth - 7.5
const DEPTH_CLEARANCE = 18; // Grid_Min_Depth_Clearance, which still decides the cutout spacing
const TAB_WIDTH = 3;
const TAB_ACROSS = 20;
const TAB_HEIGHT = THICKNESS + 4; // height + TabProtrusionHeight
const TAB_FROM_END = 6;
const TAB_CHAMFER = 0.5;
const TAB_CENTRE_FROM_END = TAB_FROM_END + TAB_WIDTH / 2;
const SUPPORT_ALONG = 18; // along the path, in from the end cap
const SUPPORT_RADIAL = 4 * GRID_UNIT;
const HOK_INSET = 4.5;
const CUTOUT_HEIGHT = 15.2;

const DEPTH = `#coreSectionDepth + ${DEPTH_OVER_CORE} mm`;
const RADIUS = `(#coreSectionDepth - ${RISER_DEPTH_UNDER_CORE} mm)/2 + #coreRadius`;
const HALF_ARC = '#arc/2';
// HOK_Connector_Spacing_Depth: three grid units when the grid would run an even number of them
// along the depth, two when odd. The 0.0001 absorbs the metre-based evaluation of an exact ratio.
const GRID_ALONG = `floor(((${DEPTH}) - ${2 * DEPTH_CLEARANCE} mm)/(${GRID_UNIT} mm) + 0.0001)`;
const HOK_SPACING = `(((${GRID_ALONG})/2 == floor((${GRID_ALONG})/2)) ? ${3 * GRID_UNIT} mm : ${2 * GRID_UNIT} mm)`;

// A point drawn on the arc's MIDPOINT cap, said where it actually lands on the end cap: the same
// point turned through half the arc about the axis. `radial` is for a point on the cap plane
// itself (x = 0), `offset` for one standing off it.
const atCap = {
  radial: (r) => ({ x: `(${r})*sin(${HALF_ARC})`, y: `(${r})*cos(${HALF_ARC})` }),
  offset: (along, r) => ({
    x: `(${along})*cos(${HALF_ARC}) - (${r})*sin(${HALF_ARC})`,
    y: `(${along})*sin(${HALF_ARC}) + (${r})*cos(${HALF_ARC})`,
  }),
};

const nominal = (() => {
  const depth = DEFAULTS.coreSectionDepth + DEPTH_OVER_CORE;
  const radius = (DEFAULTS.coreSectionDepth - RISER_DEPTH_UNDER_CORE) / 2 + DEFAULTS.coreRadius;
  const gridAlong = Math.floor((depth - 2 * DEPTH_CLEARANCE) / GRID_UNIT + 0.0001);
  return {
    depth,
    radius,
    hokSpacing: gridAlong % 2 === 0 ? 3 * GRID_UNIT : 2 * GRID_UNIT,
  };
})();

/**
 * The swept profile, on the Right plane so its own x runs along the plate's depth — the radial
 * direction here — and its y up, centred on the path radius. Traced clockwise from the foot of the
 * inner chamfer, up the inner lip, down into the tray and back up the other side; the outer edge
 * has no bottom chamfer, which is why the loop is not symmetric.
 */
function profileSketch() {
  const { depth, radius } = nominal;
  const sketch = new SketchBuilder({ name: 'Plate profile', plane: 'Right' });
  const interfaceDiagonal = `(${INTERFACE_CHAMFER} mm)*sqrt(2)`;
  const trayDiagonal = `(${TRAY_CHAMFER} mm)*sqrt(2)`;
  sketch.loop('profile', {
    start: [radius - depth / 2 + BOTTOM_CHAMFER, 0], heading: 135,
    anchor: { x: `(${RADIUS}) - (${DEPTH})/2 + ${BOTTOM_CHAMFER} mm` },
  }).run([
    ['move', BOTTOM_CHAMFER * Math.SQRT2, `(${BOTTOM_CHAMFER} mm)*sqrt(2)`],
    ['right', 45], ['move', THICKNESS + INTERFACE_CHAMFER - BOTTOM_CHAMFER, `${THICKNESS + INTERFACE_CHAMFER - BOTTOM_CHAMFER} mm`],
    ['right', 135], ['move', INTERFACE_CHAMFER * Math.SQRT2, interfaceDiagonal],
    ['left', 45], ['move', RESTING_SURFACE, `${RESTING_SURFACE} mm`],
    ['right', 45], ['move', TRAY_CHAMFER * Math.SQRT2, trayDiagonal],
    ['left', 45], ['move', depth - 2 * TRAY_INSET, `(${DEPTH}) - ${2 * TRAY_INSET} mm`],
    ['left', 45], ['move', TRAY_CHAMFER * Math.SQRT2, trayDiagonal],
    ['right', 45], ['move', RESTING_SURFACE, `${RESTING_SURFACE} mm`],
    ['left', 45], ['move', INTERFACE_CHAMFER * Math.SQRT2, interfaceDiagonal],
    ['right', 135], ['move', THICKNESS + INTERFACE_CHAMFER, `${THICKNESS + INTERFACE_CHAMFER} mm`],
    ['right', 90], ['move', depth - BOTTOM_CHAMFER, `(${DEPTH}) - ${BOTTOM_CHAMFER} mm`],
  ]).close();
  return sketch;
}

/** The tab, as if the plate's end were at the arc's midpoint: TAB_CENTRE_FROM_END along the tangent. */
function tabSketch() {
  const sketch = new SketchBuilder({ name: 'Top plate tab', plane: 'Top' });
  sketch.rectangle('tab', {
    center: [TAB_CENTRE_FROM_END, nominal.radius], size: [TAB_WIDTH, TAB_ACROSS],
    exprs: { cx: `${TAB_CENTRE_FROM_END} mm`, cy: RADIUS, w: `${TAB_WIDTH} mm`, h: `${TAB_ACROSS} mm` },
  });
  return sketch;
}

/** The support block, from the midpoint cap inward along the path, centred on the path radially. */
function supportSketch() {
  const sketch = new SketchBuilder({ name: 'Top plate support', plane: 'Top' });
  sketch.rectangle('support', {
    center: [SUPPORT_ALONG / 2, nominal.radius], size: [SUPPORT_ALONG, SUPPORT_RADIAL],
    exprs: { cx: `${SUPPORT_ALONG / 2} mm`, cy: RADIUS, w: `${SUPPORT_ALONG} mm`, h: `${SUPPORT_RADIAL} mm` },
  });
  return sketch;
}

const REFERENCE = {
  defaults: { volume: 314120.27, size: [189.808, 210.069, 23.000] },
  arc60radius70: { volume: 466675.28, size: [267.997, 215.115, 23.000] },
  arc90: { volume: 609060.31, size: [350.722, 219.010, 23.000] },
  arc20: { volume: 150247.10, size: [86.127, 207.577, 23.000] },
  depth280: { volume: 541424.74, size: [254.097, 294.051, 23.000] },
};

const near = (a, b, tol) => Math.abs(a - b) <= tol;
const expectPlate = (ref) => (bodies) => {
  const results = [{ name: 'one solid body', ok: bodies.length === 1, detail: `${bodies.length} found` }];
  const body = bodies[0];
  if (!body) return results;
  const size = body.max.map((v, i) => v - body.min[i]);
  results.push({
    name: 'size',
    ok: size.every((v, i) => near(v, ref.size[i], ref.sizeTol ?? 0.1)) && near(body.min[2], 0, 0.02),
    detail: `${size.map((v) => v.toFixed(3)).join(' x ')} from z = ${body.min[2].toFixed(3)}`,
  });
  const err = (body.volume - ref.volume) / ref.volume;
  results.push({
    name: 'volume against OpenSCAD',
    ok: Math.abs(err) < (ref.volumeTol ?? 0.002),
    detail: `${body.volume.toFixed(3)} mm3 vs ${ref.volume} (${(err * 100).toFixed(3)}%)`,
  });
  return results;
};

/** The render, moved onto this frame by wherever the source's evaluation put the arc centre. */
function scad(assignments) {
  const spec = {
    include: 'Deskware/Deskware_Main.scad',
    assignments: { Show_Plate: 99, MakerWorld_Render_Mode: true, Enable_Curve_Mode: true, ...assignments },
    call: 'basePlateBuilderPath(Base_Plate_Depth, Base_Plate_Width, arc=Degrees_of_Arc, radius=Core_Radius, anchor=BOT);',
  };
  return { ...spec, translate: () => frameShift(spec) };
}

export const model = {
  name: 'Arc Baseplate',
  references: { hokConnector: 'HOK Connector', keyway: 'Dovetail Keyway' },
  configuration: [
    quantityInput('coreSectionDepth', 'Core section depth', DEFAULTS.coreSectionDepth, [112.5, 840.5]),
    angleInput('arc', 'Degrees of arc', DEFAULTS.arc, [1, 180]),
    quantityInput('coreRadius', 'Core radius', DEFAULTS.coreRadius, [0, 2000]),
  ],
  steps: [
    { key: 'profile', make: () => profileSketch().build() },
    // The arc's axis is a mate connector at the origin — its z is the world's, and there is nothing
    // to draw. Every revolve and turn about the arc centre selects it.
    { key: 'axis', make: () => mateConnector({ name: 'Arc axis' }) },
    // Half the plate: the profile revolved through half the arc about the axis at the arc centre.
    { key: 'body', make: (ids) => revolve({ name: 'Half plate', regions: q.sketchRegions(ids.profile), axis: q.mateConnectors([ids.axis]), angle: HALF_ARC }) },

    // The tab that stands up into the top plate's pocket, chamfered on every edge but its base.
    { key: 'tab', make: () => tabSketch().build() },
    { key: 'tabBody', make: (ids) => extrude({ name: 'Top plate tab', regions: q.sketchRegions(ids.tab), depth: `${TAB_HEIGHT} mm` }) },
    {
      key: 'tabEdges',
      make: (ids) => queryVariable({
        name: 'tabEdges', description: 'Every edge of the tab but the ones at its base',
        query: `query=qSubtraction(qCreatedBy(makeId("${ids.tabBody}"), EntityType.EDGE), qCapEntity(makeId("${ids.tabBody}"), CapType.START, EntityType.EDGE));`,
      }),
    },
    { key: 'tabChamfer', make: () => chamfer({ name: 'Tab chamfer', edges: q.variable('tabEdges'), width: `${TAB_CHAMFER} mm` }) },

    // The block that carries the top plate's end: as tall as the plate, chamfered along its top
    // edges except the one on the end cap, where it meets the plate's own end wall.
    { key: 'support', make: () => supportSketch().build() },
    { key: 'supportBody', make: (ids) => extrude({ name: 'Top plate support', regions: q.sketchRegions(ids.support), depth: `${THICKNESS} mm` }) },
    {
      key: 'supportEdges',
      make: (ids) => queryVariable({
        name: 'supportTopEdges', description: 'The top of the support block, less the edge on the end cap',
        query: `query=qSubtraction(qCapEntity(makeId("${ids.supportBody}"), CapType.END, EntityType.EDGE), qCoincidesWithPlane(qCreatedBy(makeId("${ids.supportBody}"), EntityType.EDGE), plane(vector(0, 0, 0) * millimeter, vector(1, 0, 0))));`,
      }),
    },
    { key: 'supportChamfer', make: () => chamfer({ name: 'Support chamfer', edges: q.variable('supportTopEdges'), width: `${TRAY_CHAMFER} mm` }) },

    // Everything DRAWN goes round to the real cap here — only the two sketched bodies, because a
    // rectangle's constraint scheme freezes its axis alignment and cannot be sketched turned.
    { key: 'toCap', make: (ids) => rotateBodies({ name: 'Turn the end pieces to the end of the arc', bodies: q.bodiesOfAll([ids.tabBody, ids.supportBody]), axis: q.mateConnectors([ids.axis]), angle: HALF_ARC }) },

    // Everything PLACED is placed where it belongs instead, with the half arc carried in the mate
    // connector's own rotation. Nothing here is transformed afterwards: a transform moves bodies
    // and leaves the connectors that positioned them behind, so the two stop agreeing the moment
    // the arc changes. A connector that already knows where it goes cannot come apart from it.
    ...[['keywayInner', 'inner', -1], ['keywayOuter', 'outer', 1]].map(([key, which, side]) => ({
      key,
      make: () => mateConnector({
        name: `Keyway, ${which}`,
        dx: `-(${atCap.radial(`(${RADIUS}) ${side < 0 ? '-' : '+'} ${DOVETAIL_SPACING / 2} mm`).x})`,
        dy: atCap.radial(`(${RADIUS}) ${side < 0 ? '-' : '+'} ${DOVETAIL_SPACING / 2} mm`).y,
        dz: `${THICKNESS} mm`,
        rotation: HALF_ARC,
      }),
    })),
    // The shape is not drawn here: the Dovetail Keyway studio holds it once and its Amalgam Tag
    // says it is a cut, so one Amalgamate at two connectors places both and does the boolean.
    {
      key: 'keyways',
      make: (ids, refs) => amalgamate({
        name: 'Dovetail keyways',
        reference: refs.keyway,
        locations: q.mateConnectors([ids.keywayInner, ids.keywayOuter]),
        subtractionTargets: q.bodiesOf(ids.supportBody),
      }),
    },

    // Two HOK connector cutouts in the end cap, a connector inset in from it and a spacing apart
    // about the path radius, turned so the connector's thickness runs into the wall.
    ...[['hokInner', 'inner', -1], ['hokOuter', 'outer', 1]].map(([key, which, side]) => ({
      key,
      make: () => {
        const at = atCap.offset(`${HOK_INSET - CLEARANCE} mm`, `(${RADIUS}) ${side < 0 ? '-' : '+'} (${HOK_SPACING})/2`);
        return mateConnector({ name: `HOK cutout, ${which}`, dx: at.x, dy: at.y, dz: `${CUTOUT_HEIGHT / 2} mm`, rotation: `90 deg + ${HALF_ARC}` });
      },
    })),
    {
      key: 'hokTools',
      make: (ids, refs) => derivePartStudio({
        name: 'HOK cutout tools',
        reference: refs.hokConnector,
        partQuery: `query = qUnion([ qCreatedBy(makeId("${refs.hokConnector.features['Cutout tool body']}"), EntityType.BODY) ]);`,
        locations: q.mateConnectors([ids.hokInner, ids.hokOuter]),
      }),
    },

    { key: 'joinEnd', make: (ids) => booleanBodies({ name: 'Tab and support on the plate', operation: 'UNION', tools: q.bodiesOfAll([ids.body, ids.tabBody, ids.supportBody]) }) },
    { key: 'hokCuts', make: (ids) => booleanBodies({ name: 'HOK cutouts', operation: 'SUBTRACTION', tools: q.bodiesOf(ids.hokTools), targets: q.bodiesOf(ids.body) }) },
    { key: 'whole', make: (ids) => mirrorParts({ name: 'Other half', bodies: q.bodiesOf(ids.body), plane: q.plane('Right'), operation: 'ADD' }) },
  ],
  partName: () => 'Arc Baseplate',
  // The render's arc is chords, so its curved surfaces are rings of facets about the z axis;
  // `facetedAbout` has the comparison take those out. The size allowance is the chord's sag.
  checks: [
    { label: 'defaults', configuration: null, expect: expectPlate(REFERENCE.defaults), scad: scad({}), minFaceArea: 5, facetedAbout: [0, 0, 1] },
    { label: 'arc 60, radius 70', configuration: { arc: '60+degree', coreRadius: 70 }, expect: expectPlate(REFERENCE.arc60radius70), scad: scad({ Degrees_of_Arc: 60, Core_Radius: 70 }), minFaceArea: 5, facetedAbout: [0, 0, 1] },
    { label: 'arc 90', configuration: { arc: '90+degree' }, expect: expectPlate(REFERENCE.arc90), scad: scad({ Degrees_of_Arc: 90 }), minFaceArea: 5, facetedAbout: [0, 0, 1] },
    { label: 'arc 20', configuration: { arc: '20+degree' }, expect: expectPlate(REFERENCE.arc20), scad: scad({ Degrees_of_Arc: 20 }), minFaceArea: 5, facetedAbout: [0, 0, 1] },
    { label: 'core depth 280.5', configuration: { coreSectionDepth: 280.5 }, expect: expectPlate(REFERENCE.depth280), scad: scad({ Core_Section_Depth: 280.5 }), minFaceArea: 5, facetedAbout: [0, 0, 1] },
  ],
};
