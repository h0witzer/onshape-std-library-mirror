// baseplateEndRound.mjs — the Deskware rounded Baseplate End as a configurable Part Studio.
//
// Source: QuackWorks `Deskware/Deskware_Main.scad`, module BasePlateEndRounded with
// style = "Rounded". Everything about the body is round: a cylinder the depth of the baseplate
// across, chamfered 5 mm at the bottom, carrying the same 3 mm interface lip and the same tray as
// the baseplate's swept profile. So rather than an extrude with chamfers cut into it, the whole
// body is ONE revolve of the section those chamfers describe — the section is the baseplate's own
// profile read from the middle outwards.
//
// Onto that go the pieces the baseplate also carries: a support block under the top plate with
// dovetail keyways, a tab standing into the top plate's pocket, and two HOK connector cutouts. The
// plate is halved last, as the source does, so the copies that fall outside simply go.
import { SketchBuilder } from '../../sketch.mjs';
import {
  extrude, revolve, chamfer, translateBodies, booleanBodies, derivePartStudio, mateConnector,
  mirrorParts, offsetPlane, loft, queryVariable, q,
} from '../../features.mjs';
import { quantityInput } from '../../lib.mjs';
import { KEYWAY_FLOOR_SECTION, KEYWAY_MOUTH_SECTION, DOVETAIL_SLIDE, DOVETAIL_SPACING, keywaySketch } from './dovetail.mjs';

const DEFAULTS = { coreSectionDepth: 196.5 };

// Deskware constants (Deskware_Main.scad, hidden section).
const CLEARANCE = 0.15;
const THICKNESS = 19; // Base_Plate_Thickness
const BOTTOM_CHAMFER = 5; // Baseplate_Bottom_Chamfer
const INTERFACE_CHAMFER = 3; // Top_Bot_Plates_Interface_Chamfer
const RESTING_SURFACE = 7.5; // Minimum_Flat_Resting_Surface
const TILE_THICKNESS = 11.5;
const TRAY_CHAMFER = THICKNESS - TILE_THICKNESS; // 7.5
const LIP_HEIGHT = THICKNESS + INTERFACE_CHAMFER; // 22, the full height including the lip
const GRID_UNIT = 28;
const DEPTH_OVER_CORE = 10.5;
const DEPTH_CLEARANCE = 18; // Grid_Min_Depth_Clearance
const SUPPORT_ACROSS = GRID_UNIT * 2.5 - 2; // 68
const SUPPORT_ALONG = GRID_UNIT * 4; // 112
const SUPPORT_HEIGHT = THICKNESS - 4; // 15
const TAB_WIDTH = 3;
const TAB_ACROSS = 20;
const TAB_HEIGHT = THICKNESS + 4;
const TAB_FROM_END = 6;
const TAB_CHAMFER = 0.5;
const HOK_INSET = 4.5;
const CUTOUT_HEIGHT = 15.2;

const DEPTH = `#coreSectionDepth + ${DEPTH_OVER_CORE} mm`;
const RADIUS = `(${DEPTH})/2`;
const GRID_ALONG = `floor(((${DEPTH}) - ${2 * DEPTH_CLEARANCE} mm)/(${GRID_UNIT} mm) + 0.0001)`;
const isEven = (units) => `((${units})/2 == floor((${units})/2))`;
const HOK_SPACING = `(${isEven(GRID_ALONG)} ? ${3 * GRID_UNIT} mm : ${2 * GRID_UNIT} mm)`;

const floorOf = (value) => Math.floor(value + 0.0001);
const nominal = { depth: DEFAULTS.coreSectionDepth + DEPTH_OVER_CORE };
nominal.radius = nominal.depth / 2;
nominal.gridAlong = floorOf((nominal.depth - 2 * DEPTH_CLEARANCE) / GRID_UNIT);
nominal.hokSpacing = nominal.gridAlong % 2 === 0 ? 3 * GRID_UNIT : 2 * GRID_UNIT;

/**
 * The section that becomes the whole body, on the Front plane with its x the radius and its y the
 * height, traced from the axis out along the bottom and back in along the tray floor. It is the
 * baseplate's own profile: a 5 mm chamfer up from the bottom, the wall, the 3 mm interface lip, the
 * flat the top plate rests on, and the 45-degree run down into the tray.
 */
function sectionSketch() {
  const { radius } = nominal;
  const sketch = new SketchBuilder({ name: 'Plate section', plane: 'Front' });
  const shelf = radius - INTERFACE_CHAMFER - RESTING_SURFACE;
  sketch.loop('section', { start: [0, 0], heading: 0 }).run([
    ['move', radius - BOTTOM_CHAMFER, `(${RADIUS}) - ${BOTTOM_CHAMFER} mm`],
    ['left', 45], ['move', BOTTOM_CHAMFER * Math.SQRT2, `(${BOTTOM_CHAMFER} mm)*sqrt(2)`],
    ['left', 45], ['move', LIP_HEIGHT - BOTTOM_CHAMFER, `${LIP_HEIGHT - BOTTOM_CHAMFER} mm`],
    ['left', 135], ['move', INTERFACE_CHAMFER * Math.SQRT2, `(${INTERFACE_CHAMFER} mm)*sqrt(2)`],
    ['right', 45], ['move', RESTING_SURFACE, `${RESTING_SURFACE} mm`],
    ['left', 45], ['move', TRAY_CHAMFER * Math.SQRT2, `(${TRAY_CHAMFER} mm)*sqrt(2)`],
    ['right', 45], ['move', shelf - TRAY_CHAMFER, `(${RADIUS}) - ${INTERFACE_CHAMFER + RESTING_SURFACE + TRAY_CHAMFER} mm`],
    ['left', 90], ['move', TILE_THICKNESS, `${TILE_THICKNESS} mm`],
  ]).close();
  sketch.constructionLine('axis', [0, -10], [0, 10]);
  return sketch;
}

/** The half of the plate that is cut away: the source halves it once everything else is on. */
function halfCutSketch() {
  const sketch = new SketchBuilder({ name: 'Half to remove', plane: 'Top' });
  sketch.rectangle('half', {
    center: [nominal.radius, 0], size: [2 * nominal.radius, 4 * nominal.radius],
    exprs: { cx: RADIUS, cy: '0 mm', w: DEPTH, h: `2*(${DEPTH})` },
  });
  return sketch;
}

/** The block that carries the end of the top plate, centred on the plate. */
function supportSketch() {
  const sketch = new SketchBuilder({ name: 'Top plate support', plane: 'Top' });
  sketch.rectangle('support', {
    center: [0, 0], size: [SUPPORT_ACROSS, SUPPORT_ALONG],
    exprs: { cx: '0 mm', cy: '0 mm', w: `${SUPPORT_ACROSS} mm`, h: `${SUPPORT_ALONG} mm` },
  });
  return sketch;
}

/** The tab that stands up into the top plate's pocket, in the half that survives the cut. */
function tabSketch() {
  const sketch = new SketchBuilder({ name: 'Top plate tab', plane: 'Top' });
  const centre = -(TAB_FROM_END + TAB_WIDTH / 2);
  sketch.rectangle('tab', {
    center: [centre, 0], size: [TAB_WIDTH, TAB_ACROSS],
    exprs: { cx: `${centre} mm`, cy: '0 mm', w: `${TAB_WIDTH} mm`, h: `${TAB_ACROSS} mm` },
  });
  return sketch;
}

const REFERENCE = {
  defaults: { volume: 245469.915, size: [103.5, 207, 23] },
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
    detail: `${size.map((v) => v.toFixed(3)).join(' x ')}, cut face at x = ${body.max[0].toFixed(3)}`,
  });
  const err = (body.volume - ref.volume) / ref.volume;
  results.push({
    name: 'volume against OpenSCAD',
    ok: Math.abs(err) < 0.002,
    detail: `${body.volume.toFixed(3)} mm3 vs ${ref.volume} (${(err * 100).toFixed(3)}%)`,
  });
  return results;
};

/** The OpenSCAD render of the rounded baseplate end. */
function scad(assignments) {
  return {
    include: 'Deskware/Deskware_Main.scad',
    assignments: { Show_Plate: 99, MakerWorld_Render_Mode: true, ...assignments },
    call: 'BasePlateEndRounded(width = Base_Plate_Width, depth = Base_Plate_Depth, height = Base_Plate_Thickness, half=LEFT, style="Rounded");',
  };
}

export const model = {
  name: 'Baseplate End Round',
  references: { hokConnector: 'HOK Connector' },
  configuration: [
    quantityInput('coreSectionDepth', 'Core section depth', DEFAULTS.coreSectionDepth, [112.5, 840.5]),
  ],
  steps: [
    { key: 'section', make: () => sectionSketch().build() },
    { key: 'body', make: (ids) => revolve({ name: 'Plate body', regions: q.sketchRegions(ids.section), axis: q.constructionEdges(ids.section) }) },

    { key: 'supports', make: () => supportSketch().build() },
    { key: 'supportBody', make: (ids) => extrude({ name: 'Support body', regions: q.sketchRegions(ids.supports), depth: `${SUPPORT_HEIGHT} mm` }) },
    { key: 'supportEdges', make: (ids) => queryVariable({ name: 'supportTopEdges', description: 'The top of the support block', query: `query=qCapEntity(makeId("${ids.supportBody}"), CapType.END, EntityType.EDGE);` }) },
    { key: 'supportChamfer', make: () => chamfer({ name: 'Support chamfer', edges: q.variable('supportTopEdges'), width: `${TRAY_CHAMFER} mm` }) },
    { key: 'supportPlace', make: (ids) => translateBodies({ name: 'Raise the support', bodies: q.bodiesOf(ids.supportBody), dz: `${THICKNESS - SUPPORT_HEIGHT} mm` }) },
    { key: 'supportJoin', make: (ids) => booleanBodies({ name: 'Join the support', operation: 'UNION', tools: q.bodiesOfAll([ids.body, ids.supportBody]) }) },

    { key: 'tabs', make: () => tabSketch().build() },
    { key: 'tabBody', make: (ids) => extrude({ name: 'Tab body', regions: q.sketchRegions(ids.tabs), depth: `${TAB_HEIGHT} mm` }) },
    { key: 'tabEdges', make: (ids) => queryVariable({ name: 'tabEdges', description: 'Every edge of the tab but the ones at its base', query: `query=qSubtraction(qCreatedBy(makeId("${ids.tabBody}"), EntityType.EDGE), qCapEntity(makeId("${ids.tabBody}"), CapType.START, EntityType.EDGE));` }) },
    { key: 'tabChamfer', make: () => chamfer({ name: 'Tab chamfer', edges: q.variable('tabEdges'), width: `${TAB_CHAMFER} mm` }) },
    { key: 'tabJoin', make: (ids) => booleanBodies({ name: 'Join the tab', operation: 'UNION', tools: q.bodiesOfAll([ids.body, ids.tabBody]) }) },

    // grid_copies(spacing = [HOK_Connector_Inset*2 - clearance*2, HOK_Connector_Spacing_Depth]):
    // four cutouts, of which the two at negative x survive the halving.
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

    // The keyways open on the face that meets the core baseplate, opposite the ones in the
    // baseplate's own support blocks, so a male dovetail bridges the joint.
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

    { key: 'halfCut', make: () => halfCutSketch().build() },
    { key: 'halfRemove', make: (ids) => extrude({ name: 'Halve the plate', regions: q.sketchRegions(ids.halfCut), operation: 'REMOVE', depth: `4*${LIP_HEIGHT} mm`, symmetric: true }) },
  ],
  partName: () => 'Baseplate End Round',
  checks: [
    { label: 'defaults', configuration: null, expect: expectEnd(REFERENCE.defaults), scad: scad({}), minFaceArea: 130 },
  ],
};

