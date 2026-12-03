# Art generators

Python scripts (numpy and Pillow) for the tileable `VoxelProp_*` textures and the `Icon_*` icons
(docs/ContentPipeline.md section 6). Run them from the repository root into a scratch folder, then copy the PNGs
you changed into `Assets/Textures/Placeables` and `Assets/Textures/Icons`. Each script also writes a
`preview_sheet.png`, so don't point it straight at `Assets`.

| Script | Makes | Run |
|---|---|---|
| `railroad_tracks.py` | track and structure textures (Ballast, Sleeper, Rail, Steel, Masonry, Earth, Mast) and the rail toolbar icons | `python Tools/ArtGen/railroad_tracks.py <dir>/textures <dir>/icons` (sheet: `<dir>/preview_sheet.png`) |
| `vehicle_icons.py` | the engine and wagon icons (`Icon_Engine_*`, `Icon_Wagon_*`) | `python Tools/ArtGen/vehicle_icons.py <dir>/icons` (sheet: `<dir>/preview_sheet.png`) |
| `ui_icons.py` | the brush size icons (`Icon_Minus`, `Icon_Plus`) and the up/down mouse cursor (`Cursor_UpDown`, goes to `Assets/Textures/Cursors`) | `python Tools/ArtGen/ui_icons.py <dir>` |
| `placeable_textures.py` | decoration textures (Bark, Leaves, PineNeedles, BushLeaves, Stone) | `python Tools/ArtGen/placeable_textures.py <dir>/textures [Assets/Materials/VoxelAtlas.png]` |

The generators are seeded, so running them again gives the same pixels. `Icon_Track_CurveWide.png` is not made by
a script yet.
