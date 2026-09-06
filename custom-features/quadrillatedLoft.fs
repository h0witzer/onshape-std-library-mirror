FeatureScript 3070;
/**
 * Quadrillated Loft
 *
 * Lofts two profile curves with PLANAR quadrilateral facets - the press-brake alternative to
 * opTessellatedLoft's triangle mesh. Triangular facets force corner reliefs wherever bends
 * intersect and make the operator cross-bend the part, so this feature emits quads ONLY.
 *
 * Planarity is structural, not solved for. A planar-quad strip is exactly a sequence of
 * planes, one per facet: each interior ruling is the intersection line of the two neighboring
 * facet planes, and the strip's vertices lie on those rulings. Whatever planes are chosen,
 * every facet is planar and a closed band closes - there is no separate closure problem. The
 * planes are fitted to station points on the input profiles, so the strip tracks the profiles
 * exactly where they bound a developable and drifts off them - on BOTH rails, by a measured
 * amount - exactly where they do not. The drift is bounded by the dialog's tolerance: above
 * it the feature refuses with the measured value rather than emitting.
 *
 * Facet boundaries follow equal turning angle across both profiles; the station-to-station
 * correspondence solves the classical developability condition (ruling, and both tangents,
 * coplanar). The whole strip is emitted as ONE surface loft between two matched polylines -
 * a single sheet body with one face per quad and shared ruling edges - and the emission is
 * verified: if the kernel classifies any resulting face as non-planar the feature rolls back.
 */
import(path : "onshape/std/common.fs", version : "3070.0");
import(path : "onshape/std/geometry.fs", version : "3070.0");
import(path : "onshape/std/path.fs", version : "3070.0");
import(path : "onshape/std/approximationUtils.fs", version : "3070.0");

// splineRefinementUtils.fs - exact refinement, normalization, and rational-aware evaluation.
import(path : "eca0e7b6ed29c5239f39f868/c6d53360a1b2036a47b2b076/9a2b77793cdc37bace6d915a", version : "a0777a349ec1b79fe71095ce");

const FACET_ANGLE_BOUNDS = { (degree) : [0.5, 10, 90] } as AngleBoundSpec;

const MIN_SEGMENTS_BOUNDS = { (unitless) : [2, 10, 500] } as IntegerBoundSpec;

const STRIP_TOLERANCE_BOUNDS = { (meter) : [1e-7, 1e-4, 0.1] } as LengthBoundSpec;

// Upper bound on quad count regardless of facet angle, so a near-smooth profile with a tiny
// facet angle cannot request thousands of stations.
const MAX_STATIONS = 512;

// Sample counts for the tabulated curve walk. The coarse pass only estimates total turning
// angle to size the station count; the final tables are sized from that count.
const COARSE_TABLE_SAMPLES = 96;
const MIN_TABLE_SAMPLES = 192;
const MAX_TABLE_SAMPLES = 1536;
const TABLE_SAMPLES_PER_STATION = 12;

// Two points closer than this are the same point (chain joints, closed-profile seams).
const COINCIDENT_POINT_TOLERANCE = 1e-7 * meter;

// squaredNorm(cross(u, v)) below this fraction of squaredNorm(u) * squaredNorm(v) means the
// two directions are parallel (sine of the angle below 1e-6).
const COLLINEAR_CROSS_FRACTION = 1e-12;

// Neighboring facet planes whose normals differ by less than this (as squared sine) are the
// SAME crease-free plane: they are merged into one exact plane, because intersecting two
// nearly parallel planes amplifies fitting noise like 1 / sin and a shared ruling must lie
// exactly in both planes.
const PLANE_MERGE_SIN_SQUARED = 1e-8;

// Bisection depth for the developability root solve.
const CORRESPONDENCE_BISECTIONS = 48;

/**
 * Loft two profiles with planar quadrilateral facets suitable for press braking.
 */
annotation { "Feature Type Name" : "Quadrillated Loft",
        "Feature Type Description" : "Loft between two profiles with planar quadrilateral facets instead of a triangle tessellation. Every emitted face is planar; the strip may leave the profiles by up to the given tolerance, and refuses beyond it." }
export const quadrillatedLoft = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Profile 1",
                    "Filter" : ((EntityType.EDGE || EntityType.BODY && BodyType.WIRE && SketchObject.NO) && ConstructionObject.NO),
                    "AdditionalBoxSelectFilter" : (EntityType.EDGE && !EntityType.BODY) }
        definition.profile1 is Query;

        annotation { "Name" : "Profile 2",
                    "Filter" : ((EntityType.EDGE || EntityType.BODY && BodyType.WIRE && SketchObject.NO) && ConstructionObject.NO),
                    "AdditionalBoxSelectFilter" : (EntityType.EDGE && !EntityType.BODY) }
        definition.profile2 is Query;

        annotation { "Name" : "Facet angle", "Description" : "Largest turning angle either profile may accumulate across one facet" }
        isAngle(definition.facetAngle, FACET_ANGLE_BOUNDS);

        annotation { "Name" : "Minimum segments", "Description" : "Lower bound on the number of facets" }
        isInteger(definition.minSegments, MIN_SEGMENTS_BOUNDS);

        annotation { "Name" : "Tolerance", "Description" : "Largest distance the strip's vertices may sit from the input profiles" }
        isLength(definition.tolerance, STRIP_TOLERANCE_BOUNDS);

        annotation { "Name" : "Show diagnostics", "Description" : "Draw the rulings and highlight the worst vertex drift" }
        definition.showDiagnostics is boolean;
    }
    {
        const result = buildQuadrillatedLoft(context, id, definition);

        const worstDrift = max(result.profile1Deviation, result.profile2Deviation);
        var message = result.stationCount ~ " planar quads (" ~ result.kernelPlanarFaceCount ~ " kernel-planar faces); vertices within " ~
            roundToPrecision(worstDrift / millimeter, 6) ~ " mm of the profiles (allowed " ~
            roundToPrecision(definition.tolerance / millimeter, 4) ~ " mm)";
        if (result.leastTwistStationCount > 0)
        {
            message ~= "; " ~ result.leastTwistStationCount ~ " station(s) placed by least twist";
        }
        reportFeatureInfo(context, id, message);

        if (worstDrift > 0.5 * definition.tolerance)
        {
            reportFeatureWarning(context, id, "The profiles are far from developable at this facet count: vertex drift " ~
                roundToPrecision(worstDrift / millimeter, 4) ~ " mm is over half the allowed tolerance.");
        }
    },
    {
        "facetAngle" : 10 * degree,
        "minSegments" : 10,
        "tolerance" : 0.1 * millimeter,
        "showDiagnostics" : false
    });

/**
 * The full pipeline: profiles to splines, station selection, developability correspondence,
 * plane-first strip construction, emission. Exposed separately from the feature so a tester
 * can read the measured diagnostics.
 *
 * @param definition {{
 *      @field profile1 {Query} : Edges or wire bodies forming one open chain or one closed loop.
 *      @field profile2 {Query} : Same, and it must match profile 1's open/closed state.
 *      @field facetAngle {ValueWithUnits} : Turning-angle budget per facet.
 *      @field minSegments {number} : Lower bound on the facet count.
 *      @field tolerance {ValueWithUnits} : Largest allowed vertex distance from the profiles; beyond it the build refuses.
 *      @field showDiagnostics {boolean} : Draw rulings and the worst vertex drift.
 * }}
 *
 * @returns {{
 *      @field stationCount {number} : Number of quads.
 *      @field closed {boolean} : Whether the strip is a closed band.
 *      @field stationParametersA / stationParametersB {array} : On-curve station parameters, unwrapped and ascending.
 *      @field stationPointsA / stationPointsB {array} : The strip's VERTICES (on the rulings, not necessarily on the curves). Open: stationCount + 1 entries; closed: the last repeats the first.
 *      @field profile1Deviation / profile2Deviation {ValueWithUnits} : Largest distance a vertex sits from its profile's station point, per rail.
 *      @field maxPlanarityDeviation {ValueWithUnits} : Residual planarity of the constructed quads - rounding-level by construction.
 *      @field worstQuadIndex {number} : Which quad carries that residual.
 *      @field leastTwistStationCount {number} : Stations where the developability condition had no root and the least-twist point was used instead.
 *      @field createdBodyCount / createdFaceCount / kernelPlanarFaceCount {number} : What the loft actually produced.
 *      @field seamPinned {boolean} : Whether a closed strip's loft accepted the seam-pinning connection.
 *      @field profile1ChordLength / profile2ChordLength {ValueWithUnits} : Total polyline length per rail.
 * }}
 */
export function buildQuadrillatedLoft(context is Context, id is Id, definition is map) returns map
{
    if (isQueryEmpty(context, definition.profile1))
    {
        throw regenError(ErrorStringEnum.CANNOT_RESOLVE_ENTITIES, ["profile1"]);
    }
    if (isQueryEmpty(context, definition.profile2))
    {
        throw regenError(ErrorStringEnum.CANNOT_RESOLVE_ENTITIES, ["profile2"]);
    }

    const profileGap = evDistance(context, {
                "side0" : definition.profile1,
                "side1" : definition.profile2
            }).distance;
    if (profileGap < COINCIDENT_POINT_TOLERANCE)
    {
        throw regenError("Profiles touch or intersect. Quadrillated Loft needs disjoint profiles.", ["profile1", "profile2"]);
    }

    const splineA = profileToSpline(context, definition.profile1, "profile1");
    var splineB = profileToSpline(context, definition.profile2, "profile2");
    const domainA = splineDomain(splineA);
    var domainB = splineDomain(splineB);

    const closedA = isClosedProfile(splineA, domainA);
    const closedB = isClosedProfile(splineB, domainB);
    if (closedA != closedB)
    {
        throw regenError("One profile is closed and the other is open; both must match.", ["profile1", "profile2"]);
    }
    const closed = closedA;

    // Alignment: profile 2 must run the same way as profile 1, and a closed profile 2
    // additionally needs a seam choice. Both are exact reparameterizations of the spline.
    const aligned = alignProfile2(splineA, domainA, splineB, closed);
    splineB = aligned.spline;
    domainB = splineDomain(splineB);
    const seamB = aligned.seamParameter;

    // Coarse pass: total turning angle of both profiles decides the station count.
    const coarseA = buildCurveTable(splineA, domainA, closed, domainA.start, COARSE_TABLE_SAMPLES);
    const coarseB = buildCurveTable(splineB, domainB, closed, seamB, COARSE_TABLE_SAMPLES);
    const coarseCombined = combineTurnCriterion(coarseA, coarseB);
    const totalTurn = coarseCombined[size(coarseCombined) - 1];

    const facetAngleRadians = definition.facetAngle / radian;
    var stationCount = definition.minSegments;
    if (totalTurn > facetAngleRadians)
    {
        // The tabulated turn accumulates acos rounding; without the epsilon an exact multiple
        // of the facet angle (a half or full turn, typically) rounds up to one extra station.
        stationCount = max(stationCount, ceil(totalTurn / facetAngleRadians - 1e-6));
    }
    stationCount = min(stationCount, MAX_STATIONS);

    // Final pass: tables dense enough to resolve every station interval.
    const tableSamples = min(MAX_TABLE_SAMPLES, max(MIN_TABLE_SAMPLES, TABLE_SAMPLES_PER_STATION * stationCount));
    const tableA = buildCurveTable(splineA, domainA, closed, domainA.start, tableSamples);
    const tableB = buildCurveTable(splineB, domainB, closed, seamB, tableSamples);
    const combinedTurn = combineTurnCriterion(tableA, tableB);

    var stationParametersA = selectStationParameters(tableA, combinedTurn, stationCount);
    stationParametersA = deduplicateStationParameters(stationParametersA, domainA.span);
    stationCount = size(stationParametersA) - 1;
    if (stationCount < 1)
    {
        throw regenError("Could not place at least two distinct stations on profile 1.", ["profile1"]);
    }

    var stationPointsA = makeArray(stationCount + 1, tableA.points[0]);
    var stationTangentsA = makeArray(stationCount + 1, vector(1, 0, 0));
    for (var i = 0; i <= stationCount; i += 1)
    {
        stationPointsA[i] = evaluateCurvePoint(splineA, domainA, closed, stationParametersA[i]);
        stationTangentsA[i] = tangentAt(splineA, domainA, closed, stationParametersA[i]);
    }
    const stationLengthFractionsA = stationLengthFractions(tableA, stationParametersA);

    const correspondence = solveCorrespondence(splineB, domainB, closed, tableB,
        stationPointsA, stationTangentsA, stationLengthFractionsA);
    const stationParametersB = correspondence.parameters;

    var targetPointsB = makeArray(stationCount + 1, tableB.points[0]);
    for (var i = 0; i <= stationCount; i += 1)
    {
        targetPointsB[i] = evaluateCurvePoint(splineB, domainB, closed, stationParametersB[i]);
    }

    // Plane-first strip: one fitted plane per quad, rulings from consecutive plane
    // intersections, vertices on the rulings. Planar by construction, closure automatic.
    const strip = buildPlanarStrip(stationPointsA, targetPointsB, closed);
    const vertexPointsA = strip.pointsA;
    const vertexPointsB = strip.pointsB;

    var profile1Deviation = 0 * meter;
    var profile2Deviation = 0 * meter;
    var worstStationIndex = 0;
    for (var i = 0; i <= stationCount; i += 1)
    {
        const driftA = norm(vertexPointsA[i] - stationPointsA[i]);
        const driftB = norm(vertexPointsB[i] - targetPointsB[i]);
        if (driftA > profile1Deviation)
        {
            profile1Deviation = driftA;
            worstStationIndex = i;
        }
        if (driftB > profile2Deviation)
        {
            profile2Deviation = driftB;
            worstStationIndex = i;
        }
    }

    const worstDrift = max(profile1Deviation, profile2Deviation);
    if (worstDrift > definition.tolerance)
    {
        throw regenError("A planar-quad strip between these profiles needs vertices up to " ~
            roundToPrecision(worstDrift / millimeter, 4) ~ " mm from the profiles (worst at station " ~ worstStationIndex ~
            "), above the allowed " ~ roundToPrecision(definition.tolerance / millimeter, 4) ~
            " mm. Increase the tolerance or the facet angle, or adjust the profiles.", ["profile1", "profile2"]);
    }

    // Residual planarity of the constructed quads: rounding-level by construction, measured
    // rather than assumed.
    var maxDeviation = 0 * meter;
    var worstQuadIndex = 0;
    for (var i = 0; i < stationCount; i += 1)
    {
        const deviation = quadPlanarityDeviation(vertexPointsA[i], vertexPointsA[i + 1], vertexPointsB[i], vertexPointsB[i + 1]);
        if (deviation > maxDeviation)
        {
            maxDeviation = deviation;
            worstQuadIndex = i;
        }
    }

    // The strip must also be SIMPLE: a planar quad whose boundary self-intersects (a bowtie)
    // is still unmanufacturable, and the kernel rejects it opaquely. Refuse with the quad
    // named and the drift measured instead.
    for (var i = 0; i < stationCount; i += 1)
    {
        if (quadIsBowtie(vertexPointsA[i], vertexPointsA[i + 1], vertexPointsB[i], vertexPointsB[i + 1]))
        {
            if (definition.showDiagnostics == true)
            {
                for (var k = 0; k <= stationCount; k += 1)
                {
                    println("[quadLoft] station " ~ k ~ ": tA " ~ roundToPrecision(stationParametersA[k], 6) ~
                        ", sB " ~ roundToPrecision(stationParametersB[k], 6) ~
                        ", A " ~ formatPointMillimeters(vertexPointsA[k]) ~ " (drift " ~ roundToPrecision(norm(vertexPointsA[k] - stationPointsA[k]) / millimeter, 4) ~
                        "), B " ~ formatPointMillimeters(vertexPointsB[k]) ~ " (drift " ~ roundToPrecision(norm(vertexPointsB[k] - targetPointsB[k]) / millimeter, 4) ~ ")");
                }
            }
            throw regenError("Quad " ~ i ~ " of " ~ stationCount ~ " self-intersects: the profiles are far from developable there (vertex drift up to " ~
                roundToPrecision(worstDrift / millimeter, 3) ~ " mm). Increase the facet angle or adjust the profiles.", ["profile1", "profile2"]);
        }
    }

    const emission = emitQuadStrip(context, id, vertexPointsA, vertexPointsB, closed);

    // The hard invariant: no face of this feature's output may be non-planar. The strip's
    // corners are exactly coplanar per quad, so every loft face must classify as a plane;
    // anything else means the emission did not build the strip that was constructed, and the
    // feature rolls back rather than leaving it in the model.
    if (emission.planarFaceCount < emission.faceCount)
    {
        throw regenError("Planarity invariant violation: " ~ (emission.faceCount - emission.planarFaceCount) ~ " of " ~
            emission.faceCount ~ " emitted faces are not planar. The loft was rolled back rather than emitted.", ["profile1", "profile2"]);
    }

    if (definition.showDiagnostics == true)
    {
        for (var i = 0; i <= stationCount; i += 1)
        {
            addDebugLine(context, vertexPointsA[i], vertexPointsB[i], DebugColor.CYAN);
        }
        addDebugPoint(context, vertexPointsA[worstStationIndex], DebugColor.RED);
        addDebugPoint(context, vertexPointsB[worstStationIndex], DebugColor.RED);
    }

    return {
            "stationCount" : stationCount,
            "closed" : closed,
            "stationParametersA" : stationParametersA,
            "stationParametersB" : stationParametersB,
            "stationPointsA" : vertexPointsA,
            "stationPointsB" : vertexPointsB,
            "profile1Deviation" : profile1Deviation,
            "profile2Deviation" : profile2Deviation,
            "maxPlanarityDeviation" : maxDeviation,
            "worstQuadIndex" : worstQuadIndex,
            "leastTwistStationCount" : correspondence.leastTwistCount,
            "createdBodyCount" : emission.bodyCount,
            "createdFaceCount" : emission.faceCount,
            "kernelPlanarFaceCount" : emission.planarFaceCount,
            "seamPinned" : emission.seamPinned,
            "profile1ChordLength" : polylineLength(vertexPointsA),
            "profile2ChordLength" : polylineLength(vertexPointsB)
        };
}

// ============================================================================================
// Profile acquisition
// ============================================================================================

function getProfileEdges(context is Context, profile is Query, parameterName is string) returns Query
{
    const edges = qEntityFilter(profile, EntityType.EDGE);
    const wireBodies = qEntityFilter(profile, EntityType.BODY)->qBodyType(BodyType.WIRE);

    if (!isQueryEmpty(context, edges))
    {
        return edges;
    }
    if (!isQueryEmpty(context, wireBodies))
    {
        return wireBodies->qOwnedByBody(EntityType.EDGE);
    }
    throw regenError(ErrorStringEnum.CANNOT_RESOLVE_ENTITIES, [parameterName]);
}

/**
 * One profile query to one normalized B-spline. A multi-edge selection is ordered into a path
 * and concatenated exactly (junctions become C0 knots), so the downstream walk sees corners as
 * turning-angle jumps rather than as separate curves.
 */
function profileToSpline(context is Context, profile is Query, parameterName is string) returns map
{
    const edges = evaluateQuery(context, getProfileEdges(context, profile, parameterName));
    if (size(edges) == 1)
    {
        return normalizeSplineDefinition(edgeToSpline(context, edges[0]));
    }

    var chain;
    try
    {
        chain = constructPath(context, qUnion(edges));
    }
    catch
    {
        throw regenError("Profile edges must form a single connected chain.", [parameterName]);
    }

    var pieces = makeArray(size(chain.edges), 0);
    for (var i = 0; i < size(chain.edges); i += 1)
    {
        var piece = normalizeSplineDefinition(edgeToSpline(context, chain.edges[i]));
        if (chain.flipped[i])
        {
            piece = reverseSpline(piece);
        }
        pieces[i] = piece;
    }
    return normalizeSplineDefinition(concatenateBSplineCurves(pieces, COINCIDENT_POINT_TOLERANCE));
}

function edgeToSpline(context is Context, edge is Query) returns map
{
    const curveDefinition = evCurveDefinition(context, { "edge" : edge, "simplify" : true });
    if (curveDefinition is Line)
    {
        // A Line definition is unbounded; take the edge's own endpoints in parameter order so
        // the piece's direction matches the edge's.
        const ends = evEdgeTangentLines(context, { "edge" : edge, "parameters" : [0, 1] });
        return bSplineCurve({
                    "degree" : 1,
                    "isPeriodic" : false,
                    "controlPoints" : [ends[0].origin, ends[1].origin]
                });
    }
    if (curveDefinition is BSplineCurve)
    {
        return curveDefinition;
    }
    return evApproximateBSplineCurve(context, { "edge" : edge });
}

// ============================================================================================
// Spline evaluation over an unwrapped parameter line
// ============================================================================================

function splineDomain(spline is map) returns map
{
    const startParameter = spline.knots[spline.degree];
    const endParameter = spline.knots[size(spline.knots) - spline.degree - 1];
    return { "start" : startParameter, "end" : endParameter, "span" : endParameter - startParameter };
}

function isClosedProfile(spline is map, domain is map) returns boolean
{
    if (spline.isPeriodic == true)
    {
        return true;
    }
    const startPoint = evaluateBSplineCurveDerivatives(spline, domain.start, 0)[0];
    const endPoint = evaluateBSplineCurveDerivatives(spline, domain.end, 0)[0];
    return squaredNorm(endPoint - startPoint) < COINCIDENT_POINT_TOLERANCE * COINCIDENT_POINT_TOLERANCE;
}

/**
 * Fold an unwrapped parameter into the spline's domain. A closed profile is evaluated modulo
 * its span (the geometry is continuous across the seam even when the parameterization is not);
 * an open one is clamped.
 */
function foldParameter(domain is map, closed is boolean, parameter is number) returns number
{
    if (closed)
    {
        var offset = (parameter - domain.start) % domain.span;
        if (offset < 0)
        {
            offset += domain.span;
        }
        return domain.start + offset;
    }
    return min(domain.end, max(domain.start, parameter));
}

function evaluateCurvePoint(spline is map, domain is map, closed is boolean, parameter is number) returns Vector
{
    return evaluateBSplineCurveDerivatives(spline, foldParameter(domain, closed, parameter), 0)[0];
}

function tangentAt(spline is map, domain is map, closed is boolean, parameter is number) returns Vector
{
    const derivatives = evaluateBSplineCurveDerivatives(spline, foldParameter(domain, closed, parameter), 1);
    if (squaredNorm(derivatives[1]) < 1e-24 * meter * meter)
    {
        return vector(1, 0, 0);
    }
    return normalize(derivatives[1]);
}

/**
 * Uniform-parameter tabulation of one full traversal of the curve, starting at
 * `startParameter` (a closed profile's seam) and covering one span. Turn and length columns
 * are plain numbers (radians, meters) so the interpolation sweeps stay unit-free; unit
 * tangents are kept per row for the developability scan.
 */
function buildCurveTable(spline is map, domain is map, closed is boolean, startParameter is number, sampleCount is number) returns map
{
    var parameters = makeArray(sampleCount + 1, 0);
    var points = makeArray(sampleCount + 1, vector(0, 0, 0) * meter);
    var tangents = makeArray(sampleCount + 1, vector(1, 0, 0));
    var cumulativeTurn = makeArray(sampleCount + 1, 0);
    var cumulativeLength = makeArray(sampleCount + 1, 0);

    var previousTangent = vector(1, 0, 0);
    var haveTangent = false;
    for (var j = 0; j <= sampleCount; j += 1)
    {
        const parameter = startParameter + domain.span * j / sampleCount;
        parameters[j] = parameter;
        const derivatives = evaluateBSplineCurveDerivatives(spline, foldParameter(domain, closed, parameter), 1);
        points[j] = derivatives[0];

        var unitTangent = previousTangent;
        if (squaredNorm(derivatives[1]) > 1e-24 * meter * meter)
        {
            unitTangent = normalize(derivatives[1]);
        }
        tangents[j] = unitTangent;
        if (j > 0)
        {
            var turnStep = 0;
            if (haveTangent)
            {
                turnStep = acos(min(1, max(-1, dot(previousTangent, unitTangent)))) / radian;
            }
            cumulativeTurn[j] = cumulativeTurn[j - 1] + turnStep;
            cumulativeLength[j] = cumulativeLength[j - 1] + norm(points[j] - points[j - 1]) / meter;
        }
        previousTangent = unitTangent;
        haveTangent = true;
    }

    return {
            "parameters" : parameters,
            "points" : points,
            "tangents" : tangents,
            "cumulativeTurn" : cumulativeTurn,
            "cumulativeLength" : cumulativeLength
        };
}

// ============================================================================================
// Station selection
// ============================================================================================

/**
 * Cumulative turning angle both profiles must spend, indexed like table A. Profile 2's turn is
 * read at the same arc-length fraction (the provisional correspondence), and the pointwise max
 * of the two cumulative turns is the budget stations are spread evenly over. This is what puts
 * facet boundaries where EITHER wall bends, not just profile 1.
 */
function combineTurnCriterion(tableA is map, tableB is map) returns array
{
    const rowCount = size(tableA.parameters);
    const lastB = size(tableB.parameters) - 1;
    const totalLengthA = tableA.cumulativeLength[rowCount - 1];
    const totalLengthB = tableB.cumulativeLength[lastB];

    var combined = makeArray(rowCount, 0);
    var pointerB = 0;
    for (var j = 0; j < rowCount; j += 1)
    {
        var fraction = j / (rowCount - 1);
        if (totalLengthA > 0)
        {
            fraction = tableA.cumulativeLength[j] / totalLengthA;
        }
        const targetLengthB = fraction * totalLengthB;
        while (pointerB < lastB - 1 && tableB.cumulativeLength[pointerB + 1] < targetLengthB)
        {
            pointerB += 1;
        }
        const lengthDelta = tableB.cumulativeLength[pointerB + 1] - tableB.cumulativeLength[pointerB];
        var turnB = tableB.cumulativeTurn[pointerB];
        if (lengthDelta > 1e-15)
        {
            const blend = min(1, max(0, (targetLengthB - tableB.cumulativeLength[pointerB]) / lengthDelta));
            turnB += blend * (tableB.cumulativeTurn[pointerB + 1] - tableB.cumulativeTurn[pointerB]);
        }
        combined[j] = max(tableA.cumulativeTurn[j], turnB);
        if (j > 0)
        {
            combined[j] = max(combined[j], combined[j - 1]);
        }
    }
    return combined;
}

/**
 * n + 1 station parameters on profile 1: equal steps of the combined turn budget, or equal arc
 * length when the profiles barely turn at all. One forward sweep; both target sequences are
 * ascending.
 */
function selectStationParameters(tableA is map, combinedTurn is array, stationCount is number) returns array
{
    const lastRow = size(tableA.parameters) - 1;
    const totalTurn = combinedTurn[lastRow];
    const totalLength = tableA.cumulativeLength[lastRow];
    const driveByTurn = totalTurn > 1e-6;
    var driver = combinedTurn;
    var total = totalTurn;
    if (!driveByTurn)
    {
        driver = tableA.cumulativeLength;
        total = totalLength;
    }

    var stationParameters = makeArray(stationCount + 1, tableA.parameters[0]);
    stationParameters[stationCount] = tableA.parameters[lastRow];
    var row = 0;
    for (var k = 1; k < stationCount; k += 1)
    {
        const target = total * k / stationCount;
        while (row < lastRow - 1 && driver[row + 1] < target)
        {
            row += 1;
        }
        const driverDelta = driver[row + 1] - driver[row];
        var blend = 1;
        if (driverDelta > 1e-15)
        {
            blend = min(1, max(0, (target - driver[row]) / driverDelta));
        }
        stationParameters[k] = tableA.parameters[row] + blend * (tableA.parameters[row + 1] - tableA.parameters[row]);
    }
    return stationParameters;
}

/**
 * A corner sharper than the facet angle maps several equal-turn targets onto one parameter;
 * such a corner gets exactly one station. The first and last stations always survive.
 */
function deduplicateStationParameters(stationParameters is array, span is number) returns array
{
    const tolerance = span * 1e-9;
    var kept = [stationParameters[0]];
    for (var k = 1; k < size(stationParameters); k += 1)
    {
        if (stationParameters[k] - kept[size(kept) - 1] > tolerance)
        {
            kept = append(kept, stationParameters[k]);
        }
    }
    return kept;
}

/** Arc-length fraction of each station along profile 1, read from its table. */
function stationLengthFractions(tableA is map, stationParameters is array) returns array
{
    const lastRow = size(tableA.parameters) - 1;
    const totalLength = tableA.cumulativeLength[lastRow];
    var fractions = makeArray(size(stationParameters), 0);
    fractions[size(fractions) - 1] = 1;
    var row = 0;
    for (var k = 1; k < size(stationParameters) - 1; k += 1)
    {
        while (row < lastRow - 1 && tableA.parameters[row + 1] < stationParameters[k])
        {
            row += 1;
        }
        const parameterDelta = tableA.parameters[row + 1] - tableA.parameters[row];
        var blend = 0;
        if (parameterDelta > 1e-15)
        {
            blend = min(1, max(0, (stationParameters[k] - tableA.parameters[row]) / parameterDelta));
        }
        const lengthAt = tableA.cumulativeLength[row] + blend * (tableA.cumulativeLength[row + 1] - tableA.cumulativeLength[row]);
        if (totalLength > 0)
        {
            fractions[k] = lengthAt / totalLength;
        }
        else
        {
            fractions[k] = k / (size(stationParameters) - 1);
        }
    }
    return fractions;
}

/** Parameter at an arc-length fraction of a tabulated curve; linear scan, used only as a fallback. */
function parameterAtLengthFraction(curveTable is map, fraction is number) returns number
{
    const lastRow = size(curveTable.parameters) - 1;
    const targetLength = min(1, max(0, fraction)) * curveTable.cumulativeLength[lastRow];
    for (var row = 0; row < lastRow; row += 1)
    {
        if (curveTable.cumulativeLength[row + 1] >= targetLength)
        {
            const lengthDelta = curveTable.cumulativeLength[row + 1] - curveTable.cumulativeLength[row];
            var blend = 1;
            if (lengthDelta > 1e-15)
            {
                blend = (targetLength - curveTable.cumulativeLength[row]) / lengthDelta;
            }
            return curveTable.parameters[row] + blend * (curveTable.parameters[row + 1] - curveTable.parameters[row]);
        }
    }
    return curveTable.parameters[lastRow];
}

// ============================================================================================
// Alignment
// ============================================================================================

/**
 * Make profile 2 run the same way as profile 1, and pick its seam. Open pair: compare the two
 * endpoint pairings and reverse if the crossed pairing is closer. Closed pair: the seam is the
 * parameter of profile 2 closest to profile 1's start (table minimum polished by ternary
 * search), reversing first if the tangents at that seam oppose.
 */
function alignProfile2(splineA is map, domainA is map, candidate is map, closed is boolean) returns map
{
    var splineB = candidate;
    var domainB = splineDomain(splineB);

    if (!closed)
    {
        const aStart = evaluateBSplineCurveDerivatives(splineA, domainA.start, 0)[0];
        const aEnd = evaluateBSplineCurveDerivatives(splineA, domainA.end, 0)[0];
        const bStart = evaluateBSplineCurveDerivatives(splineB, domainB.start, 0)[0];
        const bEnd = evaluateBSplineCurveDerivatives(splineB, domainB.end, 0)[0];
        const sameWay = squaredNorm(aStart - bStart) + squaredNorm(aEnd - bEnd);
        const crossedWay = squaredNorm(aStart - bEnd) + squaredNorm(aEnd - bStart);
        if (crossedWay < sameWay)
        {
            splineB = reverseSpline(splineB);
            domainB = splineDomain(splineB);
        }
        return { "spline" : splineB, "seamParameter" : domainB.start };
    }

    const anchor = evaluateBSplineCurveDerivatives(splineA, domainA.start, 0)[0];
    var seam = closestParameterOnCurve(splineB, domainB, anchor);

    const tangentA = tangentAt(splineA, domainA, true, domainA.start);
    const tangentB = tangentAt(splineB, domainB, true, seam);
    if (dot(tangentA, tangentB) < 0)
    {
        splineB = reverseSpline(splineB);
        domainB = splineDomain(splineB);
        seam = closestParameterOnCurve(splineB, domainB, anchor);
    }
    return { "spline" : splineB, "seamParameter" : seam };
}

/**
 * Parameter of the point on a closed curve nearest to `target`: coarse table minimum, then
 * ternary search on the squared distance over the two neighboring table intervals.
 */
function closestParameterOnCurve(spline is map, domain is map, target is Vector) returns number
{
    const seekTable = buildCurveTable(spline, domain, true, domain.start, COARSE_TABLE_SAMPLES);
    var bestRow = 0;
    var bestDistance = squaredNorm(seekTable.points[0] - target);
    for (var row = 1; row < size(seekTable.points); row += 1)
    {
        const distance = squaredNorm(seekTable.points[row] - target);
        if (distance < bestDistance)
        {
            bestDistance = distance;
            bestRow = row;
        }
    }

    var low = seekTable.parameters[max(0, bestRow - 1)];
    var high = seekTable.parameters[min(size(seekTable.parameters) - 1, bestRow + 1)];
    for (var iteration = 0; iteration < 60; iteration += 1)
    {
        const third = (high - low) / 3;
        const leftProbe = low + third;
        const rightProbe = high - third;
        const leftDistance = squaredNorm(evaluateCurvePoint(spline, domain, true, leftProbe) - target);
        const rightDistance = squaredNorm(evaluateCurvePoint(spline, domain, true, rightProbe) - target);
        if (leftDistance < rightDistance)
        {
            high = rightProbe;
        }
        else
        {
            low = leftProbe;
        }
    }
    return 0.5 * (low + high);
}

// ============================================================================================
// Correspondence: the developability condition
// ============================================================================================

// How far (in station spacings of profile 2's span) a developability root may pull a station
// away from its arc-proportional pace. Exact developables have their root AT the proportional
// position; anything farther is a runaway pairing (a mirrored pair's roots pair early
// profile 1 with mid profile 2), and the station stays on pace instead - the twist is then
// absorbed by the plane construction and shows up as measured drift.
const CORRESPONDENCE_WINDOW_SPACINGS = 0.5;

/**
 * For each interior station on profile 1, the parameter on profile 2 where the connecting
 * ruling is a developable ruling: the classical condition that the ruling and both tangents
 * are coplanar, dot(cross(tangentA, tangentB(s)), B(s) - A) = 0. Each station searches a
 * WINDOW around its arc-proportional position (and strictly forward of the previous station,
 * so monotonicity is structural): the sign-change bracket nearest the proportional position
 * is refined by bisection on the exact spline. A window with no root keeps the station at its
 * proportional position - counted, not hidden - so a twist-dominated pair stays on pace
 * instead of chasing a far-away pairing that exhausts profile 2 halfway along. The first and
 * last stations are pinned to the seam and the far end so the strip always spans profile 2.
 */
function solveCorrespondence(splineB is map, domainB is map, closed is boolean, tableB is map,
        stationPointsA is array, stationTangentsA is array, stationLengthFractionsA is array) returns map
{
    const stationCount = size(stationPointsA) - 1;
    const lastRow = size(tableB.parameters) - 1;
    const seamStart = tableB.parameters[0];
    const horizon = tableB.parameters[lastRow];
    const minimumStep = (horizon - seamStart) * 1e-7;
    const windowRadius = (horizon - seamStart) * CORRESPONDENCE_WINDOW_SPACINGS / stationCount;

    var parameters = makeArray(stationCount + 1, seamStart);
    parameters[stationCount] = horizon;
    var leastTwistCount = 0;

    for (var i = 1; i < stationCount; i += 1)
    {
        const aPoint = stationPointsA[i];
        const aTangent = stationTangentsA[i];
        const proportional = parameterAtLengthFraction(tableB, stationLengthFractionsA[i]);
        const ceiling = horizon - (stationCount - i) * minimumStep;
        const windowLow = max(parameters[i - 1] + minimumStep, proportional - windowRadius);
        var windowHigh = min(ceiling, proportional + windowRadius);
        if (windowHigh < windowLow)
        {
            windowHigh = windowLow;
        }

        var previousValue;
        var previousParameter = windowLow;
        var bestBracketLow;
        var bestBracketHigh;
        var bestBracketDistance = 0;
        for (var scanRow = 0; scanRow <= lastRow; scanRow += 1)
        {
            const rowParameter = tableB.parameters[scanRow];
            if (rowParameter <= windowLow)
            {
                continue;
            }
            if (rowParameter > windowHigh)
            {
                break;
            }
            const twist = dot(cross(aTangent, tableB.tangents[scanRow]), tableB.points[scanRow] - aPoint) / meter;
            if (previousValue != undefined && previousValue * twist < 0)
            {
                const bracketDistance = abs(0.5 * (previousParameter + rowParameter) - proportional);
                if (bestBracketLow == undefined || bracketDistance < bestBracketDistance)
                {
                    bestBracketLow = previousParameter;
                    bestBracketHigh = rowParameter;
                    bestBracketDistance = bracketDistance;
                }
            }
            previousValue = twist;
            previousParameter = rowParameter;
        }

        var solved;
        if (bestBracketLow != undefined)
        {
            solved = refineDevelopabilityRoot(splineB, domainB, closed, bestBracketLow, bestBracketHigh, aPoint, aTangent);
        }
        else
        {
            solved = proportional;
            leastTwistCount += 1;
        }
        if (solved < parameters[i - 1] + minimumStep)
        {
            solved = parameters[i - 1] + minimumStep;
        }
        if (solved > ceiling)
        {
            solved = ceiling;
        }
        parameters[i] = solved;
    }

    return { "parameters" : parameters, "leastTwistCount" : leastTwistCount };
}

function refineDevelopabilityRoot(splineB is map, domainB is map, closed is boolean,
        lowParameter is number, highParameter is number, aPoint is Vector, aTangent is Vector) returns number
{
    var low = lowParameter;
    var high = highParameter;
    var lowValue = developabilityValue(splineB, domainB, closed, low, aPoint, aTangent);
    for (var iteration = 0; iteration < CORRESPONDENCE_BISECTIONS; iteration += 1)
    {
        const middle = 0.5 * (low + high);
        const middleValue = developabilityValue(splineB, domainB, closed, middle, aPoint, aTangent);
        if (middleValue * lowValue > 0)
        {
            low = middle;
            lowValue = middleValue;
        }
        else
        {
            high = middle;
        }
    }
    return 0.5 * (low + high);
}

function developabilityValue(splineB is map, domainB is map, closed is boolean,
        parameter is number, aPoint is Vector, aTangent is Vector) returns number
{
    const derivatives = evaluateBSplineCurveDerivatives(splineB, foldParameter(domainB, closed, parameter), 1);
    var bTangent = vector(1, 0, 0);
    if (squaredNorm(derivatives[1]) > 1e-24 * meter * meter)
    {
        bTangent = normalize(derivatives[1]);
    }
    return dot(cross(aTangent, bTangent), derivatives[0] - aPoint) / meter;
}

// ============================================================================================
// The plane-first strip
// ============================================================================================

/**
 * Build the exactly planar quad strip from the on-curve station points. One plane is fitted
 * per quad; near-coplanar neighbors are merged into literally the same plane (a shared ruling
 * must lie exactly in both, and intersecting nearly parallel planes only amplifies fit
 * noise); each interior ruling is then the intersection line of its two neighboring planes,
 * with the strip's vertices at the points of that line nearest the station points. End
 * rulings of an open strip project the end stations into the single end plane. Every quad's
 * four vertices lie in its plane by construction - a closed band needs no closure step, since
 * ruling 0 comes from the plane pair (last, first) like any other.
 *
 * When the station quads are already coplanar (a developable pair), both neighboring fitted
 * planes contain the two shared corner stations, their intersection is the corner-to-corner
 * ruling, and the vertices land exactly on the curves - zero drift.
 */
function buildPlanarStrip(stationPointsA is array, targetPointsB is array, closed is boolean) returns map
{
    const stationCount = size(stationPointsA) - 1;

    var planeOrigins = makeArray(stationCount, stationPointsA[0]);
    var planeNormals = makeArray(stationCount);
    for (var i = 0; i < stationCount; i += 1)
    {
        const fitted = fitQuadPlane(stationPointsA[i], stationPointsA[i + 1], targetPointsB[i + 1], targetPointsB[i]);
        if (fitted != undefined)
        {
            planeOrigins[i] = fitted.origin;
            planeNormals[i] = fitted.normal;
        }
    }

    // Degenerate fits (a quad collapsed to a line) borrow the nearest defined neighbor.
    for (var i = 1; i < stationCount; i += 1)
    {
        if (planeNormals[i] == undefined && planeNormals[i - 1] != undefined)
        {
            planeNormals[i] = planeNormals[i - 1];
            planeOrigins[i] = planeOrigins[i - 1];
        }
    }
    for (var i = stationCount - 2; i >= 0; i -= 1)
    {
        if (planeNormals[i] == undefined && planeNormals[i + 1] != undefined)
        {
            planeNormals[i] = planeNormals[i + 1];
            planeOrigins[i] = planeOrigins[i + 1];
        }
    }
    if (planeNormals[0] == undefined)
    {
        throw regenError("The profiles are collinear; no strip plane exists.", ["profile1", "profile2"]);
    }

    // Merge near-coplanar neighbors into one exact plane, sweeping until stable so a flat run
    // collapses to a single plane and a closed band's wrap pair is consistent too.
    var changed = true;
    var sweepGuard = 0;
    while (changed && sweepGuard < stationCount + 2)
    {
        changed = false;
        sweepGuard += 1;
        for (var i = 1; i < stationCount; i += 1)
        {
            if (planesShouldMerge(planeNormals[i - 1], planeNormals[i], planeOrigins[i - 1], planeOrigins[i]))
            {
                planeNormals[i] = planeNormals[i - 1];
                planeOrigins[i] = planeOrigins[i - 1];
                changed = true;
            }
        }
        if (closed && stationCount > 1 &&
            planesShouldMerge(planeNormals[stationCount - 1], planeNormals[0], planeOrigins[stationCount - 1], planeOrigins[0]))
        {
            planeNormals[0] = planeNormals[stationCount - 1];
            planeOrigins[0] = planeOrigins[stationCount - 1];
            changed = true;
        }
    }

    var pointsA = makeArray(stationCount + 1, stationPointsA[0]);
    var pointsB = makeArray(stationCount + 1, targetPointsB[0]);
    for (var i = 0; i <= stationCount; i += 1)
    {
        if (closed && i == stationCount)
        {
            pointsA[i] = pointsA[0];
            pointsB[i] = pointsB[0];
            continue;
        }

        var leftIndex = i - 1;
        if (closed && i == 0)
        {
            leftIndex = stationCount - 1;
        }
        const hasLeft = leftIndex >= 0;
        const hasRight = i < stationCount;

        // Merged neighbors are literally the same plane: their intersection is undefined, and
        // the single-plane projection below already keeps the ruling in both.
        var planesDistinct = false;
        if (hasLeft && hasRight)
        {
            planesDistinct = !(planeNormals[leftIndex] == planeNormals[i] && planeOrigins[leftIndex] == planeOrigins[i]);
        }

        if (planesDistinct)
        {
            const lineDirection = cross(planeNormals[leftIndex], planeNormals[i]);
            const reference = 0.5 * (stationPointsA[i] + targetPointsB[i]);
            const linePoint = closestPointOnPlaneIntersection(reference,
                planeOrigins[leftIndex], planeNormals[leftIndex], planeOrigins[i], planeNormals[i]);
            if (linePoint != undefined)
            {
                const unitDirection = normalize(lineDirection);
                const vertexA = closestPointOnLine(linePoint, unitDirection, stationPointsA[i]);
                const vertexB = closestPointOnLine(linePoint, unitDirection, targetPointsB[i]);
                // A bend puts the intersection line through the shared corner stations; a
                // TWIST rotates the planes about the strip's long axis instead, so the line
                // runs along the strip and the vertices collapse toward mid-band. A twist
                // cannot be creased: when the line lands that far from its stations, merge
                // the two planes (locally flatten) and let the projection below place a
                // transverse ruling - the compromise is charged to the measured drift.
                const rulingScale = norm(targetPointsB[i] - stationPointsA[i]);
                if (norm(vertexA - stationPointsA[i]) < 0.5 * rulingScale &&
                    norm(vertexB - targetPointsB[i]) < 0.5 * rulingScale)
                {
                    pointsA[i] = vertexA;
                    pointsB[i] = vertexB;
                    continue;
                }
            }
            // Degenerate or twist-dominated: force the two quads onto one exact plane so the
            // shared ruling can live in both.
            planeNormals[i] = planeNormals[leftIndex];
            planeOrigins[i] = planeOrigins[leftIndex];
        }

        var planeIndex = i;
        if (!hasRight)
        {
            planeIndex = leftIndex;
        }
        pointsA[i] = projectOntoPlane(stationPointsA[i], planeOrigins[planeIndex], planeNormals[planeIndex]);
        pointsB[i] = projectOntoPlane(targetPointsB[i], planeOrigins[planeIndex], planeNormals[planeIndex]);
    }

    return { "pointsA" : pointsA, "pointsB" : pointsB };
}

/**
 * Whether two neighboring quad planes are the same crease-free plane. Orientation-free (the
 * normals' cross length is the sine either way); the origins are not compared because the
 * merge policy is by dihedral alone - a parallel-but-offset pair means the fits disagree
 * about a flat region, and merging charges that disagreement to the measured vertex drift
 * instead of intersecting two nearly parallel planes.
 */
function planesShouldMerge(normal1, normal2, origin1 is Vector, origin2 is Vector) returns boolean
{
    if (normal1 == normal2 && origin1 == origin2)
    {
        return false;
    }
    return squaredNorm(cross(normal1, normal2)) < PLANE_MERGE_SIN_SQUARED;
}

/**
 * Best-fit plane of one quad's four corner stations, taken in cyclic boundary order. The
 * normal is the sum of the four corner cross products (each corner's two adjacent edges),
 * which are consistently oriented around the cycle; for exactly coplanar corners this IS the
 * plane through them. Returns undefined when the corners are collinear.
 */
function fitQuadPlane(corner0 is Vector, corner1 is Vector, corner2 is Vector, corner3 is Vector)
{
    const centroid = 0.25 * (corner0 + corner1 + corner2 + corner3);
    const accumulated = cross(corner1 - corner0, corner3 - corner0) +
        cross(corner2 - corner1, corner0 - corner1) +
        cross(corner3 - corner2, corner1 - corner2) +
        cross(corner0 - corner3, corner2 - corner3);
    const edgeScale = squaredNorm(corner1 - corner0) + squaredNorm(corner2 - corner1) +
        squaredNorm(corner3 - corner2) + squaredNorm(corner0 - corner3);
    if (squaredNorm(accumulated) < COLLINEAR_CROSS_FRACTION * edgeScale * edgeScale)
    {
        return undefined;
    }
    return { "origin" : centroid, "normal" : normalize(accumulated) };
}

/**
 * The point nearest `reference` that lies on both planes (each given by a point and a unit
 * normal): the correction is solved in the span of the two normals, which is exactly the
 * space perpendicular to the planes' intersection line. Returns undefined when the planes are
 * near parallel.
 */
function closestPointOnPlaneIntersection(reference is Vector, planePoint1 is Vector, unitNormal1 is Vector,
        planePoint2 is Vector, unitNormal2 is Vector)
{
    const cosine = dot(unitNormal1, unitNormal2);
    const determinant = 1 - cosine * cosine;
    if (determinant < 1e-12)
    {
        return undefined;
    }
    const distance1 = dot(reference - planePoint1, unitNormal1);
    const distance2 = dot(reference - planePoint2, unitNormal2);
    const alpha = (-distance1 + cosine * distance2) / determinant;
    const beta = (-distance2 + cosine * distance1) / determinant;
    return reference + alpha * unitNormal1 + beta * unitNormal2;
}

function closestPointOnLine(linePoint is Vector, unitDirection is Vector, target is Vector) returns Vector
{
    return linePoint + dot(target - linePoint, unitDirection) * unitDirection;
}

function projectOntoPlane(point is Vector, planePoint is Vector, unitNormal is Vector) returns Vector
{
    return point - dot(point - planePoint, unitNormal) * unitNormal;
}

// ============================================================================================
// Measurement and emission
// ============================================================================================

/**
 * Whether the quad's boundary (a0 to a1 to b1 to b0) self-intersects. Tested in the quad's own
 * plane: a bowtie means either the two chords cross or the two rulings cross. Uses strict
 * proper-intersection tests, so shared or touching endpoints do not count.
 */
function quadIsBowtie(a0 is Vector, a1 is Vector, b0 is Vector, b1 is Vector) returns boolean
{
    var planeNormal = cross(a1 - a0, b0 - a0);
    if (squaredNorm(planeNormal) < COLLINEAR_CROSS_FRACTION * squaredNorm(a1 - a0) * squaredNorm(b0 - a0))
    {
        planeNormal = cross(a1 - a0, b1 - a0);
        if (squaredNorm(planeNormal) < COLLINEAR_CROSS_FRACTION * squaredNorm(a1 - a0) * squaredNorm(b1 - a0))
        {
            return false;
        }
    }
    const xAxis = normalize(a1 - a0);
    const yAxis = normalize(cross(normalize(planeNormal), xAxis));
    const pointA0 = [0, 0];
    const pointA1 = [dot(a1 - a0, xAxis) / meter, dot(a1 - a0, yAxis) / meter];
    const pointB0 = [dot(b0 - a0, xAxis) / meter, dot(b0 - a0, yAxis) / meter];
    const pointB1 = [dot(b1 - a0, xAxis) / meter, dot(b1 - a0, yAxis) / meter];
    return segmentsProperlyCross(pointA0, pointA1, pointB0, pointB1) ||
        segmentsProperlyCross(pointA0, pointB0, pointA1, pointB1);
}

function orientation2d(origin is array, first is array, second is array) returns number
{
    return (first[0] - origin[0]) * (second[1] - origin[1]) - (first[1] - origin[1]) * (second[0] - origin[0]);
}

function segmentsProperlyCross(start1 is array, end1 is array, start2 is array, end2 is array) returns boolean
{
    const side1 = orientation2d(start2, end2, start1);
    const side2 = orientation2d(start2, end2, end1);
    const side3 = orientation2d(start1, end1, start2);
    const side4 = orientation2d(start1, end1, end2);
    return side1 * side2 < 0 && side3 * side4 < 0;
}

/** Distance of the quad's fourth corner from the plane of its other three. */
function quadPlanarityDeviation(a0 is Vector, a1 is Vector, b0 is Vector, b1 is Vector) returns ValueWithUnits
{
    var planeNormal = cross(a1 - a0, b0 - a0);
    var fourthCorner = b1;
    if (squaredNorm(planeNormal) < COLLINEAR_CROSS_FRACTION * squaredNorm(a1 - a0) * squaredNorm(b0 - a0))
    {
        planeNormal = cross(a1 - a0, b1 - a0);
        fourthCorner = b0;
        if (squaredNorm(planeNormal) < COLLINEAR_CROSS_FRACTION * squaredNorm(a1 - a0) * squaredNorm(b1 - a0))
        {
            return 0 * meter;
        }
    }
    return abs(dot(fourthCorner - a0, planeNormal)) / norm(planeNormal);
}

function formatPointMillimeters(point is Vector) returns string
{
    return "(" ~ roundToPrecision(point[0] / millimeter, 3) ~ ", " ~
        roundToPrecision(point[1] / millimeter, 3) ~ ", " ~
        roundToPrecision(point[2] / millimeter, 3) ~ ")";
}

function polylineLength(points is array) returns ValueWithUnits
{
    var total = 0 * meter;
    for (var i = 0; i < size(points) - 1; i += 1)
    {
        total += norm(points[i + 1] - points[i]);
    }
    return total;
}

/**
 * One matched polyline per profile, one surface loft between them. Equal segment counts give
 * the loft a vertex-to-vertex correspondence, so it produces exactly one ruled face per
 * segment pair; a closed pair additionally pins the seam vertices with a loft connection so
 * the correspondence cannot rotate.
 */
function emitQuadStrip(context is Context, id is Id, stationPointsA is array, stationPointsB is array, closed is boolean) returns map
{
    const stationCount = size(stationPointsA) - 1;
    for (var i = 0; i < stationCount; i += 1)
    {
        if (norm(stationPointsA[i + 1] - stationPointsA[i]) < COINCIDENT_POINT_TOLERANCE ||
            norm(stationPointsB[i + 1] - stationPointsB[i]) < COINCIDENT_POINT_TOLERANCE)
        {
            throw regenError("Stations " ~ i ~ " and " ~ (i + 1) ~ " coincide on one profile. Increase the facet angle or reduce minimum segments.");
        }
    }

    const profileA = createPolyline(context, getUnstableIncrementingId(id + "segmentA"), stationPointsA);
    const profileB = createPolyline(context, getUnstableIncrementingId(id + "segmentB"), stationPointsB);

    const baseDefinition = {
            "profileSubqueries" : [profileA.edges, profileB.edges],
            "bodyType" : ToolBodyType.SURFACE
        };
    var loftId = id + "loft";
    var seamPinned = false;
    var loftSucceeded = false;
    if (closed)
    {
        // Pin the seam vertices so the closed correspondence cannot rotate; fall back to the
        // loft's own alignment if the kernel rejects the pinned form, and report which ran.
        var pinnedDefinition = baseDefinition;
        pinnedDefinition.connections = [{
                    "connectionEntities" : qUnion([
                                qContainsPoint(qCreatedBy(profileA.firstSegmentId, EntityType.VERTEX), stationPointsA[0]),
                                qContainsPoint(qCreatedBy(profileB.firstSegmentId, EntityType.VERTEX), stationPointsB[0])
                            ]),
                    "connectionEdges" : [],
                    "connectionEdgeParameters" : []
                }];
        try silent
        {
            opLoft(context, loftId, pinnedDefinition);
            loftSucceeded = true;
            seamPinned = true;
        }
        if (!loftSucceeded)
        {
            loftId = id + "loftUnpinned";
        }
    }
    if (!loftSucceeded)
    {
        try
        {
            opLoft(context, loftId, baseDefinition);
        }
        catch
        {
            throw regenError("The planar strip could not be knitted into one sheet: the kernel rejected the loft between the matched polylines. The profiles are likely too twisted for this facet count; increase the facet angle or adjust the profiles.", ["profile1", "profile2"]);
        }
    }

    opDeleteBodies(context, id + "cleanup", {
                "entities" : qCreatedBy(id, EntityType.BODY)->qBodyType(BodyType.WIRE)
            });

    const loftFaces = qCreatedBy(loftId, EntityType.FACE);
    return {
            "bodyCount" : size(evaluateQuery(context, qCreatedBy(loftId, EntityType.BODY))),
            "faceCount" : size(evaluateQuery(context, loftFaces)),
            "planarFaceCount" : size(evaluateQuery(context, qGeometry(loftFaces, GeometryType.PLANE))),
            "seamPinned" : seamPinned
        };
}

function createPolyline(context is Context, idGenerator is function, points is array) returns map
{
    // A closed strip's station arrays carry the seam point twice (first and last), so the same
    // segment walk produces a geometrically closed loop without a special case.
    const segmentCount = size(points) - 1;
    var firstSegmentId;
    var edgeQueries = makeArray(segmentCount, qNothing());
    for (var i = 0; i < segmentCount; i += 1)
    {
        const segmentId = idGenerator();
        if (i == 0)
        {
            firstSegmentId = segmentId;
        }
        opCreateBSplineCurve(context, segmentId, {
                    "bSplineCurve" : bSplineCurve({
                                "degree" : 1,
                                "isPeriodic" : false,
                                "controlPoints" : [points[i], points[i + 1]]
                            })
                });
        edgeQueries[i] = qCreatedBy(segmentId, EntityType.EDGE);
    }
    return { "edges" : qUnion(edgeQueries), "firstSegmentId" : firstSegmentId };
}
