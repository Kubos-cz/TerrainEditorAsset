# Rail UI and Rolling Stock (UI pass 1)

Status: **implemented** (2026-11-28), all nine steps of §9, with the self-test at 12 of 12. Design agreed with Kubos in the thread "Plan train and line screens". How it works is now also described in [RailSystem.md](RailSystem.md) and [VoxelTerrain.md](VoxelTerrain.md) §9; the test results are in RailSystem.md §11.

**Changes after testing (2026-11-28), replacing what the text below says:**

- The side bar is in the **top left** corner. It has the bottom toolbar's sizes (button 44, spacing 4, padding 10), and both bars use a frame without the inner groove (§7.2).
- **R** turns the engine being placed round; the camera no longer decides its heading. The preview is centred on the mouse.
- **One thing active at a time:** opening a window switches every tool off, and switching a tool on closes the window.
- A new train is **stopped**. The train window has **Start engine** / **Stop engine**; a stopping train brakes at its Braking rate. The self-test has a 13th check for it.
- **Picking** a train goes by its model on screen, not by the ground under the mouse (`TrainController.Pick`, RailSystem.md §9). It replaces `FindNearest` (§6.7, §8.1).

**Deviations and additions:**

- **Side images:** each wholly covered 4 × 4 texel is snapped to one colour, because the lighting varied by 1 to 6 colour levels inside a texel. The placeholder engine also gets an image (`Side_Train_Engine.png`), as it now has a `RollingStock`; its cubes are off the texel grid, so a few of its blocks aren't uniform.
- **Placeholder values:** `Train_Engine` has the diesel's figures under the name "Placeholder Engine". Unity adds a missing `RollingStock` with wagon defaults by itself, so the menu checks the kind too.
- **Side buttons:** neither is pushed in while a train window is open, even one opened from the list. Clicking **Trains** then goes to the list.
- **State text** reads "At stop", "Waiting at end" and "No route" for `Dwelling`, `WaitingAtEnd` and `NoRoute`. The lists have column headings.
- **Extra files:** `Scripts/UI/RTSHover.cs` (hover tooltips, also on disabled buttons) and `Scripts/UI/RTSConfirmButton.cs` (the "Sure?" button).
- The red **!** and the Line mode labels (IMGUI, which draws over all UI) are hidden where a window covers them.
- `CanAddCar` and `CanRemoveCar` take in pending track changes first, so remembering the new reach can't hide track that has just gone. A car deleted by hand in the Hierarchy is dropped from its train.

Read first: [RailSystem.md](RailSystem.md) (network, `TrainController`, stops, lines, Trains tool) and [VoxelTerrain.md](VoxelTerrain.md) §9 (RTS toolbar). All code is in the `TerrainEditor` namespace under `Assets/Scripts`, with no asmdefs. Unity 6000.6, URP, **Input System only**. The game is a sim: trains drive themselves.

This pass is a **draft UI**. It keeps the toolbar's look (riveted steel frame, bevelled buttons, legacy `Text` with the built-in font) and doesn't try to be final art.

---

## 1. What this pass adds

1. **Bottom toolbar order:** Rail, Stops, Engines, then Objects, then Brush.
2. **Left side bar:** a vertical bar on the left screen edge with two buttons, **Trains** and **Lines**. Each opens a window in the middle of the screen.
3. **Trains list** and **Lines list** windows: every active train or line, each row with a **Delete** button.
4. **Train window:** a side view of the selected train built from pre-rendered images, buttons to add and remove cars from the available rolling stock, and the train's stats.
5. **Cars in the rail system:** a train is an engine plus up to 10 cars. They follow the track bogie by bogie, the controller knows how many cars it has and of what type, and it works out stats from its vehicles.

## 2. Decisions

The user decided:

| Topic | Decision |
|---|---|
| When and where cars are added or removed | **Anywhere, any time, instantly** (sandbox). Depots come later with line management. |
| UI technology | Unity UI (uGUI) **built in code**, like `RTSToolbar`, in the same style. |
| Side view | **Pre-rendered static images**, one PNG per vehicle prefab, made by an editor menu. Custom colour schemes may come later. They would re-render at runtime with the same studio code, so nothing here should rule that out. |
| Toolbar order | Rail, Engines, Objects, Brush. |
| Trains and lines lists | List the active trains and lines. Both can be deleted from the list. |
| Stats | Engine stats come from its controller. Train stats (car count, types, length) are shown now. Later they will depend on cargo and length. |

Proposed in the thread and accepted with "draft looks good":

| Topic | Decision |
|---|---|
| Stops button | Goes with the rail tools: **Rail, Stops, Engines \| Objects \| Brush**. |
| Reversing with cars | **Push-pull.** The cars keep their order and the engine pushes them back. Running round the train needs switches (later). |
| Engines per train | One, always vehicle 0. Only cars can be added or removed. |
| Car data | A `RollingStock` component on every vehicle prefab, engine included: name, length, mass, cargo type, capacity, side image. The engine also gets a power figure. |
| Effect of stats on driving | **None yet.** Mass, power and capacity are shown only. Driving still uses the engine's Max Speed, Acceleration and Braking. |
| Game while a window is open | Keeps running. Clicks on a window don't reach the world. |
| Opening the train window | From the Trains list, or by **left-clicking a train or car in the world while no tool is on**. |
| Removing a car | Removes the selected car, or the last car if none is selected. |
| Deleting | Asks for a second click: the button changes to **"Sure?"** for 3 seconds. This applies in the lists and in the train window. |

Calls made while writing this spec. Each is marked *(spec call)* where it is used:

- The blank placeholder buttons on the bottom bar go away. The bar shows just the five tools.
- The bottom Trains tool's tooltip becomes **"Engines (Y)"**, so it doesn't clash with the new Trains list. The id stays `train`.
- The side bar reuses `Icon_Train.png` and `Icon_Line.png` for now. There are no new icons in this pass.
- A lone engine also stops turning round when it reverses: it drives cab-last (push-pull applies to every train).
- At most **10 cars** per train (`maxCars`).
- New cars are always added at the end of the train away from the engine.
- Only one window is open at a time.

## 3. Non-goals for this pass

- No depots, no buying, no money, no cargo loading. Cargo mass is always 0.
- No reordering of cars and no more than one engine.
- No change to driving physics from mass or length.
- No saving. Trains, cars and lines still last for the Play session only.
- No line editing in the Lines window: it lists and deletes only. Lines are still made with the Trains tool's Line mode.
- No new keyboard shortcuts.

---

## 4. Rolling stock data

### 4.1 `RollingStock` component

New file `Scripts/Rails/RollingStock.cs`. It goes on the root of every vehicle prefab: the engine and each wagon.

```csharp
public enum RollingStockKind { Engine, Wagon }   // saved as numbers: add new ones at the end

[DisallowMultipleComponent]
public class RollingStock : MonoBehaviour
{
    public string displayName = "Wagon";            // shown in the UI
    public RollingStockKind kind = RollingStockKind.Wagon;
    [Min(0.1f)] public float length = 2.25f;        // coupler face to coupler face, tiles
    [Min(0f)]   public float bogieSpacing = 1f;     // distance between its two bogie points, tiles, centred on the vehicle
    [Min(0f)]   public float emptyMass = 30f;       // tonnes
    [Min(0f)]   public float power = 0f;            // kW, engines only
    public string cargoType = "";                   // e.g. "General"; empty = carries nothing
    [Min(0f)]   public float capacity = 0f;         // tonnes of cargoType
    public Sprite sideImage;                        // pre-rendered side view (§5)

    [System.NonSerialized] public TrainController Train;  // the train this vehicle belongs to, set at runtime
}
```

The pivot convention is the same for every vehicle: the root sits on the track centreline at face height, with the A end (cab end for an engine) on +Z. The vehicle is centred on its pivot along Z, so its bogie points are at ±`bogieSpacing`/2.

Values for the two existing prefabs. They are set in code by the sample menus, so running a menu again restores them:

| Prefab | displayName | kind | length | bogieSpacing | emptyMass | power | cargoType | capacity |
|---|---|---|---|---|---|---|---|---|
| `Engines/Engine_Diesel_BNSF` | BNSF Diesel | Engine | 2.25 | 1 | 195 | 3300 | (empty) | 0 |
| `RollingStock/Wagon_Flatbed` | Flatbed | Wagon | 2.25 | 1 | 30 | 0 | General | 80 |

The length 2.25 is 36 texels: the 34-texel body plus a 1-texel coupler at each end (z = 17 and z = -18 in `BuildDiesel` and `BuildFlatbed`). Spacing vehicles by `length` makes the couplers of neighbouring vehicles touch.

### 4.2 Catalog: `RollingStockCatalog`

New file `Scripts/Rails/RollingStockCatalog.cs`. It goes on the World next to `TrainTool`. This is the "available rolling stock" the train window offers.

```csharp
[DisallowMultipleComponent]
public class RollingStockCatalog : MonoBehaviour
{
    [SerializeField] private List<RollingStock> wagons = new List<RollingStock>();
    public IReadOnlyList<RollingStock> Wagons => wagons;   // prefabs, in the order the UI shows them
    public void Add(RollingStock prefab) { /* if not already listed */ }
}
```

---

## 5. Side images

### 5.1 The menu

New file `Scripts/Editor/Placement/RollingStockImages.cs`. It adds the menu **Tools > Voxel Terrain > Render Rolling Stock Images**, and *Create Sample Trains* also runs it at the end. Run it with Play mode stopped.

For every prefab with a `RollingStock` under `Assets/Prefabs/Placeables/Trains/` (subfolders included):

1. Instantiate it in a temporary preview scene: `EditorSceneManager.NewPreviewScene()`. Strip every component except `Transform`, `MeshFilter` and `MeshRenderer` so no scripts run.
2. Set up an **orthographic** camera that renders that scene only (`camera.scene = previewScene`):
   - The camera is on the **-X side looking towards +X**, so the vehicle's +Z (A or cab) end is on the **left** of the image.
   - Use one directional light from the camera's side and slightly above, with a little ambient, so side faces come out as flat colours close to the palette.
   - Background is transparent (`clearFlags = SolidColor`, colour (0, 0, 0, 0)). MSAA and post-processing are off.
3. The image scale is **4 pixels per texel** (64 pixels per tile). Image width = `length × 64` pixels: 144 for both sample vehicles. Image height = **24 texels × 4 = 96 pixels**, from face height (y = 0) up.
   - Set `orthographicSize` = height / 2 in tiles: 96 px / 64 px per tile / 2 = 0.75.
   - Centre the camera on (x, 0.75, 0) in the vehicle's space.
   - Render into a `RenderTexture` of exactly width × height with point filtering, then read it back with `Texture2D.ReadPixels`.
4. Save it as `Assets/Textures/RollingStock/Side_{prefabName}.png`. Then set its importer in code: Sprite (Single), Point filter, no compression, no mipmaps, alpha is transparency, Pixels Per Unit 64, pivot bottom-centre.
5. Assign the sprite to the prefab's `RollingStock.sideImage` and save the prefab.

The engine and the flatbed are 36 texels long, so their images line up on the same 4-pixel grid. Add a runtime-usable studio class only if it is free to do. The colour-scheme feature that would need one is not in this pass.

### 5.2 Fallback

If a vehicle has no `sideImage`, the train window draws a plain grey box of the vehicle's length with its `displayName` in it.

---

## 6. Trains with cars: `TrainController` changes

### 6.1 Vehicles and offsets

The train is a list of vehicles in **consist order**: index 0 is the engine (the `RollingStock` on the controller's own GameObject), then the cars in the order they were added.

- `TrainController` gets `[RequireComponent(typeof(RollingStock))]`.
- **Remove** the serialized `bogieOffsets` field. Offsets are now worked out from the vehicles. The diesel prefab's serialized `bogieOffsets` data is simply dropped.
- **Car GameObjects** are instances of the catalog prefab, siblings of the engine under the World's `Trains` child. Each is named `"{TrainName} car {n}"` and carries its own `RollingStock`, with `Train` set to the owning controller. Cars have no `TrainController` and no scripts besides `RollingStock`. The controller destroys its cars in `OnDestroy`.

Each vehicle i gets two offsets, measured from the **engine's A-end bogie** along the train:

```
centre[0] = bogieSpacing[0] / 2
centre[i] = centre[i-1] + (length[i-1] + length[i]) / 2
aBogie[i] = centre[i] - bogieSpacing[i] / 2     // the bogie towards the engine end
bBogie[i] = centre[i] + bogieSpacing[i] / 2     // the bogie away from it
Span      = bBogie[last]                        // first to last bogie of the whole train
```

For the sample train (engine plus flatbeds) this gives engine 0 and 1, car 1 2.25 and 3.25, car 2 4.5 and 5.5, and so on. Span = 1 + 2.25 × cars.

### 6.2 Push-pull and `Front`

`Front` keeps its meaning: the **leading bogie in the direction of travel**. Every rule in RailSystem.md that uses the front bogie is unchanged: stopping on a stop, the end margin, planning and derailing.

A new private flag, `bool engineLeads = true`, says which end of the train leads:

- The track position of a bogie at consist offset `o` is `BogiePosition(Network, Front, engineLeads ? o : Span - o, out _)`.
- `Reverse()` sets `Front` to the bogie `Span` behind it (as today, with the old `Wheelbase` replaced by `Span`) and **flips `engineLeads`**.
- Everywhere `Wheelbase` was used (`Plan`, `Reverse`, `OnNetworkChanged`, `TryReattach`, `Remember`), use `Span`. Delete the `Wheelbase` property.
- **Re-attach direction:** `TryReattach` passes `transform.forward` (the engine model's facing) as the direction hint today. Under push-pull the engine can face against travel, so that hint would re-attach the train backwards. `Remember()` also stores `lastTravelForward = Front.Forward`, and `TryReattach` uses that instead *(spec call)*. The drop-snap in `Start` keeps `transform.forward`, because `engineLeads` is true there.

### 6.3 Placing the models

`PlaceModel()` places **every** vehicle:

- Get the track positions of the vehicle's `aBogie` and `bBogie` (§6.2).
- The position is their midpoint.
- The rotation is `LookRotation(posA - posB, up)`. The A end always faces its A bogie, so the engine's cab faces backwards while it pushes. `up` is `Segment.Instance.transform.up` of the segment under `posA`.

`ModelPose(network, front, offsets)` stays for the Trains tool's preview of a single engine. Add an overload `ModelPose(network, front, RollingStock vehicle)` that uses `0` and `vehicle.bogieSpacing`. The tool's preview calls `ModelPose(network, spot, enginePrefab.GetComponent<RollingStock>())`.

`BogieOffsets` (public) now returns the offsets of all bogies from the **current front**, front to back (for gizmos and tests): `aBogie` and `bBogie` of each vehicle converted with the rule in §6.2, sorted ascending.

### 6.4 New public API

```csharp
public string TrainName { get; private set; }            // "Train N", from a static counter, set in Awake
public IReadOnlyList<RollingStock> Vehicles { get; }     // [0] = engine, then cars in consist order
public int CarCount => Vehicles.Count - 1;
public RollingStock Engine => Vehicles[0];
public float Span { get; }                               // tiles, first to last bogie
public float Length { get; }                             // tiles, coupler to coupler = sum of vehicle lengths
public int MaxCars => maxCars;                           // [SerializeField, Min(0)] int maxCars = 10

public bool CanAddCar(RollingStock prefab, out string reason);
public RollingStock AddCar(RollingStock prefab);         // null if it can't
public bool CanRemoveCar(int vehicleIndex, out string reason);   // vehicleIndex >= 1
public bool RemoveCar(int vehicleIndex);

public TrainStats GetStats();
public static TrainController FindNearest(Vector3 worldPoint, float maxDistanceXZ);  // nearest engine OR car, returns its train
public bool LineUnusable => lineUnusable;                // for the train window's warning text
public float MaxSpeed => maxSpeed; public float Acceleration => acceleration; public float Braking => braking;
```

`Tick(float dt)` changes from `internal` to **`public`**. The self-test lives in `Assembly-CSharp-Editor`, which can't see `internal` members of `Assembly-CSharp`, and the project has no `InternalsVisibleTo`.

`TrainName` uses a static counter that is never reset within the session, so names are unique. The Trains tool also names the GameObject after it.

### 6.5 Adding and removing cars

Use the reason strings below exactly. The train window shows them.

**`CanAddCar`:**

1. If `prefab` is null or its kind isn't `Wagon`, it refuses with "Not a wagon".
2. If the train is at its car limit, it refuses with "Train is full ({maxCars} cars)".
3. If the state is `Derailed` or `!Front.IsValid`, it refuses with "Train is off the track".
4. Otherwise check for room. Let `delta = newSpan - Span`, where `newSpan` comes from the §6.1 formula with the car appended.
   - **Engine leads**, so the new car goes at the rear. `BogiePosition(Network, Front, newSpan, out reach)` must reach `reach >= newSpan - 0.001`. If not, it refuses with "No track behind the train".
   - **Engine pushes**, so the car end leads and the new car goes ahead of the front. A copy of `Front` advanced by `delta` must move the full `delta` (within 0.001). If not, it refuses with "No track ahead of the train".

**`AddCar`:**

1. If `CanAddCar` refuses, return null.
2. Instantiate the car. When the engine pushes, also advance `Front` by `delta`.
3. Recompute the offsets.
4. Call `Remember()`, so the new span isn't read as track lost.
5. Unless the state is `Dwelling` or `WaitingAtEnd`, call `Plan()`. In those states the train keeps waiting.
6. Call `PlaceModel()`.

**`CanRemoveCar`:**
- If the state is `Derailed` or `!Front.IsValid`, it refuses with "Train is off the track" *(spec call)*. The derail rules (`lastReach`, re-attach, `Plan` setting `Driving`) assume the train's length doesn't change while it is frozen. To clear a derailed train, delete it.
- Otherwise the index must be 1 or more and less than `Vehicles.Count`. If not, it refuses with "No car selected".

**`RemoveCar(i)`:**

1. Let `delta = Span - newSpan`.
2. Destroy car i. The cars behind it close up towards the engine.
3. When the engine pushes, move `Front` back by `delta`: reverse it, advance it by `delta`, and reverse it again. When the engine leads, `Front` stays where it is.
4. Recompute the offsets, then call `Remember()`. This step is **required**: without it the shorter reach reads as track lost and derails the train.
5. Call `Plan()` (same state rule as for adding) and `PlaceModel()`.

**Known limits.** They are accepted for this sandbox pass and must be written into RailSystem.md §2 "Known limits":
- The existing dead-end limit (two stops closer together than the train can end in `NoRoute`) now scales with `Span`. With 10 cars that is up to 23.5 tiles, so long trains on short dead-end lines will often show the red **!**.
- Adding a car to a **pushing** train moves its front 2.25 tiles at once.
  - At a stop, it is no longer on the stop.
  - If the front jumps past its target stop, the train goes round again on a loop, or ends in `NoRoute` on a dead end.
  - Don't add extra logic for this. It is fixed properly with depots later.

### 6.6 Stats

```csharp
public struct TrainStats
{
    public int Cars;
    public List<(string name, int count)> CarTypes;   // grouped by displayName, in first-seen order
    public float Length;          // tiles, coupler to coupler
    public float EmptyMass;       // t, all vehicles
    public float CargoMass;       // t, always 0 in this pass
    public float TotalMass;       // EmptyMass + CargoMass
    public float Capacity;        // t, sum over cars
    public string CapacityText;   // e.g. "160 t General"; "none" if 0. Different cargo types are joined with ", "
    public float Power;           // kW, from the engine's RollingStock
    public float PowerPerTonne;   // Power / TotalMass
    public float MaxSpeed, Acceleration, Braking;   // from this controller's settings (unchanged by mass for now)
}
```

Expose `MaxSpeed`, `Acceleration` and `Braking` as public read-only properties on `TrainController` too.

### 6.7 Picking and deleting trains

- `TrainController.FindNearest` looks at every vehicle of every train in `All`. It measures from each vehicle's transform position in XZ and returns the train of the nearest one within the given distance.
- In `TrainTool`, `NearestTrain(point)` becomes `TrainController.FindNearest(point, PickRadius * world.VoxelSize)`. Right-clicking a car in Engine mode then removes its whole train, and Line mode can pick a train by its car.
- Deleting a train moves to `RailLines` as a public method, so the Trains tool, the lists and the train window share it:

```csharp
public void DeleteTrain(TrainController train);   // today's TrainTool.RemoveTrain + RemoveIfUnused(line)
public void RemoveIfUnused(TrainLine line);       // moved from TrainTool
```

- `TrainTool.RemoveTrain` and `FinishLine` call these. `RailLines` also gets `int TrainCount(TrainLine line)`.

---

## 7. UI building blocks

### 7.1 `RTSUISkin`: the shared style

New file `Scripts/UI/RTSUISkin.cs`. Move the procedural sprites and the button builder out of `RTSToolbar` so every bar and window draws the same pixel art:

- It holds the sprites (frame, button, pressed, well, separator) and the font (`LegacyRuntime.ttf`). It is made from colours and `pixelScale`, with the same parameters and drawing functions `RTSToolbar.CreateSprites` uses today. It is a plain C# class created by its owner, with a `Dispose()` that destroys the generated textures and sprites.
- It offers helpers:
  - `NewRect(name, parent)`, `Frame(rect)` (sliced frame image) and `Well(rect)`.
  - `IconButton(parent, sprite, size)`, the existing bevelled square button with its sunken well.
  - `TextButton(parent, text, width, height)`, the same bevel with a centred label instead of an icon.
  - `Label(parent, text, size, style, colour)`, which adds a black `Shadow` like the tooltip.
  - `ColourSwatch(parent, colour, size)`.
- `RTSToolbar` uses it. **No visible change** to the bottom bar.

### 7.2 `RTSSideBar`: the left bar

New file `Scripts/UI/RTSSideBar.cs`. This is a separate component, not a second `RTSToolbar`, because the Brush, the placers and the Trains tool find "the" toolbar with `FindAnyObjectByType<RTSToolbar>()`.

- It has its own Screen Space Overlay canvas with the same scaler settings as the toolbar (reference height 720, match height). Sorting order is 100.
- A frame on the **left edge, vertically centred**, `screenMargin` (6) from the edge. Inside is a `VerticalLayoutGroup` of square icon buttons, `buttonSize` 44 and spacing 4. The frame grows to fit, like `RTSToolbarFit`.
- `AddButton(string id, Sprite icon, string tooltip, bool toggle)` returns the button and fires `Clicked(id)`. `SetToggled(id, on)` pushes a button in to show that its window is open.
- The tooltip appears to the **right** of the hovered button, in the toolbar's tooltip style.

### 7.3 `RTSWindow`: a centred window

New file `Scripts/UI/RTSWindow.cs`. It is the base for the three windows.

- It has its own canvas with **sorting order 110**, above both bars, and the same scaler. A frame is anchored to the screen centre. The default size is **640 × 440** reference pixels, and each window sets its own.
- A title bar holds the title label, an optional **Back** text button and a **close [X]** button at the top right. The content area fills the rest.
- `ScrollList`: a helper for a vertical scrolling list. It is a `ScrollRect` with a `RectMask2D` viewport, a `VerticalLayoutGroup` content and a thin scrollbar, with rows 32 px high. The mouse wheel scrolls it. Over UI the camera already ignores the wheel (`VoxelRTSCamera`, `IsPointerOverGameObject`).
- `Open()`, `Close()`, `IsOpen`, and an event `Closed`.
- `ConfirmButton(parent, text)`: a text button that changes to **"Sure?"** on the first click. A second click within 3 seconds fires; otherwise it changes back.

Clicks on any window or bar are already ignored by the brush, the placers and the Trains tool. They all check `EventSystem.current.IsPointerOverGameObject()`.

---

## 8. The rail screens

### 8.1 `RailScreens`: the controller

New file `Scripts/Rails/UI/RailScreens.cs`. It goes on the World, and *Create Sample Trains* adds it.

- `Start`:
  1. Find or create the `RTSSideBar`, on its own GameObject "RTS Side Bar" if the scene has none.
  2. Add two buttons: `trains` ("Trains", `Icon_Train.png`) and `lines` ("Lines", `Icon_Line.png`). The sprites are serialized fields filled by the menu.
  3. Create the three windows.
- Clicking a side button opens its window and closes any other. Clicking the button of the open window closes it. The pressed state follows whichever window is open.
- `OpenTrain(TrainController train)` opens the train window. When it is opened from the list, it has a Back button that returns to the Trains list.
- **World click** (in `Update`), when all of these hold:
  - the left mouse button was pressed this frame,
  - no tool is on: `VoxelTerrainBrush.BrushActive`, `VoxelObjectPlacer.PlacerActive` and `TrainTool.Active` are all false,
  - the pointer is not over UI,
  - `world.Raycast` hits.

  Then it calls `TrainController.FindNearest(hit.point, 1 tile)` and opens the train window for that train if one is found. A click that hits nothing leaves the windows as they are.

### 8.2 Trains list

`Scripts/Rails/UI/TrainListWindow.cs`. Its title is "Trains (N)".

One row per train in `TrainController.All`, in the order they were made:

| Column | Content |
|---|---|
| Name | `TrainName` |
| Line | colour swatch + line name, or "No line" |
| State | `State` as text, red when `HasWarning` |
| Cars | `CarCount` |
| | **Open** text button |
| | **Delete** confirm button, calls `RailLines.DeleteTrain` |

- When the list is empty, it shows "No trains. Place one with the Engines tool (Y)."
- Rows are rebuilt when the set of trains changes. Their texts refresh 4 times per second.

### 8.3 Lines list

`Scripts/Rails/UI/LineListWindow.cs`. Its title is "Lines (N)".

One row per line in `RailLines.Lines`:

| Column | Content |
|---|---|
| | colour swatch |
| Name | line name |
| Stops | stop count |
| Trains | `RailLines.TrainCount(line)` |
| | **Delete** confirm button, calls `RailLines.Remove`. Its trains go back to shuttling, as today. |

When the list is empty, it shows "No lines. Make one with the Engines tool, Line mode (Y, then the last button)." It refreshes like the Trains list.

### 8.4 Train window

`Scripts/Rails/UI/TrainWindow.cs`. It is 720 × 510 reference pixels, and its title is the `TrainName`.

*Changed 2026-11-29 (five wagons no longer fit one row):* the Add list shows three wagons per row, two rows high, and scrolls beyond six; **Remove car** is on the bottom row beside the engine button. The sketch below shows the first layout.

```
+-- Train 3 ---------------------------------------- [Back] [X] -+
| Line: [■] Line 2        State: Driving        Speed: 1.8 tiles/s |
| +------------------------------------------------------------+   |
| | [engine][flatbed][flatbed]                    (h. scroll)  |   |
| | ============================================================|  |
| +------------------------------------------------------------+   |
| Add: [img Flatbed  +]                       [Remove car]         |
| (message line: "No track behind the train")                      |
| ENGINE  BNSF Diesel          TRAIN                               |
|   Max speed  3.0 tiles/s       Cars       2 (Flatbed x2)         |
|   Accel      1.0 tiles/s²      Length     6.75 tiles             |
|   Braking    1.5 tiles/s²      Mass       255 t (cargo 0 t)      |
|   Power      3300 kW           Capacity   160 t General          |
|                                Power/mass 12.9 kW/t              |
|                                                    [Delete train]|
+-----------------------------------------------------------------+
```

- **Status row:** line (swatch and name, or "No line, shuttling"), state, and speed with one decimal. If `HasWarning`, a red note follows: "Off the track", "Can't reach next stop" or "No stop on this line has track".
- **Side view:**
  - The vehicles' `sideImage` sprites in consist order, left to right, engine first. Their A ends point left, as rendered.
  - They are drawn at 1× (64 reference px per tile) when the train fits the strip, or 0.5× otherwise. They sit on a dark rail line 2 px high, inside a sunken well.
  - Keep the window's normal `CanvasScaler`. Crisp pixels at 720 and 1080 screen heights are enough for this draft. Other heights may show slightly uneven pixels *(spec call)*.
  - The strip scrolls horizontally when the train is longer than the window.
  - Clicking a car selects it and draws a yellow outline round it. Clicking it again deselects it. The engine can't be selected.
  - The images show which way the train is built, not its direction of travel.
- **Add row:**
  - One entry per catalog wagon: its side image at 0.5×, its name and a **+** button that calls `AddCar`.
  - The button is disabled with a tooltip showing the reason while `CanAddCar` is false. It is checked 4 times per second.
  - **Remove car** calls `RemoveCar` on the selected car, or on the last one when none is selected. It is disabled when there are no cars.
- **Message line:** the last refusal reason, cleared after 3 seconds.
- **Stats:** from `GetStats()`, refreshed 4 times per second. Mass and power have no decimals. Lengths have two decimals and speeds one.
- **Delete train:** a confirm button that calls `RailLines.DeleteTrain` and closes the window, or goes back to the list when it was opened from there.
- If the train is destroyed some other way (for example by right-clicking it with the Trains tool), the window closes, or goes back to the list.

---

## 9. Steps

Before step 1, make sure the project compiles and *Rail Self-Test* passes 7 of 7.

### Step 1. Bottom toolbar order

- `RTSToolbar.DefaultIcons` becomes, in order: `rail` (tooltip "Railroad (T)"), `stop` ("Stops (U)"), `train` ("Engines (Y)"), `place` ("Decorations (P)", `separatorBefore`) and `brush` (brush icon, "Terrain Brush (B)", `separatorBefore`). The rail, stop and train entries have no icon and `toggle = true`. The blank `empty*` placeholders go away *(spec call)*.
- New menu **Tools > Voxel Terrain > Reset Toolbar Buttons** in `Editor/UI/RTSToolbarMenu.cs`. It sets every `RTSToolbar` in the open scenes back to these defaults, keeping the brush icon. It is undoable and marks the scene dirty. *Create Sample Trains* calls it too.
- In `VoxelSampleTrains.SetUpTrainTool`, set `toolbarTooltip` to "Engines (Y)".
- This works with the code that is already there: each tool finds its entry by id and only fills in an icon that is missing (`EnsureToolbarButton` in `VoxelObjectPlacer` and `TrainTool`).

**Check:**
1. Run *Reset Toolbar Buttons* and *Create Sample Trains*.
2. Enter Play mode. The bar reads Rail, Stops, Engines | Decorations | Brush, every one with its icon and no blank buttons.
3. T, U, Y, P and B each switch on the right tool, and only one tool is on at a time.
4. Exit and enter Play mode again, and the order is the same.

### Step 2. `RollingStock` data and catalog

- Add `RollingStock.cs` and `RollingStockCatalog.cs` (§4).
- Add `[RequireComponent(typeof(RollingStock))]` to `TrainController`. Nothing else changes in it yet.
- `VoxelSampleEngines.SaveDiesel` and `VoxelSampleRollingStock` (flatbed) add and fill `RollingStock` with the values in §4.1.
- `VoxelSampleTrains`:
  - adds a `RollingStock` with engine values to `Train_Engine.prefab` (the placeholder), so `RequireComponent` doesn't break it;
  - adds `RollingStockCatalog` to every World and puts the flatbed in it.

**Check:**
1. Run *Create Sample Trains*.
2. Both prefabs show a `RollingStock` with the §4.1 values, and the World has a catalog listing the flatbed.
3. Trains still place and drive exactly as before, and the self-test passes 7 of 7.

### Step 3. Cars in `TrainController`

- Implement §6.1 to §6.6:
  - vehicles and offsets
  - the push-pull flag
  - `Span` in place of `Wheelbase`
  - placing every model
  - the new API
  - adding and removing cars with their room checks
  - stats
- Remove `bogieOffsets`, and update `TrainTool`'s preview to the new `ModelPose` overload.
- Implement §6.7: `FindNearest`, `RailLines.DeleteTrain` and `RemoveIfUnused`, and the `TrainTool` changes.
- Extend `Editor/Placement/RailSelfTest.cs` with these checks. Each one places a train with `TrainController` on the test world, uses the sample diesel and flatbed prefabs, and steps time with `Tick`:
  1. **"Consist offsets"**: engine + 2 flatbeds gives bogies at 0, 1, 2.25, 3.25, 4.5, 5.5, and Span 5.5.
  2. **"Cars follow the track"**: on the oval, after 30 simulated seconds every bogie of every vehicle is within 0.001 tile of the track, and neighbouring vehicles' centres are `length` apart along the track (within 0.01).
  3. **"No room behind"**: on a dead-end straight of 4 tiles with the engine's front bogie 1.5 tiles from the far end and heading to it, `CanAddCar` gives "No track behind the train".
  4. **"Push-pull reverse"**: on a dead end, a train with 2 cars shuttles. After its first reverse, the vehicle order is unchanged, the engine is the last vehicle in the direction of travel, and its model faces against the direction of travel.
  5. **"Remove middle car"**: removing car 1 of 2 leaves 1 car, Span 3.25, and the train isn't derailed after the next `Tick`.

**Check:**
1. The self-test passes 12 of 12.
2. In Play mode, give a train 3 flatbeds from the Inspector or a temporary debug call (there's no UI yet). It runs round an oval with the couplers touching, and shuttles on a dead end with the engine pushing on the way back.
3. Removing track under a car derails the train, and putting the track back re-attaches it.
4. Right-clicking a car with the Trains tool removes the whole train.

### Step 4. Side images

- Add `RollingStockImages.cs` (§5).
- *Create Sample Trains* runs it last.

**Check:**
1. `Assets/Textures/RollingStock/Side_Engine_Diesel_BNSF.png` and `Side_Wagon_Flatbed.png` exist.
2. Each is 144 × 96 with a transparent background. The cab or A end is on the left. The pixels are crisp, one texel = 4 × 4 pixels with no blur or seams.
3. Each prefab's `sideImage` points to its PNG.
4. Look at both PNGs. The colours should be close to the in-game model.

### Step 5. Shared skin

- Add `RTSUISkin` (§7.1).
- Change `RTSToolbar` to use it.

**Check:**
1. Take a Game view screenshot of the bottom bar with its sub bar open (brush on) before and after.
2. They are the same, pixel for pixel or close to it.

### Step 6. Side bar and window base

- Add `RTSSideBar` and `RTSWindow` (§7.2, §7.3).
- Add `RailScreens` (§8.1), with the two buttons opening empty placeholder windows titled "Trains" and "Lines". *Create Sample Trains* adds `RailScreens` to the World and fills its icon fields.

**Check:**
1. In Play mode the left bar shows two buttons, and each shows its tooltip to the right.
2. Each button opens its window centred on screen and pushes in. Clicking it again, or clicking [X], closes it. Opening one closes the other.
3. Clicking or scrolling over a window doesn't place, dig or zoom.
4. The windows sit above both bars at 1280 × 720 and at 1920 × 1080.

### Step 7. Trains list and Lines list

- Implement §8.2 and §8.3.

**Check:**
1. With 3 trains and 2 lines, both lists show the right rows and the states update while trains drive.
2. Delete asks "Sure?", and a second click deletes. Deleting a train removes it and its cars from the world. Deleting a train that was the only one on its line also removes that line.
3. Deleting a line sends its trains to shuttling.
4. The empty texts show when there's nothing to list.
5. Opening the list with 20 trains scrolls.

### Step 8. Train window

- Implement §8.4.
- The list's **Open** button and `RailScreens.OpenTrain` show it.

**Check:**
1. Open a lone engine and add 3 flatbeds. They appear in the world at once, behind the engine, and in the side view.
2. The stats read Cars 3 (Flatbed x3), Length 9.00 tiles, Mass 285 t (cargo 0 t), Capacity 240 t General, and Power/mass 11.6 kW/t.
3. Select the middle car and Remove it. The rear car closes up, and the stats update.
4. At a dead end with no room, the + button is disabled with "No track behind the train".
5. A train that reverses while the window is open keeps its side view order.
6. Delete train works and returns to the list. Right-clicking the open train with the Trains tool closes the window.

### Step 9. World click and docs

- Implement the world click in §8.1.
- Update the docs:
  - **RailSystem.md**: §1 (rolling stock is no longer "later"), §2 controls, §6 (vehicles, push-pull, `Span`, the new API), §10 files, §11 tests and §12 (step 4 partly done).
  - **VoxelTerrain.md**: the toolbar section, for the new order, the side bar and the windows.
  - **This file**: change Status to implemented, and list any deviations.

**Check:**
1. With no tool on, left-clicking an engine or a car opens its train window.
2. With any tool on, the click does the tool's job instead.
3. Clicking empty ground does nothing.

---

## 10. Files

| File | New/changed | What |
|---|---|---|
| `Scripts/Rails/RollingStock.cs` | new | `RollingStock`, `RollingStockKind` |
| `Scripts/Rails/RollingStockCatalog.cs` | new | available wagons |
| `Scripts/Rails/TrainController.cs` | changed | vehicles, push-pull, cars API, stats, `FindNearest`, `TrainName` |
| `Scripts/Rails/RailLines.cs` | changed | `DeleteTrain`, `RemoveIfUnused`, `TrainCount` |
| `Scripts/Rails/TrainTool.cs` | changed | uses `FindNearest`, `DeleteTrain`, new `ModelPose` overload |
| `Scripts/Rails/UI/RailScreens.cs` | new | side buttons, window switching, world click |
| `Scripts/Rails/UI/TrainListWindow.cs`, `LineListWindow.cs`, `TrainWindow.cs` | new | the three windows |
| `Scripts/UI/RTSUISkin.cs` | new | shared sprites, font and widget helpers |
| `Scripts/UI/RTSSideBar.cs` | new | vertical left bar |
| `Scripts/UI/RTSWindow.cs` | new | centred window, scroll list, confirm button |
| `Scripts/UI/RTSToolbar.cs` | changed | new default icons, uses `RTSUISkin` |
| `Scripts/Editor/UI/RTSToolbarMenu.cs` | changed | *Reset Toolbar Buttons* |
| `Scripts/Editor/Placement/RollingStockImages.cs` | new | *Render Rolling Stock Images* |
| `Scripts/Editor/Placement/VoxelSampleEngines.cs`, `VoxelSampleRollingStock.cs`, `VoxelSampleTrains.cs` | changed | `RollingStock` values, catalog, `RailScreens`, tooltip, toolbar reset, images |
| `Scripts/Editor/Placement/RailSelfTest.cs` | changed | 5 new checks |
| `Textures/RollingStock/Side_*.png` | new | side images |

## 11. Pitfalls

- **Call `Remember()` after every change to the train.** Shortening the span without it makes `OnNetworkChanged` think track vanished under a bogie, and the train derails.
- `TrainController.All` is changed by `OnEnable` and `OnDisable`. Deactivate before destroying, as `TrainTool.RemoveTrain` does today, and iterate over a copy when deleting from a list.
- Cars are not in `TrainController.All`. Anything that picks or draws vehicles must go through each train's `Vehicles`.
- Don't use `FindAnyObjectByType<RTSToolbar>()` for the side bar. Keep the side bar a separate type (§7.2).
- If the Editor loses focus, the Input System disables the keyboard and mouse, so simulated input does nothing until they are re-enabled (RailSystem.md §11).
- Add new enum values at the end, since enums are saved as numbers.
- Unity tags and layers must be added in Edit mode. This pass needs none.

## 12. Later

- **Mass and length change driving:** acceleration from power per tonne, braking distance from mass, and speed limits per car type.
- **Cargo:** loading at stops, cargo types and filling `CargoMass`.
- **Depots and buying cars**, with limits on where the train can be changed.
- **More engines per train** and reordering cars.
- **Custom colour schemes:** a runtime studio re-renders side images with a livery.
- **The Lines window grows into line management:** editing stops, the back-and-forth line type, and assigning trains.
- **Saving** trains, cars and lines.
