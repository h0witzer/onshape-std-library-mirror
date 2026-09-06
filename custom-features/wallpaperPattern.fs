FeatureScript 3070;
/**
 * Wallpaper Pattern
 *
 * Tiles a seed (parts, faces, or features) across a plane under one of the seventeen plane
 * symmetry groups, so the copies carry the group's mirrors, glides, and rotation centers exactly
 * where the group places them.
 *
 * The user describes the symmetry by answering small questions - rotation order, mirror lines,
 * then one follow-up (glide reflections, staggered rows, or mirror placement) - and the answers
 * resolve to a group. Each group is a table of symmetry operations in lattice coordinates: a
 * 2x2 integer matrix plus a translation in fractions of a cell, transcribed from the general
 * positions in the International Tables for Crystallography, Volume A. The table is conjugated
 * by the user's frame (a plane pick, an optional origin, and cell lengths fixed by the group's
 * lattice system) to produce world transforms, which are handed to the standard library's
 * applyPattern. Every group therefore shares one code path; only the table differs.
 *
 * Design and test plan: docs/specs/WALLPAPER_PATTERN_SPEC.md
 */
import(path : "onshape/std/geometry.fs", version : "3070.0");
// The precondition analyzer requires every enum used as a parameter type to be exported from this
// module, including the ones the standard pattern predicates declare: PatternType lives in
// patternCommon.fs and NewBodyOperationType in tool.fs.
export import(path : "onshape/std/patternCommon.fs", version : "3070.0");
export import(path : "onshape/std/tool.fs", version : "3070.0");

/** Angle between the two lattice directions of an oblique cell. */
const CELL_ANGLE_BOUNDS = { (degree) : [1, 60, 179] } as AngleBoundSpec;

/** Two lattice-coordinate values closer than this are the same value. */
const LATTICE_TOLERANCE = 1e-9;

/** The smallest rotation that maps the pattern onto itself. */
export enum WallpaperRotation
{
    annotation { "Name" : "None" }
    NONE,
    annotation { "Name" : "Half turn" }
    HALF_TURN,
    annotation { "Name" : "Third turn" }
    THIRD_TURN,
    annotation { "Name" : "Quarter turn" }
    QUARTER_TURN,
    annotation { "Name" : "Sixth turn" }
    SIXTH_TURN
}

/** Mirror line directions available when the rotation is a half turn. */
export enum WallpaperMirrorDirections
{
    annotation { "Name" : "None" }
    NONE,
    annotation { "Name" : "One direction" }
    ONE_DIRECTION,
    annotation { "Name" : "Two directions" }
    TWO_DIRECTIONS
}

/** Where the mirror lines sit relative to the rotation centers, for third and quarter turns. */
export enum WallpaperMirrorPlacement
{
    annotation { "Name" : "Through every rotation center" }
    THROUGH_ALL_CENTERS,
    annotation { "Name" : "Between some rotation centers" }
    BETWEEN_CENTERS
}

/** The seventeen plane symmetry groups, in crystallographic notation. */
export enum WallpaperGroup
{
    P1, P2, PM, PG, CM, PMM, PMG, PGG, CMM, P4, P4M, P4G, P3, P3M1, P31M, P6, P6M
}

/** The five lattice types; each group lives on exactly one. */
export enum WallpaperLattice
{
    OBLIQUE, RECTANGULAR, CENTERED_RECTANGULAR, SQUARE, HEXAGONAL
}

annotation { "Feature Type Name" : "Wallpaper pattern", "Filter Selector" : "allparts" }
export const wallpaperPattern = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        patternTypePredicate(definition);
        wallpaperSymmetryPredicate(definition);
        wallpaperFramePredicate(definition);
        wallpaperWindowPredicate(definition);

        if (definition.patternType == PatternType.PART)
        {
            booleanPatternScopePredicate(definition);
        }

        if (definition.patternType == PatternType.FEATURE)
        {
            annotation { "Name" : "Reapply features" }
            definition.fullFeaturePattern is boolean;
        }
    }
    {
        verifyNoMesh(context, definition, "plane");
        definition = adjustPatternDefinitionEntities(context, definition, false);

        const group = resolveWallpaperGroup(definition);
        var operations = wallpaperOperations(group);
        if (definition.swapDirections == true && hasInequivalentDirections(group))
            operations = swapOperationDirections(operations);

        const remainingTransform = getRemainderPatternTransform(context, { "references" : getReferencesForRemainderTransform(definition) });
        const frame = evaluateWallpaperFrame(context, definition, group, remainingTransform);

        const patternTransforms = buildWallpaperTransforms(frame, operations, {
                    "countOne" : definition.countOne,
                    "countTwo" : definition.countTwo,
                    "isCenteredOne" : definition.isCenteredOne,
                    "isCenteredTwo" : definition.isCenteredTwo
                });
        verifyPatternSize(context, id, size(patternTransforms.transforms) + 1);

        definition.transforms = patternTransforms.transforms;
        definition.instanceNames = patternTransforms.instanceNames;
        definition.seed = definition.entities;
        definition.sketchPatternInfo = ErrorStringEnum.LINEAR_PATTERN_SKETCH_REAPPLY_INFO;

        applyPattern(context, id, definition, remainingTransform);

        if (definition.showSymmetry)
            drawWallpaperSymmetry(context, frame, operations);

        reportFeatureInfo(context, id, describeWallpaperGroup(group) ~ ": " ~ size(patternTransforms.transforms) ~ " new instances");
    }, {
            patternType : PatternType.PART,
            operationType : NewBodyOperationType.NEW,
            rotation : WallpaperRotation.NONE,
            mirrorDirections : WallpaperMirrorDirections.NONE,
            hasMirrors : false,
            hasGlides : false,
            isStaggered : false,
            mirrorPlacement : WallpaperMirrorPlacement.THROUGH_ALL_CENTERS,
            showSymmetry : false,
            swapDirections : false,
            isCenteredOne : false,
            isCenteredTwo : false,
            fullFeaturePattern : false
        });

/**
 * The symmetry questions. Each answer opens only the follow-up that still separates groups, and
 * the cell inputs that appear are the ones the resulting lattice type leaves free.
 *
 * A feature parameter may be declared only once in the whole precondition, so each question is
 * declared a single time under the union of the conditions that need it, and the comments name
 * the groups each condition stands for. Conditions read only parameters declared above them.
 */
export predicate wallpaperSymmetryPredicate(definition is map)
{
    annotation { "Name" : "Rotation", "UIHint" : [UIHint.SHOW_LABEL, UIHint.HORIZONTAL_ENUM],
                "Description" : "The smallest turn that maps the pattern onto itself." }
    definition.rotation is WallpaperRotation;

    if (definition.rotation == WallpaperRotation.HALF_TURN)
    {
        annotation { "Name" : "Mirror lines", "UIHint" : UIHint.SHOW_LABEL,
                    "Description" : "Directions in which the pattern reflects onto itself. Two perpendicular mirror directions always come with a half turn." }
        definition.mirrorDirections is WallpaperMirrorDirections;
    }
    else
    {
        mirrorLinesPredicate(definition);
    }

    // p1 or pg; p2 or pgg
    if ((definition.rotation == WallpaperRotation.NONE && !definition.hasMirrors)
        || (definition.rotation == WallpaperRotation.HALF_TURN && definition.mirrorDirections == WallpaperMirrorDirections.NONE))
    {
        glideReflectionsPredicate(definition);
    }

    // pm or cm; pmm or cmm
    if ((definition.rotation == WallpaperRotation.NONE && definition.hasMirrors)
        || (definition.rotation == WallpaperRotation.HALF_TURN && definition.mirrorDirections == WallpaperMirrorDirections.TWO_DIRECTIONS))
    {
        staggeredRowsPredicate(definition);
    }

    // p3m1 or p31m; p4m or p4g
    if ((definition.rotation == WallpaperRotation.THIRD_TURN || definition.rotation == WallpaperRotation.QUARTER_TURN)
        && definition.hasMirrors)
    {
        annotation { "Name" : "Mirror placement", "UIHint" : UIHint.SHOW_LABEL,
                    "Description" : "Through every rotation center: each rotation center lies on a mirror line. Between some rotation centers: one family of centers sits between the mirror lines. Turn on Show symmetry to see the difference in the model." }
        definition.mirrorPlacement is WallpaperMirrorPlacement;
    }

    // pm, pg, pmg: the groups whose two lattice directions are inequivalent
    if ((definition.rotation == WallpaperRotation.NONE && definition.hasMirrors && !definition.isStaggered)
        || (definition.rotation == WallpaperRotation.NONE && !definition.hasMirrors && definition.hasGlides)
        || (definition.rotation == WallpaperRotation.HALF_TURN && definition.mirrorDirections == WallpaperMirrorDirections.ONE_DIRECTION))
    {
        swapDirectionsPredicate(definition);
    }

    if (definition.rotation == WallpaperRotation.NONE || definition.rotation == WallpaperRotation.HALF_TURN)
    {
        twoLengthCellPredicate(definition); // oblique, rectangular, and staggered rectangular lattices

        // p1 and p2, the oblique lattice
        if ((definition.rotation == WallpaperRotation.NONE && !definition.hasMirrors && !definition.hasGlides)
            || (definition.rotation == WallpaperRotation.HALF_TURN && definition.mirrorDirections == WallpaperMirrorDirections.NONE && !definition.hasGlides))
        {
            cellAnglePredicate(definition);
        }
    }
    else
    {
        singleLengthCellPredicate(definition); // square and hexagonal lattices
    }
}

predicate mirrorLinesPredicate(definition is map)
{
    annotation { "Name" : "Mirror lines", "Description" : "The pattern reflects onto itself across straight lines." }
    definition.hasMirrors is boolean;
}

predicate glideReflectionsPredicate(definition is map)
{
    annotation { "Name" : "Glide reflections",
                "Description" : "Alternate copies are flipped and shifted half a cell along the line." }
    definition.hasGlides is boolean;
}

predicate staggeredRowsPredicate(definition is map)
{
    annotation { "Name" : "Staggered rows",
                "Description" : "Every other row is offset by half a cell, like brickwork." }
    definition.isStaggered is boolean;
}

/** Offered for the groups whose two lattice directions are inequivalent: pm, pg, and pmg. */
predicate swapDirectionsPredicate(definition is map)
{
    annotation { "Name" : "Swap directions",
                "Description" : "Runs the mirror or glide lines along direction 1 instead of direction 2." }
    definition.swapDirections is boolean;
}

/** Square and hexagonal lattices: both directions share one length. */
predicate singleLengthCellPredicate(definition is map)
{
    annotation { "Name" : "Cell length" }
    isLength(definition.cellLength, LENGTH_BOUNDS);
}

/** Rectangular and staggered rectangular lattices: two lengths at a right angle. */
predicate twoLengthCellPredicate(definition is map)
{
    annotation { "Name" : "Length 1" }
    isLength(definition.lengthOne, LENGTH_BOUNDS);

    annotation { "Name" : "Length 2" }
    isLength(definition.lengthTwo, LENGTH_BOUNDS);
}

/** Oblique lattice: the angle between the two lattice directions, on top of the two lengths. */
predicate cellAnglePredicate(definition is map)
{
    annotation { "Name" : "Cell angle", "Description" : "Angle between the two lattice directions." }
    isAngle(definition.cellAngle, CELL_ANGLE_BOUNDS);
}

/** Where the pattern lies: the plane, an optional cell origin, the in-plane rotation, and the overlay toggle. */
export predicate wallpaperFramePredicate(definition is map)
{
    annotation { "Name" : "Plane", "Filter" : QueryFilterCompound.ALLOWS_PLANE, "MaxNumberOfPicks" : 1,
                "Description" : "Planar face, construction plane, or mate connector. Direction 1 follows its x axis, and its origin is the cell origin unless an Origin is picked." }
    definition.plane is Query;

    annotation { "Name" : "Origin", "Filter" : EntityType.VERTEX || BodyType.MATE_CONNECTOR, "MaxNumberOfPicks" : 1,
                "Description" : "Optional. The cell origin, where the highest-order symmetry elements meet." }
    definition.origin is Query;

    annotation { "Name" : "Angle", "Description" : "Turns direction 1 within the plane." }
    isAngle(definition.frameAngle, ANGLE_360_ZERO_DEFAULT_BOUNDS);

    annotation { "Name" : "Show symmetry",
                "Description" : "Draws the cell, the mirror lines (dashed for glides), and the rotation centers." }
    definition.showSymmetry is boolean;
}

/** How many cells to fill along each lattice direction, and whether to fill both sides of the seed. */
export predicate wallpaperWindowPredicate(definition is map)
{
    annotation { "Name" : "Count 1" }
    isInteger(definition.countOne, PRIMARY_PATTERN_BOUNDS);

    annotation { "Name" : "Centered", "Column Name" : "Centered 1" }
    definition.isCenteredOne is boolean;

    annotation { "Name" : "Count 2" }
    isInteger(definition.countTwo, PRIMARY_PATTERN_BOUNDS);

    annotation { "Name" : "Centered", "Column Name" : "Centered 2" }
    definition.isCenteredTwo is boolean;
}

/** True for the groups whose two lattice directions play different roles, where Swap directions is meaningful. */
function hasInequivalentDirections(group is WallpaperGroup) returns boolean
{
    return group == WallpaperGroup.PM || group == WallpaperGroup.PG || group == WallpaperGroup.PMG;
}

/**
 * Resolves the dialog's symmetry answers to a group. Reads only the answers that are visible for
 * the given rotation, so a hidden stale answer never influences the result.
 *
 * @param definition {{
 *      @field rotation {WallpaperRotation}
 *      @field hasMirrors {boolean} : read for every rotation except the half turn
 *      @field mirrorDirections {WallpaperMirrorDirections} : read for the half turn only
 *      @field hasGlides {boolean} : read when there are no mirror lines and the rotation is none or a half turn
 *      @field isStaggered {boolean} : read for mirrors with no rotation, and for two mirror directions with a half turn
 *      @field mirrorPlacement {WallpaperMirrorPlacement} : read for third and quarter turns with mirrors
 * }}
 */
export function resolveWallpaperGroup(definition is map) returns WallpaperGroup
{
    const rotation = definition.rotation;
    if (rotation == WallpaperRotation.NONE)
    {
        if (definition.hasMirrors == true)
            return definition.isStaggered == true ? WallpaperGroup.CM : WallpaperGroup.PM;
        return definition.hasGlides == true ? WallpaperGroup.PG : WallpaperGroup.P1;
    }
    if (rotation == WallpaperRotation.HALF_TURN)
    {
        if (definition.mirrorDirections == WallpaperMirrorDirections.ONE_DIRECTION)
            return WallpaperGroup.PMG;
        if (definition.mirrorDirections == WallpaperMirrorDirections.TWO_DIRECTIONS)
            return definition.isStaggered == true ? WallpaperGroup.CMM : WallpaperGroup.PMM;
        return definition.hasGlides == true ? WallpaperGroup.PGG : WallpaperGroup.P2;
    }
    if (rotation == WallpaperRotation.THIRD_TURN)
    {
        if (definition.hasMirrors != true)
            return WallpaperGroup.P3;
        return definition.mirrorPlacement == WallpaperMirrorPlacement.BETWEEN_CENTERS ? WallpaperGroup.P31M : WallpaperGroup.P3M1;
    }
    if (rotation == WallpaperRotation.QUARTER_TURN)
    {
        if (definition.hasMirrors != true)
            return WallpaperGroup.P4;
        return definition.mirrorPlacement == WallpaperMirrorPlacement.BETWEEN_CENTERS ? WallpaperGroup.P4G : WallpaperGroup.P4M;
    }
    return definition.hasMirrors == true ? WallpaperGroup.P6M : WallpaperGroup.P6;
}

/** The lattice type a group lives on. */
export function wallpaperLattice(group is WallpaperGroup) returns WallpaperLattice
{
    if (group == WallpaperGroup.P1 || group == WallpaperGroup.P2)
        return WallpaperLattice.OBLIQUE;
    if (group == WallpaperGroup.CM || group == WallpaperGroup.CMM)
        return WallpaperLattice.CENTERED_RECTANGULAR;
    if (group == WallpaperGroup.P4 || group == WallpaperGroup.P4M || group == WallpaperGroup.P4G)
        return WallpaperLattice.SQUARE;
    if (group == WallpaperGroup.P3 || group == WallpaperGroup.P3M1 || group == WallpaperGroup.P31M
        || group == WallpaperGroup.P6 || group == WallpaperGroup.P6M)
        return WallpaperLattice.HEXAGONAL;
    return WallpaperLattice.RECTANGULAR;
}

/** The angle from lattice direction 1 to lattice direction 2 that the lattice type fixes, or undefined for the oblique lattice. */
export function wallpaperLatticeAngle(lattice is WallpaperLattice)
{
    if (lattice == WallpaperLattice.OBLIQUE)
        return undefined;
    if (lattice == WallpaperLattice.HEXAGONAL)
        return 120 * degree;
    return 90 * degree;
}

/** Crystallographic name, orbifold name, and lattice type of a group, for the feature info line. */
export function describeWallpaperGroup(group is WallpaperGroup) returns string
{
    const names = {
            WallpaperGroup.P1 : "p1 (o)", WallpaperGroup.P2 : "p2 (2222)",
            WallpaperGroup.PM : "pm (**)", WallpaperGroup.PG : "pg (xx)", WallpaperGroup.CM : "cm (*x)",
            WallpaperGroup.PMM : "pmm (*2222)", WallpaperGroup.PMG : "pmg (22*)", WallpaperGroup.PGG : "pgg (22x)",
            WallpaperGroup.CMM : "cmm (2*22)",
            WallpaperGroup.P4 : "p4 (442)", WallpaperGroup.P4M : "p4m (*442)", WallpaperGroup.P4G : "p4g (4*2)",
            WallpaperGroup.P3 : "p3 (333)", WallpaperGroup.P3M1 : "p3m1 (*333)", WallpaperGroup.P31M : "p31m (3*3)",
            WallpaperGroup.P6 : "p6 (632)", WallpaperGroup.P6M : "p6m (*632)"
        };
    const latticeNames = {
            WallpaperLattice.OBLIQUE : "oblique", WallpaperLattice.RECTANGULAR : "rectangular",
            WallpaperLattice.CENTERED_RECTANGULAR : "staggered rectangular", WallpaperLattice.SQUARE : "square",
            WallpaperLattice.HEXAGONAL : "hexagonal"
        };
    return names[group] ~ ", " ~ latticeNames[wallpaperLattice(group)] ~ " lattice";
}

/**
 * One symmetry operation in lattice coordinates: a point (x, y) maps to
 * (m11 x + m12 y + t1, m21 x + m22 y + t2).
 *
 * @returns {{
 *      @field matrix {array} : `[[m11, m12], [m21, m22]]`, integer entries, determinant +1 or -1
 *      @field translation {array} : `[t1, t2]` in fractions of a cell
 * }}
 */
function symmetryOperation(m11 is number, m12 is number, m21 is number, m22 is number, t1 is number, t2 is number) returns map
{
    return { "matrix" : [[m11, m12], [m21, m22]], "translation" : [t1, t2] };
}

/** Every operation shifted by the centering translation (1/2, 1/2), appended to the originals. */
function withCentering(operations is array) returns array
{
    var centered = makeArray(size(operations));
    for (var index = 0; index < size(operations); index += 1)
    {
        const operation = operations[index];
        centered[index] = {
                "matrix" : operation.matrix,
                "translation" : [operation.translation[0] + 0.5, operation.translation[1] + 0.5]
            };
    }
    return concatenateArrays(operations, centered);
}

/**
 * The coset representatives of the lattice in a group: applied to the seed together with every
 * lattice translation, they generate the whole pattern. Entry 0 is always the identity. The
 * comments give each operation as the image of (x, y), which is how the International Tables list
 * them; the hexagonal groups assume lattice directions 120 degrees apart.
 */
export function wallpaperOperations(group is WallpaperGroup) returns array
{
    const identity = symmetryOperation(1, 0, 0, 1, 0, 0);
    const halfTurn = symmetryOperation(-1, 0, 0, -1, 0, 0); // (-x, -y)
    const reflectAcrossDirectionTwo = symmetryOperation(-1, 0, 0, 1, 0, 0); // (-x, y)
    const reflectAcrossDirectionOne = symmetryOperation(1, 0, 0, -1, 0, 0); // (x, -y)

    const pmmOperations = [identity, halfTurn, reflectAcrossDirectionTwo, reflectAcrossDirectionOne];

    const p4Operations = [
            identity,
            halfTurn,
            symmetryOperation(0, -1, 1, 0, 0, 0), // (-y, x)
            symmetryOperation(0, 1, -1, 0, 0, 0) // (y, -x)
        ];

    const p3Operations = [
            identity,
            symmetryOperation(0, -1, 1, -1, 0, 0), // (-y, x - y)
            symmetryOperation(-1, 1, -1, 0, 0, 0) // (-x + y, -x)
        ];

    // Mirror lines through the origin along the three directions a + b, a, and b.
    const p3m1Mirrors = [
            symmetryOperation(0, -1, -1, 0, 0, 0), // (-y, -x)
            symmetryOperation(-1, 1, 0, 1, 0, 0), // (-x + y, y)
            symmetryOperation(1, 0, 1, -1, 0, 0) // (x, x - y)
        ];

    // Mirror lines through the origin along the three directions a - b, 2a + b, and a + 2b.
    const p31mMirrors = [
            symmetryOperation(0, 1, 1, 0, 0, 0), // (y, x)
            symmetryOperation(1, -1, 0, -1, 0, 0), // (x - y, -y)
            symmetryOperation(-1, 0, -1, 1, 0, 0) // (-x, -x + y)
        ];

    const p6Operations = concatenateArrays(p3Operations, [
                halfTurn,
                symmetryOperation(0, 1, -1, 1, 0, 0), // (y, -x + y)
                symmetryOperation(1, -1, 1, 0, 0, 0) // (x - y, x)
            ]);

    if (group == WallpaperGroup.P1)
        return [identity];
    if (group == WallpaperGroup.P2)
        return [identity, halfTurn];
    if (group == WallpaperGroup.PM)
        return [identity, reflectAcrossDirectionTwo];
    if (group == WallpaperGroup.PG)
        return [identity, symmetryOperation(-1, 0, 0, 1, 0, 0.5)]; // (-x, y + 1/2)
    if (group == WallpaperGroup.CM)
        return withCentering([identity, reflectAcrossDirectionTwo]);
    if (group == WallpaperGroup.PMM)
        return pmmOperations;
    if (group == WallpaperGroup.PMG)
        return [
                identity,
                halfTurn,
                symmetryOperation(-1, 0, 0, 1, 0.5, 0), // (-x + 1/2, y)
                symmetryOperation(1, 0, 0, -1, 0.5, 0) // (x + 1/2, -y)
            ];
    if (group == WallpaperGroup.PGG)
        return [
                identity,
                halfTurn,
                symmetryOperation(-1, 0, 0, 1, 0.5, 0.5), // (-x + 1/2, y + 1/2)
                symmetryOperation(1, 0, 0, -1, 0.5, 0.5) // (x + 1/2, -y + 1/2)
            ];
    if (group == WallpaperGroup.CMM)
        return withCentering(pmmOperations);
    if (group == WallpaperGroup.P4)
        return p4Operations;
    if (group == WallpaperGroup.P4M)
        return concatenateArrays(p4Operations, [
                    reflectAcrossDirectionTwo,
                    reflectAcrossDirectionOne,
                    symmetryOperation(0, 1, 1, 0, 0, 0), // (y, x)
                    symmetryOperation(0, -1, -1, 0, 0, 0) // (-y, -x)
                ]);
    if (group == WallpaperGroup.P4G)
        return concatenateArrays(p4Operations, [
                    symmetryOperation(-1, 0, 0, 1, 0.5, 0.5), // (-x + 1/2, y + 1/2)
                    symmetryOperation(1, 0, 0, -1, 0.5, 0.5), // (x + 1/2, -y + 1/2)
                    symmetryOperation(0, 1, 1, 0, 0.5, 0.5), // (y + 1/2, x + 1/2)
                    symmetryOperation(0, -1, -1, 0, 0.5, 0.5) // (-y + 1/2, -x + 1/2)
                ]);
    if (group == WallpaperGroup.P3)
        return p3Operations;
    if (group == WallpaperGroup.P3M1)
        return concatenateArrays(p3Operations, p3m1Mirrors);
    if (group == WallpaperGroup.P31M)
        return concatenateArrays(p3Operations, p31mMirrors);
    if (group == WallpaperGroup.P6)
        return p6Operations;
    return concatenateArrays(p6Operations, concatenateArrays(p3m1Mirrors, p31mMirrors));
}

/**
 * The same group with lattice directions 1 and 2 exchanged: each operation is conjugated by the
 * swap (x, y) -> (y, x). Mirror and glide lines that ran along direction 2 now run along
 * direction 1. Only meaningful for groups whose two directions are inequivalent (pm, pg, pmg).
 */
export function swapOperationDirections(operations is array) returns array
{
    var swapped = makeArray(size(operations));
    for (var index = 0; index < size(operations); index += 1)
    {
        const entries = operations[index].matrix;
        const shift = operations[index].translation;
        swapped[index] = {
                "matrix" : [[entries[1][1], entries[1][0]], [entries[0][1], entries[0][0]]],
                "translation" : [shift[1], shift[0]]
            };
    }
    return swapped;
}

/**
 * Builds the pattern frame from the dialog: the cell origin, the plane normal, and the two lattice
 * vectors with the lengths and angle the group's lattice type allows.
 *
 * @param remainingTransform : the transform an enclosing feature pattern applies to the seed; the
 *      frame follows its own references the same way `computePatternOffset` does for directions.
 * @returns {{
 *      @field origin {Vector} : the cell origin, a world point
 *      @field normal {Vector} : unit normal of the pattern plane
 *      @field vectorA {Vector} : lattice direction 1, with its length
 *      @field vectorB {Vector} : lattice direction 2, with its length
 * }}
 */
function evaluateWallpaperFrame(context is Context, definition is map, group is WallpaperGroup, remainingTransform is Transform) returns map
{
    var plane = try(evPlane(context, { "face" : definition.plane }));
    if (plane == undefined)
        throw regenError("Select a planar face, construction plane, or mate connector for the pattern plane.", ["plane"]);

    var originPoint = plane.origin;
    if (!isQueryEmpty(context, definition.origin))
    {
        const originVertex = qEntityFilter(definition.origin, EntityType.VERTEX);
        if (!isQueryEmpty(context, originVertex))
            originPoint = evVertexPoint(context, { "vertex" : originVertex });
        else
            originPoint = evPlane(context, { "face" : definition.origin }).origin;
    }

    const frameAdjust = inverse(remainingTransform) * getRemainderPatternTransform(context, { "references" : definition.plane });
    plane = frameAdjust * plane;
    originPoint = frameAdjust * originPoint;

    const lattice = wallpaperLattice(group);
    var lengthA;
    var lengthB;
    var cellAngle = wallpaperLatticeAngle(lattice);
    if (lattice == WallpaperLattice.SQUARE || lattice == WallpaperLattice.HEXAGONAL)
    {
        lengthA = definition.cellLength;
        lengthB = definition.cellLength;
    }
    else
    {
        lengthA = definition.lengthOne;
        lengthB = definition.lengthTwo;
        if (lattice == WallpaperLattice.OBLIQUE)
            cellAngle = definition.cellAngle;
    }

    const directionOne = rotationMatrix3d(plane.normal, definition.frameAngle) * plane.x;
    const directionTwo = rotationMatrix3d(plane.normal, cellAngle) * directionOne;
    return {
            "origin" : originPoint,
            "normal" : plane.normal,
            "vectorA" : lengthA * directionOne,
            "vectorB" : lengthB * directionTwo
        };
}

/** A frame from explicit vectors, for callers that have no dialog (the tester). */
export function makeWallpaperFrame(origin is Vector, vectorA is Vector, vectorB is Vector) returns map
{
    return {
            "origin" : origin,
            "normal" : normalize(cross(vectorA, vectorB)),
            "vectorA" : vectorA,
            "vectorB" : vectorB
        };
}

/** The unitless 3x3 matrix whose columns are lattice direction 1, lattice direction 2, and the normal. */
function frameMatrix(frame is map) returns Matrix
{
    const columnA = frame.vectorA / meter;
    const columnB = frame.vectorB / meter;
    const columnN = frame.normal;
    return matrix([
                [columnA[0], columnB[0], columnN[0]],
                [columnA[1], columnB[1], columnN[1]],
                [columnA[2], columnB[2], columnN[2]]
            ]);
}

/**
 * The world transform of one symmetry operation in one lattice cell: the operation conjugated by
 * the frame, followed by the cell's lattice translation. The cell origin is the fixed point of
 * every origin-fixing operation.
 */
export function wallpaperWorldTransform(frame is map, operation is map, cellOne is number, cellTwo is number) returns Transform
{
    const frameToWorld = frameMatrix(frame);
    const entries = operation.matrix;
    const lifted = matrix([
                [entries[0][0], entries[0][1], 0],
                [entries[1][0], entries[1][1], 0],
                [0, 0, 1]
            ]);
    const linear = frameToWorld * lifted * inverse(frameToWorld);
    const shift = operation.translation;
    const translation = frame.origin + (shift[0] + cellOne) * frame.vectorA + (shift[1] + cellTwo) * frame.vectorB - linear * frame.origin;
    return transform(linear, translation);
}

/**
 * Every instance transform for a window of cells, seed excluded. Instance names are
 * `<cell 1>_<cell 2>_<operation index>` so a name identifies the same copy however the counts
 * change.
 *
 * @param window {{
 *      @field countOne {number} : cells along lattice direction 1
 *      @field countTwo {number} : cells along lattice direction 2
 *      @field isCenteredOne {boolean} : also fill `countOne - 1` cells on the negative side
 *      @field isCenteredTwo {boolean}
 * }}
 */
export function buildWallpaperTransforms(frame is map, operations is array, window is map) returns PatternTransforms
{
    const frameToWorld = frameMatrix(frame);
    const worldToFrame = inverse(frameToWorld);
    const operationCount = size(operations);

    // Linear parts and cell-(0, 0) translations, computed once per operation.
    var linearParts = makeArray(operationCount);
    var baseTranslations = makeArray(operationCount);
    for (var index = 0; index < operationCount; index += 1)
    {
        const entries = operations[index].matrix;
        const lifted = matrix([
                    [entries[0][0], entries[0][1], 0],
                    [entries[1][0], entries[1][1], 0],
                    [0, 0, 1]
                ]);
        linearParts[index] = frameToWorld * lifted * worldToFrame;
        const shift = operations[index].translation;
        baseTranslations[index] = frame.origin + shift[0] * frame.vectorA + shift[1] * frame.vectorB - linearParts[index] * frame.origin;
    }

    const startOne = window.isCenteredOne == true ? 1 - window.countOne : 0;
    const startTwo = window.isCenteredTwo == true ? 1 - window.countTwo : 0;
    const cellCount = (window.countOne - startOne) * (window.countTwo - startTwo);
    const instanceCount = cellCount * operationCount - 1;

    var transforms = makeArray(instanceCount);
    var instanceNames = makeArray(instanceCount);
    var instanceIndex = 0;
    for (var cellTwo = startTwo; cellTwo < window.countTwo; cellTwo += 1)
    {
        for (var cellOne = startOne; cellOne < window.countOne; cellOne += 1)
        {
            const cellShift = cellOne * frame.vectorA + cellTwo * frame.vectorB;
            for (var index = 0; index < operationCount; index += 1)
            {
                if (cellOne == 0 && cellTwo == 0 && index == 0)
                    continue; // the seed itself
                transforms[instanceIndex] = transform(linearParts[index], baseTranslations[index] + cellShift);
                instanceNames[instanceIndex] = cellOne ~ "_" ~ cellTwo ~ "_" ~ index;
                instanceIndex += 1;
            }
        }
    }
    return { "transforms" : transforms, "instanceNames" : instanceNames, "manipulatorPoints" : [] } as PatternTransforms;
}

/** World point of lattice coordinates (x, y) in the frame's plane. */
function latticePoint(frame is map, x is number, y is number) returns Vector
{
    return frame.origin + x * frame.vectorA + y * frame.vectorB;
}

/**
 * Draws the cell outline for the seed cell and its eight neighbors, then the symmetry elements of
 * every operation: rotation centers as points colored by order (red 2, green 3, blue 4, magenta
 * 6) and mirror lines as solid lines, glide lines dashed. Elements are derived from the operation
 * table: a rotation's center is the fixed point of `matrix * p + translation`, and a reflection's
 * line is found by splitting its translation along and across the mirror direction.
 */
function drawWallpaperSymmetry(context is Context, frame is map, operations is array)
{
    for (var cellTwo = -1; cellTwo <= 1; cellTwo += 1)
    {
        for (var cellOne = -1; cellOne <= 1; cellOne += 1)
        {
            const color = (cellOne == 0 && cellTwo == 0) ? DebugColor.YELLOW : DebugColor.CYAN;
            addDebugLine(context, latticePoint(frame, cellOne, cellTwo), latticePoint(frame, cellOne + 1, cellTwo), color);
            addDebugLine(context, latticePoint(frame, cellOne + 1, cellTwo), latticePoint(frame, cellOne + 1, cellTwo + 1), color);
            addDebugLine(context, latticePoint(frame, cellOne + 1, cellTwo + 1), latticePoint(frame, cellOne, cellTwo + 1), color);
            addDebugLine(context, latticePoint(frame, cellOne, cellTwo + 1), latticePoint(frame, cellOne, cellTwo), color);
        }
    }

    // Rotation centers, keyed by position so a center shared by a half turn and a quarter turn is
    // drawn once, in the color of its highest order.
    var centersByPosition = {};
    for (var index = 1; index < size(operations); index += 1)
    {
        if (!isRotationOperation(operations[index]) || isTranslationOperation(operations[index]))
            continue;
        const order = rotationOrder(operations[index]);
        for (var center in rotationCenters(operations[index]))
        {
            const key = roundToPrecision(center[0], 6) ~ "," ~ roundToPrecision(center[1], 6);
            if (centersByPosition[key] == undefined || centersByPosition[key].order < order)
                centersByPosition[key] = { "center" : center, "order" : order };
        }
    }
    for (var entry in centersByPosition)
    {
        addDebugPoint(context, latticePoint(frame, entry.value.center[0], entry.value.center[1]), rotationColor(entry.value.order));
    }

    for (var index = 1; index < size(operations); index += 1)
    {
        if (isRotationOperation(operations[index]))
            continue;
        for (var line in reflectionLines(operations[index]))
        {
            drawLatticeLine(context, frame, line);
        }
    }
}

/** True for an operation with determinant +1: a rotation, or a pure translation such as the centering entry of cm and cmm. */
export function isRotationOperation(operation is map) returns boolean
{
    const entries = operation.matrix;
    return entries[0][0] * entries[1][1] - entries[0][1] * entries[1][0] > 0;
}

/** True when the matrix is the identity: the seed entry, or a centering translation. Such an entry has no rotation center. */
export function isTranslationOperation(operation is map) returns boolean
{
    const entries = operation.matrix;
    return abs(entries[0][0] - 1) < LATTICE_TOLERANCE && abs(entries[1][1] - 1) < LATTICE_TOLERANCE
        && abs(entries[0][1]) < LATTICE_TOLERANCE && abs(entries[1][0]) < LATTICE_TOLERANCE;
}

/** Order of a rotation operation from its trace: 2, 3, 4, or 6. */
export function rotationOrder(operation is map) returns number
{
    const trace = operation.matrix[0][0] + operation.matrix[1][1];
    if (trace == -2)
        return 2;
    if (trace == -1)
        return 3;
    if (trace == 0)
        return 4;
    return 6;
}

function rotationColor(order is number) returns DebugColor
{
    if (order == 2)
        return DebugColor.RED;
    if (order == 3)
        return DebugColor.GREEN;
    if (order == 4)
        return DebugColor.BLUE;
    return DebugColor.MAGENTA;
}

/**
 * Every rotation center of a rotation operation's coset with lattice coordinates in [-1, 2], as
 * `[x, y]` pairs. A center solves `(identity - matrix) * center = translation + shift` for an
 * integer shift. The matrix has no eigenvalue 1, so the system is invertible; the inverse is
 * not integer, so the centers are denser than the lattice (a half turn has four inequivalent
 * centers per cell, a third turn three).
 */
export function rotationCenters(operation is map) returns array
{
    const entries = operation.matrix;
    const a11 = 1 - entries[0][0];
    const a12 = -entries[0][1];
    const a21 = -entries[1][0];
    const a22 = 1 - entries[1][1];
    const det = a11 * a22 - a12 * a21;
    var centers = [];
    if (abs(det) < LATTICE_TOLERANCE)
        return centers; // a pure translation has no fixed point
    for (var shiftTwo = -6; shiftTwo <= 6; shiftTwo += 1)
    {
        for (var shiftOne = -6; shiftOne <= 6; shiftOne += 1)
        {
            const t1 = operation.translation[0] + shiftOne;
            const t2 = operation.translation[1] + shiftTwo;
            const centerX = (a22 * t1 - a12 * t2) / det;
            const centerY = (-a21 * t1 + a11 * t2) / det;
            if (centerX < -1 - LATTICE_TOLERANCE || centerX > 2 + LATTICE_TOLERANCE
                || centerY < -1 - LATTICE_TOLERANCE || centerY > 2 + LATTICE_TOLERANCE)
                continue;
            centers = append(centers, [centerX, centerY]);
        }
    }
    return centers;
}

/**
 * The distinct mirror and glide lines of a reflection operation's coset near the seed cell.
 *
 * Writing the translation as `glide * along + offset * across`, with `along` the eigenvector of
 * eigenvalue +1 (the mirror direction) and `across` the eigenvector of eigenvalue -1, the
 * operation maps the line through `(offset / 2) * across` with direction `along` onto itself,
 * sliding it by `glide`. Lattice shifts of the translation reach the coset's other lines and
 * change the slide by whole steps; a line is a pure mirror when some member of the coset has a
 * whole-number slide, and a glide line otherwise.
 *
 * @returns {array} : maps `{ point, direction, offset, isGlide }` in lattice coordinates
 */
export function reflectionLines(operation is map) returns array
{
    const entries = operation.matrix;
    const along = primitiveDirection(nonZeroColumn([[entries[0][0] + 1, entries[1][0]], [entries[0][1], entries[1][1] + 1]]));
    const across = primitiveDirection(nonZeroColumn([[entries[0][0] - 1, entries[1][0]], [entries[0][1], entries[1][1] - 1]]));
    const det = along[0] * across[1] - along[1] * across[0];

    var lines = [];
    for (var shiftTwo = -3; shiftTwo <= 3; shiftTwo += 1)
    {
        for (var shiftOne = -3; shiftOne <= 3; shiftOne += 1)
        {
            const t1 = operation.translation[0] + shiftOne;
            const t2 = operation.translation[1] + shiftTwo;
            const glide = (t1 * across[1] - t2 * across[0]) / det;
            const offset = (along[0] * t2 - along[1] * t1) / det;
            const point = [0.5 * offset * across[0], 0.5 * offset * across[1]];
            if (point[0] < -3 || point[0] > 4 || point[1] < -3 || point[1] > 4)
                continue;
            const isGlide = abs(glide - round(glide)) > LATTICE_TOLERANCE;

            var existing = -1;
            for (var index = 0; index < size(lines); index += 1)
            {
                if (abs(lines[index].offset - offset) < LATTICE_TOLERANCE)
                    existing = index;
            }
            if (existing >= 0)
            {
                if (!isGlide)
                    lines[existing].isGlide = false;
            }
            else
            {
                lines = append(lines, { "point" : point, "direction" : along, "offset" : offset, "isGlide" : isGlide });
            }
        }
    }
    return lines;
}

/** The first of two columns that is not the zero vector. */
function nonZeroColumn(columns is array) returns array
{
    if (abs(columns[0][0]) > LATTICE_TOLERANCE || abs(columns[0][1]) > LATTICE_TOLERANCE)
        return columns[0];
    return columns[1];
}

/** An integer direction divided by the greatest common divisor of its entries, so lattice steps along it are whole. */
function primitiveDirection(direction is array) returns array
{
    var a = abs(round(direction[0]));
    var b = abs(round(direction[1]));
    while (b != 0)
    {
        const remainder = a % b;
        a = b;
        b = remainder;
    }
    return [direction[0] / a, direction[1] / a];
}

/** Draws one mirror line (solid) or glide line (dashed) across the seed cell and its neighbors. */
function drawLatticeLine(context is Context, frame is map, line is map)
{
    const halfSpan = 2.5;
    const baseX = line.point[0];
    const baseY = line.point[1];
    const dirX = line.direction[0];
    const dirY = line.direction[1];
    if (!line.isGlide)
    {
        addDebugLine(context, latticePoint(frame, baseX - halfSpan * dirX, baseY - halfSpan * dirY),
            latticePoint(frame, baseX + halfSpan * dirX, baseY + halfSpan * dirY), DebugColor.ORANGE);
        return;
    }
    const dashCount = 20;
    const dashLength = 2 * halfSpan / dashCount;
    for (var dash = 0; dash < dashCount; dash += 2)
    {
        const startParameter = -halfSpan + dash * dashLength;
        const endParameter = startParameter + dashLength / 2;
        addDebugLine(context, latticePoint(frame, baseX + startParameter * dirX, baseY + startParameter * dirY),
            latticePoint(frame, baseX + endParameter * dirX, baseY + endParameter * dirY), DebugColor.ORANGE);
    }
}
