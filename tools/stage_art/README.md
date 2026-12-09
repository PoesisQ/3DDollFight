# Stage models

The five Unity model prefabs come from the GLBs under `Assets/Resources/DollFight/StageCraft`. Open their mesh nodes in the Project window to inspect the paired drums, clock wheels, masonry bays, beam joints, rigging and floor courses. The GLBs use metres, with a clear fighting lane centred at the origin.

`python tools/stage_art/battle_sets.py` regenerates the five authored meshes with Python and NumPy. Unity's existing UniGLTF importer creates native meshes at import. The Windows player loads those resources locally. `StageCraftSet` supplies the material maps, places the scanned props and drives the move-specific fixtures. The two cinematics use a separate distant sky and the contact marks follow the characters' sole positions.

## Inspect the sets in the Windows player

From the repository root, this command records both moves using the game's paired actors and camera cuts. `-dollfightModelStudy` also records two passes of the same camera path at each location. The numbered images in each study directory contain only the stage meshes in clay. The `material` subdirectory contains the matched colour frames. The standalone recorder supports Direct3D 11 for offline readback. The dual-camera game launcher uses Direct3D 12.

```powershell
$stageOutput = Join-Path $env:TEMP 'DollFightStageReview'
& '.\outputs\arcade-select\DollFight.exe' -batchmode -force-d3d11 -dollfightReplay -dollfightSkipSelection -dollfightModelStudy -dollfightUltimateFrames "$stageOutput"
```

Use `-dollfightStage <id> -dollfightArenaReel <folder>` in place of the ultimate capture argument to inspect a regular arena. The stage IDs are `underground`, `saint-maurice` and `cloud`.

With `-dollfightConstructionDetails` the study records low views of the waterfronts, bell bearings, bridge and observatory. Run `python tools/stage_art/test_stage_bearings.py` to check the exported triangles supporting the boxes, bell frame and observatory.

The water mesh reads the local wind spectrum, shore mask and two baked environment views from `StageCraft/Water`. Run `python tools/stage_art/water_maps.py` with Pillow and NumPy to regenerate the spectrum and masks. To update the reflections after moving the waterfront buildings, add `-dollfightWaterProbe -dollfightModelStudy` to the quake or underground capture. Pass its directory of 12 PNG faces to `python tools/stage_art/water_maps.py --probes <directory> --scene dohyo` or use `--scene quay` for underground. Rebuild the player to include the updated panoramas.

## Surface and prop sources

The workshop geometry, placements and moving fixtures were authored for DollFight. The following external assets are distributed under [Poly Haven's CC0 asset licence](https://polyhaven.com/license). Game copies of the larger prop meshes use simplified index buffers and smaller copies of the original material maps.

- Quay and harbour props include [Dutch Ship Medium](https://polyhaven.com/a/dutch_ship_medium), [Industrial Storage Cart](https://polyhaven.com/a/industrial_storage_cart), [Wooden Crate 01](https://polyhaven.com/a/wooden_crate_01), [Barrel 03](https://polyhaven.com/a/barrel_03) and [Old Tyre](https://polyhaven.com/a/old_tyre).
- Stonework and hanging fixtures include [Gothic Statue](https://polyhaven.com/a/gothic_statue), [Lantern Chandelier 01](https://polyhaven.com/a/lantern_chandelier_01) and [Brass Diya Lantern](https://polyhaven.com/a/brass_diya_lantern).
- The connected summit ridge uses [Rock Boulder Cracked](https://polyhaven.com/a/rock_boulder_cracked). Its terraces, bridge landings and rotating armillary are authored in metres in `mountain_foundations.py`.
- Tiled surface maps come from [Brown Mud Dry](https://polyhaven.com/a/brown_mud_dry), [Rough Wood](https://polyhaven.com/a/rough_wood), [Rusty Metal 02](https://polyhaven.com/a/rusty_metal_02), [Sandstone Blocks 05](https://polyhaven.com/a/sandstone_blocks_05), [Granite Tile 03](https://polyhaven.com/a/granite_tile_03) [Brown Leather](https://polyhaven.com/a/brown_leather) and [Fabric Pattern 07](https://polyhaven.com/a/fabric_pattern_07).
- The distant skies were tone-mapped from [Industrial Sunset Pure Sky](https://polyhaven.com/a/industrial_sunset_puresky) and [Qwantani Night Pure Sky](https://polyhaven.com/a/qwantani_night_puresky).

