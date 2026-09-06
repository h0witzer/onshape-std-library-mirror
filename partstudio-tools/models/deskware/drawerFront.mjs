// drawerFront.mjs — the Deskware Drawer Front as a configurable Part Studio.
//
// Source: QuackWorks `Deskware/Deskware_Main.scad`, module DrawerFront. The face that goes on the
// drawer box: a slab as wide as the core section less a lateral clearance each side, as tall as the
// drawer, 3.5 mm thick, chamfered around the face that shows; two dovetail tails standing off its
// back to slide down the drawer box's slots; and, through it, either the printed handle's screw
// clearance holes or the hardware pull's screw holes. An inlay recess in the visible face is an
// alternative to the tails — the source drops them when the recess is on, because the part has to
// be printed the other way up.
//
// Built as it prints and as the source models it: flat, thickness along z, the chamfered face on
// the bed at z = 0 and the tails standing up. The one departure from the source's frame is that
// the bottom edge sits at y = 0 rather than straddling it, so every height reads as the drawer's
// own — the tails stop at `drawer height - 4.5`, which is exactly where the drawer box's front
// wall was cut down. The reference render is placed in the same frame by the call itself.
//
// A tail's taper runs in ONE axis: it is 9.7 mm wide against the slab and 15.7 mm at its tip, and
// the same length up the drawer throughout. So it is its own section — a trapezoid in the plane
// across the drawer — extruded along the drawer's height, not a drafted extrude and not a loft.
//
// Two things in the source do nothing, both confirmed by rendering (see the upstream findings):
// `Drawer_Front_Chamfer` is a customizer input the module shadows with a local `= 1`, so the
// render is identical at any value; and the handle screw's counterbore is attached OUTSIDE the
// slab, so only the through hole under it survives. This studio takes the chamfer as a live input
// defaulting to the 1 mm the source actually uses, and does not build the counterbore.
//
// Inputs mirror the SCAD customizer's Drawers section: Core_Section_Width, the drawer's height in
// slide units, the front chamfer, the mounting method with its screw diameter, spacing and height
// adjustment, and the inlay recess with its depth and inset. Deskware's fixed numbers (the 3.5 mm
// thickness, the 2 mm lateral clearance, the 4.5 mm height reduction, the dovetail dimensions and
// their 0.15 mm fit clearances) stay literal in the expressions. Reference volumes are OpenSCAD
// renders of the module (see docs/specs/DESKWARE_PORT_SPEC.md).
import { SketchBuilder } from '../../sketch.mjs';
import { extrude, chamfer, offsetPlane, queryVariable, suppressedByEnumValues, suppressedByInput, q } from '../../features.mjs';
import { quantityInput, integerInput, booleanInput, enumInput } from '../../lib.mjs';

const DEFAULTS = {
  coreSectionWidth: 196, heightUnits: 1, frontChamfer: 1,
  mountingMethod: 'HANDLE', pullScrewDiameter: 5, pullScrewSpacing: 75, pullHeightAdjustment: 0,
  frontRecess: false, recessDepth: 0.5, recessInset: 0.4,
};
const METHODS = ['HANDLE', 'SCREW_SINGLE', 'SCREW_DOUBLE'];
const METHOD_ENUM = 'mountingMethod_conf';

// Deskware constants (Deskware_Main.scad, hidden section).
const CLEARANCE = 0.15;
const RISER_WIDTH = 22;
const WALL = 3; // DrawerThickness
const THICKNESS = 3.5; // drawerFrontThickness
const LATERAL_CLEARANCE = 2; // drawerFrontLateralClearance
const VERTICAL_CLEARANCE = 1.5;
const SLIDE_SPACING = 40;
const DOVETAIL_WIDTH = 10;
const DOVETAIL_HEIGHT = 25;
const FRONT_REDUCTION = 4.5; // drawerFrontHeightReduction
const HANDLE_SPACING = 70; // handleDovetail_DistanceBetweenCenters
const HANDLE_SCREW_DIAMETER = 6.747 + 0.25; // Outer_Diameter_Sm plus the source's fit allowance

// The tail is the drawer box's slot less a fit clearance on every face: narrower by two
// clearances, shorter by one, and tapering back to the box's mouth width against the slab.
const TAIL_TIP = DOVETAIL_WIDTH + 2 * WALL - 2 * CLEARANCE;
const TAIL_BASE = TAIL_TIP - 2 * WALL;

// The width the source reaches by taking a clearance off the drawer's outside width and giving it
// back on the inside: the core section, less two lateral clearances.
const WIDTH = `#coreSectionWidth - ${2 * LATERAL_CLEARANCE} mm`;
const HEIGHT = `#heightUnits*${SLIDE_SPACING} mm - ${VERTICAL_CLEARANCE} mm`;
const TAIL_SPACING = `#coreSectionWidth - ${RISER_WIDTH + 2 * WALL + 28} mm`;
const TAIL_TOP = `(${HEIGHT}) - ${FRONT_REDUCTION} mm`;
const TAIL_LENGTH = `#heightUnits*${DOVETAIL_HEIGHT} mm - ${CLEARANCE} mm`;
const SCREW_CENTRE = `(${HEIGHT})/2 + #pullHeightAdjustment`;
const RECESS_WIDTH = `(${WIDTH}) - 2*#frontChamfer - 2*#recessInset`;
const RECESS_HEIGHT = `(${HEIGHT}) - 2*#frontChamfer - 2*#recessInset`;

const nominal = {
  width: DEFAULTS.coreSectionWidth - 2 * LATERAL_CLEARANCE,
  height: DEFAULTS.heightUnits * SLIDE_SPACING - VERTICAL_CLEARANCE,
  tailSpacing: DEFAULTS.coreSectionWidth - (RISER_WIDTH + 2 * WALL + 28),
  recessWidth: DEFAULTS.coreSectionWidth - 2 * LATERAL_CLEARANCE - 2 * DEFAULTS.frontChamfer - 2 * DEFAULTS.recessInset,
  recessHeight: DEFAULTS.heightUnits * SLIDE_SPACING - VERTICAL_CLEARANCE - 2 * DEFAULTS.frontChamfer - 2 * DEFAULTS.recessInset,
};

/** A construction plane's face, to sketch on. */
const faceOf = (featureId) => `query=qCreatedBy(makeId("${featureId}"), EntityType.FACE);`;

/** The slab, its bottom edge on the x axis. */
function outlineSketch() {
  const sketch = new SketchBuilder({ name: 'Drawer front outline', plane: 'Top' });
  sketch.rectangle('outline', {
    center: [0, nominal.height / 2], size: [nominal.width, nominal.height],
    exprs: { cx: '0 mm', cy: `(${HEIGHT})/2`, w: WIDTH, h: HEIGHT },
  });
  return sketch;
}

/**
 * Both tails as sections across the drawer (x across, y the slab's thickness): the base against
 * the slab's back face, flaring 45 degrees out to the tip a wall thickness behind it.
 */
function tailSketch(plane) {
  const sketch = new SketchBuilder({ name: 'Dovetail sections', plane });
  const base = TAIL_BASE / 2;
  const tip = TAIL_TIP / 2;
  const centre = nominal.tailSpacing / 2;
  for (const [id, side] of [['tailRight', 1], ['tailLeft', -1]]) {
    sketch.polygon(id, [
      [side * (centre - base), THICKNESS],
      [side * (centre + base), THICKNESS],
      [side * (centre + tip), THICKNESS + WALL],
      [side * (centre - tip), THICKNESS + WALL],
    ], {
      anchor: { x: `(${TAIL_SPACING})/2 - ${base} mm`, y: `${THICKNESS} mm` },
      exprs: {
        0: `${TAIL_BASE} mm`,
        1: { dx: `${WALL} mm`, dy: `${WALL} mm` },
        2: `${TAIL_TIP} mm`,
        3: { dx: `${WALL} mm`, dy: `${WALL} mm` },
      },
    });
  }
  return sketch;
}

/** A pair of holes through the slab, one each side of the centre line, at the given height. */
function pairSketch(name, id, offsetMm, offsetExpr, diameterMm, diameterExpr, centreExpr) {
  const sketch = new SketchBuilder({ name, plane: 'Top' });
  for (const [suffix, side] of [['Right', 1], ['Left', -1]]) {
    sketch.circle(`${id}${suffix}`, {
      center: [side * offsetMm, nominal.height / 2],
      radius: diameterMm / 2,
      exprs: { cx: offsetExpr, cy: centreExpr, radius: `(${diameterExpr})/2` },
    });
  }
  return sketch;
}

/** One hole through the slab, on the centre line. */
function centreSketch(name, id, diameterExpr, centreExpr) {
  const sketch = new SketchBuilder({ name, plane: 'Top' });
  sketch.circle(id, {
    center: [0, nominal.height / 2],
    radius: DEFAULTS.pullScrewDiameter / 2,
    exprs: { cy: centreExpr, radius: `(${diameterExpr})/2` },
  });
  return sketch;
}

/** The inlay recess in the face that shows, inset from the chamfer's inner edge. */
function recessSketch() {
  const sketch = new SketchBuilder({ name: 'Inlay recess', plane: 'Top' });
  sketch.rectangle('recess', {
    center: [0, nominal.height / 2], size: [nominal.recessWidth, nominal.recessHeight],
    exprs: { cx: '0 mm', cy: `(${HEIGHT})/2`, w: RECESS_WIDTH, h: RECESS_HEIGHT },
  });
  return sketch;
}

const onlyFor = (...methods) => (featureJson) =>
  suppressedByEnumValues(featureJson, 'mountingMethod', METHOD_ENUM, METHODS, METHODS.filter((m) => !methods.includes(m)));

// OpenSCAD renders of DrawerFront() (snapshot 2026.09.03, --enable=roof), shifted by the render
// call so the slab's bottom edge is at y = 0. This studio uses the design values where the source
// carries a 0.01 mm shiftout, which makes each tail 3.00 mm thick rather than 3.02 and flares it
// over its whole thickness; that is the 11 mm3 the volumes differ by, and it stays inside the face
// comparison's tolerance.
const REFERENCE = {
  defaults: { volume: 27280.847, size: [192.000, 38.500, 6.510] },
  units2: { volume: 56036.692, size: [192.000, 78.500, 6.510] },
  width280: { volume: 38515.847, size: [276.000, 38.500, 6.510] },
  single: { volume: 27479.182, size: [192.000, 38.500, 6.510] },
  double: { volume: 27411.181, size: [192.000, 38.500, 6.510] },
  recess: { volume: 22037.325, size: [192.000, 38.500, 3.500] },
  // No render can answer for a chamfer other than 1 mm, since the module shadows the input; this
  // one only asks that the studio still makes one solid body of the right size.
  chamfer3: { volume: null, size: [192.000, 38.500, 6.500] },
};

const near = (a, b, tol) => Math.abs(a - b) <= tol;
const expectFront = (ref) => (bodies) => {
  const results = [{ name: 'one solid body', ok: bodies.length === 1, detail: `${bodies.length} found` }];
  const body = bodies[0];
  if (!body) return results;
  const size = body.max.map((v, i) => v - body.min[i]);
  results.push({
    name: 'size',
    ok: size.every((v, i) => near(v, ref.size[i], 0.03)) && near(body.min[2], 0, 0.02) && near(body.min[1], 0, 0.02),
    detail: `${size.map((v) => v.toFixed(3)).join(' x ')} from z = ${body.min[2].toFixed(3)}, y = ${body.min[1].toFixed(3)}`,
  });
  if (ref.volume === null) return results;
  const err = (body.volume - ref.volume) / ref.volume;
  results.push({
    name: 'volume against OpenSCAD',
    ok: Math.abs(err) < 0.002,
    detail: `${body.volume.toFixed(3)} mm3 vs ${ref.volume} (${(err * 100).toFixed(3)}%)`,
  });
  return results;
};

export const model = {
  name: 'Drawer Front',
  configuration: [
    quantityInput('coreSectionWidth', 'Core section width', DEFAULTS.coreSectionWidth, [112, 952]),
    integerInput('heightUnits', 'Height in slide units', DEFAULTS.heightUnits, [1, 4]),
    quantityInput('frontChamfer', 'Front chamfer', DEFAULTS.frontChamfer, [0.2, 5]),
    enumInput('mountingMethod', 'Pull mounting', [
      { id: 'HANDLE', name: 'Printed handle' },
      { id: 'SCREW_SINGLE', name: 'Single screw hole' },
      { id: 'SCREW_DOUBLE', name: 'Double screw holes' },
    ], DEFAULTS.mountingMethod),
    quantityInput('pullScrewDiameter', 'Pull screw diameter', DEFAULTS.pullScrewDiameter, [2, 12]),
    quantityInput('pullScrewSpacing', 'Pull screw spacing', DEFAULTS.pullScrewSpacing, [20, 300]),
    quantityInput('pullHeightAdjustment', 'Pull height adjustment', DEFAULTS.pullHeightAdjustment, [-30, 30]),
    booleanInput('frontRecess', 'Inlay recess', DEFAULTS.frontRecess),
    quantityInput('recessDepth', 'Inlay recess depth', DEFAULTS.recessDepth, [0.1, 3]),
    quantityInput('recessInset', 'Inlay recess inset', DEFAULTS.recessInset, [0, 5]),
  ],
  steps: [
    { key: 'outline', make: () => outlineSketch().build() },
    { key: 'slab', make: (ids) => extrude({ name: 'Drawer front slab', regions: q.sketchRegions(ids.outline), depth: `${THICKNESS} mm` }) },
    // The face that shows is the one the slab starts from, so its four edges are the start cap's.
    {
      key: 'faceEdges',
      make: (ids) => queryVariable({
        name: 'frontFaceEdges', description: 'The four edges of the face that shows',
        query: `query=qCapEntity(makeId("${ids.slab}"), CapType.START, EntityType.EDGE);`,
      }),
    },
    { key: 'faceChamfer', make: () => chamfer({ name: 'Front chamfer', edges: q.variable('frontFaceEdges'), width: '#frontChamfer' }) },

    // The tails stop where the drawer box's front wall was cut down, so their plane is that height
    // and they run from it towards the bottom of the front.
    { key: 'tailPlane', make: () => suppressedByInput(offsetPlane({ name: 'Dovetail top', plane: q.plane('Front'), offset: TAIL_TOP, oppositeDirection: true }), 'frontRecess', true) },
    { key: 'tails', make: (ids) => suppressedByInput(tailSketch(faceOf(ids.tailPlane)).build(), 'frontRecess', true) },
    { key: 'tailBodies', make: (ids) => suppressedByInput(extrude({ name: 'Dovetails', regions: q.sketchRegions(ids.tails), operation: 'ADD', depth: TAIL_LENGTH }), 'frontRecess', true) },

    { key: 'handleScrews', make: () => onlyFor('HANDLE')(pairSketch('Handle screw holes', 'screw', HANDLE_SPACING / 2, `${HANDLE_SPACING / 2} mm`, HANDLE_SCREW_DIAMETER, `${HANDLE_SCREW_DIAMETER} mm`, `(${HEIGHT})/2`).build()) },
    { key: 'handleScrewCut', make: (ids) => onlyFor('HANDLE')(extrude({ name: 'Handle screw holes', regions: q.sketchRegions(ids.handleScrews), operation: 'REMOVE', throughAll: true, symmetric: true })) },
    { key: 'singleHole', make: () => onlyFor('SCREW_SINGLE')(centreSketch('Pull screw hole', 'pullScrew', '#pullScrewDiameter', SCREW_CENTRE).build()) },
    { key: 'singleHoleCut', make: (ids) => onlyFor('SCREW_SINGLE')(extrude({ name: 'Pull screw hole', regions: q.sketchRegions(ids.singleHole), operation: 'REMOVE', throughAll: true, symmetric: true })) },
    { key: 'doubleHoles', make: () => onlyFor('SCREW_DOUBLE')(pairSketch('Pull screw holes', 'pullScrew', DEFAULTS.pullScrewSpacing / 2, '#pullScrewSpacing/2', DEFAULTS.pullScrewDiameter, '#pullScrewDiameter', SCREW_CENTRE).build()) },
    { key: 'doubleHoleCut', make: (ids) => onlyFor('SCREW_DOUBLE')(extrude({ name: 'Pull screw holes', regions: q.sketchRegions(ids.doubleHoles), operation: 'REMOVE', throughAll: true, symmetric: true })) },

    { key: 'recess', make: () => suppressedByInput(recessSketch().build(), 'frontRecess', false) },
    { key: 'recessCut', make: (ids) => suppressedByInput(extrude({ name: 'Inlay recess', regions: q.sketchRegions(ids.recess), operation: 'REMOVE', depth: '#recessDepth' }), 'frontRecess', false) },
  ],
  partName: () => 'Drawer Front',
  checks: [
    { label: 'defaults', configuration: null, expect: expectFront(REFERENCE.defaults), scad: scad({}), minFaceArea: 10 },
    { label: 'two slide units high', configuration: { heightUnits: '2' }, expect: expectFront(REFERENCE.units2), scad: scad({}, 2), minFaceArea: 10 },
    { label: 'coreSectionWidth 280', configuration: { coreSectionWidth: 280 }, expect: expectFront(REFERENCE.width280), scad: scad({ Core_Section_Width: 280 }), minFaceArea: 10 },
    { label: 'single screw hole', configuration: { mountingMethod: 'SCREW_SINGLE' }, expect: expectFront(REFERENCE.single), scad: scad({ Drawer_Mounting_Method: 'Screw Holes - Single' }), minFaceArea: 10 },
    { label: 'double screw holes', configuration: { mountingMethod: 'SCREW_DOUBLE' }, expect: expectFront(REFERENCE.double), scad: scad({ Drawer_Mounting_Method: 'Screw Holes - Double' }), minFaceArea: 10 },
    { label: 'inlay recess', configuration: { frontRecess: true }, expect: expectFront(REFERENCE.recess), scad: scad({ Drawer_Front_Recess: true }), minFaceArea: 10 },
    { label: 'front chamfer 3 mm', configuration: { frontChamfer: 3 }, expect: expectFront(REFERENCE.chamfer3) },
  ],
};

/**
 * The OpenSCAD render of DrawerFront() with the given customizer overrides. `back()` carries the
 * module's centred frame onto this studio's, whose datum is the slab's bottom edge.
 */
function scad(assignments, units = 1) {
  return {
    include: 'Deskware/Deskware_Main.scad',
    assignments: { Show_Plate: 99, MakerWorld_Render_Mode: true, ...assignments },
    call: `back(${units}*${SLIDE_SPACING / 2} - ${VERTICAL_CLEARANCE / 2}) DrawerFront(height_units = ${units}, inside_width = Drawer_Outside_Width - DrawerThickness*2, anchor=BOT);`,
  };
}
