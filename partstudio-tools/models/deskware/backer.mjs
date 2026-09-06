// backer.mjs — the Deskware Backer as a configurable Part Studio.
//
// Source: `Deskware_Main.scad`, module Backer. A 12.5 mm plate, Core_Section_Width less clearance
// wide and Core_Section_Height high, with: a window holding an openGrid board flush with the back
// face (as many 28 mm tiles as fit, 11 mm clear of each side, 2 mm up from the bottom); notches in
// its two front corners where the risers overlap it; two tabs on the notch faces that reach 8 mm
// into the risers' pockets; two HOK cutouts in the top face near the back; and, only when the
// grid comes within 17 mm of the top, two solid blocks filling the top-row tiles behind the
// cutouts so the connectors have something to bite.
//
// The board is DERIVED from the openGrid Board studio with its tile counts set from this studio's
// inputs, and the cutout tool from the HOK Connector studio. Inputs mirror Core_Section_Width and
// Total_Height; Deskware's fixed numbers stay literal in the expressions. Reference volumes are
// OpenSCAD renders of Backer() (docs/specs/DESKWARE_PORT_SPEC.md).
import { SketchBuilder, quantityParam, booleanParam } from '../../sketch.mjs';
import {
  extrude, chamfer, mirrorParts, rotateBodies, translateBodies, booleanBodies, derivePartStudio, queryVariable, activeWhenExpression, q,
} from '../../features.mjs';
import { quantityInput } from '../../lib.mjs';

const DEFAULTS = { coreSectionWidth: 196, totalHeight: 107.5 };

// Deskware constants (Deskware_Main.scad).
const CLEARANCE = 0.15;
const THICKNESS = 12.5;
const PLATES = 8.5 + 19;
const GRID = 28;
const GRID_SIDE_CLEARANCE = 22 / 2;      // Grid_Min_Side_Clearance = Riser_Width / 2
const GRID_FROM_BOTTOM = 2;
const MIN_TOP_SPACING = 2;
const SAFE_HOK_CLEARANCE = 17;
const TILE_THICKNESS = 6.8;
const SIDE_CUTOUT_DEPTH = 3.65;
const SIDE_CUTOUT_WIDTH = 22 / 2 + CLEARANCE;
const HOK_INSET = 4.5;
const CUTOUT_HEIGHT = 15.2;
const TAB_WIDTH = 3;
const TAB_ACROSS = 20;
const TAB_INSET = 2;
const TAB_LENGTH = THICKNESS - SIDE_CUTOUT_DEPTH + 8;   // buried in the plate, then 8 mm into the riser
const BLOCK_DEPTH = THICKNESS - SIDE_CUTOUT_DEPTH;

const WIDTH = `#coreSectionWidth - ${2 * CLEARANCE} mm`;
const HEIGHT = `#totalHeight - ${PLATES} mm`;
// Onshape evaluates lengths in metres, so a ratio that is exactly an integer in millimetres (56/28)
// can come out a hair under it (1.9999999) and floor one row short; the epsilon absorbs that.
const GRID_W = `floor((#coreSectionWidth - ${2 * GRID_SIDE_CLEARANCE} mm)/(${GRID} mm) + 0.0001)`;
const GRID_H = `floor((${HEIGHT} - ${GRID_FROM_BOTTOM + MIN_TOP_SPACING} mm)/(${GRID} mm) + 0.0001)`;
// Default_HOK_Connector_Spacing_Back: the outer grid columns, capped at four units when the count is odd, three when even.
const SPACING_BACK = `min(${GRID} mm*((${GRID_W}) - 1), (((${GRID_W})/2 == floor((${GRID_W})/2)) ? ${3 * GRID} mm : ${4 * GRID} mm))`;
const BLOCKS_ACTIVE = `${HEIGHT} - (${GRID_H})*${GRID} mm - ${GRID_FROM_BOTTOM} mm < ${SAFE_HOK_CLEARANCE} mm`;

const nominal = (() => {
  const width = DEFAULTS.coreSectionWidth - 2 * CLEARANCE;
  const height = DEFAULTS.totalHeight - PLATES;
  const gridW = Math.floor((DEFAULTS.coreSectionWidth - 2 * GRID_SIDE_CLEARANCE) / GRID);
  const gridH = Math.floor((height - GRID_FROM_BOTTOM - MIN_TOP_SPACING) / GRID);
  const spacingBack = Math.min(GRID * (gridW - 1), gridW % 2 === 0 ? 3 * GRID : 4 * GRID);
  return { width, height, gridW, gridH, spacingBack };
})();

function plateSketch() {
  const sketch = new SketchBuilder({ name: 'Backer footprint', plane: 'Top' });
  sketch.rectangle('plate', { center: [0, 0], size: [nominal.width, THICKNESS], exprs: { w: WIDTH, h: `${THICKNESS} mm` } });
  return sketch;
}

/** The grid window on the Front plane (x across, y up): gridW by gridH tiles, centred, 2 mm off the bottom. */
function windowSketch() {
  const sketch = new SketchBuilder({ name: 'Grid window', plane: 'Front' });
  const w = nominal.gridW * GRID;
  const h = nominal.gridH * GRID;
  sketch.rectangle('window', {
    center: [0, GRID_FROM_BOTTOM + h / 2], size: [w, h],
    exprs: { cy: `${GRID_FROM_BOTTOM} mm + (${GRID_H})*${GRID / 2} mm`, w: `(${GRID_W})*${GRID} mm`, h: `(${GRID_H})*${GRID} mm` },
  });
  return sketch;
}

/** The two riser notches at the front corners, on the Top plane. */
function notchSketch() {
  const sketch = new SketchBuilder({ name: 'Riser notches', plane: 'Top' });
  const centre = nominal.width / 2 - SIDE_CUTOUT_WIDTH / 2;
  for (const [id, sign] of [['notchRight', 1], ['notchLeft', -1]]) {
    sketch.rectangle(id, {
      center: [sign * centre, -THICKNESS / 2 + SIDE_CUTOUT_DEPTH / 2], size: [SIDE_CUTOUT_WIDTH, SIDE_CUTOUT_DEPTH],
      exprs: { cx: `${sign > 0 ? '' : '-'}((${WIDTH})/2 - ${SIDE_CUTOUT_WIDTH / 2} mm)`, cy: `${-THICKNESS / 2 + SIDE_CUTOUT_DEPTH / 2} mm`, w: `${SIDE_CUTOUT_WIDTH} mm`, h: `${SIDE_CUTOUT_DEPTH} mm` },
    });
  }
  return sketch;
}

/** The two riser tabs' sections on the Front plane: TAB_WIDTH by TAB_ACROSS, centred at mid-height, inset from each side. */
function tabSketch() {
  const sketch = new SketchBuilder({ name: 'Riser tab sections', plane: 'Front' });
  const centre = nominal.width / 2 - (TAB_INSET - CLEARANCE) - TAB_WIDTH / 2;
  for (const [id, sign] of [['tabRight', 1], ['tabLeft', -1]]) {
    sketch.rectangle(id, {
      center: [sign * centre, nominal.height / 2], size: [TAB_WIDTH, TAB_ACROSS],
      exprs: { cx: `${sign > 0 ? '' : '-'}((${WIDTH})/2 - ${TAB_INSET - CLEARANCE + TAB_WIDTH / 2} mm)`, cy: `(${HEIGHT})/2`, w: `${TAB_WIDTH} mm`, h: `${TAB_ACROSS} mm` },
    });
  }
  return sketch;
}

/** The two HOK blocks' sections on the Front plane: one tile square each, in the grid's top row under the connector positions. */
function blockSketch() {
  const sketch = new SketchBuilder({ name: 'HOK block sections', plane: 'Front' });
  const zCentre = GRID_FROM_BOTTOM + (nominal.gridH - 0.5) * GRID;
  for (const [id, sign] of [['blockRight', 1], ['blockLeft', -1]]) {
    sketch.rectangle(id, {
      center: [sign * nominal.spacingBack / 2, zCentre], size: [GRID, GRID],
      exprs: { cx: `${sign > 0 ? '' : '-'}(${SPACING_BACK})/2`, cy: `${GRID_FROM_BOTTOM} mm + ((${GRID_H}) - 0.5)*${GRID} mm`, w: `${GRID} mm`, h: `${GRID} mm` },
    });
  }
  return sketch;
}

function axisSketch(name, plane, from, to) {
  const sketch = new SketchBuilder({ name, plane });
  sketch.constructionLine('axis', from, to);
  return sketch;
}

// OpenSCAD renders of Backer() (snapshot 2026.09.03, --enable=roof).
const REFERENCE = {
  defaults: { volume: 85815.119, min: [-97.85, -10.6, 0], max: [97.85, 6.25, 80] },
  height87: { volume: 49917.128, min: [-97.85, -10.6, 0], max: [97.85, 6.25, 60] },
  width280: { volume: 118358.159, min: [-139.85, -10.6, 0], max: [139.85, 6.25, 80] },
};

const near = (a, b, tol) => Math.abs(a - b) <= tol;
const expectBacker = (ref) => (bodies) => {
  const results = [{ name: 'one solid body', ok: bodies.length === 1, detail: `${bodies.length} found` }];
  const body = bodies[0];
  if (!body) return results;
  results.push({ name: 'bounding box', ok: body.min.every((v, i) => near(v, ref.min[i], 0.02)) && body.max.every((v, i) => near(v, ref.max[i], 0.02)), detail: `${body.min.map((v) => v.toFixed(2))} to ${body.max.map((v) => v.toFixed(2))}` });
  const err = (body.volume - ref.volume) / ref.volume;
  results.push({ name: 'volume against OpenSCAD', ok: Math.abs(err) < 0.003, detail: `${body.volume.toFixed(3)} mm3 vs ${ref.volume} (${(err * 100).toFixed(3)}%)` });
  return results;
};

const blocks = (featureJson) => activeWhenExpression(featureJson, BLOCKS_ACTIVE);

export const model = {
  name: 'Backer',
  references: { hokConnector: 'HOK Connector', board: 'openGrid Board' },
  configuration: [
    quantityInput('coreSectionWidth', 'Core section width', DEFAULTS.coreSectionWidth, [112, 952]),
    quantityInput('totalHeight', 'Total height', DEFAULTS.totalHeight, [67.5, 387.5]),
  ],
  steps: [
    { key: 'footprint', make: () => plateSketch().build() },
    { key: 'plate', make: (ids) => extrude({ name: 'Backer plate', regions: q.sketchRegions(ids.footprint), depth: HEIGHT }) },
    { key: 'window', make: () => windowSketch().build() },
    { key: 'windowCut', make: (ids) => extrude({ name: 'Grid window cut', regions: q.sketchRegions(ids.window), operation: 'REMOVE', depth: `${THICKNESS + 2} mm`, symmetric: true }) },
    {
      key: 'board',
      make: (ids, refs) => derivePartStudio({
        name: 'openGrid board',
        reference: refs.board,
        partQuery: 'query = qBodyType(qEverything(EntityType.BODY), BodyType.SOLID);',
        configuration: [
          quantityParam('tileSize', `${GRID} mm`),
          quantityParam('tileThickness', `${TILE_THICKNESS} mm`),
          quantityParam('boardWidth', GRID_W, true),
          quantityParam('boardHeight', GRID_H, true),
          booleanParam('lite', false),
        ],
      }),
    },
    { key: 'xAxis', make: () => axisSketch('X axis', 'Top', [-10, 0], [10, 0]).build() },
    // The board arrives flat in the x-y plane; stand it in the window with its back face flush with the plate's back.
    { key: 'boardTurn', make: (ids) => rotateBodies({ name: 'Stand board up', bodies: q.bodiesOf(ids.board), axis: q.constructionEdges(ids.xAxis), angle: '90 deg' }) },
    { key: 'boardPlace', make: (ids) => translateBodies({ name: 'Seat board in window', bodies: q.bodiesOf(ids.board), dy: `${THICKNESS / 2 - TILE_THICKNESS / 2} mm`, dz: `${GRID_FROM_BOTTOM} mm + (${GRID_H})*${GRID / 2} mm` }) },
    { key: 'boardJoin', make: (ids) => booleanBodies({ name: 'Join board', operation: 'UNION', tools: q.bodiesOfAll([ids.plate, ids.board]) }) },
    { key: 'notches', make: () => notchSketch().build() },
    { key: 'notchCut', make: (ids) => extrude({ name: 'Riser notch cut', regions: q.sketchRegions(ids.notches), operation: 'REMOVE', depth: '#totalHeight' }) },
    { key: 'tabs', make: () => tabSketch().build() },
    { key: 'tabBodies', make: (ids) => extrude({ name: 'Riser tab bodies', regions: q.sketchRegions(ids.tabs), depth: `${TAB_LENGTH} mm`, symmetric: true }) },
    // TopPlateTab: chamfered on every edge but its base, so here the tip end's edges and the four edges along the tab.
    {
      key: 'tabEdges',
      make: (ids) => queryVariable({
        name: 'riserTabEdges', description: 'Every edge of the riser tabs but their roots',
        query: `query=qUnion([qCoincidesWithPlane(qCreatedBy(makeId("${ids.tabBodies}"), EntityType.EDGE), plane(vector(0, ${-TAB_LENGTH / 2}, 0) * millimeter, vector(0, 1, 0))), qParallelEdges(qCreatedBy(makeId("${ids.tabBodies}"), EntityType.EDGE), vector(0, 1, 0))]);`,
      }),
    },
    { key: 'tabChamfer', make: () => chamfer({ name: 'Riser tab chamfer', edges: q.variable('riserTabEdges'), width: '0.5 mm' }) },
    { key: 'tabPlace', make: (ids) => translateBodies({ name: 'Seat tabs', bodies: q.bodiesOf(ids.tabBodies), dy: `${THICKNESS / 2 - TAB_LENGTH / 2} mm` }) },
    { key: 'tabJoin', make: (ids) => booleanBodies({ name: 'Join tabs', operation: 'UNION', tools: q.bodiesOfAll([ids.plate, ids.tabBodies]) }) },
    // HOK blocks, only when the grid reaches within 17 mm of the top.
    { key: 'blocks', make: () => blocks(blockSketch().build()) },
    { key: 'blockBodies', make: (ids) => blocks(extrude({ name: 'HOK block bodies', regions: q.sketchRegions(ids.blocks), depth: `${BLOCK_DEPTH} mm`, symmetric: true })) },
    // chamfer=0.5 on the front face's edges except the top one (the SCAD's except_edges=BACK). The top
    // edge is the higher of the two horizontal ones; qFarthestAlong over all four would also take the
    // vertical edges, whose upper ends reach the same height.
    {
      key: 'blockEdges',
      make: (ids) => {
        const frontEdges = `qCoincidesWithPlane(qCreatedBy(makeId("${ids.blockBodies}"), EntityType.EDGE), plane(vector(0, ${-BLOCK_DEPTH / 2}, 0) * millimeter, vector(0, 1, 0)))`;
        return blocks(queryVariable({
          name: 'hokBlockFrontEdges', description: 'The front face edges of the blocks, less the top one',
          query: `query=qSubtraction(${frontEdges}, qFarthestAlong(qParallelEdges(${frontEdges}, vector(1, 0, 0)), vector(0, 0, 1)));`,
        }));
      },
    },
    { key: 'blockChamfer', make: () => blocks(chamfer({ name: 'HOK block chamfer', edges: q.variable('hokBlockFrontEdges'), width: '0.5 mm' })) },
    { key: 'blockPlace', make: (ids) => blocks(translateBodies({ name: 'Seat HOK blocks', bodies: q.bodiesOf(ids.blockBodies), dy: `${THICKNESS / 2 - BLOCK_DEPTH / 2} mm` })) },
    { key: 'blockJoin', make: (ids) => blocks(booleanBodies({ name: 'Join HOK blocks', operation: 'UNION', tools: q.bodiesOfAll([ids.plate, ids.blockBodies]) })) },
    // HOK cutouts from the top face, 4.5 mm off the back, tip down, at plus and minus half the back spacing.
    {
      key: 'cutoutTool',
      make: (ids, refs) => derivePartStudio({
        name: 'HOK cutout tool',
        reference: refs.hokConnector,
        partQuery: `query = qUnion([ qCreatedBy(makeId("${refs.hokConnector.features['Cutout tool body']}"), EntityType.BODY) ]);`,
      }),
    },
    { key: 'toolFlip', make: (ids) => rotateBodies({ name: 'Point tool down', bodies: q.bodiesOf(ids.cutoutTool), axis: q.constructionEdges(ids.xAxis), angle: '180 deg' }) },
    { key: 'toolPlace', make: (ids) => translateBodies({ name: 'Seat tool at top', bodies: q.bodiesOf(ids.cutoutTool), dx: `-(${SPACING_BACK})/2`, dy: `${THICKNESS / 2 - HOK_INSET} mm`, dz: `${HEIGHT} - ${CUTOUT_HEIGHT / 2} mm` }) },
    { key: 'toolMirror', make: (ids) => mirrorParts({ name: 'Second tool', bodies: q.bodiesOf(ids.cutoutTool), plane: q.plane('Right') }) },
    { key: 'cutouts', make: (ids) => booleanBodies({ name: 'HOK cutouts', operation: 'SUBTRACTION', tools: q.bodiesOfAll([ids.cutoutTool, ids.toolMirror]), targets: q.bodiesOf(ids.plate) }) },
  ],
  partName: () => 'Backer',
  checks: [
    { label: 'defaults', configuration: null, expect: expectBacker(REFERENCE.defaults), scad: scad({}) },
    { label: 'totalHeight 87.5 (HOK blocks active)', configuration: { totalHeight: 87.5 }, expect: expectBacker(REFERENCE.height87), scad: scad({ Total_Height: 87.5 }) },
    { label: 'coreSectionWidth 280 (nine tiles, 112 mm spacing)', configuration: { coreSectionWidth: 280 }, expect: expectBacker(REFERENCE.width280), scad: scad({ Core_Section_Width: 280 }) },
  ],
};

/** The OpenSCAD render of Backer() with the given customizer overrides, for the face comparison. */
function scad(assignments) {
  return {
    include: 'Deskware/Deskware_Main.scad',
    assignments: { Show_Plate: 99, MakerWorld_Render_Mode: true, ...assignments },
    call: 'Backer();',
  };
}
