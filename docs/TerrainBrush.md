# Terrain Brush: brush size, area selection and drag-to-sculpt

Status: **implemented 2026-12-01 (phases 1-5), not yet compiled or run in Unity** (see §14). Planned 2026-12-01. Checked the same day for use as an implementation brief: §3-§11 give exact APIs, algorithms and steps per phase. Written in the thread "Plan terrain brush expansion". It is meant to be handed to implementing sessions **one phase at a time**, in the order of §11. Each phase lists its files, its steps, its self-tests and a check in Unity. The decisions in §2 are spec calls made while writing; Kubos answered the open questions the same day (§12), and the text below includes the answers.

Read first: [VoxelTerrain.md](VoxelTerrain.md) §2 (columns and corners), §6 (editing, both brushes, the `GroundEditCheck` hook), §7 (water), §8 (object slots), §9 (toolbar sub bar) and §10 (RTS camera). Track refusals are described in [TrackBuilding.md](TrackBuilding.md) §7.

All code is in the `TerrainEditor` namespace under `Assets/Scripts`, in Assembly-CSharp (no asmdefs). Unity 6000.6, URP, **Input System only** for the in-game brush. The project has no Test Framework; automated checks go into a new *Tools > Voxel Terrain > Brush Self-Test* (same pattern as the Rail Self-Test).

**Commits:** only when Kubos asks. Commit messages never mention Claude and carry no Claude signature or co-author line.

---

## 0. What this pass adds

Kubos asked for two things (2026-12-01):

1. **A bigger edit area.** Today every edit changes exactly one face (or one edge, or one wall cube). The brush gets a **size** (1×1 up to 9×9 columns around the cursor) and, for large jobs such as a station yard, a **rectangle selection** of any size that can then be raised or lowered as one piece.
2. **New controls.** No more "left click adds, right click removes". Instead **press and hold the left mouse button on the terrain, then move the mouse up to raise or down to lower**, like a push-pull tool. The terrain follows the mouse live, one voxel step at a time, and is committed when the button is released.

Both apply to Ground and Water, in game first (`VoxelTerrainBrush`), then in the Scene view brush (`VoxelSceneBrush`) so the editor and the game feel the same.

Also in this pass: a **Level** modifier that flattens the area to the anchor height, cancel during a drag (right click or Esc), a step label at the cursor, one undo step per drag in the editor, and in-game undo (Ctrl+Z).

Out of scope (§13): smoothing/noise brushes, painting textures, a round brush with soft falloff (listed as a later phase), saving Play-mode edits.

---

## 1. Review of the current brush

What the code does today, and what has to change:

| # | Where | Finding | Fixed in |
|---|---|---|---|
| B1 | `VoxelTerrainBrush.TryGetPointer` | Reads only `wasPressedThisFrame` for left/right. No notion of a held button or a drag. | Phase 1 |
| B2 | `VoxelTerrain.TryAddVoxel` / `TryRemoveVoxel` | One column per call, one step per call, each call rebuilds the block (`RebuildAround`). A 9×9 area moved 5 steps would be 405 rebuilds. Area edits need a batch API that validates and commits many columns, then rebuilds each touched block **once**. | Phase 1 |
| B3 | `TryAddVoxel` on a wall | Adds the cube to the *neighbouring* column (the one in front of the wall). With push-pull, a Ground wall press grabs its own column (§2, "Walls"). `VoxelHit.column` of a wall hit is already the wall's own column. | Phase 1 |
| B4 | `TryAddVoxel` | Sets the column's water to 0 at once on any raise ("ground built in water replaces it for good"). During a live drag that would delete water the moment the mouse wobbles up one step. Water must only be lost when the drag is **committed**. | Phase 1 |
| B5 | `VoxelTerrainBrush.DrawOutline` | `MaxSegments = 6`, fixed arrays. An area outline needs a growing list (a 9×9 outline on rough ground is ~36 to 80 segments). | Phase 2 |
| B6 | `GroundEditCheck` | Refuses per column with one reason. Fine for one column; for an area the brush must decide what a partial refusal means (§2, "Refusals"). | Phase 2 |
| B7 | `VoxelRTSCamera` | Right drag pans **only while the brush is off**, because the brush used right click. Once the brush stops using right click, right-drag pan can be on all the time. Edge scrolling must pause during a drag, because dragging up naturally takes the cursor toward the top edge. | Phase 1 |
| B8 | `VoxelSceneBrush` | One `Undo.RecordObjects` per click. A drag must be **one** undo step, recorded once at the press. | Phase 4 |
| B9 | In game | No undo at all. With area edits, a mistake is much bigger. | Phase 5 |

What stays as it is: the raycast (`VoxelWorld.Raycast`, `VoxelHit`), the corner data model and the one-voxel-slope rule, the track hook, placeables following their slot pose on rebuild (`UpdatePlacedObjects`), the Ground / Water sub bar and keys 1 / 2, B to toggle.

---

## 2. Decisions

| Topic | Decision |
|---|---|
| Button | **Left button only** edits. Press on the terrain starts a **stroke**; moving the mouse up raises, down lowers; release commits. |
| Click without moving | Does nothing to the terrain (no direction is known). The label shows "Drag up to raise, down to lower" for a second. (Kubos, Q1.) |
| Right button | **Cancels** the stroke in progress (terrain snaps back to how it was at the press). When no stroke is running, right drag **pans the camera** (always, not only with the brush off). |
| Esc | Cancels a stroke in progress; otherwise switches the brush off as today. |
| Step measure | The vertical world axis through the anchor point is projected onto the screen; mouse travel along that screen direction is divided by the on-screen length of one voxel. So the surface **stays under the cursor**, whatever the zoom or tilt. Clamped to 12 to 80 pixels per step so it stays usable when looking straight down or zoomed far out (§4.2). |
| Relative vs level | Default **Relative**: every column in the area moves by the same Δ, bumps and slopes kept. Holding **Ctrl at the press** gives **Level**: every column is set to the anchor column's height + Δ, so the area becomes one flat plateau (with Δ = 0 at the press, it flattens at once). Bumps kept by default (Kubos, Q3). |
| Brush size | Square, **1×1 to 9×9**, odd sizes only (1, 3, 5, 7, 9) so the hovered column is the centre. Chosen by hand with **minus and plus icons on the toolbar's second row** (Kubos, Q2), and keys **[** and **]**. No automatic growing of the area. Remembered in `PlayerPrefs`. |
| Rectangle selection | **Shift + left drag** over the terrain draws a rectangle of columns (up to 64×64). It stays selected (yellow outline) until Esc, or a Shift-drag elsewhere. Pressing (without Shift) on a column inside it starts a stroke on the whole rectangle; pressing outside it clears it and works with the normal brush. |
| Edges and slopes | With size 1 the edge selection stays: a stroke on an edge raises or lowers that edge step by step (repeated `RaiseEdge` / `LowerEdge`), so one step makes a slope and more steps lift the column with the slope on top. With size > 1 or a rectangle, only whole faces are picked (edges are ignored) and corners move by Δ. Slope tools for areas are §11 phase 6. |
| Walls | Pressing on a wall grabs **the column the wall belongs to** (the higher one), as if its top had been pressed. Pull down to cut the cliff, pull up to grow it. The old "click a wall to build a cube in front of it" is replaced by pressing the lower column's top face. Size and rectangle work the same, centred on that column. |
| Empty ground | Pressing an empty column (ground hit) starts at height 0; pulling up builds it. |
| Limits | Each corner is clamped to 0 and Max Height. A column that hits the limit stops there; the rest of the area keeps moving. |
| Refusals (track) | **Per column**: a column the track hook refuses at the current Δ is put back to how it was **at the press** and drawn with a red cross; the rest of the area moves (Kubos, Q4). The label shows the reason and the count, e.g. "Track in the way (3)". |
| Water and ground | During the drag the terrain is recomputed from the **snapshot taken at the press** every time Δ changes, so dragging up and back down returns the water untouched. Only at **release** does the old rule apply, unchanged: a column that had water and whose ground was raised (any corner higher than at the press) loses its water for good, as `TryAddVoxel` does today. |
| Water mode | Same stroke, blue outline. Δ moves the **water level** of every column in the area (exact rule in §3.5). A wall pressed in Water mode targets the column **in front of** the wall (where water can go), as today. Shift + drag stays the rectangle selection; the editor's flood / drain move to keys F / G (§8). |
| Live vs ghost preview | **Live**: the real terrain is changed while dragging (`SetSteps` runs at most once per frame and only when Δ changes), so trees, bridges and water all show the true result. |
| Undo | Editor: one undo step per stroke, recorded at the release (§7). Game: **Ctrl+Z** undoes the last stroke (20 kept), **Ctrl+Y** redoes. An undo is itself checked by the track hook (track laid since then can refuse it). |
| Cursor | The cursor stays visible (Kubos, Q5) and becomes an **up/down arrow** while the brush is over the terrain and during a stroke. This is the first user of a small custom cursor system that the Track tool and others will use later (§5.4). |
| Other tools | Unchanged. The Track tool keeps left click place / right click remove. Only the terrain brush moves to drag. |

---

## 3. Core: batch edits and the stroke

### 3.1 Batch edit API on `VoxelTerrain` (new partial file `Terrain/VoxelTerrain.Batch.cs`)

```csharp
public struct ColumnEdit
{
    public int x, z;                 // local column of this block
    public int c0, c1, c2, c3;       // the 4 corner heights (corner order as in VoxelTerrain)
    public int water;                // water level, 0 = none
}

public enum ColumnEditResult { Unchanged, Changed, Refused }

/// Reads a column into a ColumnEdit.
public ColumnEdit ReadColumn(int x, int z);

/// Writes one column without rebuilding. If the corners and water equal the current ones: Unchanged.
/// If check is true, asks GroundEditCheck first; a refusal sets LastEditRefusal and returns Refused (nothing written).
/// Otherwise writes with SetCorner x4 and SetWater and returns Changed.
public ColumnEditResult ApplyColumn(in ColumnEdit e, bool check);

/// Adds this block, plus each neighbour block whose shared border (x, z) lies on, to the set.
/// Same rule as RebuildAround (x == 0 -> neighbourNegX, x == sizeX - 1 -> neighbourPosX, same for z).
public void AddRebuildSet(int x, int z, HashSet<VoxelTerrain> set);

/// Calls Rebuild() once on every block in the set, then clears the set.
public static void RebuildAll(HashSet<VoxelTerrain> set);
```

`ApplyColumn` reuses the private helpers already in `VoxelTerrain.cs`: compare like `Commit` does, call `GroundEditCheck?.Invoke(this, x, z, corners, water)` directly (do not use `EditAllowed`, which does not clear `LastEditRefusal` on success; set `LastEditRefusal = reason` only on refusal). Make `RaiseTo`, `LowerTo`, `RaiseEdge`, `LowerEdge` `internal static` so the stroke can call them. `TryAddVoxel` / `TryRemoveVoxel` stay as they are (API and old self-tests).

### 3.2 Resolving world columns (`Terrain/VoxelColumns.cs`, new static class)

Every brush list holds **world columns** (`Vector2Int`). A hit's `column` is local to the block that was hit, so convert with `hitBlock.ColumnOrigin + hit.column`.

```csharp
public static class VoxelColumns
{
    /// world != null: world.BlockAtColumn(column, out lx, out lz).
    /// else: terrain.InBounds(column.x, column.y) ? terrain : null (ColumnOrigin of a standalone terrain is (0, 0)).
    public static VoxelTerrain Resolve(VoxelWorld world, VoxelTerrain terrain, Vector2Int column, out int lx, out int lz);
}
```

### 3.3 The stroke (`Terrain/VoxelBrushStroke.cs`, new, plain C# class)

```csharp
public sealed class VoxelBrushStroke
{
    public enum Kind { Ground, Water }
    public enum Shape { Relative, Level }

    // Begin snapshots every column in `columns` (world columns; ones that don't resolve are dropped),
    // stores the anchor and, for Shape.Level, applies Δ = 0 at once (the area flattens on the press).
    public static VoxelBrushStroke Begin(VoxelWorld world, VoxelTerrain terrain,
        VoxelHit hit, VoxelTerrain hitBlock, IReadOnlyList<Vector2Int> columns, Kind kind, Shape shape);

    public int Steps { get; }                         // current Δ
    public IReadOnlyList<Vector2Int> Columns { get; } // the resolved world columns, same order as the snapshot
    public bool IsRefused(int index);                 // after the last SetSteps
    public int RefusedCount { get; }
    public string RefusalReason { get; }              // last LastEditRefusal seen, or null
    public Vector3 AnchorWorld { get; }               // hit.point at the press
    public Vector2Int AnchorColumn { get; }           // world column the stroke is centred on
    public bool EdgeMode { get; }                     // see below
    public int AnchorHeight { get; }                  // Level reference (see 3.4 / 3.5)

    public void SetSteps(int n);                      // no-op when n == Steps (except the first call for Level)
    public VoxelBrushRecord Commit();                 // null when nothing changed
    public void Cancel();
}

public sealed class VoxelBrushRecord              // one committed stroke, used by undo (§7)
{
    public List<VoxelTerrain> blocks = new();
    public List<ColumnEdit> before = new(), after = new();   // same index = same column; blocks[i] owns it
}
```

**Begin details**

- `EdgeMode = kind == Ground && columns.Count == 1 && hit.isTop && hit.IsEdge`. In every other case the edge of the hit is ignored.
- `AnchorColumn` is the centre column the brush computed (§4.3), not necessarily `hit.column`.
- Snapshot: for each column, `Resolve`, then `block.ReadColumn(lx, lz)`. Keep parallel arrays `blocks[]`, `baseline[]`, `refused[]`.
- `AnchorHeight`: Ground: the anchor column's snapshot **max** corner (0 for an empty column). Water: the anchor column's snapshot water if it is wet (`water > min corner`), else its **min** corner.

**SetSteps(n)**

```
var rebuild = new HashSet<VoxelTerrain>();
RefusalReason = null;
for i in columns:
    ColumnEdit target = Target(i, n);                    // §3.4 / §3.5
    var r = blocks[i].ApplyColumn(target, check: true);
    if (r == Refused) {
        RefusalReason = VoxelTerrain.LastEditRefusal;
        r = blocks[i].ApplyColumn(baseline[i], check: false);   // back to the press state
        refused[i] = true;
    } else refused[i] = false;
    if (r == Changed) blocks[i].AddRebuildSet(baseline[i].x, baseline[i].z, rebuild);
Steps = n;
VoxelTerrain.RebuildAll(rebuild);
```

**Commit()**

1. Ground only: for each column that is not refused, had water at the press (`baseline.water > 0`) and now has any corner higher than its baseline corner, apply the current corners with `water = 0` (`check: true`; if refused, keep the water). Rebuild the touched blocks.
2. Build a `VoxelBrushRecord` from every column whose current state differs from its baseline (`ReadColumn` vs baseline). Return null if there are none.

**Cancel()**: `ApplyColumn(baseline[i], check: false)` for every column, rebuild what changed.

### 3.4 Ground target of one column

Let `b` be the snapshot (`c[0..3]`, `water`), `n` the Δ, `max = block.MaxHeight`. The water in the target is always `b.water` (removal only happens in `Commit`). If `n == 0` and Shape is Relative, the target is `b`.

| Case | Target corners |
|---|---|
| `EdgeMode` | Start from `c`; call `RaiseEdge(c, hit.edge, max)` `n` times (n > 0) or `LowerEdge(c, hit.edge)` `-n` times; stop early when it returns false. Ctrl is ignored. |
| Shape Level | Every corner = `clamp(AnchorHeight + n, 0, max)`. |
| Relative, 1 column | Apply `StepFace(c, up)` `abs(n)` times, stopping when it returns false. `StepFace` up: `RaiseTo(c, flat ? top + 1 : top, max)`; down: `LowerTo(c, flat ? min - 1 : min)`, where `top`/`min` are the current max/min corner and `flat = top == min`. This is exactly the old left/right click, so a ±1 stroke equals one old click. |
| Relative, area (2+ columns) | Every corner `c[i] = clamp(c[i] + n, 0, max)`. Slopes and bumps are kept. |

### 3.5 Water target of one column

Corners stay `b.c`. Let `min`/`top` be the snapshot's min/max corner and `wet = b.water > min`.

- Relative: `base = wet ? b.water : min`; `level = min(base + n, max)`.
- Level: `level = min(AnchorHeight + n, max)` for every column.
- Then: `water = level > min ? level : 0`.

Examples: dry flat top at 2, n = +1 gives water 3 (one voxel of water, as the old click). Dry slope 2/3, n = +1 gives 3 (slope filled to its top, as the old click). A lake at 5 over ground 2, n = −3 gives 2, which is ≤ min, so 0 (dry).

### 3.6 From mouse movement to steps (pure function, in `VoxelBrushStroke`)

```csharp
/// pointer, pressPointer: screen (or GUI) positions. anchorNow / anchorUpNow: the anchor and the anchor + one voxel up,
/// projected this frame. pressOffset = pressPointer - anchorAtPress (projected at the press).
public static int StepsFromPointer(Vector2 pointer, Vector2 pressOffset, Vector2 anchorNow, Vector2 anchorUpNow,
                                   int currentSteps, float minPixels = 12f, float maxPixels = 80f)
{
    Vector2 axis = anchorUpNow - anchorNow;
    Vector2 dir = axis.magnitude < 1f ? Vector2.up : axis.normalized;   // in GUI space the brush passes Vector2.down instead
    float pixelsPerStep = Mathf.Clamp(axis.magnitude, minPixels, maxPixels);
    float travel = Vector2.Dot(pointer - (anchorNow + pressOffset), dir);
    float raw = travel / pixelsPerStep;
    return Mathf.Abs(raw - currentSteps) >= 0.8f ? Mathf.RoundToInt(raw) : currentSteps;   // hysteresis
}
```

In game: `anchorNow = cam.WorldToScreenPoint(AnchorWorld)`, `anchorUpNow = cam.WorldToScreenPoint(AnchorWorld + Vector3.up * voxelSize)` (drop z). In the Scene view: `HandleUtility.WorldToGUIPoint` for both, and the fallback direction is `Vector2.down` (GUI y grows downward); add a `fallbackDir` parameter for that. Because the anchor is re-projected every frame, keyboard pan and Q/E during a drag stay correct.

Example: at the default view one voxel is about 25 px on a 1080p screen, so pulling up 100 px gives +4.

---

## 4. In-game brush (`VoxelTerrainBrush`)

### 4.1 New fields and properties

```csharp
[SerializeField, Range(1, 9)] int brushSize = 1;           // odd; loaded from PlayerPrefs "VoxelTerrainBrush.Size"
[SerializeField] Color selectionColor = new Color(1f, 0.85f, 0.1f, 1f);
[SerializeField] Texture2D upDownCursor;                    // OnValidate loads UpDownCursorPath if empty
[SerializeField] Sprite minusIcon, plusIcon;                // OnValidate loads MinusIconPath / PlusIconPath
public const string UpDownCursorPath = "Assets/Textures/Cursors/Cursor_UpDown.png";
public const string MinusIconPath = "Assets/Textures/Icons/Icon_Minus.png";
public const string PlusIconPath  = "Assets/Textures/Icons/Icon_Plus.png";
const string SizeMinusId = "brush_size_minus", SizePlusId = "brush_size_plus";

VoxelBrushStroke stroke;           // non-null while a stroke runs
Vector2 pressOffset;
bool selecting; Vector2Int selectA, selectB; bool hasSelection;   // phase 3
public bool StrokeActive => stroke != null;
public bool Selecting => selecting;
public bool SuppressRightDrag { get; private set; }   // true from a cancelling right press until the right button is released
public int BrushSize { get; set; }                     // clamps to 1..9 odd, saves PlayerPrefs, refreshes the sub bar
```

### 4.2 `Update()` order

```
if TogglePressed: BrushActive = !brushActive          (BrushActive = false also calls CancelStroke())
if !brushActive: RTSCursors.Clear(this); return
digits 1/2 -> Mode (ignored while a stroke runs)
[ / ] -> BrushSize -= 2 / += 2 (ignored while a stroke runs)
Mouse m = Mouse.current; Keyboard kb = Keyboard.current
if (SuppressRightDrag && !m.rightButton.isPressed) SuppressRightDrag = false

if stroke != null:
    if m.rightButton.wasPressedThisFrame || RTSTools.EscapePressed:
        CancelStroke(); SuppressRightDrag = m.rightButton.isPressed; RTSTools.UseEscape(); return
    if m.leftButton.wasReleasedThisFrame || !m.leftButton.isPressed:
        record = stroke.Commit(); history.Push(record) (phase 5); stroke = null; return
    n = VoxelBrushStroke.StepsFromPointer(...)        // §3.6
    if n != stroke.Steps: stroke.SetSteps(n)
    RTSCursors.Set(this, upDownCursor, hotspot centre); DrawStroke(cam); return

// idle
if pointer over UI (blockedByUI): RTSCursors.Clear(this); return
raycast -> hover, hoverBlock; if none: RTSCursors.Clear(this); return
RTSCursors.Set(this, upDownCursor, centre)
if m.leftButton.wasPressedThisFrame:
    (phase 3: if Shift held -> start selecting; return)
    footprint = VoxelBrushFootprint.Square(centre, BrushSize)  (phase 3: or the selection if centre is inside it)
    shape = kb.ctrlKey.isPressed ? Level : Relative
    stroke = VoxelBrushStroke.Begin(world, terrain, hover, hoverBlock, footprint, kind, shape)
    pressOffset = pointer - projected(stroke.AnchorWorld)
DrawHover(cam)
```

`CancelStroke()`: `stroke?.Cancel(); stroke = null;`. Also call it from `OnDisable`, from `BrushActive = false` (which `RTSTools.Activate` uses when another tool switches on), and from `OnApplicationFocus(false)`.

Esc with no stroke: phase 3 clears a selection first (`RTSTools.UseEscape()`); otherwise the existing `RTSTools` router switches the brush off as today.

### 4.3 Centre column of the footprint

```
VoxelTerrain b = hoverBlock; Vector2Int col = b.ColumnOrigin + hover.column;
if (mode == Water && !hover.isTop && !hover.isGround && !hover.isWater) col += new Vector2Int(hover.normal.x, hover.normal.z);
```

### 4.4 Keys

| Input | Does |
|---|---|
| Left press + drag up / down | Raise / lower the brush area (or the selection if pressed inside it, phase 3). |
| Ctrl held at the press | Level for this stroke. |
| Shift + left drag | Rectangle selection (phase 3). |
| Right press or Esc during a stroke | Cancel. |
| Right drag (no stroke) | Pan the camera. |
| [ / ] or the minus / plus icons | Brush size down / up (1, 3, 5, 7, 9). |
| 1 / 2 | Ground / Water. |
| Ctrl+Z / Ctrl+Y | Undo / redo (phase 5). |
| B | Brush on / off. |

### 4.5 Camera (`VoxelRTSCamera`)

- Line 133 becomes `bool dragPan = (middleHeld && fast) || (rightHeld && !(brushOn && (brush.StrokeActive || brush.SuppressRightDrag)));`
- Line 138 adds `&& !(brushOn && (brush.StrokeActive || brush.Selecting))` to the edge-scroll condition.
- Update the class summary comment and VoxelTerrain.md §10 (the "only while the terrain brush is off" note goes).

---

## 5. Drawing

### 5.1 Segment list

Replace the fixed arrays (`MaxSegments`, `lineVerts`, `lineColors`) with `List<Vector3> verts`, `List<Color> colors`, `List<int> tris` that are cleared each frame. `AddSegment(p0, p1, width, color, camPos)` appends 4 verts and 6 indices (same maths as today). Use `lineMesh.SetVertices(verts)`, `SetColors(colors)`, `SetTriangles(tris, 0)`; set `lineMesh.indexFormat = UInt32` once. Rendering stays `Graphics.RenderMesh`, built each frame.

### 5.2 What is drawn

| State | Drawn |
|---|---|
| Hover, size 1 | Exactly today's `DrawOutline` (face loop, or edge + faint face + tick; water outline in Water mode). |
| Hover, size > 1 | `VoxelBrushFootprint.Outline` of the square (§5.3): outer segments in the mode colour (red / blue), width `lineWidth`; inner grid in the same colour at alpha 0.25, width `lineWidth * 0.5`. |
| Hover inside a selection (phase 3) | The selection's outline in `selectionColor`, inner grid off. |
| Stroke, 1 column | `GetSelectionOutline` (or `GetWaterOutline` in Water mode) on a hit built for the stroke column: `isTop = true, isGround = false, isWater = block.HasWater(x, z)` (Water only), `edge = EdgeMode ? hit.edge : -1`. This reads the live corners, so it follows the surface. Do **not** reuse a wall hit (its `quad` is stale after a rebuild). |
| Stroke, area | `Outline` of `stroke.Columns` (it reads live corners). |
| Stroke, refused columns | Two red diagonals across the top of each refused column (corners 0-2 and 1-3), `highlightColor`. |
| Stroke, guide | A segment from `AnchorWorld` to `AnchorWorld + Vector3.up * Steps * voxelSize`, plus a tick every voxel: a segment of 0.3 voxel along `cam.transform.right`, centred on the line. |
| Selecting (phase 3) | `Outline` of `VoxelBrushFootprint.Rect(selectA, hovered)` in `selectionColor`. |

### 5.3 `VoxelBrushFootprint` (`Terrain/VoxelBrushFootprint.cs`, new static class)

```csharp
public static List<Vector2Int> Square(VoxelWorld w, VoxelTerrain t, Vector2Int centre, int size);
    // all columns centre ± size/2 that Resolve; row-major from (minX, minZ)
public static List<Vector2Int> Rect(VoxelWorld w, VoxelTerrain t, Vector2Int a, Vector2Int b, int maxSide = 64);
    // the box between a and b, each side clamped to maxSide (extending from a toward b), resolved columns only
public static void Outline(VoxelWorld w, VoxelTerrain t, IReadOnlyList<Vector2Int> columns,
                           List<(Vector3 a, Vector3 b)> outer, List<(Vector3 a, Vector3 b)> inner);
```

`Outline` algorithm:

1. Put the columns in a `HashSet<Vector2Int>`.
2. For each column and each edge e (0 = −Z, 1 = +X, 2 = +Z, 3 = −X; neighbour offsets (0,−1), (1,0), (0,1), (−1,0)): the segment is `CornerWorld(lx, lz, e)` → `CornerWorld(lx, lz, (e + 1) % 4)`. If the neighbour column is **not** in the set, add it to `outer`. If it is in the set and e is 1 or 2 (so each inner edge is drawn once), add it to `inner`.
3. Vertical joins: group the `outer` endpoints by their grid XZ (round `x / voxelSize`, `z / voxelSize` in the block's local space, or simply the world XZ rounded to 0.001). For each group whose Y values differ, add a vertical segment from the lowest to the highest Y to `outer`.

The Scene view brush uses the same lists and draws them with `Handles.DrawAAPolyLine`.

### 5.4 Labels (`OnGUI`, existing style)

| When | Text, beside the cursor |
|---|---|
| Stroke, Steps > 0 / < 0 | "+3" / "−2" (Ground) or "Water +3" (Water). Level: "Level 7" (the target height). |
| Stroke, Steps == 0 | "Drag up to raise, down to lower". |
| Stroke with refusals | A second line in red: `RefusalReason + " (" + RefusedCount + ")"`. |
| Size just changed | "3×3" for 1 second. |
| Selecting | "12×8". |

### 5.5 Custom cursor (`UI/RTSCursors.cs`, new static class)

Kubos wants custom cursors for the tools (brush, track, ...), so this pass adds the shared piece and the brush's cursor.

```csharp
public static class RTSCursors
{
    // Last caller wins. Calls Cursor.SetCursor only when the texture changes.
    public static void Set(object owner, Texture2D texture, Vector2 hotspot);
    // Clears only if `owner` is the current owner; then Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto).
    public static void Clear(object owner);
}
```

- `RTSTools.Activate`: after switching a tool off, call `RTSCursors.Clear(thatTool)`.
- The brush calls `Set` while hovering the terrain and during a stroke (even over UI mid-stroke), and `Clear` when over UI, off the terrain, while selecting, and when switched off.
- Art: `Assets/Textures/Cursors/Cursor_UpDown.png`, 32×32, a vertical double-headed arrow, white with a 1-pixel black outline, transparent background, hotspot (16, 16). Draw it with a new `cursor_updown()` function in `Tools/ArtGen/railroad_tracks.py` style (or a new `Tools/ArtGen/ui_cursors.py`; add it to `Tools/ArtGen/README.md`).
- Import: add a rule to `Editor/Import/PixelTextureImporter.cs`: file names starting with `Cursor_` get `textureType = TextureImporterType.Cursor`, `isReadable = true`, `mipmapEnabled = false`, `filterMode = Point`, `textureCompression = Uncompressed`, `alphaIsTransparency = true`.
- ContentPipeline.md: add a "Cursor (`Cursor_*`)" row to the asset table and a short §6.x.

---

## 6. Water, slots, placeables and track

| Thing | What happens |
|---|---|
| Water in a raised column | Kept during the drag, removed at commit if the column had water and its ground was raised (§3.3 Commit). A column lowered under a lake does **not** fill with water (water never flows). |
| Water mode over an area | Each column moves its own level by Δ (§3.5), so a 5×5 stroke on a sloping shore gives a stepped surface. Ctrl (Level) sets every column to the anchor's level + Δ. |
| Placeables | Ride with their face: `Rebuild` already calls `UpdatePlacedObjects` and `MarkDecorationsDirty`. Nothing new. |
| Placeables and water | Raising water over a tree is allowed and the tree stays, as today. |
| Track | Every column goes through `GroundEditCheck` on every `SetSteps`. Bridges and portals follow through `Rebuilt`, as today. |
| Block borders | World columns cross blocks freely. `AddRebuildSet` adds the neighbour block when a border column changed. |
| Performance | A 9×9 area touches at most 4 blocks of 32×32; a 64×64 selection at most 9. Phase 3 logs the time of each `SetSteps` (`System.Diagnostics.Stopwatch`) for a 64×64 stroke; if it is over 8 ms, lower `maxSide` in `Rect` to 32 and note it in §14. |

---

## 7. Undo

**Editor (`VoxelSceneBrush`), recorded at the release, not the press.** Live edits across many frames don't fit `Undo.RecordObjects` (it records the state at the call, and changes in later events are not reliably captured for redo). So at the release:

1. `record = stroke.Commit()`; if null, stop.
2. Write `record.before` back silently: `record.blocks[i].ApplyColumn(record.before[i], check: false)` for all i.
3. `Undo.RecordObjects(distinct blocks of the record plus their neighbours (GetSelfAndNeighbours), name)`, where name is "Raise Terrain", "Lower Terrain", "Level Terrain" or "Add Water" / "Remove Water".
4. Write `record.after` with `check: false`, then `RebuildAll`. No rebuild is needed between steps 2 and 4.

Cancel needs no Undo call (nothing was recorded).

**Game (`Terrain/VoxelBrushHistory.cs`, phase 5):**

```csharp
public sealed class VoxelBrushHistory
{
    public const int Capacity = 20;
    public void Push(VoxelBrushRecord r);   // null ignored; clears the redo stack; drops the oldest past 20
    public bool Undo(out string refusal);   // applies `before` with check: true; see below
    public bool Redo(out string refusal);   // applies `after` with check: true
}
```

Undo/redo apply every column with `check: true`. Refused columns stay as they are; `refusal` is set to `LastEditRefusal + " (count)"` and shown by the brush label for 2 s. The record moves to the redo stack (or back) even if some columns were refused. The brush owns one history; Ctrl+Z / Ctrl+Y (`kb.ctrlKey.isPressed && kb.zKey.wasPressedThisFrame`) only while the brush is on and no stroke runs.

---

## 8. Scene view brush (`VoxelSceneBrush`)

- New prefs: `TerrainEditor.VoxelBrushSize` (int, default 1). Inspector: `EditorGUILayout.IntSlider("Size", size, 1, 9)` rounded to odd, shown for Terrain and Water modes.
- Static state: `VoxelBrushStroke stroke; Vector2 pressOffset; bool selecting; Vector2Int selectA, selectB; bool hasSelection;`.
- `MouseDown` (button 0, not Alt, nearest control): Shift → start selecting; else start a stroke exactly as §4.2 (Ctrl = Level, centre §4.3, footprint Square or selection). `GUIUtility.hotControl = controlId; e.Use()`.
- `MouseDrag` while a stroke runs: `StepsFromPointer(e.mousePosition, pressOffset, WorldToGUIPoint(anchor), WorldToGUIPoint(anchor + up * voxel), stroke.Steps, fallbackDir: Vector2.down)`, `SetSteps` if changed, `e.Use()`, `HandleUtility.Repaint()`.
- `MouseDown` button 1 while a stroke runs, or `KeyDown` Escape: `stroke.Cancel()`, `e.Use()`.
- `MouseUp` button 0: commit with undo (§7), release hotControl.
- `KeyDown` `[` / `]`: size −2 / +2. `KeyDown` F / G in Water mode: the current flood (`FloodWater`, one level up, same code as the old Shift + left click) / drain (`DrainWater`, the old Shift + right click), each with its existing `Undo.RecordObjects(FloodScope(...))`. Two inspector buttons "Flood (F)" and "Drain (G)" do the same on the last hovered column.
- Objects mode: unchanged (left place, right remove).
- Cursor: in `Repaint` when the brush is on in Terrain or Water mode, `EditorGUIUtility.AddCursorRect(new Rect(0, 0, Screen.width, Screen.height), MouseCursor.ResizeVertical)`.
- Drawing: size 1 as today; areas, refused Xs and selections from `VoxelBrushFootprint.Outline`, drawn with `Handles.DrawAAPolyLine(width, a, b)`; the label with `Handles.Label` as today.
- Help boxes: rewrite for Terrain and Water to describe press-and-drag, Ctrl, Shift, [ ], right click / Esc cancel, F / G.

---

## 9. Toolbar (sub bar)

`UpdateModeBar` builds: Ground, Water, then `new RTSToolbarIcon { id = SizeMinusId, icon = minusIcon, tooltip = $"Smaller brush, {s}×{s} ([)", separatorBefore = true, interactable = s > 1 }` and `{ id = SizePlusId, icon = plusIcon, tooltip = $"Bigger brush, {s}×{s} (])", interactable = s < 9 }` (not toggles). `OnSubIconClicked` handles the two ids by changing `BrushSize`. The `BrushSize` setter calls `UpdateModeBar()` so the tooltips and greying follow (calling `ShowSubBar` again with the same owner rebuilds the row).

Icons `Icon_Minus.png` and `Icon_Plus.png`: 24×24, ContentPipeline.md §6.2 rules (transparent, 1-pixel dark outline). A thick white "−" / "+" (bars 4 px wide, 14 px long) with the `outline` helper. Add the drawing functions to `Tools/ArtGen/railroad_tracks.py` next to `snap_icon`, or a new `Tools/ArtGen/ui_icons.py`, and list them in the README and ContentPipeline.md's generator table.

---

## 10. Files

| File | Phase | Change |
|---|---|---|
| `Terrain/VoxelTerrain.Batch.cs` | 1 | New. §3.1. |
| `Terrain/VoxelTerrain.cs` | 1 | `RaiseTo`, `LowerTo`, `RaiseEdge`, `LowerEdge` become `internal static`. |
| `Terrain/VoxelColumns.cs` | 1 | New. §3.2. |
| `Terrain/VoxelBrushStroke.cs` | 1 | New. §3.3-3.6, `VoxelBrushRecord`. |
| `Terrain/VoxelBrushFootprint.cs` | 2 (`Rect` in 3) | New. §5.3. |
| `Terrain/VoxelTerrainBrush.cs` | 1-3, 5 | §4, §5, §9. |
| `UI/RTSCursors.cs` | 1 | New. §5.5. |
| `UI/RTSTools.cs` | 1 | Clear the cursor of a tool switched off. |
| `Camera/VoxelRTSCamera.cs` | 1 | §4.5. |
| `Editor/Import/PixelTextureImporter.cs` | 1 | `Cursor_` rule. |
| `Textures/Cursors/Cursor_UpDown.png`, generator | 1 | New art. |
| `Textures/Icons/Icon_Minus.png`, `Icon_Plus.png`, generator | 2 | New art. |
| `Terrain/VoxelBrushHistory.cs` | 5 | New. §7. |
| `Editor/Terrain/VoxelSceneBrush.cs` | 4 | §8. |
| `Editor/Terrain/BrushSelfTest.cs` | 1-5 | New. Self-tests (§11.0). |
| `docs/VoxelTerrain.md`, `docs/ContentPipeline.md` | each | Docs as listed per phase. |

---

## 11. Phases

Each phase ends with: the self-test passing (*Tools > Voxel Terrain > Brush Self-Test*, and *Rail Self-Test* still passing, since `TestGroundEdits` uses the old API), no compiler warnings in the touched files, the docs updated, and a short "As built" entry added to §14 of this doc (what differs from the plan, what was checked). No commit unless Kubos asks.

### 11.0 Self-test harness (`Editor/Terrain/BrushSelfTest.cs`, phase 1)

Copy the structure of `RailSelfTest.cs`: `[MenuItem("Tools/Voxel Terrain/Brush Self-Test")] Run()`, refuse in Play mode, `Check(string name, Func<string> test)` (null = pass), an additive empty scene closed in `finally`, and a `WithWorld(Func<VoxelWorld, string>, blocksX, blocksZ)` that copies `RailSelfTest.WithWorld` (lines ~253-281): a `GameObject` with `VoxelWorld`, the same `SerializedObject` settings (blockCount, blockSize 32, maxHeight 8, voxelSize 1, saveBlocks, baseHeight 2, heightRange 0, no lakes, sea level 0, no vegetation), `world.Generate()`, run the test, `Object.DestroyImmediate(root)` in `finally`. No `RailNetwork` is added, so `GroundEditCheck` is whatever the rail code hooked (it finds no network and allows everything); tests that need refusals set their own hook. Set heights with `SetHeight` / `SetCorner` / `SetWater` then `Rebuild()`, as `RailSelfTest.Landscape` does. Helpers:

- `static VoxelHit TopHit(VoxelTerrain b, int x, int z, int edge = -1)` → `{ column = (x, z), isTop = true, edge = edge, normal = up, point = centre of the top face }`.
- `static VoxelHit WallHit(VoxelTerrain b, int x, int z, Vector3Int normal, int layer)`.
- `static int[] Corners(VoxelTerrain b, int x, int z)`.
- Strokes are driven with `Begin` / `SetSteps` / `Commit` / `Cancel` directly (no camera, no input).
- To test track refusals without building track, set `VoxelTerrain.GroundEditCheck` to a lambda that refuses chosen columns, and restore the previous value in `finally`.

### Phase 1. Strokes with the 1×1 brush (in game)

**Read:** this doc §2, §3, §4, §5.1-5.2 (size-1 rows), §5.4-5.5; VoxelTerrain.md §6-7; `VoxelTerrainBrush.cs`, `VoxelTerrain.cs` (editing region), `VoxelTerrain.Water.cs` (`TryAddWater`, `TryRemoveWater`), `VoxelRTSCamera.cs` (lines ~125-140), `RTSTools.cs`.

**Steps:**
1. `VoxelTerrain.Batch.cs` (§3.1) and make the 4 helpers `internal static`.
2. `VoxelColumns.cs` (§3.2).
3. `VoxelBrushStroke.cs` with `VoxelBrushRecord` (§3.3-3.6). Footprint for now: `new List<Vector2Int> { centre }`.
4. `RTSCursors.cs`, the `RTSTools.Activate` hook, the `Cursor_` importer rule and `Cursor_UpDown.png` (§5.5).
5. `VoxelTerrainBrush`: replace `TryGetPointer`/`Edit` with the §4.2 flow (no Shift, no size keys yet), the §4.3 centre, `CancelStroke` hooks, the segment lists (§5.1), the size-1 rows of §5.2, guide line, labels (§5.4), cursor. Update the class summary comment.
6. `VoxelRTSCamera` (§4.5).
7. `BrushSelfTest.cs` with the harness (§11.0) and the tests below.
8. Docs: VoxelTerrain.md §6 "What a click does" → "Sculpting" (the §3.4 table in player words), §6 in-game brush, §7 "Editing water" (in-game part), §10 controls. ContentPipeline.md cursor entry.

**Self-tests (each one `Check`):**
1. Flat column at 2: stroke +1, commit → corners all 3 (same as `TryAddVoxel` on a copy).
2. Flat column at 2: stroke −1 → all 1.
3. Slope 2/2/3/3: stroke +1 → all 3; stroke −1 on a fresh slope → all 2.
4. Edge 0 of a flat column at 2: stroke +2 → equals calling `TryAddVoxel` with the edge hit twice on a second identical column.
5. Wall hit on column (5,5) at height 4 (neighbour at 2): stroke −2 → (5,5) is 2, the neighbour unchanged.
6. `SetSteps(3)` then `Cancel()` → corners and water equal the snapshot.
7. Column at 2 with water 4: `SetSteps(3)`, `SetSteps(0)`, `Commit()` → water still 4 and `Commit` returns null.
8. Column at 2 with water 4: stroke +1, commit → water 0.
9. Column at 7 (maxHeight 8): stroke +5 → 8.
10. Refusal hook on (5,5): stroke +1 → (5,5) unchanged, `IsRefused(0)`, `RefusedCount == 1`, reason set.
11. Water, dry flat at 2: stroke +1 → water 3. Lake at 5 over 2: stroke −3 → water 0. Wall hit in Water mode adds to the column in front.
12. `StepsFromPointer`: axis 25 px up, travel 100 px → 4; travel 15 px from 0 → 0 (hysteresis); travel 20 px → 1; axis of 0.5 px uses the fallback direction and 12 px per step.

**Unity check (Play mode, by hand):** B; press on a face and pull up 3 steps: the column rises under the cursor and the label reads +3; release keeps it. Pull down past the ground: stops at 0. Press, pull up, right click: snaps back, and the camera does not pan. Steep tilt and far zoom: steps still track the mouse. Right drag pans with the brush on. Pull up to the screen top: no edge scrolling. Cursor: up/down arrow over the terrain, normal over the toolbar, normal again after B. Track tool (T) still works with left/right click.

### Phase 2. Brush size and area outline

**Read:** §2 (Brush size, Relative vs level, Refusals), §3.4 area rows, §5, §9.

**Steps:**
1. `VoxelBrushFootprint.Square` and `Outline` (§5.3).
2. `BrushSize` with `PlayerPrefs`, [ / ] keys, the minus / plus sub bar icons and their art (§9).
3. Use `Square(centre, BrushSize)` as the footprint; Ctrl → `Shape.Level`.
4. Drawing rows for size > 1 and refused Xs (§5.2); "3×3" label.
5. Docs: VoxelTerrain.md §6 (size, Ctrl, refusals), §9 (the two new sub bar icons). ContentPipeline.md generator table.

**Self-tests:**
1. `Square` of size 3 at (5,5) → 9 columns; size 3 at (0,0) → 4 (clipped).
2. 3×3 Relative +2 on columns of heights 2,3,4 → 4,5,6.
3. 3×3 Level, `SetSteps` never called after Begin → all 9 at the anchor's max corner; then +1 → all one higher.
4. 5×5 centred on the block border (31, 5) of a 2×1 world → columns in both blocks changed; the rebuild set had 2 blocks (expose a static counter `VoxelTerrain.RebuildCount` under `#if UNITY_EDITOR` or count via `VoxelTerrain.Rebuilt`).
5. Refusal hook on one column of a 3×3 → 8 moved, 1 refused, `RefusedCount == 1`.
6. `Outline` of a flat 3×3 → 12 outer, 12 inner. Centre column 1 higher → 12 outer, 0 vertical joins (the centre is not on the border). Corner column (0,0) of the square 1 higher → 12 edge segments + 2 vertical joins = 14 outer (its corners shared with the two border neighbours differ in height; its own outer corner does not).
7. `BrushSize` setter: 9 + 2 stays 9, 1 − 2 stays 1, 4 becomes 5.

**Unity check:** plus icon twice → "5×5", minus greyed at 1×1 and plus at 9×9. Hover a hillside: the outline steps with the ground. Pull up 2: the patch rises, trees ride along. Ctrl + press on a bumpy patch: flattens at once; pull up, a plateau rises. Next to track: track columns stay with red Xs and the label reads "Track in the way (n)".

### Phase 3. Rectangle selection

**Read:** §2 (Rectangle selection), §4.2 (Shift and selection branches), §5.2 selection rows, §6 Performance.

**Steps:**
1. `VoxelBrushFootprint.Rect`.
2. Brush: Shift + left press starts `selecting` (`selectA` = centre column); while held, `selectB` follows the hovered column; release sets `hasSelection`. A plain left press on a column inside the selection uses `Rect(selectA, selectB)` as the footprint; outside clears the selection and uses `Square`. Esc with a selection clears it (and `UseEscape`). Brush off clears it.
3. Drawing and labels for selecting / selected.
4. Stopwatch log of `SetSteps` for a 64×64 stroke (remove the log after measuring; record the numbers in §14).
5. Docs: VoxelTerrain.md §6.

**Self-tests:** `Rect((2,2),(11,7))` → 60 columns; `Rect` of 100×3 → 64×3; a 10×6 Relative +1 changes exactly 60 columns; a 40×40 rect on a 2×2 world touches 4 blocks.

**Unity check:** Shift-drag a 20×8 yard beside a line ("20×8" label), Ctrl + press inside and pull to the track's level: a flat station yard. Press outside: the selection goes. Frame rate stays smooth during a 64×64 drag.

### Phase 4. Scene view brush

**Read:** §7 (editor part), §8; `VoxelSceneBrush.cs` whole file.

**Steps:** everything in §8, in the order listed there; inspector help boxes; docs VoxelTerrain.md §6 "Scene view brush" and §7 "In the editor".

**Self-tests:** (no Scene view needed; call the commit-with-undo helper directly, so put it in a `internal static void CommitWithUndo(VoxelBrushStroke s)` in `VoxelSceneBrush`) a +2 stroke on a 3×3, `CommitWithUndo`, `Undo.PerformUndo()` → all 9 back at 2; `Undo.PerformRedo()` → all 9 at 4. A cancelled stroke adds no undo group (`Undo.GetCurrentGroup()` unchanged).

**Unity check:** select the world, size 5, drag a hill up 4, Ctrl+Z once: all of it goes; Ctrl+Y: back. Right click mid-drag cancels. Water mode: F floods a basin one level, G drains it. Objects mode still places and removes. Alt + drag orbits.

### Phase 5. In-game undo

**Read:** §7 (game part).

**Steps:** `VoxelBrushHistory`; the brush pushes each commit's record; Ctrl+Z / Ctrl+Y in `Update` (brush on, no stroke); refusal label. Docs VoxelTerrain.md §6 in-game brush.

**Self-tests:** two strokes, undo twice → original; redo once → after the first stroke; 25 strokes keep only 20; undo with a refusal hook on one changed column → that column stays, the rest go back, refusal text contains "(1)".

**Unity check:** Play mode: build a hill, dig a hole, Ctrl+Z twice, Ctrl+Y once. Lay track over a raised spot, then Ctrl+Z: the track columns stay and the label shows why.

### Phase 6. Later (only if wanted)

Round brush; a **slope border** toggle (a one-voxel slope ring around a moved area instead of a cliff); smoothing. Each is its own small plan when asked for.

---

## 12. Questions answered by Kubos (2026-12-01)

| # | Question | Answer |
|---|---|---|
| Q1 | A plain click (press and release without moving)? | **Nothing happens.** |
| Q2 | How is the bigger area chosen? | **By hand**: brush size set with **minus and plus icons on the toolbar** (§9). No automatic growing. The Shift-drag rectangle (phase 3) is kept as the hand-picked option for big jobs; drop it if not wanted. |
| Q3 | Keep bumps or flatten by default? | **Keep bumps** (Relative); Ctrl flattens (Level). |
| Q4 | Track blocking part of the area? | **The rest moves**; blocked columns stay with a red X. |
| Q5 | Cursor during a drag? | **Keep it visible**, and show an **up/down arrow** cursor. Custom cursors will be wanted for other tools too (track, ...), hence the shared `RTSCursors` (§5.4). |
| Q6 | Same drag controls in the Scene view? | **Yes** (phase 4). |

---

## 13. Out of scope

Saving Play-mode edits (the bigger gap, shared with rail); texture painting; noise / erosion / smoothing brushes; water that flows; terraforming costs or money; touch and gamepad input.

---

## 14. As built

Written by the implementing session on 2026-12-01. **Nothing could be compiled or run** (the session had no Unity or C# compiler), so every file below is untested: the first thing to do is open Unity, fix any compile error, run *Tools > Voxel Terrain > Brush Self-Test* and *Rail Self-Test*, and do the checks listed per phase. Nothing is committed. Files added or changed are as listed in §10.

**Differences from the plan (all phases)**

- `VoxelBrushStroke.Begin` takes one more argument, `Vector2Int anchorColumn` (after `hitBlock`), because the plan's signature gave no way to pass the centre column. The stroke also exposes `Edge`, `AnchorBlock`, `StrokeKind` and `StrokeShape`.
- `ColumnEdit` has an indexer `[corner]` and `Max` / `Min` / `SameAs` helpers. `VoxelTerrain.LastRebuildAllCount` (editor only) is the counter for the border / block-count self-tests.
- Phases 1, 2, 3 and 5 were written in one pass in `VoxelTerrainBrush.cs` (they share the file), then the Scene view brush (phase 4). Cursor and icon art come from the new `Tools/ArtGen/ui_icons.py` (also `Icon_Minus` / `Icon_Plus`, made in phase 1 instead of 2). The PNGs are in `Assets/Textures/Cursors` and `Assets/Textures/Icons`; they have no `.meta` yet, Unity makes them on import with the `Icon_` / `Cursor_` importer rules. The brush finds the icons and the cursor in `OnValidate` / `Reset`: **select the brush component once (or re-add it) so the new fields fill in.**
- The self-test for `Rect` with 100 x 3 runs on the 32-column test world, so it expects 96 (32 x 3), not 192; the clamp to 64 is not reached there.
- Phase 3 performance: the 64 x 64 `SetSteps` time was **not measured** (no Unity). Measure it, and lower `maxSide` in `Rect` to 32 if it is over 8 ms.
- Scene view drawing of an area uses `Handles.DrawAAPolyLine` one segment at a time, and the stroke label sits above the guide line (`Handles.Label`).
- The old in-game `Refusal` / `HasHover` pair is gone: the brush now shows refusals as the second label line during a stroke and as a 2 s message for undo. `HasHover` stays.
- The old `VoxelTerrain.TryAddVoxel` / `TryRemoveVoxel` / `TryAddWater` / `TryRemoveWater` stay (used by the Brush and Rail self-tests); the brushes no longer call them.

**Self-tests** (`Editor/Terrain/BrushSelfTest.cs`, `BrushSelfTest.SceneBrush.cs`): 12 (phase 1) + 7 (phase 2) + 3 (phase 3) + 3 (phase 5) + 2 (phase 4) = 27 checks, none run yet.

**Still to check by hand in Unity** (the "Unity check" lists in §11): press-drag-release in Play mode, right-click cancel and no camera pan after it, no edge scroll while dragging up, the cursor, size icons and tooltips, Ctrl level, Shift rectangle, Ctrl+Z / Ctrl+Y, track refusals with red crosses, the Scene view drag with undo, F / G in Water mode, Objects mode unchanged, the Track tool unchanged.

**Not done:** the Scene view help for Objects mode is unchanged; phase 6 extras; the `.meta` files.
