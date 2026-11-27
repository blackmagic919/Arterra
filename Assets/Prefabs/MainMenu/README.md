# MainMenuCopy

Open `Assets/Scenes/MainMenuCopy.unity` to preview the imported environment, or use
`MainMenuCopy.prefab` to place it in another scene. The existing main menu is not replaced.

All FBXs are in `FBX/`. Geometry Nodes, instances, curves, and non-skeletal modifiers are
converted to geometry at the source frame. Four foreground tree rigs retain skinning
and baked wind clips, with a 0.75-second blend closing each three-second loop. Rigs are reduced to
20 bones per tree; removed bone weights are merged into retained ancestors.
The four `*WindClip.fbx` files store the small rig/animation payload separately
from the skinned geometry in `*Wind.fbx`. Their combined size is checked against
a strict 10,000,000-byte limit, including Animator controllers at Unity import. Trunks and leaves
share a rig and play together through their Animator controller. `DistantTrees` is excluded as a
standalone collection; referenced instances remain in the scatter. LeafPlace captures
canopy normals at leaf placement points, realizes the leaves, and stores actual mesh
normals, which Unity imports rather than recalculating.

The meshes use three shared surface materials: vertex color, textured/cutout, and PBR.
The skybox has its own material and reproduces Blender's world texture mapping.
Plant/flower ramps and procedural ground, grass-shell opacity, and dirt are baked.
PBR surface maps store metallic in R and roughness in G. Normal maps are tangent-space
OpenGL maps; the rope's source green-channel inversion is included.

UV0 contains material coordinates. UV1 stores shader-wind bend weights (grass roots
are pinned); it is not a lightmap channel in this menu shader. UV2 (Unity channel index 2) stores texture-array layer
and emission. Vertex RGB contains albedo; vertex alpha stores roughness, not opacity.
Do not recalculate imported mesh normals or overwrite UV1/UV2. Source FBXs remain readable
for the import validation. Texture arrays use DXT5 compression at 1024 pixels per slice.
Original 2048-pixel rock and logo textures are retained in Textures/.

To re-export:

```sh
/Applications/Blender.app/Contents/MacOS/Blender --background --factory-startup \
  /path/to/MainMenuCopy.blend --python ArtTools/Blender/ExportMainMenu.py -- /path/to/Arterra
```

Refresh Unity assets. The importer assembles the prefab and preview scene automatically
when `Export.json` changes. You can also run **Arterra > Import > Rebuild MainMenuCopy**.
The Unity import report and rendered preview are saved in `Library/MainMenuCopy/`.

This export preserves the foreground armature wind; Geometry Nodes leaf flutter remains frozen. It does not recreate those
animations or connect the existing menu UI to the signs. Lighting uses Unity's URP PBR
shading, so it will not exactly reproduce Blender's Filmic/EEVEE render.

Foliage wind uses the shared 32×32 MenuWindNoise texture and time-interpolated
vertex displacement in forward, depth, and shadow passes. Rigged foreground trees
have zero shader-wind weights to avoid duplicate movement. Panel area lights are
replaced by broad realtime spot fills in URP.
