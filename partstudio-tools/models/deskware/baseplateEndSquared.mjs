// baseplateEndSquared.mjs — the Deskware squared Baseplate End as a configurable Part Studio.
//
// Source: QuackWorks `Deskware/Deskware_Main.scad`, module baseplateEndSquared. The end that ramps:
// 22 mm thick where it butts against the core baseplate and 5 mm at its outer edge, its underside
// tilted 11 degrees. One module serves both end styles, and so does this studio: `cornerRadius` is
// the source's `radius`, which the plating calls with topPlateSquareVersionRadius = 1 for "Squared"
// and Rounded_Square_Rounding = 50 for "Rounded Square".
//
// The body is the one part in the system that is not a swept profile. The source builds it as
//
//     intersection(tilt(), base(), linear_extrude(...) square([width, depth]))
//
// where both tilt() and base() are a `roof()` truncated at a bevel height and then run through
// `stretch()` — a minkowski sum with a 100 mm segment pointing straight down, which means "this
// surface and everything below it". So the shape is a prism trimmed by two surfaces.
//
// `base()` and the bounding box collapse into ONE prism: a six-sided section carrying the 5 mm
// bottom chamfer on the front and the back, swept the plate's width. `tilt()` stays a trim, and it
// contributes two separate things, which is what makes this part interesting:
//
//   * its ROOF is the underside — the 11 degree plateau and the 2.5 mm rim around it. The tool for
//     that is the roof's COMPLEMENT, everything below the surface, which is a loft and never a
//     chamfer: a chamfer always leaves its inset face on the side it cut from, where the skirt
//     under a roof runs the other way, wide at the roof's edge and narrow at its plateau.
//   * its FOOTPRINT is the plate's outline. `stretch()` sweeps straight DOWN in WORLD z, after the
//     11 degree turn, so the outline is the tilted rectangle seen from above: its corner arcs
//     projected, which are ellipses rather than circles. At radius 1 that is a 1 mm corner, but at
//     radius 50 it is most of the plate's plan and a circular corner of the same radius misses it
//     by 0.92 mm. So the outline is swept, which is what a minkowski with a segment is.
//
// The rim cannot be had as a chamfer on the finished plate either, tempting as that looks. Its
// offset is 2.5 mm in the TILTED frame, and read back in the world that is 2.5 mm along the front
// and back, 2.01 mm at the outer end, and everything in between around the corner arcs. Constant
// only where it was drawn, which is why both the roof and the outline are drawn on a plane at the
// end's angle rather than flat and rotated afterwards.
//
// Both roof surfaces genuinely matter. Along the front and back edges the floor is whichever of the
// two is higher, and they change places 26 mm in from the joint: outboard of that the tilt's own
// rim wins, inboard the 5 mm bottom chamfer does. A single chamfered prism gets one of them wrong.
//
// Onto the trimmed body go the pieces the rest of the system shares: the 3 mm interface lip cut
// into the top, the tray, a support block under the middle of the top plate, a tab standing into
// the top plate's pocket, two HOK connector cutouts and two dovetail keyways.
import { SketchBuilder } from '../../sketch.mjs';
import {
  extrude, chamfer, sweep, anglePlane, translateBodies, booleanBodies,
  derivePartStudio, mateConnector, mirrorParts, offsetPlane, loft, queryVariable, q,
} from '../../features.mjs';
import { quantityInput } from '../../lib.mjs';
import { KEYWAY_FLOOR_SECTION, KEYWAY_MOUTH_SECTION, DOVETAIL_SLIDE, DOVETAIL_SPACING, keywaySketch } from './dovetail.mjs';

const DEFAULTS = { coreSectionDepth: 196.5, cornerRadius: 1 };

// Deskware constants (Deskware_Main.scad, hidden section).
const CLEARANCE = 0.15;
const THICKNESS = 19; // Base_Plate_Thickness
const INTERFACE_CHAMFER = 3; // Top_Bot_Plates_Interface_Chamfer
const RESTING_SURFACE = 7.5; // Minimum_Flat_Resting_Surface
const TILE_THICKNESS = 11.5;
const TRAY_CHAMFER = THICKNESS - TILE_THICKNESS; // 7.5
const LIP_HEIGHT = THICKNESS + INTERFACE_CHAMFER; // 22, the full height including the lip
const GRID_UNIT = 28;
const DEPTH_OVER_CORE = 10.5;
const DEPTH_CLEARANCE = 18; // Grid_Min_Depth_Clearance
const ANGLE_UP = 11; // baseplateEndAngleUp, the angle the end rises through
const ANGLE_DISTANCE = 89; // baseplateEndAngleDistance, the rectangle that is then tilted
const ANGLE_BEVEL = 5; // baseplateEndAngleBevel, the bottom chamfer, half of it on the tilt
const ROOF_BEVEL = ANGLE_BEVEL / 2; // the tilt's own rim
const SUPPORT_ACROSS = 20;
const SUPPORT_ALONG = GRID_UNIT * 4; // 112
const SUPPORT_HEIGHT = THICKNESS - 4; // 15
const TAB_WIDTH = 3;
const TAB_ACROSS = 20;
const TAB_HEIGHT = THICKNESS + 4;
const TAB_FROM_END = 6;
const TAB_CHAMFER = 0.5;
const HOK_INSET = 4.5;
const CUTOUT_HEIGHT = 15.2;
const TRAY_HEIGHT = THICKNESS - TILE_THICKNESS + INTERFACE_CHAMFER; // 10.5
const TRAY_INSET = 2 * RESTING_SURFACE + 2 * INTERFACE_CHAMFER; // 21, off the plate's depth
// How far past the joint face the tray tool runs, so that its chamfer opens onto that face instead
// of turning the corner short of it. The source says the same thing with `except_edges=RIGHT`.
const TRAY_OVERHANG = TRAY_CHAMFER + 1.5;
// The plate section is swept a little wide and trimmed back to the swept footprint, so that no two
// faces of the two solids start out coincident.
const BODY_OVERHANG = 2;
const TILT_TOOL_DEPTH = 40; // deep enough to reach past the thick end's floor
const SWEEP_BELOW = 5; // past the plateau, which sits 2.55 mm below the rectangle's own plane
const SWEEP_ABOVE = 40; // past the top of the lip

const DEPTH = `#coreSectionDepth + ${DEPTH_OVER_CORE} mm`;
// The plate's width is not a free number: the 89 mm rectangle is tilted, so what is left across
// the plate is its cosine. Written out rather than reduced, because that is where it comes from.
const LATERAL = `${ANGLE_DISTANCE} mm*cos(${ANGLE_UP} deg)`;
// An outline offset inward keeps its radius less the offset, floored at a hairline: OpenSCAD
// squares off a corner whose radius would go negative rather than reporting anything.
const ROOF_RADIUS = `max(#cornerRadius - ${ROOF_BEVEL} mm, 0.05 mm)`;
const RECESS_RADIUS = `max(#cornerRadius - ${INTERFACE_CHAMFER} mm, 0.05 mm)`;
// baseplateEndAngleDistance - Minimum_Flat_Resting_Surface*3 - radius/2.
const TRAY_ACROSS = `${ANGLE_DISTANCE - RESTING_SURFACE * 3} mm - #cornerRadius/2`;
const GRID_ALONG = `floor(((${DEPTH}) - ${2 * DEPTH_CLEARANCE} mm)/(${GRID_UNIT} mm) + 0.0001)`;
const isEven = (units) => `((${units})/2 == floor((${units})/2))`;
const HOK_SPACING = `(${isEven(GRID_ALONG)} ? ${3 * GRID_UNIT} mm : ${2 * GRID_UNIT} mm)`;

const nominal = {
  depth: DEFAULTS.coreSectionDepth + DEPTH_OVER_CORE,
  lateral: ANGLE_DISTANCE * Math.cos((ANGLE_UP * Math.PI) / 180),
  radius: DEFAULTS.cornerRadius,
};
const insetRadius = (inset) => Math.max(DEFAULTS.cornerRadius - inset, 0.05);
nominal.trayAcross = ANGLE_DISTANCE - RESTING_SURFACE * 3 - DEFAULTS.cornerRadius / 2;

/** A construction plane's face, to sketch on or offset from. */
const faceOf = (featureId) => `query=qCreatedBy(makeId("${featureId}"), EntityType.FACE);`;

/** The plane x = 0, the face that meets the core baseplate. */
const JOINT_FACE = 'plane(vector(0, 0, 0) * millimeter, vector(1, 0, 0))';

/**
 * The plate's section on the Right plane, the depth across and the height up: a 5 mm chamfer at
 * the bottom of the front and of the back, then straight walls to the top of the interface lip.
 * Swept the plate's width this is `base()` and the bounding box together — everything the source
 * intersects except the tilt.
 */
function sectionSketch() {
  const { depth } = nominal;
  const sketch = new SketchBuilder({ name: 'Plate section', plane: 'Right' });
  const bevelDiagonal = `(${ANGLE_BEVEL} mm)*sqrt(2)`;
  const wall = `${LIP_HEIGHT - ANGLE_BEVEL} mm`;
  sketch.loop('section', {
    start: [-depth / 2 + ANGLE_BEVEL, 0], heading: 0,
    anchor: { x: `(${DEPTH})/2 - ${ANGLE_BEVEL} mm` },
  }).run([
    ['move', depth - 2 * ANGLE_BEVEL, `(${DEPTH}) - ${2 * ANGLE_BEVEL} mm`],
    ['left', 45], ['move', ANGLE_BEVEL * Math.SQRT2, bevelDiagonal],
    ['left', 45], ['move', LIP_HEIGHT - ANGLE_BEVEL, wall],
    ['left', 90], ['move', depth, DEPTH],
    ['left', 90], ['move', LIP_HEIGHT - ANGLE_BEVEL, wall],
    ['left', 45], ['move', ANGLE_BEVEL * Math.SQRT2, bevelDiagonal],
  ]).close();
  return sketch;
}

/**
 * A rounded rectangle centred on the origin, `inset` in from a half-width and half-depth. The tilt
 * is a roof over the first of these and the interface lip a roof over the other, which is why one
 * routine draws both: each takes the outline and the outline offset inward by its own bevel.
 */
function outlineSketch({ name, plane, id, halfWidth, halfWidthExpr, inset }) {
  const sketch = new SketchBuilder({ name, plane });
  sketch.roundedRectangle(id, {
    center: [0, 0],
    size: [2 * (halfWidth - inset), nominal.depth - 2 * inset],
    radius: insetRadius(inset),
    exprs: {
      cx: '0 mm', cy: '0 mm',
      w: `2*((${halfWidthExpr}) - ${inset} mm)`, h: `(${DEPTH}) - ${2 * inset} mm`,
      radius: inset === 0 ? '#cornerRadius' : `max(#cornerRadius - ${inset} mm, 0.05 mm)`,
    },
  });
  return sketch;
}

const tiltOutline = (name, plane, inset) => outlineSketch({
  name, plane, id: 'tilt', halfWidth: ANGLE_DISTANCE, halfWidthExpr: `${ANGLE_DISTANCE} mm`, inset,
});
const recessOutline = (name, plane, inset) => outlineSketch({
  name, plane, id: 'recess', halfWidth: nominal.lateral, halfWidthExpr: LATERAL, inset,
});

/** The line the end's angle is measured about: the plate's depth direction through the origin. */
function tiltAxisSketch() {
  const sketch = new SketchBuilder({ name: 'Angle axis', plane: 'Top' });
  sketch.constructionLine('axis', [0, -10], [0, 10]);
  return sketch;
}

/** The segment the tilted rectangle is swept along: straight up, in world z. */
function sweepPathSketch() {
  const sketch = new SketchBuilder({ name: 'Sweep straight up', plane: 'Front' });
  sketch.line('path', [0, -SWEEP_BELOW], [0, SWEEP_ABOVE]);
  return sketch;
}

/** The tool that sinks the tray, chamfered 7.5 mm around its floor. */
function traySketch(plane) {
  const width = nominal.trayAcross + TRAY_OVERHANG;
  const sketch = new SketchBuilder({ name: 'Tray outline', plane });
  sketch.rectangle('tray', {
    center: [TRAY_OVERHANG - width / 2, 0], size: [width, nominal.depth - TRAY_INSET],
    exprs: {
      cx: `${TRAY_OVERHANG} mm - ((${TRAY_ACROSS}) + ${TRAY_OVERHANG} mm)/2`, cy: '0 mm',
      w: `(${TRAY_ACROSS}) + ${TRAY_OVERHANG} mm`, h: `(${DEPTH}) - ${TRAY_INSET} mm`,
    },
  });
  return sketch;
}

/** The block that carries the middle of the top plate, up against the joint face. */
function supportSketch() {
  const sketch = new SketchBuilder({ name: 'Top plate support', plane: 'Top' });
  sketch.rectangle('support', {
    center: [-SUPPORT_ACROSS / 2, 0], size: [SUPPORT_ACROSS, SUPPORT_ALONG],
    exprs: { cx: `${-SUPPORT_ACROSS / 2} mm`, cy: '0 mm', w: `${SUPPORT_ACROSS} mm`, h: `${SUPPORT_ALONG} mm` },
  });
  return sketch;
}

/** The tab that stands up into the top plate's pocket. */
function tabSketch() {
  const sketch = new SketchBuilder({ name: 'Top plate tab', plane: 'Top' });
  const centre = -(TAB_FROM_END + TAB_WIDTH / 2);
  sketch.rectangle('tab', {
    center: [centre, 0], size: [TAB_WIDTH, TAB_ACROSS],
    exprs: { cx: `${centre} mm`, cy: '0 mm', w: `${TAB_WIDTH} mm`, h: `${TAB_ACROSS} mm` },
  });
  return sketch;
}

// OpenSCAD renders of baseplateEndSquared (snapshot 2026.09.03, --enable=roof).
const REFERENCE = {
  squared: { volume: 160854.884, size: [87.365, 207, 23] },
  squaredDeep: { volume: 216293.948, size: [87.365, 291, 23] },
  rounded: { volume: 186585.830, size: [87.365, 207, 23] },
  roundedDeep: { volume: 257459.894, size: [87.365, 291, 23] },
};

const near = (a, b, tol) => Math.abs(a - b) <= tol;
const expectEnd = (ref) => (bodies) => {
  const results = [{ name: 'one solid body', ok: bodies.length === 1, detail: `${bodies.length} found` }];
  const body = bodies[0];
  if (!body) return results;
  const size = body.max.map((v, i) => v - body.min[i]);
  results.push({
    name: 'size and position',
    ok: size.every((v, i) => near(v, ref.size[i], 0.06)) && near(body.max[0], 0, 0.02) && near(body.min[2], 0, 0.02),
    detail: `${size.map((v) => v.toFixed(3)).join(' x ')}, joint face at x = ${body.max[0].toFixed(3)}, bottom at z = ${body.min[2].toFixed(3)}`,
  });
  const err = (body.volume - ref.volume) / ref.volume;
  results.push({
    name: 'volume against OpenSCAD',
    ok: Math.abs(err) < 0.002,
    detail: `${body.volume.toFixed(3)} mm3 vs ${ref.volume} (${(err * 100).toFixed(3)}%)`,
  });
  return results;
};

/** The OpenSCAD render, anchored so the joint face sits at the origin and the plate runs to -x. */
function scad(radius, assignments = {}) {
  return {
    include: 'Deskware/Deskware_Main.scad',
    assignments: {
      Show_Plate: 99, MakerWorld_Render_Mode: true,
      End_Style: radius === 1 ? 'Squared' : 'Rounded Square', Rounded_Square_Rounding: radius,
      ...assignments,
    },
    call: 'baseplateEndSquared(depth = Base_Plate_Depth, height = Base_Plate_Thickness, radius = Rounded_Square_Rounding, anchor=BOT+RIGHT);',
  };
}

export const model = {
  name: 'Baseplate End Squared',
  references: { hokConnector: 'HOK Connector' },
  configuration: [
    quantityInput('coreSectionDepth', 'Core section depth', DEFAULTS.coreSectionDepth, [112.5, 840.5]),
    // 1 is the source's "Squared" style and 50 its "Rounded Square". The upper bound is the
    // largest rounding the shallowest plate can carry: at 112.5 the tilted rectangle is only
    // 123 mm along, so a corner wider than 61.5 would have nothing left to round.
    quantityInput('cornerRadius', 'Corner radius', DEFAULTS.cornerRadius, [1, 50]),
  ],
  steps: [
    // The end's angle appears once, as a plane, and everything the tilt is made of is drawn on it
    // at its own nominal numbers. The rectangle is then used three times over: the block below it,
    // the roof lofted off that block, and the plate's outline swept straight up from it.
    { key: 'tiltAxis', make: () => tiltAxisSketch().build() },
    { key: 'tiltPlane', make: (ids) => anglePlane({ name: 'End angle', entities: q.plus(q.constructionEdges(ids.tiltAxis), q.plane('Top')), angle: `${ANGLE_UP} deg` }) },
    { key: 'tilt', make: (ids) => tiltOutline('Tilted rectangle', faceOf(ids.tiltPlane), 0).build() },
    { key: 'plateauPlane', make: (ids) => offsetPlane({ name: 'Roof plateau', plane: faceOf(ids.tiltPlane), offset: `${ROOF_BEVEL} mm` }) },
    { key: 'plateau', make: (ids) => tiltOutline('Plateau rectangle', faceOf(ids.plateauPlane), ROOF_BEVEL).build() },
    { key: 'tiltBlock', make: (ids) => extrude({ name: 'Under the roof', regions: q.sketchRegions(ids.tilt), depth: `${TILT_TOOL_DEPTH} mm` }) },
    { key: 'tiltRoof', make: (ids) => loft({ name: 'Roof', profiles: [q.sketchRegions(ids.tilt), q.sketchRegions(ids.plateau)], operation: 'REMOVE' }) },
    { key: 'sweepPath', make: () => sweepPathSketch().build() },
    { key: 'footprint', make: (ids) => sweep({ name: 'Plate outline', profiles: q.sketchRegions(ids.tilt), path: q.sketchEdges(ids.sweepPath) }) },

    { key: 'section', make: () => sectionSketch().build() },
    { key: 'body', make: (ids) => extrude({ name: 'Plate body', regions: q.sketchRegions(ids.section), depth: `(${LATERAL}) + ${BODY_OVERHANG} mm`, oppositeDirection: true }) },
    { key: 'tiltCut', make: (ids) => booleanBodies({ name: 'Trim to the angle', operation: 'SUBTRACTION', tools: q.bodiesOf(ids.tiltBlock), targets: q.bodiesOf(ids.body) }) },

    // The 3 mm interface lip: everything above it goes but the rim, which the tool's own taper
    // leaves behind. A roof again, so a loft again, and this one is a roof over the plate's own
    // lateral outline rather than over the tilted rectangle.
    { key: 'recessPlane', make: () => offsetPlane({ name: 'Resting surface', plane: q.plane('Top'), offset: `${THICKNESS} mm` }) },
    { key: 'recessLower', make: (ids) => recessOutline('Interface lip floor', `query=qCreatedBy(makeId("${ids.recessPlane}"), EntityType.FACE);`, INTERFACE_CHAMFER).build() },
    { key: 'lipPlane', make: () => offsetPlane({ name: 'Top of lip', plane: q.plane('Top'), offset: `${LIP_HEIGHT} mm` }) },
    { key: 'recessUpper', make: (ids) => recessOutline('Interface lip mouth', `query=qCreatedBy(makeId("${ids.lipPlane}"), EntityType.FACE);`, 0).build() },
    { key: 'recessTool', make: (ids) => loft({ name: 'Interface lip tool', profiles: [q.sketchRegions(ids.recessLower), q.sketchRegions(ids.recessUpper)] }) },
    { key: 'recessCut', make: (ids) => booleanBodies({ name: 'Cut the interface lip', operation: 'SUBTRACTION', tools: q.bodiesOf(ids.recessTool), targets: q.bodiesOf(ids.body) }) },

    { key: 'trayPlane', make: () => offsetPlane({ name: 'Tray floor', plane: q.plane('Top'), offset: `${TILE_THICKNESS} mm` }) },
    { key: 'tray', make: (ids) => traySketch(`query=qCreatedBy(makeId("${ids.trayPlane}"), EntityType.FACE);`).build() },
    { key: 'trayBlock', make: (ids) => extrude({ name: 'Tray tool', regions: q.sketchRegions(ids.tray), depth: `${TRAY_HEIGHT + 1} mm` }) },
    {
      key: 'trayEdges',
      make: (ids) => queryVariable({
        name: 'trayFloorEdges', description: 'The tray tool at its floor',
        query: `query=qCoincidesWithPlane(qCreatedBy(makeId("${ids.trayBlock}"), EntityType.EDGE), plane(vector(0, 0, ${TILE_THICKNESS}) * millimeter, vector(0, 0, 1)));`,
      }),
    },
    { key: 'trayChamfer', make: () => chamfer({ name: 'Tray chamfer', edges: q.variable('trayFloorEdges'), width: `${TRAY_CHAMFER} mm` }) },
    { key: 'trayCut', make: (ids) => booleanBodies({ name: 'Sink the tray', operation: 'SUBTRACTION', tools: q.bodiesOf(ids.trayBlock), targets: q.bodiesOf(ids.body) }) },

    // The support block runs up to the joint face, so unlike the tray tool it cannot overhang it:
    // its chamfer takes every top edge but that one.
    { key: 'supports', make: () => supportSketch().build() },
    { key: 'supportBody', make: (ids) => extrude({ name: 'Support body', regions: q.sketchRegions(ids.supports), depth: `${SUPPORT_HEIGHT} mm` }) },
    {
      key: 'supportEdges',
      make: (ids) => queryVariable({
        name: 'supportTopEdges', description: 'The top of the support block, joint face aside',
        query: `query=qSubtraction(qCapEntity(makeId("${ids.supportBody}"), CapType.END, EntityType.EDGE), qCoincidesWithPlane(qCreatedBy(makeId("${ids.supportBody}"), EntityType.EDGE), ${JOINT_FACE}));`,
      }),
    },
    { key: 'supportChamfer', make: () => chamfer({ name: 'Support chamfer', edges: q.variable('supportTopEdges'), width: `${TRAY_CHAMFER} mm` }) },
    { key: 'supportPlace', make: (ids) => translateBodies({ name: 'Raise the support', bodies: q.bodiesOf(ids.supportBody), dz: `${THICKNESS - SUPPORT_HEIGHT} mm` }) },
    { key: 'supportJoin', make: (ids) => booleanBodies({ name: 'Join the support', operation: 'UNION', tools: q.bodiesOfAll([ids.body, ids.supportBody]) }) },

    { key: 'tabs', make: () => tabSketch().build() },
    { key: 'tabBody', make: (ids) => extrude({ name: 'Tab body', regions: q.sketchRegions(ids.tabs), depth: `${TAB_HEIGHT} mm` }) },
    { key: 'tabEdges', make: (ids) => queryVariable({ name: 'tabEdges', description: 'Every edge of the tab but the ones at its base', query: `query=qSubtraction(qCreatedBy(makeId("${ids.tabBody}"), EntityType.EDGE), qCapEntity(makeId("${ids.tabBody}"), CapType.START, EntityType.EDGE));` }) },
    { key: 'tabChamfer', make: () => chamfer({ name: 'Tab chamfer', edges: q.variable('tabEdges'), width: `${TAB_CHAMFER} mm` }) },
    { key: 'tabJoin', make: (ids) => booleanBodies({ name: 'Join the tab', operation: 'UNION', tools: q.bodiesOfAll([ids.body, ids.tabBody]) }) },

    // xcopies(spacing = HOK_Connector_Spacing_Depth): two cutouts in the joint face, turned so the
    // connector's thickness runs into it. One derive, one location each.
    ...[['hokFront', -1], ['hokBack', 1]].map(([key, side]) => ({
      key,
      make: () => mateConnector({
        name: `HOK cutout, ${side < 0 ? 'front' : 'back'}`,
        dx: `-${HOK_INSET - CLEARANCE} mm`,
        dy: `${side < 0 ? '-' : ''}(${HOK_SPACING})/2`,
        dz: `${CUTOUT_HEIGHT / 2} mm`,
        rotation: '90 deg',
      }),
    })),
    {
      key: 'hokTools',
      make: (ids, refs) => derivePartStudio({
        name: 'HOK cutout tools',
        reference: refs.hokConnector,
        partQuery: `query = qUnion([ qCreatedBy(makeId("${refs.hokConnector.features['Cutout tool body']}"), EntityType.BODY) ]);`,
        locations: q.mateConnectors([ids.hokFront, ids.hokBack]),
      }),
    },
    { key: 'hokCuts', make: (ids) => booleanBodies({ name: 'HOK cutouts', operation: 'SUBTRACTION', tools: q.bodiesOf(ids.hokTools), targets: q.bodiesOf(ids.body) }) },

    // The keyways open on the joint face at the top of the support block, opposite the ones in the
    // core baseplate's own support, so a male dovetail bridges the joint.
    { key: 'keywayFloor', make: () => offsetPlane({ name: 'Keyway floor', plane: q.plane('Top'), offset: `${THICKNESS - DOVETAIL_SLIDE} mm` }) },
    { key: 'keywayMouth', make: () => offsetPlane({ name: 'Keyway mouth', plane: q.plane('Top'), offset: `${THICKNESS} mm` }) },
    ...[['keywayLower', KEYWAY_FLOOR_SECTION, 'keywayFloor', 'Keyway at the floor'], ['keywayUpper', KEYWAY_MOUTH_SECTION, 'keywayMouth', 'Keyway at the mouth']].map(([key, section, plane, name]) => ({
      key,
      make: (ids) => keywaySketch({
        name, section, plane: `query=qCreatedBy(makeId("${ids[plane]}"), EntityType.FACE);`,
        faceAt: { value: 0, expression: '0 mm' }, inward: -1,
        centre: { value: -DOVETAIL_SPACING / 2, expression: `${-DOVETAIL_SPACING / 2} mm` },
      }).build(),
    })),
    { key: 'keywayTool', make: (ids) => loft({ name: 'Keyway tool', profiles: [q.sketchRegions(ids.keywayLower), q.sketchRegions(ids.keywayUpper)] }) },
    { key: 'keywayPair', make: (ids) => mirrorParts({ name: 'Keyway tools front and back', bodies: q.bodiesOf(ids.keywayTool), plane: q.plane('Front') }) },
    { key: 'keywayCut', make: (ids) => booleanBodies({ name: 'Dovetail keyways', operation: 'SUBTRACTION', tools: q.bodiesOfAll([ids.keywayTool, ids.keywayPair]), targets: q.bodiesOf(ids.body) }) },

    // Last, because an intersection hands its result back under a NEW identity: every feature above
    // selects the plate as the body its own extrude made, and this is where that stops resolving.
    // The two orders agree — everything cut is cut the same either way, and everything joined lies
    // well inside the outline.
    { key: 'outlineTrim', make: (ids) => booleanBodies({ name: 'Trim to the outline', operation: 'INTERSECTION', tools: q.bodiesOfAll([ids.body, ids.footprint]) }) },
  ],
  partName: () => 'Baseplate End Squared',
  checks: [
    // The rounded square's outline is mostly arc, and the render facets it at $fn = 150, so its
    // face floor has to clear a 30 mm2 facet where the squared style's clears nothing.
    { label: 'squared (cornerRadius 1)', configuration: null, expect: expectEnd(REFERENCE.squared), scad: scad(1), minFaceArea: 2 },
    { label: 'rounded square (cornerRadius 50)', configuration: { cornerRadius: 50 }, expect: expectEnd(REFERENCE.rounded), scad: scad(50), minFaceArea: 32 },
    { label: 'squared, coreSectionDepth 280.5', configuration: { coreSectionDepth: 280.5 }, expect: expectEnd(REFERENCE.squaredDeep), scad: scad(1, { Core_Section_Depth: 280.5 }), minFaceArea: 2 },
    { label: 'rounded square, coreSectionDepth 280.5', configuration: { cornerRadius: 50, coreSectionDepth: 280.5 }, expect: expectEnd(REFERENCE.roundedDeep), scad: scad(50, { Core_Section_Depth: 280.5 }), minFaceArea: 32 },
  ],
};
