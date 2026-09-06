// board.mjs — an openGrid board (David D's openGrid, as embedded in Deskware) as a configurable Part Studio.
//
// Source: `Deskware_Main.scad`, modules openGrid, openGridTileAp1 and openGridLite. One tile is a
// square frame whose four straight walls carry a snap rail: 1.5 mm lips at the top and bottom
// faces (with a 0.4 mm chamfer at the mouth), a 0.8 mm wall through the middle 2 mm, and slopes
// 0.7 across by 1.0 up joining them. The corners are filled by 45-degree walls 5.57 mm from the
// corner along the diagonal, chamfered 1.4 mm at the mouth and with no middle recess. A board is
// a grid of tiles merged into one body. The lite board is the top 4 mm of the full one.
//
// Built as cuts into a solid square rather than as the SCAD's swept rail plus corner prisms: the
// lip-level octagon through the tile, the recess octagon through the middle, a two-offset chamfer
// on the ledge edges for the slopes, and two mouth chamfers. Inputs: tileSize, tileThickness,
// boardWidth, boardHeight, lite. Deskware's Backer derives this at 6.8 mm, its Baseplate at
// 11.5 mm. Reference volumes are OpenSCAD renders of the modules (docs/specs/DESKWARE_PORT_SPEC.md).
import { SketchBuilder } from '../../sketch.mjs';
import {
  extrude, chamfer, chamferTwoOffsets, translateBodies, linearPatternParts, booleanBodies, queryVariable, suppressedByInput, activeWhenExpression, q,
} from '../../features.mjs';
import { quantityInput, integerInput, booleanInput } from '../../lib.mjs';

const DEFAULTS = { tileSize: 28, tileThickness: 6.8, boardWidth: 1, boardHeight: 1, lite: false };

// openGridTileAp1's fixed numbers.
const OUTSIDE_EXTRUSION = 0.8;          // wall through the middle
const TOP_CHAMFER = 0.4;                // mouth chamfer on the straight walls
const MIDDLE_CHAMFER = 1;               // height of the slope between lip and middle wall
const TOP_CAPTURE_INSET = 2.4;          // lip zone from each face
const CORNER_SQUARE_THICKNESS = 2.6;
const INTERSECTION_DISTANCE = 4.2;
const INNER_SIZE_DIFFERENCE = 3;        // opening is tileSize - 3 at the lips
const LIP = INNER_SIZE_DIFFERENCE / 2;  // 1.5: the lip wall
const CORNER_OFFSET = Math.sqrt(INTERSECTION_DISTANCE ** 2 / 2) + CORNER_SQUARE_THICKNESS; // 5.5698 along the diagonal
const CORNER_CHAMFER = TOP_CAPTURE_INSET - MIDDLE_CHAMFER; // 1.4: mouth chamfer on the diagonal walls
const DIAGONAL_SUM = CORNER_OFFSET * Math.SQRT2; // 7.877: the diagonal wall is x' + y' = DIAGONAL_SUM from the corner
const LITE_THICKNESS = 4;

const MIDDLE_HEIGHT = `#tileThickness - ${2 * TOP_CAPTURE_INSET} mm`;

/** The square footprint, tileSize on a side, centred. */
function footprintSketch(size) {
  const sketch = new SketchBuilder({ name: 'Tile footprint', plane: 'Top' });
  sketch.loop('tile', { start: [-size / 2, -size / 2], heading: 0, anchor: { x: '#tileSize/2', y: '#tileSize/2' } })
    .run([['move', size, '#tileSize'], ['left', 90], ['move', size, '#tileSize'], ['left', 90], ['move', size, '#tileSize'], ['left', 90], ['move', size, '#tileSize']])
    .close();
  return sketch;
}

/**
 * The opening at a wall inset `wall` from the outer face: an octagon whose straight sides sit at
 * tileSize/2 - wall and whose diagonal sides lie on x' + y' = DIAGONAL_SUM from each corner.
 */
function openingSketch(name, size, wall) {
  const sketch = new SketchBuilder({ name, plane: 'Top' });
  const half = size / 2;
  const straight = 2 * (half - DIAGONAL_SUM + wall);
  const diagonal = (DIAGONAL_SUM - 2 * wall) * Math.SQRT2;
  const straightExpr = `#tileSize - ${Number((2 * DIAGONAL_SUM - 2 * wall).toFixed(6))} mm`;
  const diagonalExpr = `${Number((DIAGONAL_SUM - 2 * wall).toFixed(6))} mm * sqrt(2)`;
  const loop = sketch.loop('opening', {
    start: [half - wall, -(half - DIAGONAL_SUM + wall)], heading: 90,
    anchor: { x: `#tileSize/2 - ${wall} mm`, y: `#tileSize/2 - ${Number((DIAGONAL_SUM - wall).toFixed(6))} mm` },
  });
  for (let side = 0; side < 4; side += 1) {
    loop.run([['move', straight, straightExpr], ['left', 45], ['move', diagonal, diagonalExpr], ['left', 45]]);
  }
  loop.close();
  return sketch;
}

/** A square well over the whole tile, the tool that trims a full tile down to the lite one. */
function liteToolSketch(size) {
  const sketch = new SketchBuilder({ name: 'Lite trim tool', plane: 'Top' });
  const s = size + 2;
  sketch.loop('trim', { start: [-s / 2, -s / 2], heading: 0, anchor: { x: '#tileSize/2 + 1 mm', y: '#tileSize/2 + 1 mm' } })
    .run([['move', s, '#tileSize + 2 mm'], ['left', 90], ['move', s, '#tileSize + 2 mm'], ['left', 90], ['move', s, '#tileSize + 2 mm'], ['left', 90], ['move', s, '#tileSize + 2 mm']])
    .close();
  return sketch;
}

// OpenSCAD renders (snapshot 2026.09.03, --enable=roof).
const REFERENCE = {
  tile: { volume: 1223.196, size: [28, 28, 6.8] },
  tile115: { volume: 2002.646, size: [28, 28, 11.5] },
  lite: { volume: 711.102, size: [28, 28, 4] },
  board22: { volume: 4892.784, size: [56, 56, 6.8] },
  board62: { volume: 14678.352, size: [168, 56, 6.8] },
};

const near = (a, b, tol) => Math.abs(a - b) <= tol;
const expectBoard = (ref) => (bodies) => {
  const results = [{ name: 'one solid body', ok: bodies.length === 1, detail: `${bodies.length} found` }];
  const body = bodies[0];
  if (!body) return results;
  const size = body.max.map((v, i) => v - body.min[i]);
  results.push({ name: 'size', ok: size.every((v, i) => near(v, ref.size[i], 0.02)), detail: size.map((v) => v.toFixed(3)).join(' x ') });
  const err = (body.volume - ref.volume) / ref.volume;
  results.push({ name: 'volume against OpenSCAD', ok: Math.abs(err) < 0.002, detail: `${body.volume.toFixed(3)} mm3 vs ${ref.volume} (${(err * 100).toFixed(3)}%)` });
  return results;
};

const straightWalls = (cutId) => `qUnion([qParallelPlanes(qCreatedBy(makeId("${cutId}"), EntityType.FACE), vector(1, 0, 0)), qParallelPlanes(qCreatedBy(makeId("${cutId}"), EntityType.FACE), vector(0, 1, 0))])`;

export const model = {
  name: 'openGrid Board',
  configuration: [
    quantityInput('tileSize', 'Tile size', DEFAULTS.tileSize, [20, 60]),
    quantityInput('tileThickness', 'Tile thickness', DEFAULTS.tileThickness, [5.2, 30]),
    integerInput('boardWidth', 'Tiles across', DEFAULTS.boardWidth, [1, 40]),
    integerInput('boardHeight', 'Tiles up', DEFAULTS.boardHeight, [1, 40]),
    booleanInput('lite', 'Lite (top 4 mm only)', DEFAULTS.lite),
  ],
  steps: [
    { key: 'footprint', make: () => footprintSketch(DEFAULTS.tileSize).build() },
    { key: 'tile', make: (ids) => extrude({ name: 'Tile blank', regions: q.sketchRegions(ids.footprint), depth: '#tileThickness', symmetric: true }) },
    { key: 'lipOpening', make: () => openingSketch('Opening at the lips', DEFAULTS.tileSize, LIP).build() },
    { key: 'lipCut', make: (ids) => extrude({ name: 'Opening', regions: q.sketchRegions(ids.lipOpening), operation: 'REMOVE', depth: '#tileThickness + 2 mm', symmetric: true }) },
    // Mouth chamfers: the opening's edges on the top and bottom faces, 0.4 mm on the straight walls and 1.4 mm on the diagonals.
    {
      key: 'mouthStraightEdges',
      make: (ids) => queryVariable({
        name: 'mouthStraightEdges', description: 'The straight walls of the opening where they meet a face',
        query: `query=qIntersection([qLoopEdges(qCapEntity(makeId("${ids.tile}"), CapType.EITHER, EntityType.FACE)), qLoopEdges(${straightWalls(ids.lipCut)})]);`,
      }),
    },
    { key: 'mouthStraight', make: () => chamfer({ name: 'Mouth chamfer, straight walls', edges: q.variable('mouthStraightEdges'), width: `${TOP_CHAMFER} mm` }) },
    {
      key: 'mouthDiagonalEdges',
      make: (ids) => queryVariable({
        name: 'mouthCornerEdges', description: 'The corner walls of the opening where they meet a face',
        query: `query=qIntersection([qLoopEdges(qCapEntity(makeId("${ids.tile}"), CapType.EITHER, EntityType.FACE)), qLoopEdges(qSubtraction(qCreatedBy(makeId("${ids.lipCut}"), EntityType.FACE), ${straightWalls(ids.lipCut)}))]);`,
      }),
    },
    { key: 'mouthDiagonal', make: () => chamfer({ name: 'Mouth chamfer, corner walls', edges: q.variable('mouthCornerEdges'), width: `${CORNER_CHAMFER} mm` }) },
    { key: 'middleOpening', make: () => openingSketch('Opening through the middle', DEFAULTS.tileSize, OUTSIDE_EXTRUSION).build() },
    { key: 'middleCut', make: (ids) => extrude({ name: 'Middle recess', regions: q.sketchRegions(ids.middleOpening), operation: 'REMOVE', depth: MIDDLE_HEIGHT, symmetric: true }) },
    // The slopes: the recess leaves a ledge under each lip; chamfering the ledge's outer edge 0.7 across by
    // 1.0 up is the slope. Measured on the first build: width1 lands on the lip wall (the face the edge
    // shares with the earlier cut), width2 on the ledge.
    {
      key: 'ledgeEdges',
      make: (ids) => queryVariable({
        name: 'ledgeOuterEdges', description: 'The outer edge of the ledge under each lip',
        query: `query=qIntersection([qCreatedBy(makeId("${ids.middleCut}"), EntityType.EDGE), qLoopEdges(${straightWalls(ids.lipCut)})]);`,
      }),
    },
    {
      key: 'slopes',
      make: () => chamferTwoOffsets({
        name: 'Lip slopes',
        edges: q.variable('ledgeOuterEdges'),
        width1: `${MIDDLE_CHAMFER} mm`,
        width2: `${LIP - OUTSIDE_EXTRUSION} mm`,
      }),
    },
    // Lite: everything below 4 mm from the top face goes, as a translated tool so the plane follows the thickness.
    { key: 'liteTool', make: () => suppressedByInput(liteToolSketch(DEFAULTS.tileSize).build(), 'lite', false) },
    { key: 'liteToolBody', make: (ids) => suppressedByInput(extrude({ name: 'Lite trim body', regions: q.sketchRegions(ids.liteTool), depth: '#tileThickness', oppositeDirection: true }), 'lite', false) },
    { key: 'liteToolPlace', make: (ids) => suppressedByInput(translateBodies({ name: 'Lite trim level', bodies: q.bodiesOf(ids.liteToolBody), dz: `#tileThickness/2 - ${LITE_THICKNESS} mm` }), 'lite', false) },
    { key: 'liteCut', make: (ids) => suppressedByInput(booleanBodies({ name: 'Lite trim', operation: 'SUBTRACTION', tools: q.bodiesOf(ids.liteToolBody), targets: q.bodiesOf(ids.tile) }), 'lite', false) },
    // The board: seed at the low corner so the grid stays centred, then pattern +x and +y, merged. A
    // pattern of one instance is an error, so each direction's pattern is active only when it has
    // more than one tile to make.
    { key: 'seat', make: (ids) => translateBodies({ name: 'Seat first tile', bodies: q.bodiesOf(ids.tile), dx: '-(#boardWidth - 1)*#tileSize/2', dy: '-(#boardHeight - 1)*#tileSize/2' }) },
    {
      key: 'row',
      make: (ids) => activeWhenExpression(linearPatternParts({
        name: 'Tiles across', bodies: q.bodiesOf(ids.tile), direction: q.plane('Right'), distance: '#tileSize', count: '#boardWidth', operation: 'ADD',
      }), '#boardWidth > 1'),
    },
    {
      key: 'board',
      make: (ids) => activeWhenExpression(linearPatternParts({
        name: 'Rows up', bodies: q.bodiesOf(ids.tile), direction: q.plane('Front'), oppositeDirection: true, distance: '#tileSize', count: '#boardHeight', operation: 'ADD',
      }), '#boardHeight > 1'),
    },
  ],
  partName: () => 'openGrid Board',
  // The lite render is recentred by the SCAD (openGridLite sits its 4 mm about z = 0) where this
  // studio keeps the trimmed tile where it was, so its face comparison would only report the shift.
  checks: [
    { label: 'one tile', configuration: null, expect: expectBoard(REFERENCE.tile), scad: scad('openGrid(1, 1);') },
    { label: 'one tile, 11.5 thick', configuration: { tileThickness: 11.5 }, expect: expectBoard(REFERENCE.tile115), scad: scad('openGrid(1, 1, Tile_Thickness = 11.5);') },
    { label: 'lite tile', configuration: { lite: true }, expect: expectBoard(REFERENCE.lite) },
    { label: 'board 2 x 2', configuration: { boardWidth: '2', boardHeight: '2' }, expect: expectBoard(REFERENCE.board22), scad: scad('openGrid(2, 2);') },
    { label: 'board 6 x 2', configuration: { boardWidth: '6', boardHeight: '2' }, expect: expectBoard(REFERENCE.board62), scad: scad('openGrid(6, 2);') },
  ],
};

/** The OpenSCAD render of an openGrid call from Deskware_Main.scad, for the face comparison. */
function scad(call) {
  return { include: 'Deskware/Deskware_Main.scad', assignments: { Show_Plate: 99, MakerWorld_Render_Mode: true }, call };
}
