// drawer.mjs — the Deskware Drawer box as a configurable Part Studio.
//
// Source: QuackWorks `Deskware/Deskware_Main.scad`, module Drawer. A `rect_tube` as wide as the
// core section less the riser, as deep as the space between the riser's side cutouts rounded DOWN
// to a Gridfinity 42 mm multiple, and 40 mm per height unit less the vertical clearance, with:
// a 2 mm floor; a slide rail down each side, 3.75 mm proud with a 45 degree ramp under it, sitting
// in the riser's groove; the front wall cut 4.5 mm down and notched 50 wide for a finger pull; two
// dovetail slots through that front wall for the drawer front; a cable port through the back wall
// and a keeper hole below it; and, for the printed handle, a screw seat bored through the front
// wall behind a thin skin the screw passes through.
//
// The tube and its floor are two extrudes, as the source has them, rather than a solid box and a
// pocket: `rect_tube` gives the walls and the floor is a slab attached inside the bottom. The
// source's slab spans the whole footprint and is 0.01 mm short of it on each side; here it fills
// the bore exactly, which unions to the same solid.
//
// Both roundings the source applies with `rounding=` are traced into the cut profiles: the pull's
// bottom corners and every corner of the keeper. So are the two `edge_profile_asym ... xflip()
// mask2d_roundover` roundovers, which round a cut's top corners OUT into the face above them —
// the pull's into the cut-down wall top, the cable port's into the drawer's top face. The pull's
// runs tangentially into the same profile; the port's is tangent to the drawer's top face, so that
// profile carries on past it rather than closing there and meeting the face in a cusp.
//
// Every cut through the front wall is made before the wall is cut down, because the single screw
// hole sits at the middle of the front wall — inside the pull notch, where the source leaves it
// removing nothing. Cutting it while the wall is whole gives the same solid and keeps the feature
// meaningful at the heights and adjustments where the hole clears the notch.
//
// Inputs mirror the SCAD customizer: Core_Section_Width, Core_Section_Depth, the drawer's height
// in slide units, and the Drawers section's mounting method, screw diameter, screw spacing and
// height adjustment. Deskware's fixed numbers (the 3 mm wall, the 2 mm floor, the slide and
// dovetail dimensions, the 42 mm Gridfinity unit) stay literal in the expressions. Reference
// volumes are OpenSCAD renders of the module (see docs/specs/DESKWARE_PORT_SPEC.md).
import { SketchBuilder } from '../../sketch.mjs';
import { extrude, offsetPlane, suppressedByEnumValues, q } from '../../features.mjs';
import { quantityInput, integerInput, enumInput } from '../../lib.mjs';

const DEFAULTS = {
  coreSectionWidth: 196, coreSectionDepth: 196.5, heightUnits: 1,
  mountingMethod: 'HANDLE', pullScrewDiameter: 5, pullScrewSpacing: 75, pullHeightAdjustment: 0,
};
const METHODS = ['HANDLE', 'SCREW_SINGLE', 'SCREW_DOUBLE'];
const METHOD_ENUM = 'mountingMethod_conf';

// Deskware constants (Deskware_Main.scad, hidden section).
const CLEARANCE = 0.15;
const RISER_WIDTH = 22;
const WALL = 3; // DrawerThickness
const FLOOR = 2; // drawerFloorThickness
const VERTICAL_CLEARANCE = 1.5;
const SLIDE_MICRO = 0.5; // DrawerSlideHeightMicroadjustement
const SLIDE_SPACING = 40;
const SLIDE_FROM_BOTTOM = 11.75;
const SLIDE_HEIGHT = 10.5;
const SLIDE_WIDTH = 4;
const SLIDE_CLEARANCE = 0.25;
const SIDE_CUTOUT_DEPTH = 3.65;
const GRIDFINITY = 42;
const DOVETAIL_WIDTH = 10;
const DOVETAIL_HEIGHT = 25;
const FRONT_REDUCTION = 4.5; // drawerFrontHeightReduction
const HANDLE_SPACING = 70; // handleDovetail_DistanceBetweenCenters
const HANDLE_SEAT_DIAMETER = 15;
const HANDLE_SCREW_DIAMETER = 6.747 + 0.25; // Outer_Diameter_Sm plus the source's fit allowance
const HANDLE_SKIN = WALL - 2.5; // what the seat leaves of the wall for the screw to pass through

// The rail is the male half of the riser's groove: narrower by the slide clearance, shorter by
// twice it, and its 45 degree ramp rises from the drawer's face to its tip.
const RAIL_PROJECTION = SLIDE_WIDTH - SLIDE_CLEARANCE;
const RAIL_HEIGHT = SLIDE_HEIGHT - 2 * SLIDE_CLEARANCE;
// Drawer_Slide_From_Top plus the microadjustment places the rail's 10.5 mm envelope below the
// drawer's top; the rail itself starts at the bottom of that envelope.
const RAIL_DROP = SLIDE_SPACING - SLIDE_FROM_BOTTOM - SLIDE_HEIGHT - SLIDE_CLEARANCE
  - VERTICAL_CLEARANCE + CLEARANCE + SLIDE_MICRO + SLIDE_HEIGHT;

// The dovetail slot is the drawer front's tail plus a wall thickness each side, tapering back to
// that tail's width at the outer face: a slide-down fit, not a push fit.
const SLOT_ROOT = DOVETAIL_WIDTH + 2 * WALL;
const SLOT_MOUTH = DOVETAIL_WIDTH;

const PULL_WIDTH = 50;
const PULL_DROP = 20;
const PULL_ROUND = 5;
const PULL_ROLL = 2;
const PORT_WIDTH = 20;
const PORT_DROP = 15;
const PORT_ROUND = 5;
const PORT_ROLL = 3;
const KEEPER_WIDTH = 20;
const KEEPER_HEIGHT = 10;
const KEEPER_ROUND = 2;
const KEEPER_FROM_TOP = 20;

// Expressions shared by several features. The width reduces to the core section less the riser:
// the clearance the source takes off the outside width it gives back on the inside before adding
// the walls. The depth is the space between the side cutouts floored to a Gridfinity unit, plus a
// wall each side; the 0.0001 inside the floor absorbs the metre-based evaluation of an exact ratio.
const WIDTH = `#coreSectionWidth - ${RISER_WIDTH} mm`;
const DEPTH = `floor((#coreSectionDepth - ${SIDE_CUTOUT_DEPTH + CLEARANCE} mm)/(${GRIDFINITY} mm) + 0.0001)*${GRIDFINITY} mm + ${2 * WALL} mm`;
const HEIGHT = `#heightUnits*${SLIDE_SPACING} mm - ${VERTICAL_CLEARANCE} mm`;
const INNER_WIDTH = `(${WIDTH}) - ${2 * WALL} mm`;
const INNER_DEPTH = `(${DEPTH}) - ${2 * WALL} mm`;
const RAIL_BOTTOM = `(${HEIGHT}) - ${RAIL_DROP} mm`;
const WALL_TOP = `(${HEIGHT}) - ${FRONT_REDUCTION} mm`;
const SLOT_SPACING = `#coreSectionWidth - ${RISER_WIDTH + 2 * WALL + 28} mm`;
const SLOT_DROP = `#heightUnits*${DOVETAIL_HEIGHT} mm + ${FRONT_REDUCTION} mm`;
const SCREW_CENTRE = `(${HEIGHT})/2 + #pullHeightAdjustment`;

const nominal = {
  width: DEFAULTS.coreSectionWidth - RISER_WIDTH,
  depth: Math.floor((DEFAULTS.coreSectionDepth - (SIDE_CUTOUT_DEPTH + CLEARANCE)) / GRIDFINITY + 0.0001) * GRIDFINITY + 2 * WALL,
  height: DEFAULTS.heightUnits * SLIDE_SPACING - VERTICAL_CLEARANCE,
  slotSpacing: DEFAULTS.coreSectionWidth - (RISER_WIDTH + 2 * WALL + 28),
};

/** A construction plane's face, to sketch on. */
const faceOf = (featureId) => `query=qCreatedBy(makeId("${featureId}"), EntityType.FACE);`;

/** The tube section: the drawer's footprint with its bore inside it, one region. */
function wallsSketch() {
  const sketch = new SketchBuilder({ name: 'Drawer walls', plane: 'Top' });
  sketch.rectangle('outer', {
    center: [0, 0], size: [nominal.width, nominal.depth],
    exprs: { cx: '0 mm', cy: '0 mm', w: WIDTH, h: DEPTH },
  });
  sketch.rectangle('bore', {
    center: [0, 0], size: [nominal.width - 2 * WALL, nominal.depth - 2 * WALL],
    exprs: { cx: '0 mm', cy: '0 mm', w: INNER_WIDTH, h: INNER_DEPTH },
  });
  return sketch;
}

/** The floor, filling the bore. */
function floorSketch() {
  const sketch = new SketchBuilder({ name: 'Drawer floor', plane: 'Top' });
  sketch.rectangle('floor', {
    center: [0, 0], size: [nominal.width - 2 * WALL, nominal.depth - 2 * WALL],
    exprs: { cx: '0 mm', cy: '0 mm', w: INNER_WIDTH, h: INNER_DEPTH },
  });
  return sketch;
}

/**
 * Both slide rails as sections on the Front plane (x across the drawer, y up): from the side face,
 * a 45 degree ramp out to the tip, the tip wall, and the flat top back to the face.
 */
function railSketch() {
  const sketch = new SketchBuilder({ name: 'Slide rails', plane: 'Front' });
  const bottom = nominal.height - RAIL_DROP;
  for (const [id, side] of [['railRight', 1], ['railLeft', -1]]) {
    const face = side * nominal.width / 2;
    const tip = side * (nominal.width / 2 + RAIL_PROJECTION);
    sketch.polygon(id, [
      [face, bottom],
      [tip, bottom + RAIL_PROJECTION],
      [tip, bottom + RAIL_HEIGHT],
      [face, bottom + RAIL_HEIGHT],
    ], {
      anchor: { x: `(${WIDTH})/2`, y: RAIL_BOTTOM },
      exprs: {
        0: { dx: `${RAIL_PROJECTION} mm`, dy: `${RAIL_PROJECTION} mm` },
        1: `${RAIL_HEIGHT - RAIL_PROJECTION} mm`,
        2: `${RAIL_PROJECTION} mm`,
      },
    });
  }
  return sketch;
}

/**
 * The front wall's cut-down top and the finger pull below it as one region: the full width above
 * the reduced wall top, then in to the pull, whose top corners roll out into that top with the
 * source's roundover and whose bottom corners are filleted.
 */
function frontNotchSketch(plane) {
  const sketch = new SketchBuilder({ name: 'Front cut down and pull', plane });
  const half = nominal.width / 2;
  const wallTop = nominal.height - FRONT_REDUCTION;
  const pullHalf = PULL_WIDTH / 2;
  const shoulder = half - pullHalf - PULL_ROLL;
  const side = PULL_DROP - PULL_ROLL - PULL_ROUND;
  sketch.loop('notch', {
    start: [half, wallTop], heading: 90,
    anchor: { x: `(${WIDTH})/2`, y: WALL_TOP },
  }).run([
    ['move', FRONT_REDUCTION, `${FRONT_REDUCTION} mm`],
    ['left', 90],
    ['move', nominal.width, WIDTH],
    ['left', 90],
    ['move', FRONT_REDUCTION, `${FRONT_REDUCTION} mm`],
    ['left', 90],
    ['move', shoulder, `(${WIDTH})/2 - ${pullHalf + PULL_ROLL} mm`],
    ['arcRight', PULL_ROLL, 90, `${PULL_ROLL} mm`],
    ['move', side, `${side} mm`],
    ['arcLeft', PULL_ROUND, 90, `${PULL_ROUND} mm`],
    ['move', PULL_WIDTH - 2 * PULL_ROUND, `${PULL_WIDTH - 2 * PULL_ROUND} mm`],
    ['arcLeft', PULL_ROUND, 90, `${PULL_ROUND} mm`],
    ['move', side, `${side} mm`],
    ['arcRight', PULL_ROLL, 90, `${PULL_ROLL} mm`],
    ['move', shoulder, `(${WIDTH})/2 - ${pullHalf + PULL_ROLL} mm`],
  ]).close();
  return sketch;
}

/** Both dovetail slots in plan, on the drawer's top: the mouth at the outer face, the root inside. */
function slotSketch(plane) {
  const sketch = new SketchBuilder({ name: 'Drawer front dovetails', plane });
  const front = -nominal.depth / 2;
  const centre = nominal.slotSpacing / 2;
  for (const [id, side] of [['slotRight', 1], ['slotLeft', -1]]) {
    sketch.polygon(id, [
      [side * (centre + SLOT_MOUTH / 2), front],
      [side * (centre + SLOT_ROOT / 2), front + WALL],
      [side * (centre - SLOT_ROOT / 2), front + WALL],
      [side * (centre - SLOT_MOUTH / 2), front],
    ], {
      anchor: { x: `(${SLOT_SPACING})/2 + ${SLOT_MOUTH / 2} mm`, y: `(${DEPTH})/2` },
      exprs: {
        0: { dx: `${WALL} mm`, dy: `${WALL} mm` },
        1: `${SLOT_ROOT} mm`,
        2: { dx: `${WALL} mm`, dy: `${WALL} mm` },
      },
    });
  }
  return sketch;
}

/**
 * The back wall's cable port and the keeper below it, as sections on the Front plane. The port's
 * top corners roll out into the drawer's top face, and the profile runs one roundover radius past
 * that face: the roll is tangent to it, so a profile closed on the face would meet it in a cusp.
 * Nothing stands above the drawer for the extra to cut.
 */
function portSketch() {
  const sketch = new SketchBuilder({ name: 'Cable port', plane: 'Front' });
  const half = PORT_WIDTH / 2;
  const side = PORT_DROP - PORT_ROUND - PORT_ROLL;
  sketch.loop('port', {
    start: [-(half - PORT_ROUND), nominal.height - PORT_DROP], heading: 0,
    anchor: { x: `${half - PORT_ROUND} mm`, y: `(${HEIGHT}) - ${PORT_DROP} mm` },
  }).run([
    ['move', PORT_WIDTH - 2 * PORT_ROUND, `${PORT_WIDTH - 2 * PORT_ROUND} mm`],
    ['arcLeft', PORT_ROUND, 90, `${PORT_ROUND} mm`],
    ['move', side, `${side} mm`],
    ['arcRight', PORT_ROLL, 90, `${PORT_ROLL} mm`],
    ['left', 90],
    ['move', PORT_ROLL, `${PORT_ROLL} mm`],
    ['left', 90],
    ['move', PORT_WIDTH + 2 * PORT_ROLL, `${PORT_WIDTH + 2 * PORT_ROLL} mm`],
    ['left', 90],
    ['move', PORT_ROLL, `${PORT_ROLL} mm`],
    ['left', 90],
    ['arcRight', PORT_ROLL, 90, `${PORT_ROLL} mm`],
    ['move', side, `${side} mm`],
    ['arcLeft', PORT_ROUND, 90, `${PORT_ROUND} mm`],
  ]).close();
  sketch.roundedRectangle('keeper', {
    center: [0, nominal.height - KEEPER_FROM_TOP - KEEPER_HEIGHT / 2],
    size: [KEEPER_WIDTH, KEEPER_HEIGHT],
    radius: KEEPER_ROUND,
    exprs: {
      cx: '0 mm', cy: `(${HEIGHT}) - ${KEEPER_FROM_TOP + KEEPER_HEIGHT / 2} mm`,
      w: `${KEEPER_WIDTH} mm`, h: `${KEEPER_HEIGHT} mm`, radius: `${KEEPER_ROUND} mm`,
    },
  });
  return sketch;
}

/** A pair of holes on the Front plane, one each side of the centre line, at the given height. */
function pairSketch(name, id, offsetMm, offsetExpr, diameterMm, diameterExpr, centreExpr) {
  const sketch = new SketchBuilder({ name, plane: 'Front' });
  for (const [suffix, side] of [['Right', 1], ['Left', -1]]) {
    sketch.circle(`${id}${suffix}`, {
      center: [side * offsetMm, nominal.height / 2],
      radius: diameterMm / 2,
      exprs: { cx: offsetExpr, cy: centreExpr, radius: `(${diameterExpr})/2` },
    });
  }
  return sketch;
}

/** One hole on the Front plane, on the centre line. */
function centreSketch(name, id, diameterExpr, centreExpr) {
  const sketch = new SketchBuilder({ name, plane: 'Front' });
  sketch.circle(id, {
    center: [0, nominal.height / 2],
    radius: DEFAULTS.pullScrewDiameter / 2,
    exprs: { cy: centreExpr, radius: `(${diameterExpr})/2` },
  });
  return sketch;
}

const onlyFor = (...methods) => (featureJson) =>
  suppressedByEnumValues(featureJson, 'mountingMethod', METHOD_ENUM, METHODS, METHODS.filter((m) => !methods.includes(m)));

// OpenSCAD renders of Drawer() (snapshot 2026.09.03, --enable=roof). This studio uses the design
// values where the source carries a 0.01 mm shiftout, which puts the rail tips 0.01 further out
// and every pocket 0.01 to 0.03 deeper; the size allowance is 0.03 for that reason.
const REFERENCE = {
  defaults: { volume: 136375.792, size: [181.480, 174.000, 38.500] },
  units2: { volume: 216502.797, size: [181.480, 174.000, 78.500] },
  width280: { volume: 182874.832, size: [265.480, 174.000, 38.500] },
  depth280: { volume: 189105.750, size: [181.480, 258.000, 38.500] },
  single: { volume: 137293.613, size: [181.480, 174.000, 38.500] },
  double: { volume: 137177.039, size: [181.480, 174.000, 38.500] },
};

const near = (a, b, tol) => Math.abs(a - b) <= tol;
const expectDrawer = (ref) => (bodies) => {
  const results = [{ name: 'one solid body', ok: bodies.length === 1, detail: `${bodies.length} found` }];
  const body = bodies[0];
  if (!body) return results;
  const size = body.max.map((v, i) => v - body.min[i]);
  results.push({
    name: 'size',
    ok: size.every((v, i) => near(v, ref.size[i], 0.03)) && near(body.min[2], 0, 0.02),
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

export const model = {
  name: 'Drawer',
  configuration: [
    quantityInput('coreSectionWidth', 'Core section width', DEFAULTS.coreSectionWidth, [112, 952]),
    quantityInput('coreSectionDepth', 'Core section depth', DEFAULTS.coreSectionDepth, [112.5, 840.5]),
    integerInput('heightUnits', 'Height in slide units', DEFAULTS.heightUnits, [1, 4]),
    enumInput('mountingMethod', 'Pull mounting', [
      { id: 'HANDLE', name: 'Printed handle' },
      { id: 'SCREW_SINGLE', name: 'Single screw hole' },
      { id: 'SCREW_DOUBLE', name: 'Double screw holes' },
    ], DEFAULTS.mountingMethod),
    quantityInput('pullScrewDiameter', 'Pull screw diameter', DEFAULTS.pullScrewDiameter, [2, 12]),
    quantityInput('pullScrewSpacing', 'Pull screw spacing', DEFAULTS.pullScrewSpacing, [20, 300]),
    quantityInput('pullHeightAdjustment', 'Pull height adjustment', DEFAULTS.pullHeightAdjustment, [-30, 30]),
  ],
  steps: [
    { key: 'walls', make: () => wallsSketch().build() },
    { key: 'tube', make: (ids) => extrude({ name: 'Drawer walls', regions: q.sketchRegions(ids.walls), depth: HEIGHT }) },
    { key: 'floorProfile', make: () => floorSketch().build() },
    { key: 'floor', make: (ids) => extrude({ name: 'Drawer floor', regions: q.sketchRegions(ids.floorProfile), operation: 'ADD', depth: `${FLOOR} mm` }) },
    { key: 'rails', make: () => railSketch().build() },
    { key: 'railBodies', make: (ids) => extrude({ name: 'Slide rails', regions: q.sketchRegions(ids.rails), operation: 'ADD', depth: DEPTH, symmetric: true }) },

    // The front wall's holes, cut while it is still full height. Each runs from the Front plane
    // towards the front of the drawer: the bore between them is already open, so the only material
    // in the way is the wall itself.
    { key: 'handleSeats', make: () => onlyFor('HANDLE')(pairSketch('Handle screw seats', 'seat', HANDLE_SPACING / 2, `${HANDLE_SPACING / 2} mm`, HANDLE_SEAT_DIAMETER, `${HANDLE_SEAT_DIAMETER} mm`, `(${HEIGHT})/2`).build()) },
    { key: 'handleSeatCut', make: (ids) => onlyFor('HANDLE')(extrude({ name: 'Handle screw seats', regions: q.sketchRegions(ids.handleSeats), operation: 'REMOVE', depth: `(${DEPTH})/2 - ${HANDLE_SKIN} mm` })) },
    { key: 'handleScrews', make: () => onlyFor('HANDLE')(pairSketch('Handle screw holes', 'screw', HANDLE_SPACING / 2, `${HANDLE_SPACING / 2} mm`, HANDLE_SCREW_DIAMETER, `${HANDLE_SCREW_DIAMETER} mm`, `(${HEIGHT})/2`).build()) },
    { key: 'handleScrewCut', make: (ids) => onlyFor('HANDLE')(extrude({ name: 'Handle screw holes', regions: q.sketchRegions(ids.handleScrews), operation: 'REMOVE', throughAll: true })) },
    { key: 'singleHole', make: () => onlyFor('SCREW_SINGLE')(centreSketch('Pull screw hole', 'pullScrew', '#pullScrewDiameter', SCREW_CENTRE).build()) },
    { key: 'singleHoleCut', make: (ids) => onlyFor('SCREW_SINGLE')(extrude({ name: 'Pull screw hole', regions: q.sketchRegions(ids.singleHole), operation: 'REMOVE', throughAll: true })) },
    { key: 'doubleHoles', make: () => onlyFor('SCREW_DOUBLE')(pairSketch('Pull screw holes', 'pullScrew', DEFAULTS.pullScrewSpacing / 2, '#pullScrewSpacing/2', DEFAULTS.pullScrewDiameter, '#pullScrewDiameter', SCREW_CENTRE).build()) },
    { key: 'doubleHoleCut', make: (ids) => onlyFor('SCREW_DOUBLE')(extrude({ name: 'Pull screw holes', regions: q.sketchRegions(ids.doubleHoles), operation: 'REMOVE', throughAll: true })) },

    { key: 'frontPlane', make: () => offsetPlane({ name: 'Front face', plane: q.plane('Front'), offset: `(${DEPTH})/2` }) },
    { key: 'frontNotch', make: (ids) => frontNotchSketch(faceOf(ids.frontPlane)).build() },
    { key: 'frontNotchCut', make: (ids) => extrude({ name: 'Front cut down and pull', regions: q.sketchRegions(ids.frontNotch), operation: 'REMOVE', depth: `${WALL} mm`, oppositeDirection: true }) },
    { key: 'topPlane', make: () => offsetPlane({ name: 'Drawer top', plane: q.plane('Top'), offset: HEIGHT }) },
    { key: 'slots', make: (ids) => slotSketch(faceOf(ids.topPlane)).build() },
    { key: 'slotCut', make: (ids) => extrude({ name: 'Drawer front dovetails', regions: q.sketchRegions(ids.slots), operation: 'REMOVE', depth: SLOT_DROP, oppositeDirection: true }) },
    { key: 'ports', make: () => portSketch().build() },
    { key: 'portCut', make: (ids) => extrude({ name: 'Cable port', regions: q.sketchRegions(ids.ports), operation: 'REMOVE', throughAll: true, oppositeDirection: true }) },
  ],
  partName: () => 'Drawer',
  checks: [
    { label: 'defaults', configuration: null, expect: expectDrawer(REFERENCE.defaults), scad: scad({}), minFaceArea: 20 },
    { label: 'two slide units high', configuration: { heightUnits: '2' }, expect: expectDrawer(REFERENCE.units2), scad: scad({}, 2), minFaceArea: 20 },
    { label: 'coreSectionWidth 280', configuration: { coreSectionWidth: 280 }, expect: expectDrawer(REFERENCE.width280), scad: scad({ Core_Section_Width: 280 }), minFaceArea: 20 },
    { label: 'coreSectionDepth 280.5', configuration: { coreSectionDepth: 280.5 }, expect: expectDrawer(REFERENCE.depth280), scad: scad({ Core_Section_Depth: 280.5 }), minFaceArea: 20 },
    { label: 'single screw hole', configuration: { mountingMethod: 'SCREW_SINGLE' }, expect: expectDrawer(REFERENCE.single), scad: scad({ Drawer_Mounting_Method: 'Screw Holes - Single' }), minFaceArea: 20 },
    { label: 'double screw holes', configuration: { mountingMethod: 'SCREW_DOUBLE' }, expect: expectDrawer(REFERENCE.double), scad: scad({ Drawer_Mounting_Method: 'Screw Holes - Double' }), minFaceArea: 20 },
  ],
};

/** The OpenSCAD render of Drawer() with the given customizer overrides, for the face comparison. */
function scad(assignments, units = 1) {
  return {
    include: 'Deskware/Deskware_Main.scad',
    assignments: { Show_Plate: 99, MakerWorld_Render_Mode: true, ...assignments },
    call: `Drawer(height_units = ${units}, inside_width = Drawer_Outside_Width - DrawerThickness*2, Drawer_Outside_Depth = Drawer_Outside_Depth, anchor=BOT);`,
  };
}
