FeatureScript 3070;
// Wallpaper Pattern test suite. Selection-free: every fixture builds what it needs, so the suite
// runs against an empty Part Studio through the evaluation endpoint and prints one verdict line
// per check. Design and the checks' rationale: docs/specs/WALLPAPER_PATTERN_SPEC.md section 7.
//
// The arithmetic checks come first and need no geometry:
//   * tables - every group's operation table has the expected size, starts with the identity,
//     has integer matrices of determinant +1 or -1, preserves its lattice's Gram matrix, and is
//     closed under composition modulo lattice translations.
//   * resolution - the dialog's answers resolve to the intended group, all seventeen distinct.
//   * frame - one reflection conjugated by a tilted frame maps a point to its closed-form image
//     about the CELL origin, and lattice translations land on the lattice.
// Then one geometry fixture per lattice type patterns an asymmetric motif and checks instance
// count, rigid volumes, and that every symmetry operation maps instance centroids onto instance
// centroids (or out of the window).

import(path : "onshape/std/common.fs", version : "3070.0");
import(path : "onshape/std/geometry.fs", version : "3070.0");

// Same-document import; Onshape rewrites the version to the tab's latest microversion on
// commit, so the read-back differs from this file on exactly this line.
import(path : "a66af0b01988a48a7cd7eb1d", version : "a5e967b0462bb2a0c0e5c131"); //wallpaperPattern.fs

const ALL_GROUPS = [
        WallpaperGroup.P1, WallpaperGroup.P2, WallpaperGroup.PM, WallpaperGroup.PG, WallpaperGroup.CM,
        WallpaperGroup.PMM, WallpaperGroup.PMG, WallpaperGroup.PGG, WallpaperGroup.CMM,
        WallpaperGroup.P4, WallpaperGroup.P4M, WallpaperGroup.P4G,
        WallpaperGroup.P3, WallpaperGroup.P3M1, WallpaperGroup.P31M, WallpaperGroup.P6, WallpaperGroup.P6M
    ];

const EXPECTED_ORDERS = {
        WallpaperGroup.P1 : 1, WallpaperGroup.P2 : 2, WallpaperGroup.PM : 2, WallpaperGroup.PG : 2, WallpaperGroup.CM : 4,
        WallpaperGroup.PMM : 4, WallpaperGroup.PMG : 4, WallpaperGroup.PGG : 4, WallpaperGroup.CMM : 8,
        WallpaperGroup.P4 : 4, WallpaperGroup.P4M : 8, WallpaperGroup.P4G : 8,
        WallpaperGroup.P3 : 3, WallpaperGroup.P3M1 : 6, WallpaperGroup.P31M : 6, WallpaperGroup.P6 : 6, WallpaperGroup.P6M : 12
    };

const ARITHMETIC_TOLERANCE = 1e-9;
const POINT_TOLERANCE = 1e-9 * meter;
const CENTROID_TOLERANCE = 1e-6 * meter;

/**
 * Runs every check and prints the verdicts. Returns a map of check name to pass/fail so the
 * evaluation endpoint's `result` carries the summary as well.
 */
export function runAllWallpaperFixtures(context is Context, id is Id) returns map
{
    println("[wallpaper] suite v1");
    var results = {};
    results.tables = verifyWallpaperTables();
    results.resolution = verifyWallpaperResolution();
    results.frame = verifyWallpaperFrame();
    results.geometry = runAllGeometryFixtures(context, id + "geometry");
    var allPass = true;
    for (var entry in results)
    {
        if (entry.value != true)
            allPass = false;
    }
    println("[wallpaper] SUITE " ~ (allPass ? "PASS" : "FAIL"));
    results.allPass = allPass;
    return results;
}

annotation { "Feature Type Name" : "Wallpaper test: everything" }
export const wallpaperAllTests = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
    }
    {
        runAllWallpaperFixtures(context, id);
    }, {});

annotation { "Feature Type Name" : "Wallpaper test: tables and frame" }
export const wallpaperArithmeticTests = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
    }
    {
        verifyWallpaperTables();
        verifyWallpaperResolution();
        verifyWallpaperFrame();
    }, {});

annotation { "Feature Type Name" : "Wallpaper test: geometry fixtures" }
export const wallpaperGeometryTests = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
    }
    {
        runAllGeometryFixtures(context, id);
    }, {});

// ---------------------------------------------------------------------------------------------
// Table checks

/**
 * Checks every group's operation table: size, identity first, integer matrices with determinant
 * +1 or -1, preservation of the lattice's Gram matrix, and closure under composition modulo
 * lattice translations. Prints one line per group.
 */
export function verifyWallpaperTables() returns boolean
{
    var allPass = true;
    for (var group in ALL_GROUPS)
    {
        const failures = tableFailures(group);
        const pass = size(failures) == 0;
        allPass = allPass && pass;
        println("[wallpaper] table " ~ describeWallpaperGroup(group) ~ ": " ~ (pass ? "PASS" : "FAIL " ~ joinStrings(failures, "; ")));
    }
    return allPass;
}

function tableFailures(group is WallpaperGroup) returns array
{
    var failures = [];
    const operations = wallpaperOperations(group);
    if (size(operations) != EXPECTED_ORDERS[group])
        failures = append(failures, "size " ~ size(operations) ~ " expected " ~ EXPECTED_ORDERS[group]);

    if (!isIdentityOperation(operations[0]))
        failures = append(failures, "entry 0 is not the identity");

    const gram = gramMatrix(wallpaperLattice(group));
    for (var index = 0; index < size(operations); index += 1)
    {
        const entries = operations[index].matrix;
        for (var row = 0; row < 2; row += 1)
        {
            for (var column = 0; column < 2; column += 1)
            {
                if (!isWholeNumber(entries[row][column]))
                    failures = append(failures, "entry " ~ index ~ " has a non-integer matrix");
            }
        }
        const det = determinant2(entries);
        if (abs(abs(det) - 1) > ARITHMETIC_TOLERANCE)
            failures = append(failures, "entry " ~ index ~ " determinant " ~ det);

        const preserved = multiply2(transpose2(entries), multiply2(gram, entries));
        if (!sameMatrix2(preserved, gram))
            failures = append(failures, "entry " ~ index ~ " does not preserve the lattice metric");
    }

    for (var first = 0; first < size(operations); first += 1)
    {
        for (var second = 0; second < size(operations); second += 1)
        {
            const composed = compose(operations[first], operations[second]);
            var matches = 0;
            for (var candidate in operations)
            {
                if (sameMatrix2(candidate.matrix, composed.matrix)
                    && isWholeNumber(composed.translation[0] - candidate.translation[0])
                    && isWholeNumber(composed.translation[1] - candidate.translation[1]))
                    matches += 1;
            }
            if (matches != 1)
                failures = append(failures, "product " ~ first ~ "*" ~ second ~ " matches " ~ matches ~ " entries");
        }
    }

    // Identity of the group, not just its consistency: closure and size cannot tell p3m1 from
    // p31m or p4m from p4g, but whether a pure mirror line exists and whether every rotation
    // center lies on one does, and those are the defining properties of the groups.
    const expectedSignature = EXPECTED_SIGNATURES[group];
    const pureMirror = hasPureMirrorLine(operations);
    if (pureMirror != expectedSignature[0])
        failures = append(failures, "pure mirror line present: " ~ pureMirror ~ ", expected " ~ expectedSignature[0]);
    const centersOnMirrors = allRotationCentersOnMirrorLines(operations);
    if (centersOnMirrors != expectedSignature[1])
        failures = append(failures, "all rotation centers on mirror lines: " ~ centersOnMirrors ~ ", expected " ~ expectedSignature[1]);
    return failures;
}

/**
 * Per group: whether a pure (non-glide) mirror line exists, and whether every rotation center
 * lies on a pure mirror line (undefined when the group has no rotations). These are the
 * properties that separate the groups the size and closure checks cannot.
 */
const EXPECTED_SIGNATURES = {
        WallpaperGroup.P1 : [false, undefined], WallpaperGroup.P2 : [false, false],
        WallpaperGroup.PM : [true, undefined], WallpaperGroup.PG : [false, undefined], WallpaperGroup.CM : [true, undefined],
        WallpaperGroup.PMM : [true, true], WallpaperGroup.PMG : [true, false], WallpaperGroup.PGG : [false, false],
        WallpaperGroup.CMM : [true, false],
        WallpaperGroup.P4 : [false, false], WallpaperGroup.P4M : [true, true], WallpaperGroup.P4G : [true, false],
        WallpaperGroup.P3 : [false, false], WallpaperGroup.P3M1 : [true, true], WallpaperGroup.P31M : [true, false],
        WallpaperGroup.P6 : [false, false], WallpaperGroup.P6M : [true, true]
    };

function hasPureMirrorLine(operations is array) returns boolean
{
    for (var operation in operations)
    {
        if (isRotationOperation(operation))
            continue;
        for (var line in reflectionLines(operation))
        {
            if (!line.isGlide)
                return true;
        }
    }
    return false;
}

/** Undefined when there are no rotations; otherwise whether every rotation center in the seed cell lies on a pure mirror line. */
function allRotationCentersOnMirrorLines(operations is array)
{
    var centers = [];
    var mirrorLines = [];
    for (var index = 1; index < size(operations); index += 1)
    {
        if (isTranslationOperation(operations[index]))
            continue;
        if (isRotationOperation(operations[index]))
        {
            for (var center in rotationCenters(operations[index]))
            {
                if (center[0] >= -ARITHMETIC_TOLERANCE && center[0] < 1 - ARITHMETIC_TOLERANCE
                    && center[1] >= -ARITHMETIC_TOLERANCE && center[1] < 1 - ARITHMETIC_TOLERANCE)
                    centers = append(centers, center);
            }
        }
        else
        {
            for (var line in reflectionLines(operations[index]))
            {
                if (!line.isGlide)
                    mirrorLines = append(mirrorLines, line);
            }
        }
    }
    if (size(centers) == 0)
        return undefined;
    for (var center in centers)
    {
        var onLine = false;
        for (var line in mirrorLines)
        {
            const relativeX = center[0] - line.point[0];
            const relativeY = center[1] - line.point[1];
            if (abs(relativeX * line.direction[1] - relativeY * line.direction[0]) < ARITHMETIC_TOLERANCE)
                onLine = true;
        }
        if (!onLine)
            return false;
    }
    return true;
}

/** Gram matrix of a representative basis for each lattice type, with unequal lengths wherever the type allows them. */
function gramMatrix(lattice is WallpaperLattice) returns array
{
    if (lattice == WallpaperLattice.OBLIQUE)
    {
        const lengthB = 1.7;
        const cosine = cos(70 * degree);
        return [[1, lengthB * cosine], [lengthB * cosine, lengthB * lengthB]];
    }
    if (lattice == WallpaperLattice.RECTANGULAR || lattice == WallpaperLattice.CENTERED_RECTANGULAR)
        return [[1, 0], [0, 4]];
    if (lattice == WallpaperLattice.SQUARE)
        return [[1, 0], [0, 1]];
    return [[1, -0.5], [-0.5, 1]];
}

/** Composition first(second(p)): matrix product, and the first matrix applied to the second translation plus the first translation. */
function compose(first is map, second is map) returns map
{
    const shifted = applyMatrix2(first.matrix, second.translation);
    return {
            "matrix" : multiply2(first.matrix, second.matrix),
            "translation" : [shifted[0] + first.translation[0], shifted[1] + first.translation[1]]
        };
}

function isIdentityOperation(operation is map) returns boolean
{
    return sameMatrix2(operation.matrix, [[1, 0], [0, 1]])
        && abs(operation.translation[0]) < ARITHMETIC_TOLERANCE
        && abs(operation.translation[1]) < ARITHMETIC_TOLERANCE;
}

function isWholeNumber(value is number) returns boolean
{
    return abs(value - round(value)) < ARITHMETIC_TOLERANCE;
}

function determinant2(entries is array) returns number
{
    return entries[0][0] * entries[1][1] - entries[0][1] * entries[1][0];
}

function transpose2(entries is array) returns array
{
    return [[entries[0][0], entries[1][0]], [entries[0][1], entries[1][1]]];
}

function multiply2(left is array, right is array) returns array
{
    var product = [[0, 0], [0, 0]];
    for (var row = 0; row < 2; row += 1)
    {
        for (var column = 0; column < 2; column += 1)
        {
            product[row][column] = left[row][0] * right[0][column] + left[row][1] * right[1][column];
        }
    }
    return product;
}

function applyMatrix2(entries is array, point is array) returns array
{
    return [entries[0][0] * point[0] + entries[0][1] * point[1], entries[1][0] * point[0] + entries[1][1] * point[1]];
}

function sameMatrix2(left is array, right is array) returns boolean
{
    for (var row = 0; row < 2; row += 1)
    {
        for (var column = 0; column < 2; column += 1)
        {
            if (abs(left[row][column] - right[row][column]) > ARITHMETIC_TOLERANCE)
                return false;
        }
    }
    return true;
}

function joinStrings(parts is array, separator is string) returns string
{
    var joined = "";
    for (var index = 0; index < size(parts); index += 1)
    {
        joined = joined ~ (index == 0 ? "" : separator) ~ parts[index];
    }
    return joined;
}

// ---------------------------------------------------------------------------------------------
// Dialog resolution check

/** Every combination of dialog answers resolves to the intended group, and the seventeen results are distinct. */
export function verifyWallpaperResolution() returns boolean
{
    const cases = [
            { "answers" : answers(WallpaperRotation.NONE, false, undefined, false, false, undefined), "expected" : WallpaperGroup.P1 },
            { "answers" : answers(WallpaperRotation.NONE, false, undefined, true, false, undefined), "expected" : WallpaperGroup.PG },
            { "answers" : answers(WallpaperRotation.NONE, true, undefined, false, false, undefined), "expected" : WallpaperGroup.PM },
            { "answers" : answers(WallpaperRotation.NONE, true, undefined, false, true, undefined), "expected" : WallpaperGroup.CM },
            { "answers" : answers(WallpaperRotation.HALF_TURN, undefined, WallpaperMirrorDirections.NONE, false, false, undefined), "expected" : WallpaperGroup.P2 },
            { "answers" : answers(WallpaperRotation.HALF_TURN, undefined, WallpaperMirrorDirections.NONE, true, false, undefined), "expected" : WallpaperGroup.PGG },
            { "answers" : answers(WallpaperRotation.HALF_TURN, undefined, WallpaperMirrorDirections.ONE_DIRECTION, false, false, undefined), "expected" : WallpaperGroup.PMG },
            { "answers" : answers(WallpaperRotation.HALF_TURN, undefined, WallpaperMirrorDirections.TWO_DIRECTIONS, false, false, undefined), "expected" : WallpaperGroup.PMM },
            { "answers" : answers(WallpaperRotation.HALF_TURN, undefined, WallpaperMirrorDirections.TWO_DIRECTIONS, false, true, undefined), "expected" : WallpaperGroup.CMM },
            { "answers" : answers(WallpaperRotation.THIRD_TURN, false, undefined, false, false, undefined), "expected" : WallpaperGroup.P3 },
            { "answers" : answers(WallpaperRotation.THIRD_TURN, true, undefined, false, false, WallpaperMirrorPlacement.THROUGH_ALL_CENTERS), "expected" : WallpaperGroup.P3M1 },
            { "answers" : answers(WallpaperRotation.THIRD_TURN, true, undefined, false, false, WallpaperMirrorPlacement.BETWEEN_CENTERS), "expected" : WallpaperGroup.P31M },
            { "answers" : answers(WallpaperRotation.QUARTER_TURN, false, undefined, false, false, undefined), "expected" : WallpaperGroup.P4 },
            { "answers" : answers(WallpaperRotation.QUARTER_TURN, true, undefined, false, false, WallpaperMirrorPlacement.THROUGH_ALL_CENTERS), "expected" : WallpaperGroup.P4M },
            { "answers" : answers(WallpaperRotation.QUARTER_TURN, true, undefined, false, false, WallpaperMirrorPlacement.BETWEEN_CENTERS), "expected" : WallpaperGroup.P4G },
            { "answers" : answers(WallpaperRotation.SIXTH_TURN, false, undefined, false, false, undefined), "expected" : WallpaperGroup.P6 },
            { "answers" : answers(WallpaperRotation.SIXTH_TURN, true, undefined, false, false, undefined), "expected" : WallpaperGroup.P6M }
        ];
    var pass = true;
    var seen = {};
    for (var testCase in cases)
    {
        const resolved = resolveWallpaperGroup(testCase.answers);
        if (resolved != testCase.expected)
        {
            pass = false;
            println("[wallpaper] resolution FAIL expected " ~ testCase.expected ~ " got " ~ resolved);
        }
        seen[resolved] = true;
    }
    if (size(seen) != 17)
    {
        pass = false;
        println("[wallpaper] resolution FAIL only " ~ size(seen) ~ " distinct groups");
    }
    println("[wallpaper] resolution " ~ (pass ? "PASS" : "FAIL"));
    return pass;
}

function answers(rotation is WallpaperRotation, hasMirrors, mirrorDirections, hasGlides, isStaggered, mirrorPlacement) returns map
{
    return {
            "rotation" : rotation,
            "hasMirrors" : hasMirrors,
            "mirrorDirections" : mirrorDirections,
            "hasGlides" : hasGlides,
            "isStaggered" : isStaggered,
            "mirrorPlacement" : mirrorPlacement
        };
}

// ---------------------------------------------------------------------------------------------
// Frame check

/** A frame tilted 20 degrees in the XY plane with its origin away from the world origin. */
function tiltedFrame(lengthA is ValueWithUnits, lengthB is ValueWithUnits, cellAngle is ValueWithUnits) returns map
{
    const tilt = 20 * degree;
    const origin = vector(50, 30, 10) * millimeter;
    const directionOne = vector(cos(tilt), sin(tilt), 0);
    const directionTwo = vector(cos(tilt + cellAngle), sin(tilt + cellAngle), 0);
    return makeWallpaperFrame(origin, lengthA * directionOne, lengthB * directionTwo);
}

/**
 * The reflection (-x, y) of pm, conjugated by a tilted frame, must map a point to its image about
 * the cell origin; a lattice translation must move a point by exactly one lattice vector; and a
 * centered window must produce the expected number of instances.
 */
export function verifyWallpaperFrame() returns boolean
{
    var pass = true;
    const frame = tiltedFrame(4 * millimeter, 6 * millimeter, 90 * degree);
    const operations = wallpaperOperations(WallpaperGroup.PM);
    const probe = frame.origin + 0.3 * frame.vectorA + 0.2 * frame.vectorB + 1 * millimeter * frame.normal;
    const expectedImage = frame.origin - 0.3 * frame.vectorA + 0.2 * frame.vectorB + 1 * millimeter * frame.normal;

    const reflection = wallpaperWorldTransform(frame, operations[1], 0, 0);
    if (!samePoint(reflection * probe, expectedImage))
    {
        pass = false;
        println("[wallpaper] frame FAIL reflection image off by " ~ (norm(reflection * probe - expectedImage) / millimeter) ~ " mm");
    }

    const window = buildWallpaperTransforms(frame, operations, { "countOne" : 2, "countTwo" : 1, "isCenteredOne" : false, "isCenteredTwo" : false });
    if (size(window.transforms) != 3 || window.instanceNames != ["0_0_1", "1_0_0", "1_0_1"])
    {
        pass = false;
        println("[wallpaper] frame FAIL 2x1 window names " ~ toString(window.instanceNames));
    }
    else if (!samePoint(window.transforms[1] * probe, probe + frame.vectorA))
    {
        pass = false;
        println("[wallpaper] frame FAIL lattice translation misses by " ~ (norm(window.transforms[1] * probe - probe - frame.vectorA) / millimeter) ~ " mm");
    }

    const centered = buildWallpaperTransforms(frame, operations, { "countOne" : 2, "countTwo" : 2, "isCenteredOne" : true, "isCenteredTwo" : false });
    if (size(centered.transforms) != 3 * 2 * 2 - 1)
    {
        pass = false;
        println("[wallpaper] frame FAIL centered window has " ~ size(centered.transforms) ~ " instances, expected 11");
    }

    println("[wallpaper] frame " ~ (pass ? "PASS" : "FAIL"));
    return pass;
}

function samePoint(left is Vector, right is Vector) returns boolean
{
    return norm(left - right) < POINT_TOLERANCE;
}

// ---------------------------------------------------------------------------------------------
// Geometry fixtures

/** One fixture per lattice type; the groups chosen are the ones the question-based dialog previously could not reach or the tables most easily get wrong. */
export function runAllGeometryFixtures(context is Context, id is Id) returns boolean
{
    var pass = true;
    pass = runGeometryFixture(context, id + "oblique", WallpaperGroup.P2, tiltedFrame(10 * millimeter, 7 * millimeter, 70 * degree)) && pass;
    pass = runGeometryFixture(context, id + "rectangular", WallpaperGroup.PMG, tiltedFrame(10 * millimeter, 6 * millimeter, 90 * degree)) && pass;
    pass = runGeometryFixture(context, id + "centered", WallpaperGroup.CMM, tiltedFrame(10 * millimeter, 6 * millimeter, 90 * degree)) && pass;
    pass = runGeometryFixture(context, id + "square", WallpaperGroup.P4G, tiltedFrame(10 * millimeter, 10 * millimeter, 90 * degree)) && pass;
    pass = runGeometryFixture(context, id + "hexagonal", WallpaperGroup.P31M, tiltedFrame(10 * millimeter, 10 * millimeter, 120 * degree)) && pass;
    return pass;
}

/**
 * Patterns an asymmetric motif over a 2x2 window and checks the instance count, that every
 * instance has the seed's volume, and that each symmetry operation maps every instance centroid
 * onto another instance centroid or out of the window.
 */
export function runGeometryFixture(context is Context, id is Id, group is WallpaperGroup, frame is map) returns boolean
{
    const label = "[wallpaper] geometry " ~ describeWallpaperGroup(group);
    var failures = [];

    const seed = createAsymmetricMotif(context, id + "seed", frame.origin + 0.15 * frame.vectorA + 0.15 * frame.vectorB);
    if (size(evaluateQuery(context, seed)) != 1)
        failures = append(failures, "motif is " ~ size(evaluateQuery(context, seed)) ~ " bodies");

    const operations = wallpaperOperations(group);
    const window = { "countOne" : 2, "countTwo" : 2, "isCenteredOne" : false, "isCenteredTwo" : false };
    const patternTransforms = buildWallpaperTransforms(frame, operations, window);
    opPattern(context, id + "pattern", {
                "entities" : seed,
                "transforms" : patternTransforms.transforms,
                "instanceNames" : patternTransforms.instanceNames
            });

    const instances = evaluateQuery(context, qCreatedBy(id + "pattern", EntityType.BODY));
    const expectedCount = 4 * size(operations) - 1;
    if (size(instances) != expectedCount)
        failures = append(failures, "created " ~ size(instances) ~ " bodies, expected " ~ expectedCount);

    const seedVolume = evVolume(context, { "entities" : seed });
    var volumeMismatches = 0;
    for (var instance in instances)
    {
        const volume = evVolume(context, { "entities" : instance });
        if (abs(volume - seedVolume) > 1e-6 * seedVolume)
            volumeMismatches += 1;
    }
    if (volumeMismatches > 0)
        failures = append(failures, volumeMismatches ~ " instances differ in volume from the seed");

    // Symmetry: the centroid set must be carried onto itself (within the window) by every operation.
    var centroids = makeArray(size(instances) + 1);
    centroids[0] = evApproximateCentroid(context, { "entities" : seed });
    for (var index = 0; index < size(instances); index += 1)
    {
        centroids[index + 1] = evApproximateCentroid(context, { "entities" : instances[index] });
    }
    const symmetryFailures = symmetryMismatches(frame, operations, window, centroids);
    if (symmetryFailures > 0)
        failures = append(failures, symmetryFailures ~ " centroid images land on no instance");

    const pass = size(failures) == 0;
    println(label ~ ": " ~ (pass ? "PASS" : "FAIL " ~ joinStrings(failures, "; ")) ~ " (" ~ size(instances) ~ " instances)");
    return pass;
}

/** A 2 x 1 x 1 mm block with a 0.5 mm cube on one top corner: a body with no symmetry of its own. */
function createAsymmetricMotif(context is Context, id is Id, corner is Vector) returns Query
{
    fCuboid(context, id + "block", {
                "corner1" : corner,
                "corner2" : corner + vector(2, 1, 1) * millimeter
            });
    fCuboid(context, id + "bump", {
                "corner1" : corner + vector(1.5, 0.5, 1) * millimeter,
                "corner2" : corner + vector(2, 1, 1.5) * millimeter
            });
    const parts = qUnion([qCreatedBy(id + "block", EntityType.BODY), qCreatedBy(id + "bump", EntityType.BODY)]);
    opBoolean(context, id + "union", { "tools" : parts, "operationType" : BooleanOperationType.UNION });
    return parts;
}

/**
 * Counts centroid images that should lie on an instance but do not. Each image is located in
 * lattice coordinates relative to the seed's images under every operation; exactly one operation
 * must place it at integer cell offsets (closure), and when that cell lies inside the window a
 * centroid must sit there.
 */
function symmetryMismatches(frame is map, operations is array, window is map, centroids is array) returns number
{
    const frameToWorld = matrix([
                [frame.vectorA[0] / meter, frame.vectorB[0] / meter, frame.normal[0]],
                [frame.vectorA[1] / meter, frame.vectorB[1] / meter, frame.normal[1]],
                [frame.vectorA[2] / meter, frame.vectorB[2] / meter, frame.normal[2]]
            ]);
    const worldToFrame = inverse(frameToWorld);

    // Lattice coordinates of the seed centroid's image under each operation, in cell (0, 0).
    var seedImages = makeArray(size(operations));
    for (var index = 0; index < size(operations); index += 1)
    {
        const image = wallpaperWorldTransform(frame, operations[index], 0, 0) * centroids[0];
        seedImages[index] = worldToFrame * ((image - frame.origin) / meter);
    }

    var mismatches = 0;
    for (var index = 1; index < size(operations); index += 1)
    {
        const operation = wallpaperWorldTransform(frame, operations[index], 0, 0);
        for (var centroid in centroids)
        {
            const image = operation * centroid;
            const latticeImage = worldToFrame * ((image - frame.origin) / meter);
            var placements = 0;
            var insideWindow = false;
            for (var candidate in seedImages)
            {
                const cellOne = latticeImage[0] - candidate[0];
                const cellTwo = latticeImage[1] - candidate[1];
                if (isWholeNumber(cellOne) && isWholeNumber(cellTwo))
                {
                    placements += 1;
                    insideWindow = round(cellOne) >= 0 && round(cellOne) < window.countOne
                        && round(cellTwo) >= 0 && round(cellTwo) < window.countTwo;
                }
            }
            if (placements != 1)
            {
                mismatches += 1;
                continue;
            }
            if (!insideWindow)
                continue;
            var found = false;
            for (var other in centroids)
            {
                if (norm(other - image) < CENTROID_TOLERANCE)
                    found = true;
            }
            if (!found)
                mismatches += 1;
        }
    }
    return mismatches;
}
