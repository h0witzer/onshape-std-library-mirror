FeatureScript 3070;
// Quadrillated Loft test suite. Selection-free by construction: each fixture feature builds
// its own profile curves and runs buildQuadrillatedLoft on them, so the set inserts into an
// empty Part Studio with no picks and prints one verdict line per fixture. Fixture curves are
// exact rational B-splines created directly, so every assert compares against closed-form
// geometry rather than against another approximation.
//
// The fixtures split the failure space:
//   * coneStrip - closed developable pair (two coaxial circles). Everything must be exact:
//     zero vertex drift at a 0.001 mm tolerance, every quad kernel-planar, rulings through
//     the analytic apex, the equal-turn polyline's analytic chord length.
//   * obliqueCone - the same but with offset centers, so the developable correspondence is
//     exercised on an asymmetric pair; the apex is still analytic (homothety center).
//   * cylinderStrip - open translated arcs. Correspondence must be the pure translation.
//   * gentleTwist / harshTwist - an S beside its mirror image, the pair whose nearest-point
//     correspondence folds back. Gentle (3 mm) with a generous tolerance must emit an
//     all-planar strip with monotonic stations; harsh (10 mm) with a tight tolerance must
//     refuse with a named, measured message. Non-planar output is never an acceptable
//     outcome for any fixture.
//
// Insert order does not matter; each fixture is independent.

import(path : "onshape/std/common.fs", version : "3070.0");
import(path : "onshape/std/geometry.fs", version : "3070.0");

// Same-document import; Onshape rewrites the version to the tab's latest microversion on
// commit, so the read-back differs from this file on exactly this line.
import(path : "706dcc724d3e5f9e7922b402", version : "bba2a7edcaad8318d56f3357"); //quadrillatedLoft.fs

const EXACT_TOLERANCE = 1e-6 * meter;

/**
 * Run every fixture and print its verdict. Each fixture's work lives in a plain function so
 * the whole suite can run two ways: as inserted features (below), or through the FeatureScript
 * evaluation endpoint, which returns console output directly and therefore needs no Part Studio
 * watcher - the workspace's watcher cap is a real limit that the owner's own open session can
 * exhaust.
 */
export function runAllQuadrillatedLoftFixtures(context is Context, id is Id) returns map
{
    runConeFixture(context, id + "cone");
    runObliqueConeFixture(context, id + "oblique");
    runMirroredSFixture(context, id + "mirrored");
    runCylinderFixture(context, id + "cylinder");
    return { "ran" : true };
}

/**
 * Two coaxial circles, radius 60 and 25, offset 80 mm: a truncated cone. With a 15 degree
 * facet angle the full turn asks for exactly 24 stations, every quad is a planar trapezoid,
 * and every ruling extended passes through the cone's apex at z = 80 * 60 / 35 mm.
 */
annotation { "Feature Type Name" : "QP Loft test: cone strip" }
export const qpLoftConeTest = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
    }
    {
        runConeFixture(context, id);
    }, {});

export function runConeFixture(context is Context, id is Id)
    {
        println("[qpLoft] coneStrip fixture v16");

        const largeRadius = 60 * millimeter;

        var diagnostics;
        try
        {
            createExactCircle(context, id + "c1", millimeter * vector(0, 0, 0), largeRadius);
            createExactCircle(context, id + "c2", millimeter * vector(0, 0, 80), 25 * millimeter);
            diagnostics = buildQuadrillatedLoft(context, id + "qp", {
                        "profile1" : qCreatedBy(id + "c1", EntityType.EDGE),
                        "profile2" : qCreatedBy(id + "c2", EntityType.EDGE),
                        "facetAngle" : 15 * degree,
                        "minSegments" : 8,
                        "tolerance" : 0.001 * millimeter,
                        "showDiagnostics" : false
                    });
        }
        catch (loftError)
        {
            println("VERDICT qpLoftCone: FAIL (buildQuadrillatedLoft threw: " ~ toString(loftError) ~ ")");
            return;
        }
        printDiagnostics("coneStrip", diagnostics);

        var failures = [];
        failures = expectEquals(failures, "station count", diagnostics.stationCount, 24);
        failures = expectEquals(failures, "body count", diagnostics.createdBodyCount, 1);
        failures = expectEquals(failures, "face count", diagnostics.createdFaceCount, 24);
        failures = expectEquals(failures, "least-twist stations", diagnostics.leastTwistStationCount, 0);
        failures = expectPlanarInvariant(failures, diagnostics);
        failures = expectShortLength(failures, "profile 1 drift", diagnostics.profile1Deviation, EXACT_TOLERANCE);
        failures = expectShortLength(failures, "profile 2 drift", diagnostics.profile2Deviation, EXACT_TOLERANCE);
        failures = expectApexConcurrency(failures, "coneStrip", diagnostics, millimeter * vector(0, 0, 80 * 60 / 35));

        // Equal-turn stations on a circle land at equal angles, so the polyline length is the
        // inscribed 24-gon perimeter. This is the guard against a doubled or short path.
        const expectedChord = 24 * 2 * largeRadius * sin(PI / 24 * radian);
        failures = expectShortLength(failures, "profile 1 chord length",
            abs(diagnostics.profile1ChordLength - expectedChord), EXACT_TOLERANCE);

        emitVerdict("qpLoftCone", failures, diagnostics);
    }

/**
 * An oblique truncated cone: radius 60 at the origin, radius 25 centered at (20, 0, 80) mm,
 * parallel planes. The pair is exactly developable (all rulings meet at the homothety
 * center), but the geometry is asymmetric, so the correspondence solver has to earn the
 * apex rather than inherit it from symmetry.
 */
annotation { "Feature Type Name" : "QP Loft test: oblique cone" }
export const qpLoftObliqueConeTest = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
    }
    {
        runObliqueConeFixture(context, id);
    }, {});

export function runObliqueConeFixture(context is Context, id is Id)
    {
        println("[qpLoft] obliqueCone fixture v16");

        var diagnostics;
        try
        {
            createExactCircle(context, id + "c1", millimeter * vector(0, 0, 0), 60 * millimeter);
            createExactCircle(context, id + "c2", millimeter * vector(20, 0, 80), 25 * millimeter);
            diagnostics = buildQuadrillatedLoft(context, id + "qp", {
                        "profile1" : qCreatedBy(id + "c1", EntityType.EDGE),
                        "profile2" : qCreatedBy(id + "c2", EntityType.EDGE),
                        "facetAngle" : 15 * degree,
                        "minSegments" : 8,
                        "tolerance" : 0.001 * millimeter,
                        "showDiagnostics" : false
                    });
        }
        catch (loftError)
        {
            println("VERDICT qpLoftObliqueCone: FAIL (buildQuadrillatedLoft threw: " ~ toString(loftError) ~ ")");
            return;
        }
        printDiagnostics("obliqueCone", diagnostics);

        var failures = [];
        failures = expectEquals(failures, "station count", diagnostics.stationCount, 24);
        failures = expectEquals(failures, "body count", diagnostics.createdBodyCount, 1);
        failures = expectEquals(failures, "face count", diagnostics.createdFaceCount, 24);
        failures = expectPlanarInvariant(failures, diagnostics);
        failures = expectShortLength(failures, "profile 1 drift", diagnostics.profile1Deviation, EXACT_TOLERANCE);
        failures = expectShortLength(failures, "profile 2 drift", diagnostics.profile2Deviation, EXACT_TOLERANCE);
        // The homothety mapping circle 1 to circle 2 has ratio 25/60, so its center - the
        // apex every ruling passes through - is the offset scaled by 60 / (60 - 25).
        failures = expectApexConcurrency(failures, "obliqueCone", diagnostics, millimeter * vector(20 * 60 / 35, 0, 80 * 60 / 35));

        emitVerdict("qpLoftObliqueCone", failures, diagnostics);
    }

/**
 * S-shaped splines beside their mirror images - the pair whose nearest-point correspondence
 * folds back. Two sub-cases: gentleTwist (3 mm amplitude, 30 mm tolerance) must emit an
 * all-planar strip with strictly increasing profile 2 stations; harshTwist (10 mm amplitude,
 * 1 mm tolerance) must refuse with the feature's own measured message. Emitted non-planar
 * geometry fails both.
 */
annotation { "Feature Type Name" : "QP Loft test: mirrored S" }
export const qpLoftMirroredSTest = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
    }
    {
        runMirroredSFixture(context, id);
    }, {});

export function runMirroredSFixture(context is Context, id is Id)
    {
        println("[qpLoft] gentleTwist fixture v16");

        var diagnostics;
        try
        {
            createMirroredSPair(context, id, "gentle", 3 * millimeter);
            diagnostics = buildQuadrillatedLoft(context, id + "gentleQp", {
                        "profile1" : qCreatedBy(id + "gentleS1", EntityType.EDGE),
                        "profile2" : qCreatedBy(id + "gentleS2", EntityType.EDGE),
                        "facetAngle" : 10 * degree,
                        "minSegments" : 10,
                        "tolerance" : 30 * millimeter,
                        "showDiagnostics" : false
                    });
        }
        catch (gentleError)
        {
            println("VERDICT qpLoftGentleTwist: FAIL (buildQuadrillatedLoft threw: " ~ toString(gentleError) ~ ")");
            diagnostics = undefined;
        }
        if (diagnostics != undefined)
        {
            printDiagnostics("gentleTwist", diagnostics);

            var failures = [];
            failures = expectEquals(failures, "body count", diagnostics.createdBodyCount, 1);
            // Adjacent quads that come out exactly coplanar are merged into one planar face by
            // the kernel, so the face count may drop below the quad count but never exceed it.
            if (diagnostics.createdFaceCount < 1 || diagnostics.createdFaceCount > diagnostics.stationCount)
            {
                failures = append(failures, "face count " ~ diagnostics.createdFaceCount ~ " outside [1, " ~ diagnostics.stationCount ~ "]");
            }

            var monotonic = true;
            for (var i = 1; i < size(diagnostics.stationParametersB); i += 1)
            {
                if (diagnostics.stationParametersB[i] <= diagnostics.stationParametersB[i - 1])
                {
                    monotonic = false;
                }
            }
            if (!monotonic)
            {
                failures = append(failures, "profile 2 stations are not strictly increasing (the closest-point failure mode)");
            }
            failures = expectPlanarInvariant(failures, diagnostics);
            failures = expectShortLength(failures, "profile 1 drift", diagnostics.profile1Deviation, 30 * millimeter);
            failures = expectShortLength(failures, "profile 2 drift", diagnostics.profile2Deviation, 30 * millimeter);

            emitVerdict("qpLoftGentleTwist", failures, diagnostics);
        }

        println("[qpLoft] harshTwist fixture v16");
        var refusal;
        var harshDiagnostics;
        try
        {
            createMirroredSPair(context, id, "harsh", 10 * millimeter);
            harshDiagnostics = buildQuadrillatedLoft(context, id + "harshQp", {
                        "profile1" : qCreatedBy(id + "harshS1", EntityType.EDGE),
                        "profile2" : qCreatedBy(id + "harshS2", EntityType.EDGE),
                        "facetAngle" : 10 * degree,
                        "minSegments" : 10,
                        "tolerance" : 1 * millimeter,
                        "showDiagnostics" : false
                    });
        }
        catch (harshError)
        {
            refusal = harshError;
        }
        if (refusal != undefined)
        {
            const refusalText = refusal is map && refusal.customMessage is string ? refusal.customMessage : toString(refusal);
            println("[qpLoft] harshTwist refusal: " ~ refusalText);
            if (match(refusalText, ".*(tolerance|self-intersects|knitted).*").hasMatch)
            {
                println("VERDICT qpLoftHarshTwist: PASS (clean measured refusal)");
            }
            else
            {
                println("VERDICT qpLoftHarshTwist: FAIL (threw something other than the named refusal: " ~ refusalText ~ ")");
            }
        }
        else
        {
            // If the strip genuinely fits inside the tight tolerance, that is only a pass when
            // the planarity invariant still holds.
            printDiagnostics("harshTwist", harshDiagnostics);
            var harshFailures = expectPlanarInvariant([], harshDiagnostics);
            emitVerdict("qpLoftHarshTwist", harshFailures, harshDiagnostics);
        }
    }

/**
 * Two half-circle arcs, radius 50, one 60 mm above the other: a half cylinder. The exact
 * correspondence is the translation itself, every quad is a planar trapezoid, and with a
 * 15 degree facet angle the half turn asks for exactly 12 stations.
 */
annotation { "Feature Type Name" : "QP Loft test: cylinder strip" }
export const qpLoftCylinderTest = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
    }
    {
        runCylinderFixture(context, id);
    }, {});

export function runCylinderFixture(context is Context, id is Id)
    {
        println("[qpLoft] cylinderStrip fixture v16");

        const radius = 50 * millimeter;
        const stripOffset = millimeter * vector(0, 0, 60);

        var diagnostics;
        try
        {
            createExactHalfCircle(context, id + "a1", millimeter * vector(0, 0, 0), radius);
            createExactHalfCircle(context, id + "a2", millimeter * vector(0, 0, 60), radius);
            diagnostics = buildQuadrillatedLoft(context, id + "qp", {
                        "profile1" : qCreatedBy(id + "a1", EntityType.EDGE),
                        "profile2" : qCreatedBy(id + "a2", EntityType.EDGE),
                        "facetAngle" : 15 * degree,
                        "minSegments" : 4,
                        "tolerance" : 0.001 * millimeter,
                        "showDiagnostics" : false
                    });
        }
        catch (loftError)
        {
            println("VERDICT qpLoftCylinder: FAIL (buildQuadrillatedLoft threw: " ~ toString(loftError) ~ ")");
            return;
        }
        printDiagnostics("cylinderStrip", diagnostics);

        var failures = [];
        failures = expectEquals(failures, "station count", diagnostics.stationCount, 12);
        failures = expectEquals(failures, "body count", diagnostics.createdBodyCount, 1);
        failures = expectEquals(failures, "face count", diagnostics.createdFaceCount, 12);
        failures = expectEquals(failures, "least-twist stations", diagnostics.leastTwistStationCount, 0);
        failures = expectPlanarInvariant(failures, diagnostics);
        failures = expectShortLength(failures, "profile 1 drift", diagnostics.profile1Deviation, EXACT_TOLERANCE);
        failures = expectShortLength(failures, "profile 2 drift", diagnostics.profile2Deviation, EXACT_TOLERANCE);

        // The correspondence must be the pure translation between the arcs.
        var worstTranslationMiss = 0 * meter;
        for (var i = 0; i < size(diagnostics.stationPointsA); i += 1)
        {
            const translationMiss = norm(diagnostics.stationPointsB[i] - diagnostics.stationPointsA[i] - stripOffset);
            if (translationMiss > worstTranslationMiss)
            {
                worstTranslationMiss = translationMiss;
            }
        }
        println("[qpLoft] cylinderStrip worst translation miss " ~ roundToPrecision(worstTranslationMiss / millimeter, 8) ~ " mm");
        failures = expectShortLength(failures, "translation correspondence", worstTranslationMiss, EXACT_TOLERANCE);

        const expectedChord = 12 * 2 * radius * sin(PI / 24 * radian);
        failures = expectShortLength(failures, "profile 1 chord length",
            abs(diagnostics.profile1ChordLength - expectedChord), EXACT_TOLERANCE);

        emitVerdict("qpLoftCylinder", failures, diagnostics);
    }

// ============================================================================================
// Exact fixture curves
// ============================================================================================

const CIRCLE_ARC_WEIGHT = sqrt(2) / 2;

/** A full circle in a z = constant plane as the standard four-arc rational quadratic, in
    closed clamped form: clamped knots, last control point coinciding with the first, and
    isPeriodic kept true. The kernel judges the closure from the control point geometry and
    rejects the same points as a self-touching OPEN curve when the flag is false. */
function createExactCircle(context is Context, id is Id, center is Vector, radius is ValueWithUnits)
{
    opCreateBSplineCurve(context, id, {
                "bSplineCurve" : bSplineCurve({
                            "degree" : 2,
                            "isPeriodic" : true,
                            "controlPoints" : [
                                    center + radius * vector(1, 0, 0),
                                    center + radius * vector(1, 1, 0),
                                    center + radius * vector(0, 1, 0),
                                    center + radius * vector(-1, 1, 0),
                                    center + radius * vector(-1, 0, 0),
                                    center + radius * vector(-1, -1, 0),
                                    center + radius * vector(0, -1, 0),
                                    center + radius * vector(1, -1, 0),
                                    center + radius * vector(1, 0, 0)
                                ],
                            "weights" : [1, CIRCLE_ARC_WEIGHT, 1, CIRCLE_ARC_WEIGHT, 1, CIRCLE_ARC_WEIGHT, 1, CIRCLE_ARC_WEIGHT, 1],
                            "knots" : knotArray([0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 4])
                        })
            });
}

/** The upper half of that circle, from +x around through +y to -x: two exact rational arcs. */
function createExactHalfCircle(context is Context, id is Id, center is Vector, radius is ValueWithUnits)
{
    opCreateBSplineCurve(context, id, {
                "bSplineCurve" : bSplineCurve({
                            "degree" : 2,
                            "isPeriodic" : false,
                            "controlPoints" : [
                                    center + radius * vector(1, 0, 0),
                                    center + radius * vector(1, 1, 0),
                                    center + radius * vector(0, 1, 0),
                                    center + radius * vector(-1, 1, 0),
                                    center + radius * vector(-1, 0, 0)
                                ],
                            "weights" : [1, CIRCLE_ARC_WEIGHT, 1, CIRCLE_ARC_WEIGHT, 1],
                            "knots" : knotArray([0, 0, 0, 1, 1, 2, 2, 2])
                        })
            });
}

/** The S-and-mirror-image profile pair, with the S amplitude as the twist severity knob. */
function createMirroredSPair(context is Context, id is Id, label is string, amplitude is ValueWithUnits)
{
    const bump = amplitude / millimeter;
    opFitSpline(context, id + (label ~ "S1"), {
                "points" : [
                        millimeter * vector(0, 0, 0),
                        millimeter * vector(30, bump, 0),
                        millimeter * vector(60, -bump, 0),
                        millimeter * vector(90, 0, 0)
                    ]
            });
    opFitSpline(context, id + (label ~ "S2"), {
                "points" : [
                        millimeter * vector(0, 0, 50),
                        millimeter * vector(30, -bump, 50),
                        millimeter * vector(60, bump, 50),
                        millimeter * vector(90, 0, 50)
                    ]
            });
}

// ============================================================================================
// Shared assertion helpers
// ============================================================================================

function printDiagnostics(fixtureName is string, diagnostics is map)
{
    println("[qpLoft] " ~ fixtureName ~ ": " ~ diagnostics.stationCount ~ " quads, " ~
        diagnostics.createdBodyCount ~ " body/ies, " ~ diagnostics.createdFaceCount ~ " faces (" ~
        diagnostics.kernelPlanarFaceCount ~ " kernel-planar), planarity residual " ~
        roundToPrecision(diagnostics.maxPlanarityDeviation / millimeter, 8) ~ " mm at quad " ~
        diagnostics.worstQuadIndex ~ ", drift A " ~
        roundToPrecision(diagnostics.profile1Deviation / millimeter, 8) ~ " mm / B " ~
        roundToPrecision(diagnostics.profile2Deviation / millimeter, 8) ~ " mm, least-twist " ~
        diagnostics.leastTwistStationCount ~ ", seamPinned " ~ diagnostics.seamPinned);
}

/** The feature's core promise: every emitted face is planar, both by our own measurement and
    by the kernel's face classification. */
function expectPlanarInvariant(failures is array, diagnostics is map) returns array
{
    var checked = expectShortLength(failures, "planarity residual", diagnostics.maxPlanarityDeviation, 1e-8 * meter);
    checked = expectEquals(checked, "kernel-planar face count", diagnostics.kernelPlanarFaceCount, diagnostics.createdFaceCount);
    return checked;
}

/** Every ruling of a conical fixture, extended, must pass through the analytic apex. */
function expectApexConcurrency(failures is array, fixtureName is string, diagnostics is map, apex is Vector) returns array
{
    var worstApexMiss = 0 * meter;
    for (var i = 0; i < diagnostics.stationCount; i += 1)
    {
        const rulingDirection = normalize(diagnostics.stationPointsB[i] - diagnostics.stationPointsA[i]);
        const apexMiss = norm(cross(apex - diagnostics.stationPointsA[i], rulingDirection));
        if (apexMiss > worstApexMiss)
        {
            worstApexMiss = apexMiss;
        }
    }
    println("[qpLoft] " ~ fixtureName ~ " worst apex miss " ~ roundToPrecision(worstApexMiss / millimeter, 8) ~ " mm");
    return expectShortLength(failures, "apex concurrency", worstApexMiss, EXACT_TOLERANCE);
}

function expectEquals(failures is array, label is string, actual, expected) returns array
{
    if (actual != expected)
    {
        return append(failures, label ~ ": expected " ~ expected ~ ", got " ~ actual);
    }
    return failures;
}

function expectShortLength(failures is array, label is string, actual is ValueWithUnits, tolerance is ValueWithUnits) returns array
{
    if (actual > tolerance)
    {
        return append(failures, label ~ ": " ~ roundToPrecision(actual / millimeter, 8) ~ " mm exceeds " ~
            roundToPrecision(tolerance / millimeter, 8) ~ " mm");
    }
    return failures;
}

function emitVerdict(testName is string, failures is array, diagnostics is map)
{
    if (size(failures) == 0)
    {
        println("VERDICT " ~ testName ~ ": PASS (" ~ diagnostics.stationCount ~ " planar quads, drift A " ~
            roundToPrecision(diagnostics.profile1Deviation / millimeter, 8) ~ " mm / B " ~
            roundToPrecision(diagnostics.profile2Deviation / millimeter, 8) ~ " mm)");
        return;
    }
    for (var failure in failures)
    {
        println("[qpLoft] " ~ testName ~ " failure: " ~ failure);
    }
    println("VERDICT " ~ testName ~ ": FAIL (" ~ size(failures) ~ " failed check(s))");
}
