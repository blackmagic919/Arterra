# Main menu assets

The runtime scene is `Assets/Scenes/MainMenu.unity`. `MainMenuCopy.prefab` contains the
Blender environment. The scene holds the world-space UI, camera animation references,
lighting, and the panorama skybox material.

- `Animations/MainMenuCamera`: camera movement clips, referenced directly by MenuHandler.
- `MainMenuAnimalEvents.asset`: editable animal event sets, probabilities, prefabs, movement
  clips, and Animator cues. Assigned to MainMenuAnimals on Main Menu Canvas.
- `Animations/Animals`: baked animal movement. Bone animations use the existing animal controllers.
- `Materials/MenuAnimal*`: menu lighting overrides; gameplay materials remain independent.
- `FBX`: foreground meshes and four reduced tree rigs with three-second wind loops.
- `Textures`: surface textures, compressed texture arrays, panorama, and foliage wind noise.

The skybox uses MenuSkybox.mat and reproduces Blender's spherical mapping. Mesh materials
use vertex color, texture-array, or PBR inputs. UV0 stores material coordinates, UV1 stores
foliage bend weights, and UV2 stores texture-array layer and emission. Preserve these channels
and imported normals. Rigged trees have no additional shader wind; grass roots remain pinned.

MainMenuCopyImporter is a model postprocessor only. It preserves FBX import settings, looping
wind clips, and generated foliage bend weights on fresh checkouts and reimports. `Export.json`
provides the texture-array layer names used by that postprocessor. It does not rebuild assets,
modify scenes, or run migrations. The one-time transfer and setup utilities have been removed.
