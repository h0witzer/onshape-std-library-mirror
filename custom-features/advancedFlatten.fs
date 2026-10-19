FeatureScript 3044;
import(path : "onshape/std/common.fs", version : "3044.0");
import(path : "onshape/std/evaluate.fs", version : "3044.0");
import(path : "onshape/std/geomOperations.fs", version : "3044.0");
import(path : "onshape/std/query.fs", version : "3044.0");
import(path : "onshape/std/vector.fs", version : "3044.0");
import(path : "onshape/std/units.fs", version : "3044.0");
import(path : "onshape/std/valueBounds.fs", version : "3044.0");
import(path : "onshape/std/surfaceGeometry.fs", version : "3044.0");
import(path : "onshape/std/curveGeometry.fs", version : "3044.0");
import(path : "onshape/std/error.fs", version : "3044.0");
import(path : "onshape/std/containers.fs", version : "3044.0");
import(path : "onshape/std/coordSystem.fs", version : "3044.0");   // coordSystem, toWorld, fromWorld
import(path : "onshape/std/transform.fs", version : "3044.0");     // Transform, transform, for the exact planar route
import(path : "onshape/std/matrix.fs", version : "3044.0");        // matrix, for the kernel's weights argument
import(path : "onshape/std/math.fs", version : "3044.0");
import(path : "onshape/std/debug.fs", version : "3044.0");        // addDebugEntities, to point at the face a number refers to
import(path : "onshape/std/wrapSurface.fs", version : "3044.0");   // makeWrapSurface, makeWrapPlane
import(path : "onshape/std/wraptype.gen.fs", version : "3044.0");  // WrapType

// splineRefinementUtils.fs, imported as a SAME-DOCUMENT tab, matching what editSurface.fs and
// splineRefinementTester.fs do while the module is co-developed with its consumers. This feature is
// the module's DEVELOPMENT, POINT INVERSION and 2D RIGID REGISTRATION sections' only caller, so the
// two change together and a published pin would mean a republish per edit.
//
// THE VERSION ID BELOW MUST BE POINTED AT THE MODULE TAB'S CURRENT MICROVERSION before this
// compiles — it is copied from editSurface.fs's import and will be stale here. The tab id (the path)
// is right; only the version needs updating, and the symptom of getting it wrong is that every
// module function below reads as undefined rather than as a type error. splineRefinementTester.fs
// carries its own, separately-updated id for the same tab, so neither file is the authority on it.
//
// The cross-document form, for whenever this stops changing in lockstep with the module:
// import(path : "eca0e7b6ed29c5239f39f868/36185a3777394c9ecb0bfc3e/9a2b77793cdc37bace6d915a", version : "db7f981bb900fa1e8c01effc");
import(path : "9a2b77793cdc37bace6d915a", version : "ebcf4b64455a175610228d39");

/*
 * ADVANCED FLATTEN — trimmed developable geometry, unrolled into the plane.
 * Full design: docs/specs/ADVANCED_FLATTEN_SPEC.md.
 *
 * WHAT THIS IS. Take a connected shell of developable faces — a bent sheet, a rolled cone, a
 * chain of both — with whatever holes and boundary detail matters, and lay it flat for
 * manufacturing. It is the generalization of opWrap run backwards, and it exists because opWrap
 * cannot be run backwards for anything but a cylinder or a cone: its mapping lives in a native
 * builtin (geomOperations.fs opWrap, restricted by its own documentation to "a plane onto a
 * cylinder or a cone" and back), and std's only other flattening is the sheet metal flat pattern,
 * which is a rigid per-wall placement derived from bend attributes rather than a surface unroll.
 * Neither is reachable as a primitive for a general trimmed spline face.
 *
 * THE ONE IDEA THAT MAKES THE TRIM SURVIVE, and the reason this feature is as short as it is.
 * evApproximateBSplineSurface hands back a surface AND its trim loops as 2D curves in THAT
 * surface's parameter space. So if the flattened surface is fitted over the SAME KNOT VECTORS and
 * the SAME DOMAIN as the source, the two share a parameterization, and the trim loops — outer
 * boundary and every hole — carry across VERBATIM. No projection, no resampling, no refitting of
 * curves, and no 3D-to-UV inversion anywhere in the trim path. A hole comes out exactly as round
 * as it went in, because it is quite literally the same curve.
 *
 * That constraint is what forces interpolateBSplineSurfaceThroughGridAtParameters rather than the
 * module's plain A9.4 interpolator: A9.4 derives its own chord-length parameters and averaged
 * knots, which would silently re-parameterize the flat surface. The loops would still be accepted.
 * The holes would come out in the wrong places.
 *
 * WHAT IT PROMISES, AND WHAT IT ONLY MEASURES. A developable surface has zero Gaussian curvature
 * and flattens exactly; every other surface has no isometry to the plane at all, and no feature can
 * invent one. So this one never refuses on curvature — it develops anyway and REPORTS the worst
 * stretch and shear it cost, as numbers, because a caller with a material and a tolerance can
 * decide what 0.4% means and this feature cannot. The same discipline applies to the joins between
 * faces: they are registered as rigidly as the geometry allows and the leftover mismatch is
 * reported rather than closed by fudging.
 *
 * THE JOIN MISMATCH HAS A FLOOR, and it is worth knowing before chasing one. Trim curves come back
 * from evApproximateBSplineSurface at TEN TIMES the surface tolerance (evaluate.fs documents this
 * directly), so two faces meeting along a shared edge cannot agree better than about that, however
 * exact the development is. The report says so alongside the number.
 *
 * NON-STANDARD DEPENDENCIES. Everything below that is not std comes from the one module imported
 * above, custom-features/splineRefinementUtils.fs, and nowhere else:
 *   normalizeSurfaceDefinition, refineSurfaceToControlPointCounts, knotDomain — surface hygiene;
 *   grevilleAbscissae, parameterAtDirectionArcLengthFraction — where to sample the development;
 *   developSurfaceIsocurveGrid — the unroll itself;
 *   interpolateBSplineSurfaceThroughGridAtParameters — the flat fit, over the SOURCE's knots;
 *   metricDistortionBetweenSurfaces — what the flatten cost;
 *   evaluateBSplineSurfacePoint, evaluateBSplineSurfaceNormal — definition-side evaluation;
 *   invertBSplineSurfacePoint, invertBSplineSurfacePointWithGridSeed — space to definition UV;
 *   rigidRegistration2d, applyRigidRegistration2d — laying the developed faces out together.
 * Each is covered by a validation vector in custom-features/splineRefinementTester.fs; the module's
 * own rule is that an entry point is done when its vector passes in Onshape, not when it compiles.
 */

/**
 * How many faces one flatten may take. Not a technical ceiling — the per-face cost is a few
 * thousand derivative evaluations and the composition is linear in the face count — but a shell of
 * more than this is almost always a mis-selection (a whole body picked instead of its developable
 * region), and finding that out after a minute of regeneration is worse than being told.
 */
const MAXIMUM_FLATTEN_FACES = 200;

/**
 * The tolerance the KERNEL APPROXIMATOR accepts: evApproximateBSplineSurface documents its own
 * bounds as 1e-8 to 1e-4 metres and throws outside them. Borrowed verbatim from editSurface.fs,
 * which learned the same lesson — the user's tolerance and the kernel's are different quantities,
 * and the user's is clamped into this range only at the moment it is handed over.
 */
const KERNEL_APPROXIMATION_TOLERANCE_MINIMUM = 1e-8 * meter;
const KERNEL_APPROXIMATION_TOLERANCE_MAXIMUM = 1e-4 * meter;

/**
 * THE TRIM CURVES COME BACK AT TEN TIMES THIS, which is the single most consequential number in the
 * feature and is stated outright in evApproximateBSplineSurface's own documentation. It is also why
 * the default here is 1e-7 m rather than something looser: the loops are what become the flat
 * pattern's cut path, they arrive "typically degree 1 or 2 and non-rational" — a representation that
 * cannot express a circle at all — and their error is therefore a MANUFACTURING error, not an
 * internal one.
 *
 * Measured: at a 1e-5 m read, a one inch circular hole came out with a 79.931 mm perimeter against a
 * true 79.796 mm, long by 0.134 mm. That is the 1e-4 m trim tolerance doing exactly what it says. At
 * 1e-7 m the same hole is bounded by roughly a micron.
 *
 * The maximum is the kernel's own (1e-4 m); anything above it is clamped away and would only be a
 * lie in the dialog.
 */
export const FLATTEN_TOLERANCE_BOUND =
{
            (meter) : [1e-8, 1e-7, 1e-4],
            (millimeter) : 0.0001,
            (inch) : 0.000005
        } as LengthBoundSpec;

/**
 * Runge-Kutta steps per inter-station interval in the development integrator.
 *
 * Eight is generous for the fourth-order scheme on any surface smooth enough to be worth
 * flattening — the tester measures the cone's apex agreement converging well before this — and the
 * cost is linear, so raising it is cheap insurance on a surface with tight local structure.
 */
/**
 * Runge-Kutta steps per span of the surface as it was READ, for the free-form development.
 *
 * Not a user control, because there is nothing a user could tell from the outside that would set it
 * better. Eight is generous for the fourth-order scheme on any surface smooth enough to be worth
 * flattening — the tester measures a cone's apex agreement converging well before this — and where
 * integration were ever the limiting factor, the refinement loop would report that refining stopped
 * helping rather than silently returning a worse answer.
 */
const DEVELOPMENT_STEPS_PER_SPAN = 8;

/**
 * Control points per direction for the optional fit refinement.
 *
 * REFINING IS FREE OF RISK TO THE TRIM, which is the only reason it can be offered as a plain
 * slider. Knot insertion adds parameters without moving the surface or changing its domain, so the
 * trim loops stay exactly as valid over the refined knots as over the original ones. What it buys
 * is a richer space for the flat fit to land in, which matters most on a source whose
 * parameterization is rational — a cylinder read from the kernel arrives as rational cubic arcs
 * whose parameter-to-arc-length map is not a polynomial, so a non-rational fit over its own sparse
 * knots carries a visible residue that refinement removes.
 *
 * IT IS NOT FREE OF COST, and the shape of that cost sets this ceiling. The development produces one
 * planar point per station per direction, so it is QUADRATIC in this number and nothing can make it
 * otherwise — the grid genuinely has that many points. Everything that used to be worse than
 * quadratic has been brought down to it: the interpolation solve is banded rather than a dense
 * inverse, the integration takes a fixed total number of steps rather than a fixed number between
 * each pair of stations, point inversion seeds from a capped grid rather than one per span, and
 * certification samples a fixed budget rather than every span. Before those, raising this setting
 * tripped Onshape's runaway-loop guard well short of the old ceiling of 400, which is the measured
 * reason this now stops at 200: a maximum that cannot be reached is a trap, not a capability.
 *
 * If a HOLE needs more resolution than the global setting can afford, the answer is not a larger
 * number here — it is refining where the loop actually is. The module's refineSurfaceToSpanDensity
 * exists for that, and the per-face report prints how many fit spans each loop crosses so the
 * decision can be made from a measurement.
 */
export const FLATTEN_REFINEMENT_BOUND =
{
            (unitless) : [4, 200, 200]
        } as IntegerBoundSpec;

/**
 * How much stretch the flat fit may leave before refinement is asked for, as a percentage.
 *
 * This is the knob that replaced a fixed refinement level, and the difference is the difference
 * between a utility and a tax. A DEVELOPABLE surface flattens exactly, so any stretch measured on one
 * is the fit's representation error and nothing else — which means it can be driven at until it is
 * gone, and for many developable surfaces (anything degree 1 along its rulings, so every extrusion)
 * it is already gone at native resolution and no refinement happens at all.
 *
 * One hundredth of a percent is roughly ten microns per metre, comfortably under any sheet process,
 * and small enough that meeting it means the fit has stopped being the limiting factor.
 */
export const FLATTEN_STRAIN_BOUND =
{
            (unitless) : [0, 0.01, 5]
        } as RealBoundSpec;

/**
 * How finely to sample Gaussian curvature when deciding whether a surface is developable, and how
 * far from zero the dimensionless result may sit before it is not.
 *
 * A 6 x 6 grid is 49 curvature evaluations, which is nothing next to any path it might select, and
 * developability is a global property that does not hide in a corner of a smooth patch. The
 * threshold separates cleanly: a genuinely developable surface measures near machine zero, and a
 * spherical patch spanning a tenth of its own radius measures near 0.01.
 */
const DEVELOPABILITY_SAMPLES_PER_DIRECTION = 6;
const DEVELOPABILITY_TOLERANCE = 1e-6;

/** How much of the measurement to print. The summary is always reported; the rest is for when a
    number in it needs explaining. */
export enum FlattenReportDetail
{
    annotation { "Name" : "Summary" }
    SUMMARY,
    annotation { "Name" : "Per face" }
    PER_FACE,
    annotation { "Name" : "Per face and join" }
    PER_JOIN
}

annotation { "Feature Type Name" : "Advanced Flatten",
        "Feature Type Description" : "Unroll a connected shell of developable faces into a flat pattern, " ~
            "preserving boundary and hole geometry, and report the distortion it cost." }
export const advancedFlatten = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Faces to flatten",
                "Description" : "The curved faces to lay flat. Select a connected group and they are laid out " ~
                    "joined together.",
                "Filter" : EntityType.FACE && ConstructionObject.NO }
        definition.facesToFlatten is Query;

        // A mate connector carries an origin AND an orientation in one pick, which is exactly the
        // three things a placement needs — where the pattern goes, which way is up, and how it is
        // turned. So it replaces a plane, an anchor point and a rotation angle with one field, and
        // the user adjusts the placement by moving the connector rather than by juggling three
        // parameters that interact. A bare plane or planar face still works and uses its own origin
        // and X direction.
        annotation { "Name" : "Lay flat on",
                "Description" : "Optional. A mate connector, plane, or flat face - the pattern is centred on it " ~
                    "and lines up with its X direction, so moving the mate connector repositions or rotates the " ~
                    "result. Leave empty to drop the pattern on the Top plane.",
                "Filter" : GeometryType.PLANE || BodyType.MATE_CONNECTOR, "MaxNumberOfPicks" : 1 }
        definition.placement is Query;

        annotation { "Group Name" : "Accuracy", "Collapsed By Default" : true }
        {
            annotation { "Name" : "Acceptable stretch (%)",
                    "Description" : "How much a face may stretch before the flatten works harder to avoid it. " ~
                        "Flat, cylindrical and conical faces are always exact and ignore this. Only free-form " ~
                        "faces use it." }
            isReal(definition.acceptableStretch, FLATTEN_STRAIN_BOUND);

            annotation { "Name" : "Effort limit",
                    "Description" : "How hard to work at reaching the acceptable stretch on a free-form face. " ~
                        "Raise it if a face reports more stretch than you asked for; lower it if the feature is " ~
                        "slow. Has no effect on flat, cylindrical or conical faces." }
            isInteger(definition.fitControlPoints, FLATTEN_REFINEMENT_BOUND);

            annotation { "Name" : "Rebuild tolerance",
                    "Description" : "How closely a free-form face is read before being rebuilt. Its cut path can " ~
                        "be out by up to ten times this, so lower it if hole sizes or outlines matter. Flat, " ~
                        "cylindrical and conical faces are never rebuilt and are unaffected." }
            isLength(definition.approximationTolerance, FLATTEN_TOLERANCE_BOUND);
        }

        annotation { "Group Name" : "Report", "Collapsed By Default" : true }
        {
            annotation { "Name" : "Detail", "UIHint" : UIHint.SHOW_LABEL,
                    "Description" : "How much the feature reports back. Summary is a single verdict; the others " ~
                        "add a line per face, and per join between faces." }
            definition.reportDetail is FlattenReportDetail;
        }
    }
    {
        const faces = evaluateQuery(context, definition.facesToFlatten);
        if (size(faces) == 0)
        {
            throw regenError("Select at least one face to flatten.", ["facesToFlatten"]);
        }
        if (size(faces) > MAXIMUM_FLATTEN_FACES)
        {
            throw regenError("This selection has " ~ size(faces) ~ " faces, past the " ~ MAXIMUM_FLATTEN_FACES ~
                    " this feature will attempt at once. Select the developable region rather than the whole body.",
                ["facesToFlatten"]);
        }
        // ---- Read and develop every face independently. ----
        // Warnings accumulate rather than being reported as they happen: reportFeatureStatus keeps
        // only the LAST status set on a feature, so a warning issued mid-run and an info reported at
        // the end silently destroy one another. Everything is folded into one message below.
        var warnings = new box([]);

        // A face this feature cannot flatten drops OUT rather than taking the others with it. One
        // closed cylinder or one degenerate patch in a selection of twenty is reported and skipped,
        // and the remaining faces still flatten.
        var developments = [];
        for (var faceIndex = 0; faceIndex < size(faces); faceIndex += 1)
        {
            try
            {
                developments = append(developments, developOneFace(context, definition, faces[faceIndex],
                        faceIndex, warnings));
            }
            catch (faceError)
            {
                recordWarning(warnings, "Face " ~ (faceIndex + 1) ~ " was skipped: " ~ faceError);
            }
        }
        if (size(developments) == 0)
        {
            throw regenError("None of the selected faces could be flattened. See the warnings for why.",
                ["facesToFlatten"]);
        }

        // ---- Lay the developed faces out relative to one another. ----
        const layout = composeFaceLayouts(context, definition, developments, warnings);

        // ---- Place the whole layout on the target plane and build the geometry. ----
        const placement = resolvePlacement(context, definition, developments, layout);
        const disambiguatedId = getDisambiguatedIncrementingId(context, id + "op");
        const idGenerator = function()
            {
                return disambiguatedId(definition.facesToFlatten);
            };

        var audits = makeArray(size(developments), 0);
        for (var faceIndex = 0; faceIndex < size(developments); faceIndex += 1)
        {
            const development = developments[faceIndex];
            var emitted = undefined;
            if (development.layoutKind == "ruled")
            {
                // The kernel unwraps the real face when it can. When it declines, or its result does
                // not land where the layout put the face, the face is rebuilt from its approximation
                // and fitted into the same spot; only if that fails as well is the face left out.
                emitted = unwrapRuledFace(context, idGenerator, development, layout.registrations[faceIndex], placement);
                if (emitted.body == undefined)
                {
                    emitted = rebuildRuledFaceFromApproximation(context, definition, idGenerator, faceIndex,
                        development, layout.registrations[faceIndex], placement, emitted.reason, warnings);
                    if (emitted.development != undefined)
                    {
                        developments[faceIndex] = emitted.development;
                    }
                }
            }
            else
            {
                const placed = development.layoutKind == "freeform" ?
                    placeFlatSurface(development.flatSurface, layout.registrations[faceIndex], placement) : undefined;
                const worldTransform = development.developmentTransform == undefined ? undefined :
                    layoutToWorldTransform(layout.registrations[faceIndex], placement) * development.developmentTransform;
                emitted = emitFlattenedFace(context, idGenerator, faceIndex, placed, development, worldTransform, warnings);
            }
            audits[faceIndex] = emitted.body == undefined ? notBuiltAudit(emitted.reason) :
                auditFlattenedFace(context, development.face, emitted.body);
            audits[faceIndex].route = emitted.route;
        }

        reportFlattenResult(context, id, definition, developments, layout, audits, warnings);
    });

// ============================================================================================
// Reading a face
// ============================================================================================

/** The user's tolerance, clamped into what the kernel approximator will accept, as the plain number
    of metres evApproximateBSplineSurface wants. */
function kernelApproximationTolerance(definition is map) returns number
{
    return min(max(definition.approximationTolerance, KERNEL_APPROXIMATION_TOLERANCE_MINIMUM),
        KERNEL_APPROXIMATION_TOLERANCE_MAXIMUM) / meter;
}

/**
 * Read one face as a surface and its trim loops, from ONE evApproximateBSplineSurface call.
 *
 * The single call is the whole point and is the same argument editSurface.fs's readSurfaceAndTrim
 * makes: the loops are 2D curves in the parameter space of the surface THIS call returns, and
 * pairing them with a surface from anywhere else — evSurfaceDefinition's exact one, most temptingly
 * — is only sound if the two happen to share a parameterization, which nothing guarantees. The
 * exact path is not taken even for a face already stored as a spline, for exactly that reason.
 */
function readFaceForFlattening(context is Context, definition is map, face is Query, faceIndex is number,
    warnings is box) returns map
{
    const periodicity = evFacePeriodicity(context, { "face" : face, "trimmed" : true });
    if (periodicity[0] || periodicity[1])
    {
        throw regenError("Face " ~ (faceIndex + 1) ~ " is closed on itself (a full cylinder or cone rather than a " ~
                "section of one), so there is no seam to cut it open at and no single way to lay it flat. Split it " ~
                "with a plane or a line first, then flatten the pieces.",
            ["facesToFlatten"]);
    }

    const tolerance = kernelApproximationTolerance(definition);
    const approximation = evApproximateBSplineSurface(context, { "face" : face, "tolerance" : tolerance });
    return {
            "tolerance" : tolerance,
            "surface" : approximation.bSplineSurface,
            "outerLoop" : approximation.boundaryBSplineCurves == undefined ? [] : approximation.boundaryBSplineCurves,
            "innerLoops" : approximation.innerLoopBSplineCurves == undefined ? [] : approximation.innerLoopBSplineCurves
        };
}

/**
 * Whether this face's DEFINITION normal points the opposite way to the face's own.
 *
 * A surface definition's normal is normalize(Su x Sv), which owes nothing to the orientation of the
 * face the definition was read from — the kernel is free to hand back either. Two adjacent faces
 * that disagree develop as mirror images of one another and then refuse to register, or worse,
 * register through a reflection and flatten one of them backwards, which is a part manufactured
 * wrong rather than a part rejected. So handedness is settled here, once per face.
 *
 * THE TWO NORMALS ARE COMPARED AT THE SAME POINT IN SPACE, which is what makes the comparison mean
 * anything. The kernel is asked for a point AND its normal in one call, and that same point is then
 * inverted into the definition's own parameterization to get the second normal. Comparing normals
 * read at two different places would be sound only while the surface turns through less than a
 * right angle between them, which a heavily trimmed or L-shaped face gives no reason to assume.
 *
 * Note which parameter goes where. evFaceTangentPlane's parameter is normalized to the face's
 * parameter-space bounding box, not expressed in knot values, so (0.5, 0.5) is fed to the KERNEL
 * and nothing else; the definition side gets its parameter from Newton inversion, in its own knot
 * domain. The two are never interchanged — only the resulting normals are compared.
 */
function developmentIsMirrored(context is Context, face is Query, surface is map) returns boolean
{
    const tangentPlane = evFaceTangentPlane(context, { "face" : face, "parameter" : vector(0.5, 0.5) });
    const located = invertBSplineSurfacePointWithGridSeed(surface, tangentPlane.origin, 2);
    const definitionNormal = evaluateBSplineSurfaceNormal(surface, located.uParameter, located.vParameter);
    return dot(definitionNormal, tangentPlane.normal) < 0;
}

// ============================================================================================
// Developing one face
// ============================================================================================

/** A developability verdict for a surface that is developable by definition, and a distortion result
    for a map that is an isometry by construction. Both are stated rather than measured, because
    measuring them can only confirm arithmetic that could not have come out any other way. */
const EXACTLY_DEVELOPABLE = { "isDevelopable" : true, "measure" : 0, "measured" : false };
const NO_DISTORTION = { "stretch" : 0, "angleChange" : 0 * radian, "areaChange" : 0, "sampleCount" : 0,
        "skippedSamples" : 0 };

/**
 * Work out how one face flattens, doing as little as its surface type allows.
 *
 * THE DISPATCH IS THE PERFORMANCE STORY. A plane and a cylinder both flatten exactly and both emit
 * from the real face — the plane copied and moved, the cylinder unwrapped by opWrap — so neither one
 * ever needs a B-spline approximation of itself, a fitted flat surface, or a certification. Reading
 * the approximation anyway (which at a micron tolerance is the single most expensive call in the
 * feature), inverting a point against it through a seeded grid search, fitting a flat surface, and
 * then measuring the stretch of a map that is an isometry BY CONSTRUCTION was most of the cost of
 * flattening a filleted cube, and every bit of it was discarded.
 *
 * What the analytic paths need is only a MAP: a way to send a point on the face to a point in the
 * layout, so faces can be registered against their neighbours and so opWrap's anchors can be placed.
 * For a plane that map is an affine frame; for a cylinder or cone it is closed-form trigonometry.
 * Both are exact, and neither needs the surface to be read at all.
 *
 * Free-form faces still earn the full machinery, and pay for it in the one case where it buys
 * something.
 */
function developOneFace(context is Context, definition is map, face is Query, faceIndex is number,
    warnings is box) returns map
{
    const analyticSurface = evSurfaceDefinition(context, { "face" : face });
    if (analyticSurface is Plane)
    {
        return developPlanarFace(context, face, analyticSurface);
    }
    if (analyticSurface is Cylinder || analyticSurface is Cone)
    {
        return developAnalyticRuledFace(context, face, analyticSurface);
    }
    return developFreeFormFace(context, definition, face, faceIndex, warnings, analyticSurface);
}

/**
 * Three points on the face and the normal at the first, all from the kernel in three calls.
 *
 * This is every fact the analytic paths need about how the face sits: a point to anchor on, two more
 * to give the two surface directions, and a normal to settle handedness against. Taken from the
 * kernel so they lie exactly on the true face, and taken at PARAMETERS OF THE FACE, which is the
 * kernel's own normalized parameterization — those values go nowhere near a surface definition.
 */
function faceOrientationProbe(context is Context, face is Query) returns map
{
    const centre = evFaceTangentPlane(context, { "face" : face, "parameter" : vector(0.5, 0.5) });
    return {
            "origin" : centre.origin,
            "normal" : centre.normal,
            "alongU" : evFaceTangentPlane(context, { "face" : face, "parameter" : vector(0.6, 0.5) }).origin,
            "alongV" : evFaceTangentPlane(context, { "face" : face, "parameter" : vector(0.5, 0.6) }).origin
        };
}

/**
 * A planar face: the layout map is the plane's own frame, and the emitted geometry is the face
 * itself moved by one rigid transform.
 *
 * Nothing is read, fitted or measured. A plane's development is a rigid motion, its distortion is
 * zero by construction, and its boundaries are exact because the face is copied rather than rebuilt.
 *
 * `mirrored` is whether the surface definition's normal disagrees with the face's own. When it does,
 * the second frame axis is negated, which turns the sheet over — a proper rigid motion, and the
 * physically correct reading of a face whose front is on the other side.
 */
function developPlanarFace(context is Context, face is Query, sourcePlane is Plane) returns map
{
    const probe = faceOrientationProbe(context, face);
    const mirrored = dot(sourcePlane.normal, probe.normal) < 0;
    const frameX = sourcePlane.x;
    const frameY = (mirrored ? -1 : 1) * cross(sourcePlane.normal, frameX);
    return {
            "face" : face,
            "layoutKind" : "plane",
            "surfaceKind" : "flat",
            "frameOrigin" : sourcePlane.origin,
            "frameX" : frameX,
            "frameY" : frameY,
            "developmentTransform" : fromWorld(coordSystem(sourcePlane.origin, frameX, cross(frameX, frameY))),
            "probe" : probe,
            "mirrored" : mirrored,
            "developability" : EXACTLY_DEVELOPABLE,
            "distortion" : NO_DISTORTION,
            "refinementVerdict" : "no fit needed",
            "innerLoops" : []
        };
}

/**
 * A cylindrical or conical face: the layout map is closed-form trigonometry, and the emitted geometry
 * comes from opWrap unwrapping the real face.
 *
 * A cylinder sends (angle, height) to (radius * angle, height); a cone sends slant distance L and
 * angle to a sector at angle * sin(halfAngle), which is the statement that a parallel circle of
 * radius L*sin(halfAngle) unrolls to an arc of radius L. Both exact, both free.
 *
 * HANDEDNESS IS MEASURED, NOT DERIVED. Whether the analytic frame runs the same way round as the face
 * is the kernel's business and not reliably knowable from the definition, so three points of the face
 * are unrolled and the sense of the triangle they make in the layout is compared with the sense the
 * same triangle has on the face itself. Disagreement flips the layout. This is the same test the grid
 * version used, reduced to the three points that actually decide it.
 */
function developAnalyticRuledFace(context is Context, face is Query, analyticSurface) returns map
{
    const probe = faceOrientationProbe(context, face);
    const coordinateSystem = analyticSurface.coordSystem;
    const localCentre = fromWorld(coordinateSystem, probe.origin);

    // Every later unroll is placed on the branch nearest this one, so a face straddling atan2's cut
    // at pi cannot come out in two pieces a circumference apart.
    const referenceAngle = atan2(localCentre[1], localCentre[0]) / radian;

    const trialCentre = unrollAnalyticPoint(analyticSurface, referenceAngle, 1, probe.origin);
    const trialU = unrollAnalyticPoint(analyticSurface, referenceAngle, 1, probe.alongU);
    const trialV = unrollAnalyticPoint(analyticSurface, referenceAngle, 1, probe.alongV);
    const layoutSense = (trialU[0] - trialCentre[0]) * (trialV[1] - trialCentre[1]) -
        (trialU[1] - trialCentre[1]) * (trialV[0] - trialCentre[0]);
    const spaceSense = dot(cross(probe.alongU - probe.origin, probe.alongV - probe.origin), probe.normal);
    const layoutSign = layoutSense * spaceSense >= 0 * layoutSense * spaceSense ? 1 : -1;

    return {
            "face" : face,
            "layoutKind" : "ruled",
            "surfaceKind" : analyticSurface is Cylinder ? "cylindrical" : "conical",
            "analyticSurface" : analyticSurface,
            "referenceAngle" : referenceAngle,
            "layoutSign" : layoutSign,
            "probe" : probe,
            "mirrored" : layoutSign < 0,
            "developability" : EXACTLY_DEVELOPABLE,
            "distortion" : NO_DISTORTION,
            "refinementVerdict" : "no fit needed",
            "innerLoops" : []
        };
}

/**
 * One point of a cylinder or cone, unrolled into the layout plane. `layoutSign` of -1 mirrors the
 * result across the X axis, which is how a layout whose handedness disagrees with the face is put
 * right.
 */
function unrollAnalyticPoint(analyticSurface, referenceAngle is number, layoutSign is number,
    worldPoint is Vector) returns Vector
{
    const local = fromWorld(analyticSurface.coordSystem, worldPoint);
    const rawAngle = atan2(local[1], local[0]) / radian;
    const angle = rawAngle + 2 * PI * round((referenceAngle - rawAngle) / (2 * PI));

    if (analyticSurface is Cylinder)
    {
        return vector(analyticSurface.radius * angle, layoutSign * local[2]);
    }
    const sectorAngle = layoutSign * angle * sin(analyticSurface.halfAngle);
    return norm(local) * vector(cos(sectorAngle * radian), sin(sectorAngle * radian));
}

/**
 * A free-form face — anything that is not a plane, cylinder or cone. This is the only path that reads
 * an approximation, fits a flat surface, and certifies what the fit cost, and it is the only path
 * where those steps buy anything.
 */
function developFreeFormFace(context is Context, definition is map, face is Query, faceIndex is number,
    warnings is box, analyticSurface) returns map
{
    const read = readFaceForFlattening(context, definition, face, faceIndex, warnings);
    const coarseSurface = normalizeSurfaceDefinition(read.surface);
    const mirrored = developmentIsMirrored(context, face, coarseSurface);
    const developability = classifyDevelopability(analyticSurface, coarseSurface);

    // Fit at the surface's OWN resolution first, and refine only if a measurement says to. An
    // extruded spline is degree 1 along its extrusion, so its development fits EXACTLY at native
    // resolution and one pass is the whole cost; a surface that genuinely needs more gets more,
    // because the residue is measured rather than guessed at.
    const acceptableStretch = definition.acceptableStretch / 100;
    var attempt = developAndFitAtRefinement(analyticSurface, coarseSurface, definition, mirrored, 0, faceIndex);
    var refinementLevel = max(size(coarseSurface.controlPoints), size(coarseSurface.controlPoints[0]));
    var refinementVerdict = attempt.distortion.stretch <= acceptableStretch ?
        "exact at native resolution" : "not refined";

    while (attempt.distortion.stretch > acceptableStretch && refinementLevel < definition.fitControlPoints)
    {
        refinementLevel = min(definition.fitControlPoints, 2 * refinementLevel);
        const refined = developAndFitAtRefinement(analyticSurface, coarseSurface, definition, mirrored,
            refinementLevel, faceIndex);
        const paidForItself = refined.distortion.stretch < 0.8 * attempt.distortion.stretch;
        attempt = refined;
        if (!paidForItself)
        {
            refinementVerdict = "refining stopped helping at " ~ refinementLevel ~ " control points";
            break;
        }
        refinementVerdict = attempt.distortion.stretch <= acceptableStretch ?
            "met the requested stretch at " ~ refinementLevel ~ " control points" :
            "refined to the " ~ refinementLevel ~ " control point ceiling";
    }

    return {
            "face" : face,
            "layoutKind" : "freeform",
            "surfaceKind" : "free-form",
            "coarseSurface" : coarseSurface,
            "sourceSurface" : attempt.sourceSurface,
            "flatSurface" : attempt.flatSurface,
            "outerLoop" : read.outerLoop,
            "innerLoops" : read.innerLoops,
            "mirrored" : mirrored,
            "developability" : developability,
            "refinementVerdict" : refinementVerdict,
            "distortion" : attempt.distortion
        };
}

/**
 * Whether this surface can be flattened WITHOUT loss, which is the question that decides how much of
 * the machinery below it deserves — and, just as importantly, how any distortion figure about it
 * should be read.
 *
 * Gaussian curvature is the whole test, by Gauss's theorema egregium: K = 0 everywhere is exactly the
 * condition for an isometry to the plane to exist. So a surface with K = 0 flattens EXACTLY, whether
 * it is a plane, a cylinder, a cone, an extruded spline, or a tangent developable nobody has a name
 * for. Those are not degrees of difficulty; they are one case, and only the representation differs.
 *
 * The measure returned is dimensionless — |K| times the square of the patch's own size — so a
 * curvature that matters on a hand-sized part is not confused with the same number on a building.
 * A genuinely developable surface lands near machine zero; a spherical patch spanning a tenth of its
 * own radius lands near 0.01, four orders above the threshold.
 *
 * The three analytic types skip the sampling entirely: they are developable by definition, and
 * measuring what is already known is exactly the overhead this classification exists to remove.
 */
function classifyDevelopability(analyticSurface, surface is map) returns map
{
    if (analyticSurface is Plane || analyticSurface is Cylinder || analyticSurface is Cone)
    {
        return { "isDevelopable" : true, "measure" : 0, "measured" : false };
    }

    const uDomain = knotDomain(surface.uKnots, surface.uDegree);
    const vDomain = knotDomain(surface.vKnots, surface.vDegree);
    const lastRow = size(surface.controlPoints) - 1;
    const lastColumn = size(surface.controlPoints[0]) - 1;
    const patchSize = norm(surface.controlPoints[lastRow][lastColumn] - surface.controlPoints[0][0]);

    var worstMeasure = 0;
    for (var uStep = 0; uStep <= DEVELOPABILITY_SAMPLES_PER_DIRECTION; uStep += 1)
    {
        for (var vStep = 0; vStep <= DEVELOPABILITY_SAMPLES_PER_DIRECTION; vStep += 1)
        {
            // Pulled a little inside the domain, so a degenerate boundary (a cone apex sitting on an
            // edge of the patch) cannot decide the verdict for the whole face.
            const uFraction = 0.02 + 0.96 * uStep / DEVELOPABILITY_SAMPLES_PER_DIRECTION;
            const vFraction = 0.02 + 0.96 * vStep / DEVELOPABILITY_SAMPLES_PER_DIRECTION;
            try
            {
                const curvature = evaluateBSplineSurfaceCurvature(surface,
                    uDomain.start + uFraction * (uDomain.end - uDomain.start),
                    vDomain.start + vFraction * (vDomain.end - vDomain.start));
                worstMeasure = max(worstMeasure, abs(curvature.gaussianCurvature * patchSize * patchSize));
            }
            catch
            {
                // A degenerate sample has no curvature to report. Skipping it is right — it says
                // nothing either way about developability — and the surrounding samples still decide.
            }
        }
    }
    return {
            "isDevelopable" : worstMeasure < DEVELOPABILITY_TOLERANCE,
            "measure" : worstMeasure,
            "measured" : true
        };
}

/**
 * One development-and-fit attempt at a given refinement level, returning the flat surface and what it
 * cost. `targetControlPoints` of 0 means the surface's own resolution, untouched.
 */
function developAndFitAtRefinement(analyticSurface, coarseSurface is map, definition is map, mirrored is boolean,
    targetControlPoints is number, faceIndex is number) returns map
{
    var sourceSurface = coarseSurface;
    if (targetControlPoints > 0)
    {
        sourceSurface = refineSurfaceToControlPointCounts(coarseSurface,
            max(targetControlPoints, size(coarseSurface.controlPoints)),
            max(targetControlPoints, size(coarseSurface.controlPoints[0])));
    }

    const uStations = grevilleAbscissae(sourceSurface.uKnots, sourceSurface.uDegree);
    const vStations = grevilleAbscissae(sourceSurface.vKnots, sourceSurface.vDegree);

    var planarGrid = undefined;
    try
    {
        planarGrid = developSurfaceIsocurveGrid(sourceSurface, uStations, vStations,
            parameterAtDirectionArcLengthFraction(sourceSurface, false, 0.5),
            integrationStepsBetweenStations(coarseSurface, definition, size(uStations), size(vStations)),
            mirrored).planarGrid;
    }
    catch (developmentError)
    {
        throw regenError("Face " ~ (faceIndex + 1) ~ " could not be flattened: " ~ developmentError ~
            " A degenerate point - a cone apex or a collapsed edge inside the face - is the usual cause; " ~
            "trim the face short of it and flatten the remainder.", ["facesToFlatten"]);
    }

    const flatSurface = interpolateBSplineSurfaceThroughGridAtParameters(
        liftDevelopedGrid(planarGrid), sourceSurface.uDegree, sourceSurface.vDegree,
        uStations, vStations, sourceSurface.uKnots, sourceSurface.vKnots);

    return {
            "sourceSurface" : sourceSurface,
            "flatSurface" : flatSurface,
            "distortion" : certifyFaceDistortion(sourceSurface, flatSurface)
        };
}

/**
 * How many Runge-Kutta sub-steps to take between adjacent development stations, so that the TOTAL
 * integration work stays fixed as the fit is refined.
 *
 * This is the difference between the development costing O(stations^2) and O(stations^2 * steps),
 * and it is a correctness argument before it is a performance one. Refinement is exact: it adds
 * control points without moving the surface, so the accuracy the integration needs is set by the
 * GEOMETRY and never by how finely the fit space has been subdivided. Stations refined to four
 * hundred sit a four-hundredth of the domain apart; taking eight sub-steps between each of them
 * integrates the same curve with three thousand steps to answer a question that was already settled
 * at a few dozen, and it does that once per station in the other direction.
 *
 * So the user's setting is read as steps per span OF THE SURFACE AS IT WAS READ, and the sub-step
 * count is whatever delivers that total across however many stations the fit ended up with. Below
 * one station per original span the answer is one sub-step, which is the floor.
 *
 * The two directions are computed separately and the larger wins, so neither is under-resolved.
 */
function integrationStepsBetweenStations(coarseSurface is map, definition is map, uStationCount is number,
    vStationCount is number) returns number
{
    const uSpanCount = spansWithinRange(coarseSurface.uKnots, coarseSurface.uDegree, -1e30, 1e30);
    const vSpanCount = spansWithinRange(coarseSurface.vKnots, coarseSurface.vDegree, -1e30, 1e30);
    const uSteps = ceil(uSpanCount * DEVELOPMENT_STEPS_PER_SPAN / max(1, uStationCount - 1));
    const vSteps = ceil(vSpanCount * DEVELOPMENT_STEPS_PER_SPAN / max(1, vStationCount - 1));
    return max(1, max(uSteps, vSteps));
}

/** How many non-degenerate spans of a knot vector overlap a parameter range. Pass a range wider than
    the domain to count them all. */
function spansWithinRange(knots is array, degree is number, rangeStart is number, rangeEnd is number) returns number
{
    var count = 0;
    for (var index = degree; index < size(knots) - degree - 1; index += 1)
    {
        if (knots[index + 1] - knots[index] > 1e-10 && knots[index + 1] > rangeStart && knots[index] < rangeEnd)
        {
            count += 1;
        }
    }
    return count;
}

/** The developed 2D grid, lifted into the Z = 0 plane so it can be fitted as an ordinary surface.
    The flat pattern lives in that plane throughout, and only the final placement moves it. */
function liftDevelopedGrid(planarGrid is array) returns array
{
    var lifted = makeArray(size(planarGrid), 0);
    for (var rowIndex = 0; rowIndex < size(planarGrid); rowIndex += 1)
    {
        var row = makeArray(size(planarGrid[0]), vector(0, 0, 0) * meter);
        for (var columnIndex = 0; columnIndex < size(planarGrid[0]); columnIndex += 1)
        {
            const planarPoint = planarGrid[rowIndex][columnIndex];
            row[columnIndex] = vector(planarPoint[0], planarPoint[1], 0 * meter);
        }
        lifted[rowIndex] = row;
    }
    return lifted;
}

/**
 * What the flattening cost this face, as the worst stretch and shear over a sample of its domain.
 *
 * Sampled at SPAN MIDPOINTS, deliberately not at the Greville abscissae the fit was built from. A
 * least-squares or interpolating fit is at its most accurate exactly where it was told to match, so
 * certifying there measures the wrong thing — it reports how well the solver did its arithmetic
 * rather than how well the surface agrees in between.
 */
function certifyFaceDistortion(sourceSurface is map, flatSurface is map) returns map
{
    const uSamples = spanMidpointSamples(sourceSurface.uKnots, sourceSurface.uDegree);
    const vSamples = spanMidpointSamples(sourceSurface.vKnots, sourceSurface.vDegree);

    var worstStretch = 0;
    var worstAngleChange = 0 * radian;
    var worstAreaChange = 0;
    var skippedSamples = 0;
    var firstSkipReason = "";
    for (var uParameter in uSamples)
    {
        for (var vParameter in vSamples)
        {
            // A sample that throws is a DEGENERATE POINT of the surface — a cone apex, a collapsed
            // isoparametric line — where no metric exists to compare. Counting those and reporting
            // the count is the honest handling: skipping silently would let a face certified from
            // two surviving samples read as confidently as one certified from fifty.
            try
            {
                const distortion = metricDistortionBetweenSurfaces(sourceSurface, flatSurface, uParameter, vParameter);
                worstStretch = max(worstStretch, max(abs(distortion.maximumStretchRatio - 1),
                        abs(distortion.minimumStretchRatio - 1)));
                worstAngleChange = max(worstAngleChange, abs(distortion.isoparametricAngleChange));
                worstAreaChange = max(worstAreaChange, abs(distortion.areaRatio - 1));
            }
            catch (samplingError)
            {
                skippedSamples += 1;
                if (firstSkipReason == "")
                {
                    firstSkipReason = "" ~ samplingError;
                }
            }
        }
    }
    return {
            "stretch" : worstStretch,
            "angleChange" : worstAngleChange,
            "areaChange" : worstAreaChange,
            "sampleCount" : size(uSamples) * size(vSamples),
            "skippedSamples" : skippedSamples,
            "firstSkipReason" : firstSkipReason
        };
}

/**
 * Span midpoints to certify at, capped at CERTIFICATION_SAMPLES_PER_DIRECTION and spread across the
 * span list when there are more spans than that.
 *
 * The cap matters because span count tracks the refinement setting: certifying every span midpoint
 * of a surface refined to four hundred control points is a hundred and sixty thousand sample points
 * per face, each costing two derivative rectangles — the certification would cost more than the
 * flattening it is checking. And it buys nothing. This is a WORST-CASE statistic over a smooth
 * quantity; a hundred and forty-four well-spread samples find the same worst case as a hundred and
 * sixty thousand, and the sample count is reported alongside the figure either way.
 */
const CERTIFICATION_SAMPLES_PER_DIRECTION = 12;

function spanMidpointSamples(knots is array, degree is number) returns array
{
    const domain = knotDomain(knots, degree);
    var breaks = [domain.start];
    for (var index = degree; index < size(knots) - degree - 1; index += 1)
    {
        if (knots[index + 1] - knots[index] > 1e-10)
        {
            breaks = append(breaks, knots[index + 1]);
        }
    }

    const spanCount = size(breaks) - 1;
    if (spanCount < 1)
    {
        return [0.5 * (domain.start + domain.end)];
    }

    const sampleCount = min(spanCount, CERTIFICATION_SAMPLES_PER_DIRECTION);
    var samples = makeArray(sampleCount, domain.start);
    for (var sampleIndex = 0; sampleIndex < sampleCount; sampleIndex += 1)
    {
        // Walk the span list fractionally and take each visited span's midpoint, so the samples stay
        // spread over the whole domain rather than crowding into its first spans.
        const spanIndex = min(spanCount - 1, floor((sampleIndex + 0.5) * spanCount / sampleCount));
        samples[sampleIndex] = 0.5 * (breaks[spanIndex] + breaks[spanIndex + 1]);
    }
    return samples;
}

// ============================================================================================
// Laying the faces out relative to one another
// ============================================================================================

/**
 * Register every face onto its neighbour so the shell comes out as one flat pattern rather than a
 * pile of independently placed pieces.
 *
 * Each face was developed starting from its own base curve at its own arbitrary origin, so the
 * layouts arrive unrelated. The fix is a spanning tree over the face adjacency graph: walk it from
 * a root, and at each step sample the edge the child shares with its parent, carry those samples
 * into BOTH developed layouts, and rigidly move the child so the two agree along it.
 *
 * The tree is chosen preferring the LONGEST shared edge at each step, which is a stability choice
 * rather than an aesthetic one — a rotation fitted to two short edges' worth of samples is far more
 * sensitive to the trim tolerance than one fitted along a long edge, and the error compounds down
 * the tree.
 *
 * Edges NOT in the tree are measured afterwards and reported. They are the cycles in the shell, and
 * a cycle is exactly where a flat pattern can be forced to disagree with itself: unrolling a shape
 * that closes around a loop generally cannot be done without a gap somewhere, and where that gap
 * falls is a choice this feature does not get to make silently.
 */
function composeFaceLayouts(context is Context, definition is map, developments is array,
    warnings is box) returns map
{
    const faceCount = size(developments);
    const identity = { "cosine" : 1, "sine" : 0, "translation" : vector(0, 0) * meter, "angle" : 0 * radian };
    if (faceCount == 1)
    {
        return { "registrations" : [identity], "joins" : [], "cycles" : [], "componentCount" : 1 };
    }

    const adjacency = buildFaceAdjacency(context, developments);

    // A SPANNING FOREST, not a spanning tree. Faces that do not touch are not an error — selecting the
    // six flat faces of a filleted cube gives six groups of one, because the fillets keep them apart,
    // and that is an ordinary thing to ask for. Each group is registered internally and then the
    // groups are set down side by side, which is a result the user can look at and act on. Refusing
    // to build anything is not.
    var registrations = makeArray(faceCount, identity);
    var placed = makeArray(faceCount, false);
    var usedAdjacency = makeArray(size(adjacency), false);
    var componentOfFace = makeArray(faceCount, 0);
    var joins = [];
    var componentCount = 0;

    for (var seedIndex = 0; seedIndex < faceCount; seedIndex += 1)
    {
        if (placed[seedIndex])
        {
            continue;
        }
        placed[seedIndex] = true;
        componentOfFace[seedIndex] = componentCount;

        // Greedy: at each step take the longest shared edge reaching a face this group has not placed.
        // Longest first is a stability choice - a rotation fitted along a long edge is far less
        // sensitive to trim tolerance than one fitted across a short one, and the error compounds.
        var growing = true;
        while (growing)
        {
            growing = false;
            var bestAdjacencyIndex = -1;
            var bestLength = 0 * meter;
            for (var adjacencyIndex = 0; adjacencyIndex < size(adjacency); adjacencyIndex += 1)
            {
                const candidate = adjacency[adjacencyIndex];
                const reachesNew = (placed[candidate.firstIndex] && !placed[candidate.secondIndex]) ||
                    (placed[candidate.secondIndex] && !placed[candidate.firstIndex]);
                if (reachesNew && candidate.length > bestLength)
                {
                    bestLength = candidate.length;
                    bestAdjacencyIndex = adjacencyIndex;
                }
            }
            if (bestAdjacencyIndex == -1)
            {
                break; // this group is complete; any faces left belong to another one
            }

            const chosen = adjacency[bestAdjacencyIndex];
            usedAdjacency[bestAdjacencyIndex] = true;
            const parentIndex = placed[chosen.firstIndex] ? chosen.firstIndex : chosen.secondIndex;
            const childIndex = placed[chosen.firstIndex] ? chosen.secondIndex : chosen.firstIndex;

            const join = registerAcrossSharedEdge(context, chosen.edge, developments[parentIndex],
                developments[childIndex], registrations[parentIndex]);
            registrations[childIndex] = join.registration;
            placed[childIndex] = true;
            componentOfFace[childIndex] = componentCount;
            growing = true;
            joins = append(joins, {
                        "parentIndex" : parentIndex,
                        "childIndex" : childIndex,
                        "rootMeanSquareResidual" : join.rootMeanSquareResidual,
                        "maximumResidual" : join.maximumResidual,
                        "reflectedFitResidual" : join.reflectedFitResidual
                    });
        }
        componentCount += 1;
    }

    if (componentCount > 1)
    {
        registrations = spreadComponentsApart(context, developments, registrations, componentOfFace, componentCount);
    }

    // Whatever adjacency the tree did not use is a cycle. Measure it where it ended up.
    var cycles = [];
    for (var adjacencyIndex = 0; adjacencyIndex < size(adjacency); adjacencyIndex += 1)
    {
        if (usedAdjacency[adjacencyIndex])
        {
            continue;
        }
        const remaining = adjacency[adjacencyIndex];
        try
        {
            const mismatch = measureJoinMismatch(context, remaining.edge, developments[remaining.firstIndex],
                developments[remaining.secondIndex], registrations[remaining.firstIndex],
                registrations[remaining.secondIndex]);
            cycles = append(cycles, {
                        "firstIndex" : remaining.firstIndex,
                        "secondIndex" : remaining.secondIndex,
                        "maximumResidual" : mismatch
                    });
        }
        catch (cycleError)
        {
            // Measuring a cycle is diagnostic, never structural — the pattern is already built and
            // placed by this point. So a failure here downgrades to a warning rather than losing the
            // whole flatten, but it does NOT pass unmentioned: an unmeasurable cycle is exactly the
            // case where the user most needs to know a gap went unchecked.
            recordWarning(warnings, "The cycle-closing edge between face " ~ (remaining.firstIndex + 1) ~
                " and face " ~ (remaining.secondIndex + 1) ~ " could not be measured, so its gap is unreported: " ~
                cycleError);
        }
    }

    return { "registrations" : registrations, "joins" : joins, "cycles" : cycles,
            "componentCount" : componentCount };
}

/**
 * Move each disconnected group clear of the ones before it, so a selection that falls into several
 * pieces comes out as several patterns laid side by side instead of several patterns stacked on top
 * of one another.
 *
 * Laid out left to right along the layout's X axis with a gap, in the order the groups were found.
 * This is placement, not nesting: it does not try to pack them efficiently, only to make every piece
 * visible and separately usable. Packing is a different problem and wants a different feature.
 */
function spreadComponentsApart(context is Context, developments is array, registrations is array,
    componentOfFace is array, componentCount is number) returns array
{
    // Each group's extent in the layout, measured through the registrations it already has.
    var lowestX = makeArray(componentCount, undefined);
    var highestX = makeArray(componentCount, undefined);
    for (var faceIndex = 0; faceIndex < size(developments); faceIndex += 1)
    {
        const component = componentOfFace[faceIndex];
        for (var layoutPoint in layoutExtentPoints(context, developments[faceIndex]))
        {
            const placedPoint = applyRigidRegistration2d(registrations[faceIndex], layoutPoint);
            lowestX[component] = lowestX[component] == undefined ?
                placedPoint[0] : min(lowestX[component], placedPoint[0]);
            highestX[component] = highestX[component] == undefined ?
                placedPoint[0] : max(highestX[component], placedPoint[0]);
        }
    }

    // The gap scales with the widest group, so it reads the same on a bracket and on a hull plate.
    var widestGroup = 0 * meter;
    for (var component = 0; component < componentCount; component += 1)
    {
        if (lowestX[component] != undefined)
        {
            widestGroup = max(widestGroup, highestX[component] - lowestX[component]);
        }
    }
    const gap = max(widestGroup * COMPONENT_GAP_FRACTION, 1 * millimeter);

    var shiftOfComponent = makeArray(componentCount, 0 * meter);
    var nextFreeX = undefined;
    for (var component = 0; component < componentCount; component += 1)
    {
        if (lowestX[component] == undefined)
        {
            continue;
        }
        if (nextFreeX == undefined)
        {
            nextFreeX = highestX[component] + gap;
            continue; // the first group stays exactly where it developed
        }
        shiftOfComponent[component] = nextFreeX - lowestX[component];
        nextFreeX += (highestX[component] - lowestX[component]) + gap;
    }

    var shifted = makeArray(size(registrations), registrations[0]);
    for (var faceIndex = 0; faceIndex < size(registrations); faceIndex += 1)
    {
        var registration = registrations[faceIndex];
        registration.translation = registration.translation +
            vector(shiftOfComponent[componentOfFace[faceIndex]], 0 * meter);
        shifted[faceIndex] = registration;
    }
    return shifted;
}

/** How far apart disconnected groups sit, as a fraction of the widest group. Big enough to read as
    separate pieces, small enough that a dozen of them still fit on one screen. */
const COMPONENT_GAP_FRACTION = 0.15;

/** Every pair of selected faces that share at least one edge, with the total length of what they
    share — the weight the spanning tree is built on. */
function buildFaceAdjacency(context is Context, developments is array) returns array
{
    var faceEdges = makeArray(size(developments), 0);
    for (var faceIndex = 0; faceIndex < size(developments); faceIndex += 1)
    {
        faceEdges[faceIndex] = qAdjacent(developments[faceIndex].face, AdjacencyType.EDGE, EntityType.EDGE);
    }

    var adjacency = [];
    for (var firstIndex = 0; firstIndex < size(developments); firstIndex += 1)
    {
        for (var secondIndex = firstIndex + 1; secondIndex < size(developments); secondIndex += 1)
        {
            const shared = qIntersection([faceEdges[firstIndex], faceEdges[secondIndex]]);
            const sharedEdges = evaluateQuery(context, shared);
            if (size(sharedEdges) == 0)
            {
                continue;
            }
            // The LONGEST single shared edge, not the union of all of them: registration samples one
            // curve, and two faces meeting along two separate edges (an L-shaped seam) would
            // otherwise be sampled across a discontinuity.
            var longestEdge = sharedEdges[0];
            var longestLength = 0 * meter;
            for (var sharedEdge in sharedEdges)
            {
                const length = evLength(context, { "entities" : sharedEdge });
                if (length > longestLength)
                {
                    longestLength = length;
                    longestEdge = sharedEdge;
                }
            }
            adjacency = append(adjacency, {
                        "firstIndex" : firstIndex,
                        "secondIndex" : secondIndex,
                        "edge" : longestEdge,
                        "length" : longestLength
                    });
        }
    }
    return adjacency;
}

/** How many points along a shared edge the registration is fitted to. More than enough to average
    the trim tolerance down, few enough that the point inversions stay cheap; the fit is
    overdetermined from three, and everything past that is noise reduction. */
const SHARED_EDGE_SAMPLE_COUNT = 12;

/**
 * Move `child` so that it agrees with `parent` along the edge they share.
 *
 * The edge is sampled in SPACE, at equal arc length, and each sample is then located separately in
 * each face's own parameterization by Newton inversion. That per-face inversion is the step that
 * cannot be skipped and cannot be replaced by the kernel's own projection: the parameter has to be
 * in the same parameterization as the flat surface, which is the surface DEFINITION'S, and
 * evDistance answers in a normalized one.
 *
 * The parent's own registration is applied to its samples before fitting, so the child lands in the
 * layout's accumulated frame rather than in the parent's private one — which is what makes the
 * composition down a chain of faces work without a separate transform-multiplication pass.
 */
function registerAcrossSharedEdge(context is Context, edge is Query, parent is map, child is map,
    parentRegistration is map) returns map
{
    const samples = sampleEdgeInBothLayouts(context, edge, parent, child);
    var parentPoints = makeArray(size(samples.parentPoints), vector(0, 0) * meter);
    for (var index = 0; index < size(samples.parentPoints); index += 1)
    {
        parentPoints[index] = applyRigidRegistration2d(parentRegistration, samples.parentPoints[index]);
    }

    const registration = rigidRegistration2d(samples.childPoints, parentPoints);
    return {
            "registration" : registration,
            "rootMeanSquareResidual" : registration.rootMeanSquareResidual,
            "maximumResidual" : registration.maximumResidual,
            "reflectedFitResidual" : registration.reflectedFitResidual
        };
}

/** The largest disagreement between two ALREADY PLACED faces along an edge they share — the
    measurement for a cycle-closing edge, which by definition gets no registration of its own. */
function measureJoinMismatch(context is Context, edge is Query, firstFace is map, secondFace is map,
    firstRegistration is map, secondRegistration is map) returns ValueWithUnits
{
    const samples = sampleEdgeInBothLayouts(context, edge, firstFace, secondFace);
    var worst = 0 * meter;
    for (var index = 0; index < size(samples.parentPoints); index += 1)
    {
        worst = max(worst, norm(applyRigidRegistration2d(firstRegistration, samples.parentPoints[index]) -
                applyRigidRegistration2d(secondRegistration, samples.childPoints[index])));
    }
    return worst;
}

/**
 * One shared edge, sampled in space and carried into both faces' developed layouts.
 *
 * Sampled at equal ARC LENGTH along the edge (evEdgeTangentLines defaults to that
 * parameterization), so the correspondence between the two faces' sample lists is geometric rather
 * than an artifact of either one's parameterization. Both faces see the identical set of 3D points,
 * which is what makes the pairing by index correct.
 */
function sampleEdgeInBothLayouts(context is Context, edge is Query, firstFace is map, secondFace is map) returns map
{
    var parameters = makeArray(SHARED_EDGE_SAMPLE_COUNT, 0);
    for (var index = 0; index < SHARED_EDGE_SAMPLE_COUNT; index += 1)
    {
        parameters[index] = index / (SHARED_EDGE_SAMPLE_COUNT - 1);
    }
    const tangentLines = evEdgeTangentLines(context, {
                "edge" : edge,
                "parameters" : parameters,
                "arcLengthParameterization" : true
            });

    var spacePoints = makeArray(size(tangentLines), tangentLines[0].origin);
    for (var index = 0; index < size(tangentLines); index += 1)
    {
        spacePoints[index] = tangentLines[index].origin;
    }
    return {
            "parentPoints" : layoutPointsFor(firstFace, spacePoints),
            "childPoints" : layoutPointsFor(secondFace, spacePoints)
        };
}

/**
 * Where a run of points in space lands in one face's developed layout: invert each into that face's
 * parameterization, then evaluate the flat surface there. Pure arithmetic against definitions this
 * feature already holds — no kernel parameter is involved at any step.
 *
 * WARM STARTED down the list, which is both faster and more robust than seeding each inversion
 * independently. These points are consecutive samples along one edge, so the previous answer is an
 * excellent guess for the next, and Newton from a good seed converges in a handful of steps. The
 * grid scan runs only for the first point, and only as a fallback afterwards if a warm-started
 * inversion fails to converge — which is what keeps a refined surface's per-span seed grid from
 * being re-scanned a dozen times per edge for no gain.
 */
function layoutPointsFor(faceDevelopment is map, spacePoints is array) returns array
{
    // The two analytic layouts are closed-form and need nothing read, inverted or fitted. This is
    // where the tiering actually pays: registration and anchor placement ask the same question of
    // every face, and only a free-form face has to do any work to answer it.
    if (faceDevelopment.layoutKind == "plane")
    {
        var planarPoints = makeArray(size(spacePoints), vector(0, 0) * meter);
        for (var index = 0; index < size(spacePoints); index += 1)
        {
            const offset = spacePoints[index] - faceDevelopment.frameOrigin;
            planarPoints[index] = vector(dot(offset, faceDevelopment.frameX), dot(offset, faceDevelopment.frameY));
        }
        return planarPoints;
    }
    if (faceDevelopment.layoutKind == "ruled")
    {
        var ruledPoints = makeArray(size(spacePoints), vector(0, 0) * meter);
        for (var index = 0; index < size(spacePoints); index += 1)
        {
            ruledPoints[index] = unrollAnalyticPoint(faceDevelopment.analyticSurface,
                faceDevelopment.referenceAngle, faceDevelopment.layoutSign, spacePoints[index]);
        }
        return ruledPoints;
    }
    return freeFormPointsInLayout(faceDevelopment, spacePoints);
}

/** The free-form layout map: invert each point into the face's own parameterization, then read the
    fitted flat surface there. The only layout map that costs anything. */
function freeFormPointsInLayout(faceDevelopment is map, spacePoints is array) returns array
{
    // The COARSE surface, not the refined one: they are the same surface over the same
    // parameterization (refinement is exact insertion), so the parameter is identical and the search
    // is over a handful of spans instead of hundreds.
    const sourceSurface = faceDevelopment.coarseSurface;
    var layoutPoints = makeArray(size(spacePoints), vector(0, 0) * meter);
    var previous = undefined;
    for (var index = 0; index < size(spacePoints); index += 1)
    {
        var located = previous == undefined ?
            invertBSplineSurfacePointWithGridSeed(sourceSurface, spacePoints[index], 2) :
            invertBSplineSurfacePoint(sourceSurface, spacePoints[index], previous.uParameter, previous.vParameter);
        if (!located.converged)
        {
            located = invertBSplineSurfacePointWithGridSeed(sourceSurface, spacePoints[index], 3);
        }
        previous = located;
        const flatPoint = evaluateBSplineSurfacePoint(faceDevelopment.flatSurface, located.uParameter, located.vParameter);
        layoutPoints[index] = vector(flatPoint[0], flatPoint[1]);
    }
    return layoutPoints;
}

// ============================================================================================
// Placing the layout and building the geometry
// ============================================================================================

/**
 * Where the assembled 2D layout goes: a rotation and an offset that, applied after every face's own
 * registration, put the pattern on the target plane the way the user asked for.
 *
 * The anchor decides the offset. With an anchor vertex, that vertex's own developed position is
 * moved to the plane's origin, so the user's chosen reference point on the folded part is the
 * pattern's reference point on the flat one. Without it the layout's bounding-box centre is used,
 * which at least puts the pattern where the plane is rather than wherever the first face's base
 * curve happened to start.
 */
function resolvePlacement(context is Context, definition is map, developments is array, layout is map) returns map
{
    // A mate connector answers all three placement questions at once — where the pattern goes, which
    // way is up, and how it is turned — so it is used directly when one was picked. A plane or flat
    // face supplies the same information in the same shape from its own origin and X direction.
    //
    // Which one it is gets ASKED rather than discovered by letting an evaluator fail: a query filter
    // is the honest test, and reserving try/catch for real failures keeps a thrown error meaning
    // something went wrong rather than meaning the user picked the other allowed kind of thing.
    //
    // AND WITH NOTHING PICKED THE PATTERN LANDS ON TOP, rather than the feature refusing to run. A
    // flat pattern on the wrong plane is a thing the user can look at, move, and understand; a red
    // feature is not, and the placement is the one input where a sensible default obviously exists.
    // WORLD_COORD_SYSTEM is the Top plane's frame exactly.
    const frame = isQueryEmpty(context, definition.placement) ? WORLD_COORD_SYSTEM :
        (isQueryEmpty(context, qBodyType(definition.placement, BodyType.MATE_CONNECTOR)) ?
                planeToFrame(evPlane(context, { "face" : definition.placement })) :
                evMateConnector(context, { "mateConnector" : definition.placement }));

    return {
            "plane" : plane(frame),
            "coordinateSystem" : frame,
            "offset" : layoutBoundingBoxCentre(context, developments, layout)
        };
}

/** A plane as a coordinate system, so a plain plane pick and a mate connector pick reach the rest of
    the placement code in the same form. */
function planeToFrame(sourcePlane is Plane) returns CoordSystem
{
    return coordSystem(sourcePlane.origin, sourcePlane.x, sourcePlane.normal);
}

/**
 * The centre of the whole placed layout, used to sit the pattern on the placement frame.
 *
 * Where the points come from depends on the layout kind, because only a free-form face has a fitted
 * surface to read. A free-form face uses its control net, which bounds the surface it describes by
 * the convex hull property and costs nothing. An analytic face is sampled on the real face in ONE
 * batched kernel call and mapped through its closed-form layout — points outside the trimmed region
 * come back undefined and are dropped, so a heavily trimmed face is bounded by its own material
 * rather than by its parameter box.
 */
function layoutExtentPoints(context is Context, development is map) returns array
{
    if (development.layoutKind == "freeform")
    {
        var netPoints = [];
        for (var row in development.flatSurface.controlPoints)
        {
            for (var controlPoint in row)
            {
                netPoints = append(netPoints, vector(controlPoint[0], controlPoint[1]));
            }
        }
        return netPoints;
    }

    var parameters = [];
    for (var uStep = 0; uStep <= LAYOUT_EXTENT_SAMPLES; uStep += 1)
    {
        for (var vStep = 0; vStep <= LAYOUT_EXTENT_SAMPLES; vStep += 1)
        {
            parameters = append(parameters, vector(uStep / LAYOUT_EXTENT_SAMPLES, vStep / LAYOUT_EXTENT_SAMPLES));
        }
    }
    const tangentPlanes = evFaceTangentPlanes(context, {
                "face" : development.face,
                "parameters" : parameters,
                "returnUndefinedOutsideFace" : true
            });

    var spacePoints = [];
    for (var tangentPlane in tangentPlanes)
    {
        if (tangentPlane != undefined)
        {
            spacePoints = append(spacePoints, tangentPlane.origin);
        }
    }
    if (size(spacePoints) == 0)
    {
        spacePoints = [development.probe.origin]; // nothing landed inside the trim; centre on the probe
    }
    return layoutPointsFor(development, spacePoints);
}

/** How finely an analytic face is sampled to find its extent. One batched call either way, and the
    result only decides where the pattern sits, so a coarse grid is ample. */
const LAYOUT_EXTENT_SAMPLES = 6;

/** The centre of the whole placed layout's bounding box. */
function layoutBoundingBoxCentre(context is Context, developments is array, layout is map) returns Vector
{
    var minimum = undefined;
    var maximum = undefined;
    for (var faceIndex = 0; faceIndex < size(developments); faceIndex += 1)
    {
        for (var layoutPoint in layoutExtentPoints(context, developments[faceIndex]))
        {
            const placed = applyRigidRegistration2d(layout.registrations[faceIndex], layoutPoint);
            minimum = minimum == undefined ? placed : vector(min(minimum[0], placed[0]), min(minimum[1], placed[1]));
            maximum = maximum == undefined ? placed : vector(max(maximum[0], placed[0]), max(maximum[1], placed[1]));
        }
    }
    return 0.5 * (minimum + maximum);
}

/**
 * Apply a face's registration and the global placement to its flat surface's control points, in one
 * pass, producing the surface as it will actually be built.
 *
 * Baked into the control points rather than applied afterwards with opTransform. Both are correct,
 * and this one is one fewer operation in the feature tree, one fewer id, and — the reason that
 * matters — it keeps the emitted body's identity tied to the create rather than to a transform that
 * a later edit could reorder.
 */
function placeFlatSurface(flatSurface is map, registration is map, placement is map) returns map
{
    var placed = flatSurface;
    var controlPoints = makeArray(size(flatSurface.controlPoints), 0);
    for (var rowIndex = 0; rowIndex < size(flatSurface.controlPoints); rowIndex += 1)
    {
        var row = makeArray(size(flatSurface.controlPoints[0]), flatSurface.controlPoints[0][0]);
        for (var columnIndex = 0; columnIndex < size(flatSurface.controlPoints[0]); columnIndex += 1)
        {
            const controlPoint = flatSurface.controlPoints[rowIndex][columnIndex];
            const centred = applyRigidRegistration2d(registration, vector(controlPoint[0], controlPoint[1])) -
                placement.offset;
            row[columnIndex] = toWorld(placement.coordinateSystem, vector(centred[0], centred[1], 0 * meter));
        }
        controlPoints[rowIndex] = row;
    }
    placed.controlPoints = controlPoints;
    return placed;
}

/** A module surface definition as the kernel's BSplineSurface. The weights field is omitted
    entirely for a non-rational surface — bSplineSurface DERIVES isRational from whether weights
    were supplied, and a flat fit is always non-rational, interpolation through points being a
    polynomial construction with nothing to make rational. */
function kernelSurfaceFromDefinition(surface is map) returns BSplineSurface
{
    const isRational = surface.isRational == true && surface.weights != undefined;
    var kernelDefinition = {
            "uDegree" : surface.uDegree,
            "vDegree" : surface.vDegree,
            "isUPeriodic" : surface.isUPeriodic == true,
            "isVPeriodic" : surface.isVPeriodic == true,
            "controlPoints" : controlPointMatrix(surface.controlPoints),
            "uKnots" : surface.uKnots is KnotArray ? surface.uKnots : knotArray(surface.uKnots),
            "vKnots" : surface.vKnots is KnotArray ? surface.vKnots : knotArray(surface.vKnots)
        };
    if (isRational)
    {
        kernelDefinition.weights = matrix(surface.weights);
    }
    return bSplineSurface(kernelDefinition);
}

/**
 * Build one flattened face, holes and all.
 *
 * The hole route is editSurface.fs's emitTrimmedSurface recipe, ported rather than re-derived,
 * because the two dead ends it records were measured against the live kernel and cost real time:
 * outer and inner loops together in one boundaryBSplineCurves array is refused with
 * BSPLINESURFACE_BOUNDARY_NOT_SINGLE_CLOSED_LOOP, and splicing them into one closed loop with a
 * keyhole bridge is refused the same way in both orientations. There is no third door —
 * boundaryBSplineCurves is single-loop by contract and innerLoopBSplineCurves exists only as an
 * OUTPUT of evApproximateBSplineSurface.
 *
 * So the hole is made topologically after construction: build the outer sheet, build each hole's
 * own patch from its own loop, imprint the patch's EDGES onto the sheet with opSplitFace, delete
 * the patches, and delete the enclosed face with leaveOpen. Edges rather than bodies is the
 * distinction that keeps this out of boolean territory — the patches share their surface with the
 * target exactly, so intersecting them as bodies would be a coincident-surface intersection, while
 * their edges already lie ON the target face by construction and the imprint computes nothing.
 */
/**
 * `placedSurface` and `worldTransform` are deliberately UNTYPED, because each is present for exactly
 * one route and undefined for the other — a planar face has a transform and no fitted surface, and a
 * free-form face has a surface to place and no transform. Typing them `is map` rejects the planar
 * route at the call, which is the type system correctly objecting to a contract that says every face
 * carries both. Cylinders and cones are unwrapped by unwrapRuledFace and reach this function only when
 * rebuilt, and then they arrive as free-form developments.
 */
function emitFlattenedFace(context is Context, idGenerator is function, faceIndex is number,
    placedSurface, faceDevelopment is map, worldTransform, warnings is box) returns map
{
    // EXACT ROUTE — the development is a rigid motion, which is every planar face. Copy the face
    // and move it. The kernel's own analytic edges come along untouched, so a circular hole stays a
    // true circle with the true perimeter and the true area.
    if (worldTransform != undefined)
    {
        const extractId = idGenerator();
        opExtractSurface(context, extractId, { "faces" : faceDevelopment.face });
        const extractedBody = qCreatedBy(extractId, EntityType.BODY);
        opTransform(context, idGenerator(), { "bodies" : extractedBody, "transform" : worldTransform });
        return { "body" : extractedBody, "route" : "copied + moved (exact)" };
    }

    const kernelSurface = kernelSurfaceFromDefinition(placedSurface);

    if (size(faceDevelopment.innerLoops) == 0)
    {
        const untrimmedId = idGenerator();
        if (size(faceDevelopment.outerLoop) == 0)
        {
            opCreateBSplineSurface(context, untrimmedId, { "bSplineSurface" : kernelSurface });
        }
        else
        {
            opCreateBSplineSurface(context, untrimmedId, {
                        "bSplineSurface" : kernelSurface,
                        "boundaryBSplineCurves" : faceDevelopment.outerLoop
                    });
        }
        return { "body" : qCreatedBy(untrimmedId, EntityType.BODY), "route" : "rebuilt from approximation" };
    }

    const outerSheetId = idGenerator();
    opCreateBSplineSurface(context, outerSheetId, {
                "bSplineSurface" : kernelSurface,
                "boundaryBSplineCurves" : faceDevelopment.outerLoop
            });

    // Captured BEFORE the imprint: these edges stay attributed to the sheet's own creation, while
    // the imprinted ones will belong to the split. That difference is what identifies the hole.
    const outerBoundaryEdges = qCreatedBy(outerSheetId, EntityType.EDGE);
    const sheetBody = qCreatedBy(outerSheetId, EntityType.BODY);

    var patchBodies = [];
    for (var loopIndex = 0; loopIndex < size(faceDevelopment.innerLoops); loopIndex += 1)
    {
        const patchId = idGenerator();
        try
        {
            opCreateBSplineSurface(context, patchId, {
                        "bSplineSurface" : kernelSurface,
                        "boundaryBSplineCurves" : faceDevelopment.innerLoops[loopIndex]
                    });
            patchBodies = append(patchBodies, qCreatedBy(patchId, EntityType.BODY));
            opSplitFace(context, idGenerator(), {
                        "faceTargets" : qOwnedByBody(sheetBody, EntityType.FACE),
                        "edgeTools" : qCreatedBy(patchId, EntityType.EDGE)
                    });
        }
        catch (holeError)
        {
            recordWarning(warnings, "Face " ~ (faceIndex + 1) ~ ", hole " ~ (loopIndex + 1) ~
                " could not be imprinted: " ~ holeError);
        }
    }

    if (size(patchBodies) > 0)
    {
        opDeleteBodies(context, idGenerator(), { "entities" : qUnion(patchBodies) });
    }

    // The face to keep is the one still carrying the sheet's ORIGINAL outer boundary; everything
    // else is enclosed by an imprinted loop and is a hole. Topological, not a geometric guess — no
    // point-in-polygon and no area comparison, so it holds for a hole of any shape.
    const keptFace = qIntersection(qOwnedByBody(sheetBody, EntityType.FACE),
        qAdjacent(outerBoundaryEdges, AdjacencyType.EDGE, EntityType.FACE));
    const holeFaces = qSubtraction(qOwnedByBody(sheetBody, EntityType.FACE), keptFace);

    if (isQueryEmpty(context, holeFaces))
    {
        recordWarning(warnings, "Face " ~ (faceIndex + 1) ~ ": no enclosed face appeared after imprinting " ~
            "its inner loops, so no hole was made. The imprint likely did not split the face.");
        return { "body" : sheetBody, "route" : "rebuilt from approximation" };
    }
    try
    {
        opDeleteFace(context, idGenerator(), {
                    "deleteFaces" : holeFaces,
                    "includeFillet" : false,
                    "capVoid" : false,
                    "leaveOpen" : true
                });
    }
    catch (deleteError)
    {
        recordWarning(warnings, "Face " ~ (faceIndex + 1) ~ ": holes were imprinted but could not be " ~
            "opened: " ~ deleteError);
    }
    return { "body" : sheetBody, "route" : "rebuilt from approximation" };
}

// ============================================================================================
// Auditing what was actually built
// ============================================================================================

/**
 * Measure the emitted flat face against the face it came from — AREA and TOTAL EDGE LENGTH, both
 * read back out of the kernel from the geometry that actually exists.
 *
 * THIS IS THE NUMBER THAT DECIDES WHETHER THE RESULT IS USABLE, and it exists because the distortion
 * figure reported elsewhere cannot answer the question. That figure compares the source surface with
 * the fitted flat surface and is honest about exactly that: it certifies the MAP. It says nothing
 * about the trim, and the trim is where the manufacturing error lives — a flat pattern whose surface
 * is a perfect isometry can still be cut out along a boundary that is a tenth of a millimetre long,
 * and it will report zero distortion while doing it. That happened: a one inch hole came out 0.134 mm
 * long in perimeter against a 0.000% distortion report.
 *
 * Area and perimeter are the right two because they are what an isometry must preserve exactly and
 * what a cutting machine actually follows. They are also independent of every internal
 * representation choice, so this measurement cannot be fooled by the same mistake twice.
 */
function auditFlattenedFace(context is Context, sourceFace is Query, flatBody is Query) returns map
{
    try
    {
        const sourceArea = evArea(context, { "entities" : sourceFace });
        const sourcePerimeter = evLength(context, {
                    "entities" : qAdjacent(sourceFace, AdjacencyType.EDGE, EntityType.EDGE)
                });
        const flatArea = evArea(context, { "entities" : qOwnedByBody(flatBody, EntityType.FACE) });
        const flatPerimeter = evLength(context, { "entities" : qOwnedByBody(flatBody, EntityType.EDGE) });
        return {
                "measured" : true,
                "areaErrorFraction" : sourceArea == 0 * meter * meter ? 0 : (flatArea - sourceArea) / sourceArea,
                "perimeterError" : flatPerimeter - sourcePerimeter,
                "sourcePerimeter" : sourcePerimeter,
                "failureReason" : ""
            };
    }
    catch (auditError)
    {
        // Never fatal — the geometry is already built and the user can measure it by hand. But an
        // unmeasured face must not pass for a verified one, so the reason travels back with it and
        // the report says so out loud.
        return {
                "measured" : false,
                "areaErrorFraction" : 0,
                "perimeterError" : 0 * meter,
                "sourcePerimeter" : 0 * meter,
                "failureReason" : "" ~ auditError
            };
    }
}

// ============================================================================================
// Reporting
// ============================================================================================

/**
 * Everything that happens to a face's layout AFTER its development: its registration onto the rest of
 * the shell, then the whole layout's placement on the target frame. All rigid, so it composes into
 * one Transform and can be handed straight to opTransform or used to place opWrap's anchors.
 *
 * `transform2 * transform1` applies transform1 first, so this reads right to left: register onto the
 * shell, shift the layout's centre to the origin, then lift the XY plane onto the target frame.
 */
function layoutToWorldTransform(registration is map, placement is map) returns Transform
{
    const registrationTransform = transform(
        matrix([[registration.cosine, -registration.sine, 0],
                    [registration.sine, registration.cosine, 0],
                    [0, 0, 1]]),
        vector(registration.translation[0], registration.translation[1], 0 * meter));
    const centringTransform = transform(vector(-placement.offset[0], -placement.offset[1], 0 * meter));
    return toWorld(placement.coordinateSystem) * centringTransform * registrationTransform;
}

/**
 * The two anchored `WrapSurface`s that make `opWrap` unwrap this face into exactly the spot the
 * layout has reserved for it — or `undefined` if the anchor cannot be established.
 *
 * opWrap unwraps the REAL face, so a circular hole in a fillet stays a true circle and there is no
 * fit residue because there is no fit. What it needs from us is only where to put the result, and it
 * takes that entirely from the anchor point and direction on each surface.
 *
 * Everything here comes from the kernel probe and the closed-form unroll: the source anchor is a
 * point the kernel put exactly on the true face, the source direction is the RULING through that
 * point, and the destination pair is those two carried through the closed-form layout map and the
 * layout-to-world transform. No approximation of the surface is read and no flat surface is fitted.
 *
 * A ruling is the one direction on a cylinder or cone that is a straight line both on the face and in
 * the development, so a step along it unrolls to a step in exactly the matching direction, however
 * long the step. Any other direction curves on the face, and the chord of a curve points slightly
 * away from the chord of its unrolled image — on a cone, by enough to turn the result about its anchor.
 *
 * @returns {map} : { source, destination (the two WrapSurfaces), layoutToWorld (Transform) }, or
 *      undefined when the probe gives no usable anchor
 */
function buildWrapPlacement(context is Context, development is map, registration is map, placement is map)
{
    const probe = development.probe;
    const analyticSurface = development.analyticSurface;

    // A cylinder's rulings run along its axis; a cone's run through its apex, which is the origin of
    // its coordinate system.
    var rulingDirection = analyticSurface.coordSystem.zAxis;
    if (analyticSurface is Cone)
    {
        const fromApex = probe.origin - analyticSurface.coordSystem.origin;
        if (norm(fromApex) <= TOLERANCE.zeroLength * meter)
        {
            return undefined; // anchored on the apex itself, where no ruling has a direction
        }
        rulingDirection = normalize(fromApex);
    }

    // Any length works along a straight line; the probe's own spacing keeps the step at the face's
    // scale, and stepping away from a cone's apex keeps it on the cone.
    const stepLength = norm(probe.alongU - probe.origin) + norm(probe.alongV - probe.origin);
    if (stepLength <= TOLERANCE.zeroLength * meter)
    {
        return undefined;
    }
    const rulingPoint = probe.origin + stepLength * rulingDirection;

    const layoutPoints = layoutPointsFor(development, [probe.origin, rulingPoint]);
    const layoutStep = layoutPoints[1] - layoutPoints[0];
    if (norm(layoutStep) <= TOLERANCE.zeroLength * meter)
    {
        return undefined;
    }

    const layoutToWorld = layoutToWorldTransform(registration, placement);
    const layoutAnchor = vector(layoutPoints[0][0], layoutPoints[0][1], 0 * meter);
    const layoutTip = layoutAnchor + vector(layoutStep[0], layoutStep[1], 0 * meter);
    const destinationPoint = layoutToWorld * layoutAnchor;
    const destinationDirection = (layoutToWorld * layoutTip) - destinationPoint;
    if (norm(destinationDirection) <= TOLERANCE.zeroLength * meter)
    {
        return undefined;
    }

    return {
            "source" : makeWrapSurface(context, development.face, probe.origin, rulingDirection),
            "destination" : makeWrapPlane(placement.plane, destinationPoint, normalize(destinationDirection)),
            "layoutToWorld" : layoutToWorld
        };
}

/**
 * How far an opWrap result may sit from where the closed-form layout puts the same face's edges before
 * it counts as misplaced. Both are exact, so a correct unwrap agrees to kernel precision; ten microns is
 * far above that and far below any misplacement worth catching, since a face turned or flipped about
 * its anchor is out by millimetres.
 */
const UNWRAP_LANDING_TOLERANCE = 1e-5 * meter;

/** The route recorded for a face that could not be built by any route. */
const NOT_BUILT_ROUTE = "not built";

/**
 * Unwrap a cylindrical or conical face with opWrap onto the spot the layout reserved for it, and
 * confirm it landed there.
 *
 * THE LANDING CHECK is what makes this route trustworthy rather than merely exact. opWrap places its
 * result from one anchor point and one direction, and a successful call does not say the anchor was
 * read the way the layout assumed: a body flipped about the anchor line or turned about the anchor has
 * the same area and perimeter as a correct one, and the audit cannot tell them apart. So points on the
 * face's own edges are carried through the closed-form layout map, and every one must lie on the
 * unwrapped body. A body that misses is deleted and the face is reported back as declined.
 *
 * @returns {map} : { body (Query, or undefined when declined), route (string), reason (string, why it
 *      was declined) }
 */
function unwrapRuledFace(context is Context, idGenerator is function, development is map, registration is map,
    placement is map) returns map
{
    const wrapPlacement = buildWrapPlacement(context, development, registration, placement);
    if (wrapPlacement == undefined)
    {
        return { "body" : undefined, "route" : "", "reason" : "no unwrap anchor could be set on it" };
    }

    const wrapId = idGenerator();
    try
    {
        opWrap(context, wrapId, {
                    "wrapType" : WrapType.SIMPLE,
                    "entities" : development.face,
                    "source" : wrapPlacement.source,
                    "destination" : wrapPlacement.destination
                });
    }
    catch (wrapError)
    {
        return { "body" : undefined, "route" : "", "reason" : "opWrap could not unwrap it (" ~ wrapError ~ ")" };
    }
    const wrappedBody = qCreatedBy(wrapId, EntityType.BODY);
    if (isQueryEmpty(context, wrappedBody))
    {
        return { "body" : undefined, "route" : "", "reason" : "opWrap ran but produced no body" };
    }

    const landingError = unwrapLandingError(context, development, wrapPlacement.layoutToWorld, wrappedBody);
    if (landingError > UNWRAP_LANDING_TOLERANCE)
    {
        opDeleteBodies(context, idGenerator(), { "entities" : wrappedBody });
        return { "body" : undefined, "route" : "",
                "reason" : "opWrap's result landed up to " ~ formatMillimetres(landingError) ~
                    " away from where the layout places it" };
    }
    return { "body" : wrappedBody, "route" : "opWrap unwrap (exact)", "reason" : "" };
}

/** The farthest that any sampled point of the face's own edges, carried through the face's layout map
    and onto the target frame, sits from the unwrapped body. */
function unwrapLandingError(context is Context, development is map, layoutToWorld is Transform,
    wrappedBody is Query) returns ValueWithUnits
{
    const layoutPoints = layoutPointsFor(development, faceEdgeSamplePoints(context, development.face));
    var worst = 0 * meter;
    for (var layoutPoint in layoutPoints)
    {
        const worldPoint = layoutToWorld * vector(layoutPoint[0], layoutPoint[1], 0 * meter);
        worst = max(worst, evDistance(context, { "side0" : worldPoint, "side1" : wrappedBody }).distance);
    }
    return worst;
}

/**
 * Points on every edge of a face, three per edge at a quarter, a half and three quarters of its length.
 * They lie ON the face by construction, which a landing or alignment check needs and which interior
 * parameters of a trimmed face cannot promise.
 */
function faceEdgeSamplePoints(context is Context, face is Query) returns array
{
    const edges = evaluateQuery(context, qAdjacent(face, AdjacencyType.EDGE, EntityType.EDGE));
    var points = makeArray(3 * size(edges), vector(0, 0, 0) * meter);
    for (var edgeIndex = 0; edgeIndex < size(edges); edgeIndex += 1)
    {
        const tangentLines = evEdgeTangentLines(context, {
                    "edge" : edges[edgeIndex],
                    "parameters" : [0.25, 0.5, 0.75],
                    "arcLengthParameterization" : true
                });
        for (var sampleIndex = 0; sampleIndex < 3; sampleIndex += 1)
        {
            points[3 * edgeIndex + sampleIndex] = tangentLines[sampleIndex].origin;
        }
    }
    return points;
}

/**
 * Build a cylindrical or conical face the way a free-form face is built — read, developed, fitted —
 * after opWrap declined it, and fit that development into the spot the closed-form layout reserved
 * for the face, so nothing else in the shell moves.
 *
 * The two layouts are the same face developed twice from two arbitrary starts, so they differ by one
 * rigid motion. That motion is fitted from points on the face's edges carried into both, then
 * composed with the face's registration; the largest residual of that fit is how well the rebuilt face
 * sits in its slot, and the warning states it.
 *
 * @returns {map} : { body, route, reason, development }. `development` is the rebuilt face's, for the
 *      report, keeping the original surface kind. When the rebuild fails too, body and development are
 *      undefined and route is NOT_BUILT_ROUTE.
 */
function rebuildRuledFaceFromApproximation(context is Context, definition is map, idGenerator is function,
    faceIndex is number, development is map, registration is map, placement is map, reason is string,
    warnings is box) returns map
{
    try
    {
        var rebuilt = developFreeFormFace(context, definition, development.face, faceIndex, warnings,
            development.analyticSurface);
        const spacePoints = faceEdgeSamplePoints(context, development.face);
        const alignment = rigidRegistration2d(layoutPointsFor(rebuilt, spacePoints),
            layoutPointsFor(development, spacePoints));
        const placed = placeFlatSurface(rebuilt.flatSurface, composeRegistrations(registration, alignment), placement);
        const emitted = emitFlattenedFace(context, idGenerator, faceIndex, placed, rebuilt, undefined, warnings);
        recordWarning(warnings, "Face " ~ (faceIndex + 1) ~ ": " ~ reason ~ ", so it was rebuilt from the " ~
            "approximation instead. It sits in its place to within " ~ formatMillimetres(alignment.maximumResidual) ~
            " and carries the trim tolerance.");
        rebuilt.surfaceKind = development.surfaceKind;
        return { "body" : emitted.body, "route" : emitted.route, "reason" : "", "development" : rebuilt };
    }
    catch (rebuildError)
    {
        recordWarning(warnings, "Face " ~ (faceIndex + 1) ~ " was not flattened: " ~ reason ~ ", and rebuilding it " ~
            "from the approximation failed too (" ~ rebuildError ~ ").");
        return { "body" : undefined, "route" : NOT_BUILT_ROUTE, "reason" : reason, "development" : undefined };
    }
}

/** The registration that applies `inner` and then `outer`. Both are rigid, so the result is one rotation
    and one translation: outer(inner(p)) = R_outer R_inner p + outer(inner.translation). */
function composeRegistrations(outer is map, inner is map) returns map
{
    return {
            "cosine" : outer.cosine * inner.cosine - outer.sine * inner.sine,
            "sine" : outer.sine * inner.cosine + outer.cosine * inner.sine,
            "angle" : outer.angle + inner.angle,
            "translation" : applyRigidRegistration2d(outer, inner.translation)
        };
}

/** The audit entry of a face no route could build: nothing to measure, and the reason in its place. */
function notBuiltAudit(reason is string) returns map
{
    return {
            "measured" : false,
            "areaErrorFraction" : 0,
            "perimeterError" : 0 * meter,
            "sourcePerimeter" : 0 * meter,
            "failureReason" : reason
        };
}

/** Add one warning to the run's collection. Never reports it directly — see reportFlattenResult for
    why a status reported mid-run is a status the user never sees. */
function recordWarning(warnings is box, message is string)
{
    warnings[] = append(warnings[], message);
}

/**
 * Say what happened, in ONE message, in as few sentences as the result allows.
 *
 * ONE, because reportFeatureInfo attaches a STATUS to the feature id — each call REPLACES the last
 * rather than appending. Reporting several lines meant the user saw only the final one. Do not add a
 * second reportFeatureInfo to this path.
 *
 * AND ONLY WHAT IS TRUE OF THE DELIVERED GEOMETRY, which is the harder discipline and the one this
 * function got wrong for a while. The fitted flat surface is an INTERNAL SCAFFOLD: for a plane it is
 * used to work out where the face goes, and for a cylinder or cone to place the opWrap anchors. In
 * neither case does the emitted geometry come from it. So its stretch says nothing about the part —
 * reporting it alongside a verdict of "exact" is not merely noisy, it reads as a contradiction, and a
 * user is right to distrust a message that contradicts itself.
 *
 * The rule: a face's stretch is reported only when the face's GEOMETRY CAME FROM THE FIT, and only
 * when it exceeds what the user said was acceptable. Everything else is either exact or already
 * within the requested bound, and in both cases the number is noise.
 */
function reportFlattenResult(context is Context, id is Id, definition is map, developments is array, layout is map,
    audits is array, warnings is box)
{
    const faceCount = size(developments);
    const acceptableStretch = definition.acceptableStretch / 100;

    // ---- What was actually delivered. ----
    var worstBoundaryError = 0 * meter;
    var worstBoundaryFace = -1;
    var unmeasuredFaces = 0;
    var exactFaces = 0;
    var rebuiltFaces = 0;
    var notBuiltFaces = [];
    for (var faceIndex = 0; faceIndex < faceCount; faceIndex += 1)
    {
        const audit = audits[faceIndex];
        if (audit.route == NOT_BUILT_ROUTE)
        {
            notBuiltFaces = append(notBuiltFaces, faceIndex);
            continue;
        }
        if (audit.route == "rebuilt from approximation")
        {
            rebuiltFaces += 1;
        }
        if (!audit.measured)
        {
            unmeasuredFaces += 1;
            continue;
        }
        if (abs(audit.perimeterError) <= EXACT_BOUNDARY_TOLERANCE &&
            abs(audit.areaErrorFraction) <= EXACT_AREA_TOLERANCE)
        {
            exactFaces += 1;
        }
        if (worstBoundaryFace == -1 || abs(audit.perimeterError) > abs(worstBoundaryError))
        {
            worstBoundaryError = audit.perimeterError;
            worstBoundaryFace = faceIndex;
        }
    }

    // ---- Stretch, but only where it describes geometry the user is holding. ----
    var stretchedFaces = [];
    var worstStretch = 0;
    var worstStretchFace = -1;
    var anyStretchIsIntrinsic = false;
    for (var faceIndex = 0; faceIndex < faceCount; faceIndex += 1)
    {
        if (audits[faceIndex].route != "rebuilt from approximation")
        {
            continue; // the fit was scaffolding here; its residue never reached the geometry
        }
        const stretch = developments[faceIndex].distortion.stretch;
        if (stretch <= acceptableStretch)
        {
            continue; // within what was asked for, so there is nothing to say
        }
        stretchedFaces = append(stretchedFaces, faceIndex);
        if (stretch > worstStretch)
        {
            worstStretch = stretch;
            worstStretchFace = faceIndex;
        }
        if (!developments[faceIndex].developability.isDevelopable)
        {
            anyStretchIsIntrinsic = true;
        }
    }

    // ---- The headline: one sentence, and the good case is one sentence total. ----
    const builtFaces = faceCount - size(notBuiltFaces);
    var report = "";
    if (builtFaces == 0)
    {
        report = "No face could be flattened.";
    }
    else if (exactFaces == builtFaces)
    {
        report = "Flattened " ~ builtFaces ~ " face(s) exactly - no measurable change in outline, hole size or area.";
    }
    else
    {
        report = "Flattened " ~ builtFaces ~ " face(s): " ~ exactFaces ~ " exact, " ~
            (builtFaces - exactFaces - unmeasuredFaces) ~ " with an outline off by up to " ~
            formatMillimetres(worstBoundaryError) ~ " (worst is face " ~ (worstBoundaryFace + 1) ~ ", shown orange).";
        if (rebuiltFaces > 0)
        {
            report ~= " Free-form faces are rebuilt when flattened, which limits their cut path to ten times the " ~
                "Rebuild tolerance setting (" ~ formatMillimetres(10 * definition.approximationTolerance) ~
                " right now). Lower it if that matters.";
        }
    }

    // ---- Stretch, only if there is any worth mentioning. ----
    if (size(stretchedFaces) > 0)
    {
        report ~= " " ~ (size(stretchedFaces) == 1 ? "Face " ~ (worstStretchFace + 1) : size(stretchedFaces) ~
                " face(s), worst face " ~ (worstStretchFace + 1)) ~ " stretched up to " ~
            formatPercentage(worstStretch) ~ ", above the " ~ formatPercentage(acceptableStretch) ~ " you asked for. " ~
            (anyStretchIsIntrinsic ?
                "That shape cannot be flattened without stretching it, whatever method is used." :
                "Raise the Effort limit to reduce it.");
    }

    if (unmeasuredFaces > 0)
    {
        report ~= " " ~ unmeasuredFaces ~ " face(s) could not be checked, so nothing here verifies them.";
    }
    if (size(notBuiltFaces) > 0)
    {
        report ~= " " ~ size(notBuiltFaces) ~ " face(s) could not be flattened at all (shown red); the warnings " ~
            "say why.";
    }
    if (layout.componentCount > 1)
    {
        report ~= " The selection fell into " ~ layout.componentCount ~ " groups that do not touch, laid out side " ~
            "by side.";
    }

    // ---- Joins, only when they actually failed to meet. ----
    var worstJoin = 0 * meter;
    for (var join in layout.joins)
    {
        worstJoin = max(worstJoin, join.maximumResidual);
    }
    if (worstJoin > EXACT_BOUNDARY_TOLERANCE)
    {
        report ~= " Faces meet with gaps of up to " ~ formatMillimetres(worstJoin) ~ " where they join.";
    }
    if (size(layout.cycles) > 0)
    {
        var worstCycle = 0 * meter;
        for (var cycle in layout.cycles)
        {
            worstCycle = max(worstCycle, cycle.maximumResidual);
        }
        report ~= " This shape closes back on itself, so it cannot lie flat without a gap somewhere; the gap is " ~
            formatMillimetres(worstCycle) ~ ".";
    }

    // ---- Per face and per join, on request. ----
    if (definition.reportDetail != FlattenReportDetail.SUMMARY)
    {
        for (var faceIndex = 0; faceIndex < faceCount; faceIndex += 1)
        {
            report ~= "  |  FACE " ~ (faceIndex + 1) ~ ": " ~
                describeOneFace(developments[faceIndex], audits[faceIndex]);
        }
    }
    if (definition.reportDetail == FlattenReportDetail.PER_JOIN)
    {
        for (var join in layout.joins)
        {
            // A reflected fit that beats the real one means the two faces disagree in handedness,
            // which is an orientation problem upstream rather than something the fit can absorb.
            report ~= "  |  JOIN " ~ (join.parentIndex + 1) ~ "-" ~ (join.childIndex + 1) ~ ": gap " ~
                formatMillimetres(join.maximumResidual) ~
                (join.reflectedFitResidual * 10 < join.rootMeanSquareResidual ?
                    " (one of these two faces appears to be mirrored relative to the other)" : "");
        }
    }

    // POINT AT THE FACE THE NUMBERS NAME. An index is not an answer to "which face" on a real part.
    for (var notBuiltIndex in notBuiltFaces)
    {
        addDebugEntities(context, developments[notBuiltIndex].face, DebugColor.RED);
    }
    if (worstBoundaryFace >= 0 && exactFaces < builtFaces)
    {
        addDebugEntities(context, developments[worstBoundaryFace].face, DebugColor.ORANGE);
    }
    else if (worstStretchFace >= 0)
    {
        addDebugEntities(context, developments[worstStretchFace].face, DebugColor.ORANGE);
    }

    // Warnings ride in the same message and set its severity, so nothing that went wrong during the
    // run can be overwritten by the summary that follows it.
    for (var warning in warnings[])
    {
        report ~= "  |  " ~ warning;
    }
    if (size(warnings[]) > 0)
    {
        reportFeatureWarning(context, id, report);
        return;
    }
    reportFeatureInfo(context, id, report);
}

/**
 * How close a measured boundary or area has to be before the result is called exact rather than
 * given a number.
 *
 * A micron of boundary and a millionth of a percent of area are both far below anything a sheet
 * process can hold, and far above the rounding of two independent kernel measurements of the same
 * shape — so a face that clears them is exact in every sense the user cares about, and a face that
 * does not gets a figure instead of a reassurance.
 */
const EXACT_BOUNDARY_TOLERANCE = 1e-6 * meter;
const EXACT_AREA_TOLERANCE = 1e-8;

/** One face's entry in the detailed report. Plain language, because the detailed report is still read
    by someone deciding whether to trust the part rather than someone debugging the feature. */
function describeOneFace(development is map, audit is map) returns string
{
    if (audit.route == NOT_BUILT_ROUTE)
    {
        return "not flattened - " ~ audit.failureReason;
    }
    if (!audit.measured)
    {
        return "could not be checked - " ~ audit.failureReason;
    }
    const exact = abs(audit.perimeterError) <= EXACT_BOUNDARY_TOLERANCE &&
        abs(audit.areaErrorFraction) <= EXACT_AREA_TOLERANCE;
    return development.surfaceKind ~ ", " ~ audit.route ~ ". " ~
        (exact ? "Exact." : "Outline off by " ~ formatMillimetres(audit.perimeterError) ~ ", area off by " ~
            formatPercentage(audit.areaErrorFraction) ~ ".") ~
        (development.developability.isDevelopable ? "" : " This surface is curved in two directions, so it cannot " ~
            "be flattened without stretching.") ~
        (development.mirrored ? " Flipped over to match the face direction." : "");
}

/** A ratio departure as a percentage, to three decimals — enough to distinguish "exact" from
    "nearly exact" without printing a float's worth of noise. */
function formatPercentage(departure is number) returns string
{
    return toString(round(departure * 100000) / 1000) ~ "%";
}

/** A length in millimetres, to four decimals — a flat pattern's join mismatch is routinely a few
    microns, and rounding that to two decimals would print every one of them as zero. */
function formatMillimetres(length is ValueWithUnits) returns string
{
    return toString(round(length / millimeter * 10000) / 10000) ~ " mm";
}
