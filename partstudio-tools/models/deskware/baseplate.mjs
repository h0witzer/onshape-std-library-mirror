// baseplate.mjs — the Deskware Baseplate as a configurable Part Studio.
//
// Source: QuackWorks `Deskware/Deskware_Main.scad`, module basePlateBuilderPath with arc = 0. The
// largest part in the system: an eleven-sided profile swept along the width, a tray sunk into its
// middle holding an openGrid board, a support block under each end of the top plate, a tab at each
// end that stands up into the top plate's pockets, and HOK connector cutouts in the side walls and
// the back.
//
// The profile is not symmetric. Its front carries a 5 mm chamfer at the bottom and its back does
// not, and the whole plate sits 2 mm forward of centre so its front face lines up with the top
// plate's while its back stops 4 mm short — the difference the source calls
// Top_Plate_Baseplate_Depth_Difference. That 2 mm holds at any depth, so it stays a literal here.
//
// The grid is the openGrid Board studio derived at 11.5 mm with its tile counts written as
// expressions of this studio's inputs, sunk into a pocket cut up from the bottom face so the tiles
// finish flush with the tray floor.
import { SketchBuilder, quantityParam, booleanParam } from '../../sketch.mjs';
import {
  extrude, chamfer, translateBodies, booleanBodies, derivePartStudio, mateConnector, mirrorParts, offsetPlane, loft, queryVariable, q,
} from '../../features.mjs';
import { quantityInput, integerInput, booleanInput } from '../../lib.mjs';
import { KEYWAY_FLOOR_SECTION, KEYWAY_MOUTH_SECTION, DOVETAIL_SLIDE, DOVETAIL_SPACING, keywaySketch } from './dovetail.mjs';

const DEFAULTS = { coreSectionWidth: 196, coreSectionDepth: 196.5, additionalTopPlateSupport: 1, centreGridOnPlate: true };

// Deskware constants (Deskware_Main.scad, hidden section).
const CLEARANCE = 0.15;
const THICKNESS = 19; // Base_Plate_Thickness
const BOTTOM_CHAMFER = 5; // Baseplate_Bottom_Chamfer, on the front edge only
const INTERFACE_CHAMFER = 3; // Top_Bot_Plates_Interface_Chamfer
const RESTING_SURFACE = 7.5; // Minimum_Flat_Resting_Surface
const TILE_THICKNESS = 11.5;
const TRAY_CHAMFER = THICKNESS - TILE_THICKNESS; // the 45-degree run from the shelf down to the tray
const TRAY_INSET = INTERFACE_CHAMFER + RESTING_SURFACE + TRAY_CHAMFER; // 18, front face to tray floor
const GRID_UNIT = 28; // openGridSize
const DEPTH_OVER_CORE = 10.5; // Base_Plate_Depth over Core_Section_Depth
const FORWARD_OF_CENTRE = 2; // (Top_Plate_Depth - Base_Plate_Depth)/2
const SIDE_CLEARANCE = 11; // Grid_Min_Side_Clearance, Riser_Width/2
const DEPTH_CLEARANCE = 18; // Grid_Min_Depth_Clearance
const SUPPORT_FOOT = 6.8; // how high the support block starts, openGrid's own default thickness
const TAB_WIDTH = 3;
const TAB_ACROSS = 20;
const TAB_HEIGHT = THICKNESS + 4; // height + TabProtrusionHeight
const TAB_FROM_END = 6;
const TAB_CHAMFER = 0.5;
const HOK_INSET = 4.5;
const CUTOUT_HEIGHT = 15.2;

const WIDTH = `#coreSectionWidth - ${2 * CLEARANCE} mm`;
const DEPTH = `#coreSectionDepth + ${DEPTH_OVER_CORE} mm`;
// The 0.0001 absorbs the metre-based evaluation of an exact-integer ratio; see the README.
const GRID_ACROSS = `floor((#coreSectionWidth - ${2 * SIDE_CLEARANCE} mm)/(${GRID_UNIT} mm) + 0.0001)`;
const GRID_ALONG = `floor(((${DEPTH}) - ${2 * DEPTH_CLEARANCE} mm)/(${GRID_UNIT} mm) + 0.0001)`;
const isEven = (units) => `((${units})/2 == floor((${units})/2))`;
// HOK_Connector_Spacing_Depth, and Default_HOK_Connector_Spacing_Back.
const HOK_SPACING_SIDE = `(${isEven(GRID_ALONG)} ? ${3 * GRID_UNIT} mm : ${2 * GRID_UNIT} mm)`;
const HOK_SPACING_BACK = `min(${GRID_UNIT} mm*((${GRID_ACROSS}) - 1), ${isEven(GRID_ACROSS)} ? ${3 * GRID_UNIT} mm : ${4 * GRID_UNIT} mm)`;
// The support block is as deep as four grid units, or three when the grid runs an odd number.
const SUPPORT_ACROSS = `${GRID_UNIT} mm*(#additionalTopPlateSupport + 0.5)`;
const SUPPORT_ALONG = `${GRID_UNIT} mm*(${isEven(GRID_ALONG)} ? 4 : 3)`;
const CENTRE_LINE = `${-FORWARD_OF_CENTRE} mm`;
// The SCAD centres the grid on the ORIGIN while the plate sits 2 mm forward of it, which leaves
// 3.5 mm of tray in front of the grid and -0.5 mm behind — the pocket overhangs the tray's back
// edge and bites into the base of the back chamfer. Centring the grid on the plate instead gives
// 1.5 mm at both ends. The input reproduces the source's placement when it is turned off, which is
// what the face checks against the render use.
const GRID_CENTRE = `(#centreGridOnPlate ? ${CENTRE_LINE} : 0 mm)`;

// Where each HOK connector cutout sits: two in each side wall, turned so the connector's thickness
// runs into the wall, and two in the back wall left as they come.
const SIDE_X = `(${WIDTH})/2 - ${HOK_INSET - CLEARANCE} mm`;
const BACK_X = `(${HOK_SPACING_BACK})/2`;
const BACK_Y = `${CENTRE_LINE} + (${DEPTH})/2 - ${HOK_INSET} mm`;
const SIDE_NEAR = `${CENTRE_LINE} - (${HOK_SPACING_SIDE})/2`;
const SIDE_FAR = `${CENTRE_LINE} + (${HOK_SPACING_SIDE})/2`;
const HOK_LOCATIONS = [
  { key: 'hokLeftFront', name: 'HOK cutout, left front', dx: `-(${SIDE_X})`, dy: SIDE_NEAR, rotation: '90 deg' },
  { key: 'hokLeftBack', name: 'HOK cutout, left back', dx: `-(${SIDE_X})`, dy: SIDE_FAR, rotation: '90 deg' },
  { key: 'hokRightFront', name: 'HOK cutout, right front', dx: SIDE_X, dy: SIDE_NEAR, rotation: '90 deg' },
  { key: 'hokRightBack', name: 'HOK cutout, right back', dx: SIDE_X, dy: SIDE_FAR, rotation: '90 deg' },
  { key: 'hokRearLeft', name: 'HOK cutout, rear left', dx: `-(${BACK_X})`, dy: BACK_Y, rotation: '0 deg' },
  { key: 'hokRearRight', name: 'HOK cutout, rear right', dx: BACK_X, dy: BACK_Y, rotation: '0 deg' },
];

const floorOf = (value) => Math.floor(value + 0.0001);
const nominal = {
  width: DEFAULTS.coreSectionWidth - 2 * CLEARANCE,
  depth: DEFAULTS.coreSectionDepth + DEPTH_OVER_CORE,
};
nominal.gridAcross = floorOf((DEFAULTS.coreSectionWidth - 2 * SIDE_CLEARANCE) / GRID_UNIT);
nominal.gridAlong = floorOf((nominal.depth - 2 * DEPTH_CLEARANCE) / GRID_UNIT);
nominal.front = -nominal.depth / 2 - FORWARD_OF_CENTRE;
nominal.back = nominal.front + nominal.depth;
nominal.supportAcross = GRID_UNIT * (DEFAULTS.additionalTopPlateSupport + 0.5);
nominal.supportAlong = GRID_UNIT * (nominal.gridAlong % 2 === 0 ? 4 : 3);
nominal.hokSpacingSide = nominal.gridAlong % 2 === 0 ? 3 * GRID_UNIT : 2 * GRID_UNIT;
nominal.hokSpacingBack = Math.min(GRID_UNIT * (nominal.gridAcross - 1), nominal.gridAcross % 2 === 0 ? 3 * GRID_UNIT : 4 * GRID_UNIT);

/**
 * The swept profile, on the Right plane so its own x runs along the plate's depth and its y up.
 * Traced clockwise from the foot of the front chamfer, up the front lip, down into the tray and
 * back up the other side. The back has no bottom chamfer, which is why the loop is not symmetric.
 */
function profileSketch() {
  const { front, back, depth } = nominal;
  const sketch = new SketchBuilder({ name: 'Plate profile', plane: 'Right' });
  const interfaceDiagonal = `(${INTERFACE_CHAMFER} mm)*sqrt(2)`;
  const trayDiagonal = `(${TRAY_CHAMFER} mm)*sqrt(2)`;
  sketch.loop('profile', {
    start: [front + BOTTOM_CHAMFER, 0], heading: 135,
    anchor: { x: `(${DEPTH})/2 + ${FORWARD_OF_CENTRE - BOTTOM_CHAMFER} mm` },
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

/** The tray pocket the openGrid board drops into, centred on the origin. */
function gridPocketSketch() {
  const sketch = new SketchBuilder({ name: 'Grid pocket', plane: 'Top' });
  sketch.rectangle('pocket', {
    center: [0, -FORWARD_OF_CENTRE], size: [nominal.gridAcross * GRID_UNIT, nominal.gridAlong * GRID_UNIT],
    exprs: { cx: '0 mm', cy: GRID_CENTRE, w: `${GRID_UNIT} mm*(${GRID_ACROSS})`, h: `${GRID_UNIT} mm*(${GRID_ALONG})` },
  });
  return sketch;
}

/** The two blocks that carry the ends of the top plate, one inside each end of the baseplate. */
function supportSketch() {
  const sketch = new SketchBuilder({ name: 'Top plate supports', plane: 'Top' });
  const centre = nominal.width / 2 - nominal.supportAcross / 2;
  const centreExpr = `(${WIDTH})/2 - (${SUPPORT_ACROSS})/2`;
  for (const [id, sign] of [['supportRight', 1], ['supportLeft', -1]]) {
    sketch.rectangle(id, {
      center: [sign * centre, -FORWARD_OF_CENTRE], size: [nominal.supportAcross, nominal.supportAlong],
      exprs: { cx: sign > 0 ? centreExpr : `-(${centreExpr})`, cy: CENTRE_LINE, w: SUPPORT_ACROSS, h: SUPPORT_ALONG },
    });
  }
  return sketch;
}

/** The two tabs that stand up into the top plate's pockets. */
function tabSketch() {
  const sketch = new SketchBuilder({ name: 'Top plate tabs', plane: 'Top' });
  const centre = nominal.width / 2 - (TAB_FROM_END + TAB_WIDTH / 2);
  const centreExpr = `(${WIDTH})/2 - ${TAB_FROM_END + TAB_WIDTH / 2} mm`;
  for (const [id, sign] of [['tabRight', 1], ['tabLeft', -1]]) {
    sketch.rectangle(id, {
      center: [sign * centre, -FORWARD_OF_CENTRE], size: [TAB_WIDTH, TAB_ACROSS],
      exprs: { cx: sign > 0 ? centreExpr : `-(${centreExpr})`, cy: CENTRE_LINE, w: `${TAB_WIDTH} mm`, h: `${TAB_ACROSS} mm` },
    });
  }
  return sketch;
}

/** A fixed construction line through the origin along the sketch plane's y axis. */
function axisSketch(name, plane) {
  const sketch = new SketchBuilder({ name, plane });
  sketch.constructionLine('axis', [0, -10], [0, 10]);
  return sketch;
}

// The two size configurations both land the grid on an ODD number of units, which flips the HOK
// side spacing to 56, the back spacing to 112 and the support blocks to three units deep.
const REFERENCE = {
  defaults: { volume: 332759.943, size: [195.7, 207, 23], min: [-97.85, -105.5, 0] },
  width280: { volume: 424142.148, size: [279.7, 207, 23], min: [-139.85, -105.5, 0] },
  depth280: { volume: 373785.545, size: [195.7, 291, 23], min: [-97.85, -147.5, 0] },
  support2: { volume: 399510.820, size: [195.7, 207, 23], min: [-97.85, -105.5, 0] },
};

// The SCAD sinks its grid pocket 0.01 mm past the tray floor so the cut leaves no coincident face,
// which leaves a hairline ring of pocket wall standing above the floor. This studio cuts the pocket
// flush, as the project's rule for a fudge that only avoids coincidence says to. Nothing real is
// this thin, so a face under 0.02 mm across cannot be hiding anything.
const SHIFTOUT_SLIVER = {
  reason: "the grid pocket's 0.01 mm shiftout, which this studio cuts flush instead",
  matches: (f) => f.max.some((v, i) => v - f.min[i] <= 0.02),
};

const near = (a, b, tol) => Math.abs(a - b) <= tol;
const expectPlate = (ref) => (bodies) => {
  const results = [{ name: 'one solid body', ok: bodies.length === 1, detail: `${bodies.length} found` }];
  const body = bodies[0];
  if (!body) return results;
  const size = body.max.map((v, i) => v - body.min[i]);
  results.push({
    name: 'size and position',
    ok: size.every((v, i) => near(v, ref.size[i], 0.02)) && body.min.every((v, i) => near(v, ref.min[i], 0.02)),
    detail: `${size.map((v) => v.toFixed(3)).join(' x ')} from ${body.min.map((v) => v.toFixed(2)).join(', ')}`,
  });
  const err = (body.volume - ref.volume) / ref.volume;
  results.push({
    name: 'volume against OpenSCAD',
    ok: Math.abs(err) < 0.002,
    detail: `${body.volume.toFixed(3)} mm3 vs ${ref.volume} (${(err * 100).toFixed(3)}%)`,
  });
  return results;
};

/**
 * The tray floor and the grid, so the check can say whether the grid sits square in the tray. The
 * source's grid is centred on the ORIGIN while the plate is 2 mm forward of it, so its pocket
 * overhangs the tray at the back; this measures what is left in front of and behind the tiles.
 */
const MARGINS = `function(context is Context, queries)
{
    const body = qBodyType(qEverything(EntityType.BODY), BodyType.SOLID);
    const bounds = evBox3d(context, { "topology" : body });
    var trayMin = 1e6; var trayMax = -1e6; var gridMin = 1e6; var gridMax = -1e6;
    for (var f in evaluateQuery(context, qOwnedByBody(body, EntityType.FACE)))
    {
        var p = undefined;
        try { p = evPlane(context, { "face" : f }); }
        if (p == undefined) continue;
        const b = evBox3d(context, { "topology" : f });
        if (p.normal[2] > 0.99 && abs(dot(p.normal, p.origin)/millimeter - ${TILE_THICKNESS}) < 0.02)
        { trayMin = min(trayMin, b.minCorner[1]/millimeter); trayMax = max(trayMax, b.maxCorner[1]/millimeter); }
        if (abs(p.normal[1]) > 0.99 && b.minCorner[2]/millimeter > -0.01 && b.maxCorner[2]/millimeter < ${TILE_THICKNESS - 0.1})
        { gridMin = min(gridMin, b.minCorner[1]/millimeter); gridMax = max(gridMax, b.maxCorner[1]/millimeter); }
    }
    return [{
        "volume" : evVolume(context, { "entities" : body }) / (millimeter * millimeter * millimeter),
        "min" : [bounds.minCorner[0]/millimeter, bounds.minCorner[1]/millimeter, bounds.minCorner[2]/millimeter],
        "max" : [bounds.maxCorner[0]/millimeter, bounds.maxCorner[1]/millimeter, bounds.maxCorner[2]/millimeter],
        "frontMargin" : gridMin - trayMin,
        "backMargin" : trayMax - gridMax
    }];
}`;

/** The grid sits square in the tray, which is the one place this studio departs from its source. */
const expectSquareGrid = (bodies) => {
  const body = bodies[0];
  if (!body) return [{ name: 'one solid body', ok: false, detail: 'none found' }];
  const size = body.max.map((v, i) => v - body.min[i]);
  return [
    { name: 'size and position', ok: size.every((v, i) => near(v, [195.7, 207, 23][i], 0.02)), detail: size.map((v) => v.toFixed(3)).join(' x ') },
    {
      name: 'grid square in the tray',
      ok: near(body.frontMargin, body.backMargin, 0.02) && body.frontMargin > 0.5,
      detail: `${body.frontMargin.toFixed(2)} mm in front, ${body.backMargin.toFixed(2)} mm behind`,
    },
  ];
};

/** The OpenSCAD render of the straight baseplate with the given customizer overrides. */
function scad(assignments) {
  return {
    include: 'Deskware/Deskware_Main.scad',
    assignments: { Show_Plate: 99, MakerWorld_Render_Mode: true, ...assignments },
    call: 'basePlateBuilderPath(Base_Plate_Depth, Base_Plate_Width, anchor=BOT);',
  };
}

export const model = {
  name: 'Baseplate',
  references: { board: 'openGrid Board', hokConnector: 'HOK Connector' },
  configuration: [
    quantityInput('coreSectionWidth', 'Core section width', DEFAULTS.coreSectionWidth, [112, 952]),
    quantityInput('coreSectionDepth', 'Core section depth', DEFAULTS.coreSectionDepth, [112.5, 840.5]),
    integerInput('additionalTopPlateSupport', 'Top plate support units', DEFAULTS.additionalTopPlateSupport, [1, 8]),
    booleanInput('centreGridOnPlate', 'Centre the grid on the plate', DEFAULTS.centreGridOnPlate),
  ],
  steps: [
    { key: 'profile', make: () => profileSketch().build() },
    { key: 'body', make: (ids) => extrude({ name: 'Plate body', regions: q.sketchRegions(ids.profile), depth: WIDTH, symmetric: true }) },

    { key: 'gridPocket', make: () => gridPocketSketch().build() },
    { key: 'gridCut', make: (ids) => extrude({ name: 'Grid pocket', regions: q.sketchRegions(ids.gridPocket), operation: 'REMOVE', depth: `${TILE_THICKNESS} mm` }) },
    {
      key: 'board',
      make: (ids, refs) => derivePartStudio({
        name: 'openGrid board',
        reference: refs.board,
        partQuery: 'query = qBodyType(qEverything(EntityType.BODY), BodyType.SOLID);',
        configuration: [
          quantityParam('tileSize', `${GRID_UNIT} mm`),
          quantityParam('tileThickness', `${TILE_THICKNESS} mm`),
          quantityParam('boardWidth', GRID_ACROSS, true),
          quantityParam('boardHeight', GRID_ALONG, true),
          booleanParam('lite', false),
        ],
      }),
    },
    { key: 'boardPlace', make: (ids) => translateBodies({ name: 'Seat the board in the tray', bodies: q.bodiesOf(ids.board), dy: GRID_CENTRE, dz: `${TILE_THICKNESS / 2} mm` }) },
    { key: 'boardJoin', make: (ids) => booleanBodies({ name: 'Join the board', operation: 'UNION', tools: q.bodiesOfAll([ids.body, ids.board]) }) },

    { key: 'supports', make: () => supportSketch().build() },
    { key: 'supportBodies', make: (ids) => extrude({ name: 'Top plate support bodies', regions: q.sketchRegions(ids.supports), depth: `${THICKNESS - SUPPORT_FOOT} mm` }) },
    // chamfer=height-Tile_Thickness on the top edges, except=LEFT: every top edge but the one at
    // the plate's own end, which is the outermost of the four running along the depth.
    {
      key: 'supportEdges',
      make: (ids) => {
        const top = `qCapEntity(makeId("${ids.supportBodies}"), CapType.END, EntityType.EDGE)`;
        const alongDepth = `qParallelEdges(${top}, vector(0, 1, 0))`;
        return queryVariable({
          name: 'supportTopEdges', description: 'The top of each support block, less the edge at the plate end',
          query: `query=qSubtraction(${top}, qUnion([qFarthestAlong(${alongDepth}, vector(1, 0, 0)), qFarthestAlong(${alongDepth}, vector(-1, 0, 0))]));`,
        });
      },
    },
    { key: 'supportChamfer', make: () => chamfer({ name: 'Support chamfer', edges: q.variable('supportTopEdges'), width: `${TRAY_CHAMFER} mm` }) },
    { key: 'supportPlace', make: (ids) => translateBodies({ name: 'Raise the supports', bodies: q.bodiesOf(ids.supportBodies), dz: `${SUPPORT_FOOT} mm` }) },
    { key: 'supportJoin', make: (ids) => booleanBodies({ name: 'Join the supports', operation: 'UNION', tools: q.bodiesOfAll([ids.body, ids.supportBodies]) }) },

    { key: 'tabs', make: () => tabSketch().build() },
    { key: 'tabBodies', make: (ids) => extrude({ name: 'Tab bodies', regions: q.sketchRegions(ids.tabs), depth: `${TAB_HEIGHT} mm` }) },
    {
      key: 'tabEdges',
      make: (ids) => queryVariable({
        name: 'tabEdges', description: 'Every edge of the tabs but the ones at their base',
        query: `query=qSubtraction(qCreatedBy(makeId("${ids.tabBodies}"), EntityType.EDGE), qCapEntity(makeId("${ids.tabBodies}"), CapType.START, EntityType.EDGE));`,
      }),
    },
    { key: 'tabChamfer', make: () => chamfer({ name: 'Tab chamfer', edges: q.variable('tabEdges'), width: `${TAB_CHAMFER} mm` }) },
    { key: 'tabJoin', make: (ids) => booleanBodies({ name: 'Join the tabs', operation: 'UNION', tools: q.bodiesOfAll([ids.body, ids.tabBodies]) }) },

    // One derive, six locations. A derive places an instance at every mate connector it is given,
    // and a second derive of the same source is rejected, so the copies and their orientations are
    // carried by the connectors rather than by a chain of mirrors.
    ...HOK_LOCATIONS.map((loc) => ({
      key: loc.key,
      make: () => mateConnector({ name: loc.name, dx: loc.dx, dy: loc.dy, dz: `${CUTOUT_HEIGHT / 2} mm`, rotation: loc.rotation }),
    })),
    {
      key: 'hokTools',
      make: (ids, refs) => derivePartStudio({
        name: 'HOK cutout tools',
        reference: refs.hokConnector,
        partQuery: `query = qUnion([ qCreatedBy(makeId("${refs.hokConnector.features['Cutout tool body']}"), EntityType.BODY) ]);`,
        locations: q.mateConnectors(HOK_LOCATIONS.map((loc) => ids[loc.key])),
      }),
    },
    { key: 'keywayFloor', make: () => offsetPlane({ name: 'Keyway floor', plane: q.plane('Top'), offset: `${THICKNESS - DOVETAIL_SLIDE} mm` }) },
    { key: 'keywayTop', make: () => offsetPlane({ name: 'Keyway mouth', plane: q.plane('Top'), offset: `${THICKNESS} mm` }) },
    ...[['keywayLower', KEYWAY_FLOOR_SECTION, 'keywayFloor', 'Keyway at the floor'], ['keywayUpper', KEYWAY_MOUTH_SECTION, 'keywayTop', 'Keyway at the mouth']].map(([key, section, plane, name]) => ({
      key,
      make: (ids) => keywaySketch({
        name, section, plane: `query=qCreatedBy(makeId("${ids[plane]}"), EntityType.FACE);`,
        faceAt: { value: -nominal.width / 2, expression: `-(${WIDTH})/2` }, inward: 1,
        centre: { value: -FORWARD_OF_CENTRE - DOVETAIL_SPACING / 2, expression: `${CENTRE_LINE} - ${DOVETAIL_SPACING / 2} mm` },
      }).build(),
    })),
    { key: 'keywayTool', make: (ids) => loft({ name: 'Keyway tool', profiles: [q.sketchRegions(ids.keywayLower), q.sketchRegions(ids.keywayUpper)] }) },
    { key: 'keywayPlane', make: () => offsetPlane({ name: 'Support block centre line', plane: q.plane('Front'), offset: `${FORWARD_OF_CENTRE} mm` }) },
    { key: 'keywayPair', make: (ids) => mirrorParts({ name: 'Keyway tools front and back', bodies: q.bodiesOf(ids.keywayTool), plane: `query=qCreatedBy(makeId("${ids.keywayPlane}"), EntityType.FACE);` }) },
    { key: 'keywayBothEnds', make: (ids) => mirrorParts({ name: 'Keyway tools both ends', bodies: q.bodiesOfAll([ids.keywayTool, ids.keywayPair]), plane: q.plane('Right') }) },
    { key: 'dovetailCut', make: (ids) => booleanBodies({ name: 'Dovetail keyways', operation: 'SUBTRACTION', tools: q.bodiesOfAll([ids.keywayTool, ids.keywayPair, ids.keywayBothEnds]), targets: q.bodiesOf(ids.body) }) },
    { key: 'hokCuts', make: (ids) => booleanBodies({ name: 'HOK cutouts', operation: 'SUBTRACTION', tools: q.bodiesOf(ids.hokTools), targets: q.bodiesOf(ids.body) }) },
  ],
  partName: () => 'Baseplate',
  checks: [
    // The default corrects the source; the four that follow ask for the source's own placement so
    // they can be compared face for face against its render.
    { label: 'grid centred on the plate (the default)', configuration: null, measure: MARGINS, expect: expectSquareGrid },
    { label: 'defaults', configuration: { centreGridOnPlate: false }, expect: expectPlate(REFERENCE.defaults), scad: scad({}), minFaceArea: 2, knownDeviations: [SHIFTOUT_SLIVER] },
    { label: 'coreSectionWidth 280', configuration: { coreSectionWidth: 280, centreGridOnPlate: false }, expect: expectPlate(REFERENCE.width280), scad: scad({ Core_Section_Width: 280 }), minFaceArea: 2, knownDeviations: [SHIFTOUT_SLIVER] },
    { label: 'coreSectionDepth 280.5', configuration: { coreSectionDepth: 280.5, centreGridOnPlate: false }, expect: expectPlate(REFERENCE.depth280), scad: scad({ Core_Section_Depth: 280.5 }), minFaceArea: 2, knownDeviations: [SHIFTOUT_SLIVER] },
    { label: 'two support units', configuration: { additionalTopPlateSupport: '2', centreGridOnPlate: false }, expect: expectPlate(REFERENCE.support2), scad: scad({ Additional_Top_Plate_Support: 2 }), minFaceArea: 2, knownDeviations: [SHIFTOUT_SLIVER] },
  ],
};
