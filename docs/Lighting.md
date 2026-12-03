# Lighting, sky and clouds

This document covers the global look of `SampleScene`: the sun, ambient light, shadows, fog and sky, and the drifting voxel clouds (`VoxelClouds`). The terrain itself is in [VoxelTerrain.md](VoxelTerrain.md).

| File | Role |
|---|---|
| `Assets/Scripts/World/VoxelClouds.cs` | Builds the blocky cloud shapes, drifts them with the wind, wraps and fades them. |
| `Assets/Textures/VoxelCloud.png` | 4 × 1 shade ramp for the clouds: top, upper side, lower side, bottom. |
| `Assets/Materials/VoxelCloud.mat` | Opaque URP/Simple Lit cloud material (whole clouds and their shadows). |
| `Assets/Materials/VoxelCloudFade.mat` | Transparent copy, used only while a cloud fades in or out. |
| `Assets/Materials/VoxelSky.mat` | Skybox/Procedural material for the sky. |
| `Assets/Scenes/SampleScene.unity` | Holds the sun (`Directional Light`), the `Clouds` object and the scene lighting settings. |
| `Assets/Settings/PC_RPAsset.asset` | URP asset: the shadow distance. |

![Before: default lighting](screenshots/lighting_before.png)

![After: tuned lighting, fog, sky and clouds](screenshots/lighting_after.png)

---

## 1. Lighting

Everything is realtime: nothing is baked and the Lighting window needs no *Generate*. The values live in the scene (*Window > Rendering > Lighting > Environment*, and the `Directional Light`) except the shadow distance, which is on the URP asset.

The aim is a bright midday look that keeps the pixel art readable: a warm sun with crisp hard shadows, cool blue-grey ambient light so the shaded sides stay coloured instead of going black, and a pale blue haze that hides the far edge of the map.

| Setting | Value | Why |
|---|---|---|
| Sun colour / intensity | (255, 244, 222) / 1.6, colour temperature off | Warm sunlight; the atlas colours stay close to how they were painted. |
| Sun rotation | (48, 320, 0) | From the south-east and above, behind the camera's default view, so the faces you see are lit. |
| Shadows | Hard, strength 0.65 | Hard edges match the pixel style and are cheaper than soft ones; 0.65 keeps shaded ground readable under trees and clouds. |
| Shadow distance | 180 (URP asset, was 50), 4 cascades, 2048 | At 50, the RTS camera's farther zoom levels showed no shadows at all. |
| Ambient | Gradient (Trilight): sky (100, 118, 148), equator (88, 92, 98), ground (58, 54, 48) | Cool light from above, dark warm bounce from below: tops read light, sides and undersides darker, never pure black. |
| Fog | Linear, 220 to 900, colour (184, 202, 222) | Haze on the far side of the map and on the void around it, matching the sky's horizon. |
| Skybox | `VoxelSky.mat` (Procedural): sun size 0.035, atmosphere 0.75, tint (120, 150, 200), ground = fog colour, exposure 1.15 | Clear blue sky; the lower half is the fog colour, so the area under the world's edge fades into the haze. |
| Reflections | Skybox, intensity 0.6 | The water picks up a softer sky reflection. |

The post-processing volume (`SampleSceneProfile`: Neutral tonemapping, light bloom, vignette) is unchanged.

![Close view: hard tree shadows and terraces](screenshots/lighting_close.png)

---

## 2. Clouds (`VoxelClouds`)

The `Clouds` object in the scene has a `VoxelClouds` component. It makes flat, blocky clouds of big cubes that drift across the sky, cast blocky shadows on the world, and wrap around so the sky never runs empty.

![Clouds over the map](screenshots/clouds_horizon.png)

![Cloud shadows seen from above](screenshots/clouds_shadows.png)

### How they are built

- **Shapes.** `Shape Count` shapes are generated from the seed. Each is a noisy ellipse of cells (`Cell Range` cubes across, about half as deep), 1 to `Max Layers` layers thick, thicker in the middle. Only outside faces are built, and side faces are split per layer, like the terrain walls.
- **Shade ramp.** Every face points its UVs at one texel of `VoxelCloud.png`: top (246, 249, 252), upper side (228, 235, 244), lower side (210, 221, 235), bottom (186, 201, 222). These are the snow tile's colours from the world atlas, so clouds and snow match. The material is lit, so the sun adds per-face shading, and the ramp is also the emission map (strength 0.8) so the undersides you see from the ground stay light instead of going grey.
- **Clouds.** `Cloud Count` cloud objects each reuse one shape, turned by a multiple of 90 degrees, at a random spot in the area and a random height in `Height Range`.
- **Nothing is saved.** Like the world blocks, the clouds are rebuilt from the seed whenever the component is enabled. The cloud objects are `DontSave` children of `Clouds`.

### Moving, wrapping and fading

Every frame (in Play mode, or in edit mode with *Animate In Edit Mode*) the wind moves all clouds by the same offset. Positions wrap around inside the cloud area (`Area Center`, `Area Size`, larger than the 640 × 640 world), so a cloud that leaves one side comes back on the other.

A cloud's opacity is the product of two fades:

- **Area edge:** it fades out over `Edge Fade` units before it reaches an edge of the area, so the jump to the other side is never seen.
- **Camera:** it starts fading when the camera is closer than `Camera Fade Start` and is gone at `Camera Fade End`. Zooming through the cloud layer doesn't put a white wall in front of the camera.

### Two materials and a shadow copy

URP switches the shadow pass off on transparent materials, and transparent objects don't write depth, which shows the far side of a blocky cloud through its near side. So:

- A **whole** cloud (opacity 1) uses the opaque `VoxelCloud.mat`, with no property block, so it depth-sorts correctly and the SRP batcher can batch it.
- A **fading** cloud switches to `VoxelCloudFade.mat` and gets its alpha through a `MaterialPropertyBlock`.
- Each cloud has a `Shadow` child with the opaque material in *Shadows Only* mode. The visible renderer never casts shadows; the shadow copy does, all the time. A cloud the camera fades out still shades the ground under it; only clouds near the area edge (outside the world) drop their shadow.

Cloud shadows land along the sun direction: with the sun at 48 degrees and clouds at 80 to 100 units, a cloud's shadow is about 75 to 90 units from the point under it. Shadows only appear within the shadow distance (180).

### Settings

| Setting | Default | Meaning |
|---|---|---|
| Material / Fade Material | `VoxelCloud.mat` / `VoxelCloudFade.mat` | Opaque and transparent cloud materials (see above). |
| Seed | 1234 | Same seed, same shapes and layout. |
| Shape Count | 8 | Different shapes shared by all clouds. |
| Cell Size / Layer Height | 4 / 3 | Size of one cloud cube in world units. |
| Cell Range | 8 to 22 | Cubes across one cloud. |
| Max Layers | 2 | Thickness of a cloud's middle, in layers. |
| Cloud Count | 70 | Clouds in the area. |
| Area Center / Area Size | (320, 320) / (1100, 1100) | The area clouds wrap around in. Centre it on the world and make it larger than the world. |
| Height Range | 80 to 100 | Height of the cloud bases. The highest mountains reach 60. |
| Wind Direction / Wind Speed | 60 degrees / 2 | Drift direction (0 = +Z, 90 = +X) and speed in units per second. |
| Animate In Edit Mode | off | Also drift in edit mode. |
| Edge Fade | 120 | Fade distance at the area edges. |
| Camera Fade Start / End | 70 / 25 | Distances where the camera fade starts and ends. |
| Opacity | 1 | Below 1, every cloud uses the fade material all the time. |
| Cast Shadows | on | Adds the shadow-only copy of each cloud. |

The area is set by hand rather than read from the `VoxelWorld`. If you change the world's size, set *Area Center* to the world's centre and *Area Size* to the world size plus about 450.

---

## 3. Cost

Measured in Play mode in the editor (Windows, GeForce GTX 1080, Game view 1812 × 891), at the camera's start pose (the whole map in view, the heaviest view):

| | FPS | Draw calls | Shadow casters |
|---|---|---|---|
| Before (default lighting, no clouds) | 117 | 4,027 | 10 |
| After (lighting, 70 clouds) | 108 to 111 | 4,466 | 372 |

Almost all of the extra cost comes from the longer shadow distance (more trees cast shadows), not from the clouds: they add about 70 draw calls for the visible clouds and as many again in the shadow pass, with 8 small meshes shared by all clouds. The per-frame script work is a position and a fade value for each cloud.

To win frames back: lower the shadow distance on `PC_RPAsset` (shadows end closer to the camera), lower *Cloud Count*, or turn off *Cast Shadows* on the clouds.

---

## 4. Common tasks

- **Make the day warmer, cooler or later:** change the `Directional Light` colour and rotation. A lower sun (smaller X rotation) gives longer shadows and moves cloud shadows further from their clouds.
- **More or fewer clouds:** *Cloud Count*. For bigger clouds raise *Cell Range*; for thicker ones raise *Max Layers*.
- **A different sky:** change the clouds' *Seed*.
- **Stronger or weaker haze:** the fog start and end distances in the Lighting window. Keep the fog colour and the skybox *Ground* colour the same, or the void under the world's edge shows a seam.
- **Paler or darker shadows:** *Strength* on the `Directional Light` (this also changes cloud shadows), or the ambient colours.

## 5. Limits and gotchas

- Cloud shadows are as dark as tree shadows: a light has one shadow strength.
- The clouds' shadow copies follow URP's shadow distance, so cloud shadows stop at 180 units from the camera, like every other shadow.
- While a cloud fades it is transparent and isn't depth-sorted against itself; seen close up during the fade its far faces can show through. It only lasts while the camera passes through the cloud layer.
- The cloud materials need the `_EMISSION` keyword and *Global Illumination* set to *Realtime*. If emission is switched off in the material inspector, the cloud undersides turn grey.
- The sky, fog and ambient light are scene settings: a new scene starts with Unity's defaults. Copy them in the Lighting window, or open `SampleScene`.
