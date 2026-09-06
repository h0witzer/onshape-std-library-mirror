# Deskware: findings to send upstream

Defects found while porting the QuackWorks Deskware source to Onshape Part Studios, each one
measured rather than inferred. Most are in Deskware itself; two, in their own section near the end,
are in BOSL2 and would go to a different maintainer. The port reproduces the source exactly except where noted, so every
figure here comes from comparing an OpenSCAD render against a model built to the design intent,
face by face. Line numbers are `Deskware/Deskware_Main.scad` as of the checkout described in
[DESKWARE_PORT_SPEC.md](DESKWARE_PORT_SPEC.md).

Nothing here has been reported yet. Method and tooling: `partstudio-tools/README.md`.

## 1. `TopPlateTab` accepts an `anchor` it never uses (line 1617)

```scad
module TopPlateTab(height = 19, deleteTool = false, anchor=CENTER, spin=0, orient=UP){
    ...
    cuboid([...], chamfer=TopPlateTabChamfer, except=BOT)
```

`anchor` is declared and never passed to `cuboid`, so it is silently ignored and the cuboid is
always centred. Two things follow.

**The end plates ask for `anchor=BOT` and do not get it** (lines 922 and 939):

```scad
up(TabProtrusionHeight/2-0.01)
xcopies(spacing = TopPlateTabWidth+TabDistanceFromOutsideEdge*2)
     TopPlateTab(height = TabProtrusionHeight, deleteTool = true, anchor=BOT);
```

Being ignored is what makes this work. Honouring it would put the tool's base at z = 1.99 and the
pocket would be a sealed void inside the plate, never reaching the bottom face at all.

**The pocket is 0.075 mm shallow.** `up()` raises by half the NOMINAL tab height (4/2 = 2), but the
delete tool is `height + clearance` = 4.15 tall, so it sits `clearance/2` low. Measured from the
renders, for the same 4 mm tab:

| plate | pocket depth |
| --- | --- |
| core top plate (`topPlateBuilderPath`, line 989) | 4.140 |
| end top plates (lines 922, 939) | 4.065 |

Neither binds, but the intent was plainly 0.15 mm of clearance in both. Suggested fix: either
`up((TabProtrusionHeight + clearance)/2 - 0.01)`, or pass the anchor through to `cuboid` and drop
the `up()` to `up(-0.01)`.

## 2. The rounded top plate end is 4 mm too shallow (line 634)

```scad
TopPlateEndRoundNew(depth = Base_Plate_Depth, ...)      // mw_plate_5, the printed part
TopPlateEndRoundNew(depth = Top_Plate_Depth, ...)       // line 480, the assembly view
```

`Base_Plate_Depth` is 207 where `Top_Plate_Depth` is 211, so the rounded end as printed is 4 mm
shallower than the core plate it butts against. The squared end three lines below (638) uses
`Top_Plate_Depth`, so the two styles disagree. The assembly's value is the one that fits.

## 3. The baseplate's grid is not centred on the plate (`basePlateBuilderPath`)

The swept profile puts the plate 2 mm forward of the origin — its front lines up with the top
plate's front while its back stops `Top_Plate_Baseplate_Depth_Difference` short — but the grid
pocket and the openGrid inside it are centred on the ORIGIN:

```scad
tag("r1")
left(0.5)
attach(BOT, BOT, inside=true, shiftout=0.01)
    cuboid([Grid_Depth_mm, Grid_Width_mm, Tile_Thickness+0.02]){
```

Measured on the render, at every depth tried (196.5, 280.5) and every width (196, 280):

| | in front of the grid | behind the grid |
| --- | --- | --- |
| tray floor to pocket wall | 3.50 mm | **-0.50 mm** |

The pocket overhangs the tray's back edge by half a millimetre and bites into the base of the back
chamfer. Shifting the pocket and the grid by the same 2 mm the profile is shifted gives 1.5 mm at
both ends. This is the one place the Onshape port deliberately departs from the source: it centres
the grid by default, and carries a setting that reproduces the source's placement for comparison.

## 4. The assembled screw mount loses the connector's slot ridge

`DeskwareScrewMount.scad` rendered as an assembly drops the ridge inside the HOK connector's spring
slot, which the standalone connector has. It looks like a BOSL2 tag leaking between nested
`diff()`s. Worth 44 mm3 and, more to the point, the ridge is what the slot grips with.

## 5. `Drawer_Front_Chamfer` does nothing (line 784)

The customizer offers it under Drawers — "Chamfer (mm) of the drawer front" — and `DrawerFront`'s
first statement is

```
module DrawerFront(height_units, inside_width, anchor=CENTER, orient=UP, spin=0){
    Drawer_Front_Chamfer = 1;
```

which shadows it for the whole module. Both places the module uses the name — the slab's
`chamfer = Drawer_Front_Chamfer` and the inlay recess's inset from it — see the local 1. Rendered
at 1 mm and at 3 mm the drawer front is identical to the milligram: 27280.847 mm3 either way.

Deleting the local line makes the input live. The Onshape port takes it as a real input defaulting
to 1 mm, so it agrees with the render everywhere the render can be asked.

## 6. The drawer front's handle counterbore is attached outside the part (line 817)

`DrawerFront` cuts the printed handle's screw clearance twice. The first is a through hole and
works. The second builds the same stepped tool the `Drawer` module uses — a 0.5 mm plug of the
screw diameter with a 15 mm counterbore behind it — and attaches it with

```
tag("remove")
    xcopies(spacing = handleDovetail_DistanceBetweenCenters)
        attach(TOP, TOP, inside=false, shiftout=0.01)
```

`inside=false` puts a removal tool OUTSIDE the parent: flipped onto the slab's top face, the plug
sits from z = 3.51 to 4.01 and the counterbore from 4.00 to 7.00, where the slab ends at 3.50.
Nothing is removed. Measured, the printed-handle drawer front is exactly two clearance holes
lighter than the un-drilled slab — 266.3 mm3 against the 266.4 mm3 two 25-sided 6.997 mm holes
through 3.5 mm come to — with no trace of a counterbore.

Reading it as `inside=true` would sink a 15 mm counterbore 3 mm into a 3.5 mm slab, which is
probably not wanted either: the screw head already has its seat in the drawer box behind. The
likely fix is to delete the block. The Onshape port does not build it.

## 7. `DrawerHandleThread()` is never called, and passes a variable that does not exist (line 1720)

```
module DrawerHandleThread(){
    trapezoidal_threaded_rod(..., $slop=Slop);
}
```

`Slop` is defined nowhere — not in `Deskware_Main.scad`, not in BOSL2 — and nothing calls the
module. Rendering it produces `WARNING: Ignoring unknown variable "Slop"` and then succeeds,
because BOSL2's `get_slop()` falls back to its own default when `$slop` is undefined. So if the
module were ever wired up it would quietly thread to BOSL2's default clearance rather than to
Deskware's. `DrawerHandleScrewFemale()` next to it does the same job correctly with `$slop=0.075`.

## Findings in BOSL2, not Deskware

These two came out of porting `trapezoidal_threaded_rod`. They belong to
[BelfrySCAD/BOSL2](https://github.com/BelfrySCAD/BOSL2), not to QuackWorks, and would go to a
different maintainer. Line references are `skin.scad` and `threading.scad` as installed in the
user library folder.

### A. `lead_in_shape = "smooth"` starts at 77% depth, not 5% (`skin.scad`, `_leadin_ogive`)

```scad
_leadin_ogive = function (x,L)
     let( minscale = .05,
          r = (L^2 + (1-minscale^2))/2/(1-minscale),
          scale = sqrt(r^2-(L*(1-x))^2) - (r-1)
     )
```

The radius is chosen so that the arc drops from full depth to `minscale` across the lead-in. Solving
`sqrt(r^2 - L^2) - r + 1 = m` for `r` gives `(L^2 + (1-m)^2) / (2*(1-m))` — the numerator wants
`(1-minscale)^2`, and the code has `1-minscale^2`. At the default lead-in of one thread depth the
two differ enough to matter: with `L = 0.5` the intended radius is 0.6066 and the code's is 0.6566,
and the depth the curve actually reaches at the mouth is **0.769, not the 0.05 the other shapes
use**. So "smooth" is not a gentler version of the default lead-in; it is very nearly the abrupt
`"cut"` shape with a small rounding on it. Rendered at `$fn = 400`, `"smooth"` comes out 296.1187
mm3 against `"cut"`'s 296.2091 and the default's 295.9031 — it sits beside the abrupt one, not
between them.

Worth noting that no radius satisfies the intended equation here anyway: the drop cannot exceed `r`,
so reaching 0.05 needs `r >= 0.95` and `L >= 0.95`, and a lead-in of 0.5 cannot ogive that far
whatever the formula. A fix would have to clamp as well as correct the algebra.

### B. A tapered thread with `blunt_start = false` is not clipped to length (`threading.scad`)

```scad
    rmax = max(r1adj,r2adj)+pmax;
    ...
    if (!blunt_start1 && clip_bev1<=0)
        down(len/2) cuboid([2*rmax+1,2*rmax+1, -len1+1], anchor=TOP);
```

With `blunt_start = false` the thread is generated a pitch past each end (`len1 = -len/2 - pitch`)
and the over-run is cut away with a cuboid sized `2*rmax+1`. But `rmax` is the radius at the rod's
ENDS, and a tapered thread keeps tapering through the over-run: at `len1` the cone is a further
`pitch*|r1adj-r2adj|/len` out. Once that growth reaches the 0.5 mm of margin the `+1` allows, the
cuboid no longer clears the over-run and the difference degenerates — the part is left clipped to
the CUBOID instead, square in plan and a pitch too long at each end.

Measured, `trapezoidal_threaded_rod(d1=8, d2=6, l=6, pitch=3, internal=true, $slop=0.075,
blunt_start=false, $fn=400)` renders **9.300 x 9.300 x 9.001** — square, and 9 mm tall for a 6 mm
request. The same call at `d2=7` (half the taper) renders 8.259 x 8.223 x 6.002, correctly. A
`blunt_start=true` version of the failing case renders 8.300 x 8.300 x 6.000, also correctly,
because it generates no over-run to clip.

The internal case is where it bites, because an internal mask's teeth grow outward from `r1adj`
while `rmax` does not account for them; an external rod of the same taper clips correctly because
its teeth grow inward.

## Not defects, but worth knowing

- **A 1 mm rounding does nothing below a 6 mm chamfer.** `roof()` keeps offsetting inward and
  mitres when the arc runs out, so on the "Squared" end style the bottom face's corner is exactly
  square — measured 0.000 mm of pull-in. The rounding only shows on the vertical band above the
  chamfer. (Onshape's chamfer refuses this case outright, which is what made us measure it.)
- **The 0.01 mm shiftouts leave hairline faces in exported meshes.** They are harmless in OpenSCAD
  and correct practice for avoiding coincident faces, but they do show up in an STL as slivers, and
  they make the pockets and grooves 0.01 shallower than their design values throughout.
- **The end plates' corner rounding is applied before the tilt, so it comes out elliptical.** In
  `baseplateEndSquared`, `radius(radius)` rounds the rectangle and `rotate([0,-11,0])` tilts it
  afterwards, and `stretch()` then sweeps it straight down. Seen from above the corner is therefore
  an ellipse with semi-axes `radius*cos(11)` by `radius` — 0.92 mm flatter in x than the radius
  asks for, at the default Rounded_Square_Rounding of 50. Harmless, and 0.02 mm at the Squared
  style's radius of 1, but it means the plan rounding is not the number in the customizer.
- **"Screw Holes - Single" puts no hole in the drawer box.** `Drawer` cuts the pull's screw holes
  with `xcopies(spacing, n = DrawerPullHoleCount)`, which for the single option is one hole on the
  centre line, at half the drawer's height. The finger-pull notch has already taken that part of
  the front wall away — 50 mm wide, 20 mm deep, centred — so the hole removes nothing: rendered,
  the single-hole drawer is byte-for-byte the drawer with `DrawerPullHoleCount = 0`, and 25 faces
  lighter than the double. The drawer FRONT still gets its hole, and a screw passing through it has
  clearance in the notch rather than a wall to bear on, so this may well be intended; but the
  `Drawer_Pull_Height_Adjustement` input only starts to do anything once it moves the hole clear of
  the notch (about -10 mm at one slide unit; at two units the hole is below the notch already).
- **One shiftout has a consequence rather than just an artifact.** In `baseplateEndSquared` the top
  pocket carries `shiftout=0.01`, so the surface the top plate rests on finishes at z = 19.01, while
  the middle support block that exists to hold the top plate up is attached without one and finishes
  at 19.00. Measured on the render, the support is 0.01 mm clear of the plate it supports. Below any
  printer's resolution, so nothing to fix in a hurry, but it is the one place the fudge lands on a
  bearing surface rather than on a cosmetic one.
