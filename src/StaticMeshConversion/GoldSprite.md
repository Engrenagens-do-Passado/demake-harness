# GoldSrc sprites in Helengine

Build the StaticMeshConversionTests CLI with `HelengineSceneCook=true`, using the same precision options as the BSP scene export. The following commands take absolute paths. Run each invocation through the workspace test launcher and keep temporary outputs in a leased directory.

```text
gold-sprite-test <fresh-test-directory>
gold-sprite-set <sprites-directory> <scene-export> <content-root> 0.0254 [sprites/example.spr ...]
gold-sprite-check <content-root>
```

The scene export contains scenes.json and the per-map gameplay.htext files written by bsp-scenes. A single dash in place of the scene directory selects only the explicit arguments. The importer discovers model, texture, EndSprite and shootmodel references in entity order and deduplicates the selected files by canonical name. Extra paths cover effects created by code. Sprites may be added to a content root with no existing sprite set. A full runtime package must also contain the shared MeshUnlit shader from the scene cook.

## Storage

The set index is sprites/sprite-set.htext. It records source names, SHA-256 digests, metadata paths, counts and scale. For sprites/example.spr, the clip is sprites/example/sprite.htext. Each frame has a material at sprites/example/hmat/0000.hasset and a corresponding image at cooked/imported/sprites/example/htex/0000.htex. The material stores the path relative to cooked/imported. The check command uses ContentManager to load the index, each clip, each material and its image without opening source files.

The decoder accepts little-endian IDSP version 2, a 256-entry RGB palette and single frames. Unsupported grouped frames are rejected. The four palette modes are opaque, additive, index alpha and alpha test. Index alpha uses palette color 255 with the pixel index as opacity. Alpha test masks index 255. Entity tint, render mode overrides, playback rate, visibility, beam placement and damage belong to the consumer.

Sizes and top-left pivot offsets are in metres. The pivot uses the negated horizontal origin and the original vertical origin. Orientation codes 0 through 4 map to viewerUpright, cameraUpright, camera, fixed and cameraRoll. An ungrouped frame has no encoded duration. The clip uses one second per frame as a time base and expects an explicit rate from the entity. The package preserves the sync flag and beam length. The synthetic test covers signed pivots, all palette modes, duplicate references, invalid headers, paths, sizes and truncated frames.

## Reference and limits

Static inspection used the local Steam 70 libraries. In hw.dll, Mod_LoadSpriteModel checks version 2 at 0x10240d8b, reads the palette count at 0x10240daa and branches at 0x10240f16. The single-frame path at 0x102408f0 uses width and height at offsets 8 and 12, computes the extents from the two signed origins and selects the texture upload mode via 0x10240a90. The group path is at 0x10240aa0.

In valve/dlls/hl.so, CSprite::Spawn at 0x95380 stores the frame count minus one and inspects the name and start flags. TurnOn at 0x99810 checks the frame rate. AnimateThink at 0x94bf0 uses elapsed time times the entity rate, with a separate branch for the play-once flag. The cook deliberately preserves all frames. The caller controls progression, including any game-specific wrap rule. Binary readback tests do not assess visual parity, timing during gameplay or active renderer configuration.
