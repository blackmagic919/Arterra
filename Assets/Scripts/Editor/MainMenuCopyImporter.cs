using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Arterra.Editor {
    public class MainMenuCopyImporter : AssetPostprocessor {
        private const string Root = "Assets/Prefabs/MainMenu";
        private const string ManifestPath = Root + "/Export.json";
        private static readonly string[] MaterialNames = { "MenuVertexColor", "MenuTextured", "MenuPBR" };
        private static bool building;
        private static bool queued;

        [Serializable] private class Layer {
            public string name;
            public string baseColor;
            public string normal;
            public string surface;
        }
        [Serializable] private class Model {
            public string file;
            public string name;
            public int vertices;
            public int triangles;
            public bool animated;
            public string windFile;
            public Color vertexColorReference;
            public bool hasVertexColorReference;
            public string[] materials;
        }
        [Serializable] private class Manifest {
            public string source;
            public Model[] models;
            public Layer[] textured;
            public Layer[] pbr;
            public string panorama;
            public float panoramaRotation;
            public Vector4 panoramaMapX;
            public Vector4 panoramaMapY;
            public Vector4 panoramaMapZ;
            public float environmentStrength;
            public int totalVertices;
            public int totalTriangles;
            public long windGeometryOverheadBytes;
        }

        private void OnPreprocessModel() {
            if (!assetPath.StartsWith(Root + "/FBX/", StringComparison.Ordinal)) return;
            ModelImporter importer = (ModelImporter)assetImporter;
            string filename = Path.GetFileNameWithoutExtension(assetPath);
            bool windClip = filename.EndsWith("_WindClip", StringComparison.Ordinal);
            bool skinned = filename.EndsWith("_Wind", StringComparison.Ordinal);
            importer.importAnimation = windClip;
            if (windClip || skinned) {
                importer.preserveHierarchy = true;
                importer.animationType = ModelImporterAnimationType.Generic;
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                importer.animationCompression = ModelImporterAnimationCompression.KeyframeReduction;
                importer.animationRotationError = .1f;
                importer.animationPositionError = .1f;
                importer.animationScaleError = .1f;
                importer.resampleCurves = true;
                ModelImporterClipAnimation[] clips = importer.defaultClipAnimations;
                foreach (ModelImporterClipAnimation clip in clips) {
                    clip.name = "Wind";
                    clip.loopTime = true;
                    clip.lockRootRotation = true;
                    clip.lockRootHeightY = true;
                    clip.lockRootPositionXZ = true;
                }
                if (clips.Length > 0) importer.clipAnimations = clips;
            }
            importer.importBlendShapes = false;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.generateSecondaryUV = false;
            importer.meshCompression = ModelImporterMeshCompression.Off;
            importer.importCameras = true;
            importer.importLights = true;
            importer.useFileScale = true;
            importer.isReadable = true;
        }

        private void OnPostprocessModel(GameObject root) {
            if (!assetPath.StartsWith(Root + "/FBX/", StringComparison.Ordinal)) return;
            Manifest manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(ManifestPath));
            bool rigged = Path.GetFileNameWithoutExtension(assetPath).EndsWith("_Wind", StringComparison.Ordinal);
            foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>())
                SetWindWeights(filter.sharedMesh, filter.GetComponent<Renderer>(), manifest, rigged);
            foreach (SkinnedMeshRenderer skin in root.GetComponentsInChildren<SkinnedMeshRenderer>())
                SetWindWeights(skin.sharedMesh, skin, manifest, true);
        }

        private static void SetWindWeights(Mesh mesh, Renderer renderer, Manifest manifest, bool rigged) {
            if (!mesh || !renderer) return;
            Vector3[] positions = mesh.vertices;
            Color[] colors = mesh.colors;
            Vector2[] weights = new Vector2[mesh.vertexCount];
            List<Vector2> surface = new List<Vector2>();
            mesh.GetUVs(2, surface);
            if (!rigged && surface.Count == mesh.vertexCount) {
                bool[] grass = new bool[mesh.vertexCount];
                int[] parent = Enumerable.Range(0, mesh.vertexCount).ToArray();
                Func<int, int> find = i => {
                    while (parent[i] != i) { parent[i] = parent[parent[i]]; i = parent[i]; }
                    return i;
                };
                Material[] materials = renderer.sharedMaterials;
                for (int sub = 0; sub < mesh.subMeshCount; sub++) {
                    string material = sub < materials.Length && materials[sub] ? materials[sub].name : "";
                    int[] triangles = mesh.GetTriangles(sub);
                    foreach (int vertex in triangles) {
                        if (material.StartsWith("MenuVertexColor", StringComparison.Ordinal) && colors.Length == mesh.vertexCount) {
                            Color c = colors[vertex];
                            bool leaf = Mathf.Abs(c.r - .035f) + Mathf.Abs(c.g - .17f) + Mathf.Abs(c.b - .065f) < .02f ||
                                Mathf.Abs(c.r - .18f) + Mathf.Abs(c.g - .49f) + Mathf.Abs(c.b - .17f) < .02f;
                            if (leaf) weights[vertex].x = .4f;
                        } else if (material.StartsWith("MenuTextured", StringComparison.Ordinal)) {
                            int layer = Mathf.RoundToInt(surface[vertex].x);
                            if (layer >= 0 && layer < manifest.textured.Length) {
                                string name = manifest.textured[layer].name;
                                grass[vertex] = name == "grass_samples" || name == "Wood";
                            }
                        }
                    }
                    for (int t = 0; t < triangles.Length; t += 3) {
                        int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                        if (!grass[a] || !grass[b] || !grass[c]) continue;
                        parent[find(b)] = find(a);
                        parent[find(c)] = find(a);
                    }
                }
                Dictionary<int, Vector2> heights = new Dictionary<int, Vector2>();
                for (int i = 0; i < grass.Length; i++) {
                    if (!grass[i]) continue;
                    int component = find(i);
                    float height = renderer.transform.TransformPoint(positions[i]).y;
                    if (!heights.TryGetValue(component, out Vector2 range)) range = new Vector2(height, height);
                    heights[component] = new Vector2(Mathf.Min(range.x, height), Mathf.Max(range.y, height));
                }
                for (int i = 0; i < grass.Length; i++) {
                    if (!grass[i]) continue;
                    Vector2 range = heights[find(i)];
                    float height = renderer.transform.TransformPoint(positions[i]).y;
                    float bend = range.y > range.x + .00001f ? Mathf.InverseLerp(range.x, range.y, height) : 0;
                    weights[i].x = bend * bend;
                }
                if (weights.Any(w => w.x > 0)) {
                    Bounds bounds = mesh.bounds;
                    Vector3 scale = renderer.transform.lossyScale;
                    float minimum = Mathf.Max(.001f, Mathf.Min(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
                    bounds.Expand(.4f / minimum);
                    mesh.bounds = bounds;
                }
            }
            // The menu shader does not use baked lightmaps. Reuse UV1 instead of a new vertex stream.
            mesh.SetUVs(1, weights.ToList());
        }

        private static void ConfigureMenuWind() {
            string path = Root + "/Textures/MenuWindNoise.asset";
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (!texture) {
                const int size = 32;
                texture = new Texture2D(size, size, TextureFormat.RGBA32, false, true) {
                    name = "MenuWindNoise", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear
                };
                Color[] pixels = new Color[size * size];
                Func<float, float, float> periodic = (u, v) => {
                    float x = u * 4, y = v * 4;
                    return Mathf.Lerp(Mathf.Lerp(Mathf.PerlinNoise(x, y), Mathf.PerlinNoise(x - 4, y), u),
                        Mathf.Lerp(Mathf.PerlinNoise(x, y - 4), Mathf.PerlinNoise(x - 4, y - 4), u), v);
                };
                for (int y = 0; y < size; y++) for (int x = 0; x < size; x++) {
                    float u = (x + .5f) / size, v = (y + .5f) / size;
                    pixels[y * size + x] = new Color(periodic(u, v), periodic(v, 1 - u), 0, 1);
                }
                texture.SetPixels(pixels);
                texture.Apply(false, true);
                AssetDatabase.CreateAsset(texture, path);
            }
            foreach (string name in MaterialNames) {
                Material material = AssetDatabase.LoadAssetAtPath<Material>(Root + "/Materials/" + name + ".mat");
                material.SetTexture("_WindNoise", texture);
                material.SetFloat("_WindStrength", .10f);
                material.SetFloat("_WindScale", .15f);
                material.SetFloat("_WindSpeed", .35f);
                EditorUtility.SetDirty(material);
                AssetDatabase.SaveAssetIfDirty(material);
            }
        }

        private static void ConfigurePanelLights(GameObject environment, Camera camera) {
            foreach (Light area in environment.GetComponentsInChildren<Light>(true)) {
                if (area.type == LightType.Rectangle || area.type == LightType.Disc) {
                    area.enabled = false;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(area);
                }
            }
            Transform holder = environment.transform.Find("Panel Lighting");
            if (!holder) {
                holder = new GameObject("Panel Lighting").transform;
                holder.SetParent(environment.transform, false);
            }
            foreach (string name in new[] { "geometry_0.002", "Cube", "Cube.001" }) {
                Transform panel = environment.transform.Find(name);
                Renderer renderer = panel ? panel.GetComponentInChildren<Renderer>() : null;
                if (!renderer) continue;
                Transform existing = holder.Find(name + " Fill");
                Light light = existing ? existing.GetComponent<Light>() : new GameObject(name + " Fill").AddComponent<Light>();
                light.transform.SetParent(holder, false);
                Vector3 center = renderer.bounds.center;
                Vector3 front = (camera.transform.position - center).normalized;
                light.transform.position = center + front * 1.8f + Vector3.up * .45f;
                light.transform.rotation = Quaternion.LookRotation(center - light.transform.position);
                light.type = LightType.Spot;
                light.lightmapBakeType = LightmapBakeType.Realtime;
                light.color = new Color(1, .93f, .83f);
                light.intensity = 2.5f;
                light.range = 5;
                light.spotAngle = 100;
                light.innerSpotAngle = 70;
                light.shadows = LightShadows.Soft;
                light.shadowStrength = .55f;
                light.shadowBias = .025f;
                light.shadowNormalBias = .02f;
                light.cullingMask = ~0;
            }
        }

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] oldPaths) {
            if (building || !imported.Contains(ManifestPath)) return;
            ScheduleBuild();
        }

        [InitializeOnLoadMethod]
        private static void ResumeImport() {
            if (File.Exists(Root + "/MainMenuCopy.prefab") && !File.Exists("Library/MainMenuCopy/MainMenuWindLighting.complete"))
                EditorApplication.delayCall += InstallInMainMenu;
            if (File.Exists(ManifestPath) && !File.Exists("Library/MainMenuCopy/ImportSmallWindLoop.complete"))
                ScheduleBuild();
        }

        private static void ScheduleBuild() {
            if (queued || building) return;
            queued = true;
            EditorApplication.delayCall += () => { queued = false; Build(); };
        }

        private static void SaveArray(Texture2DArray array, string path, bool create) {
            if (create) AssetDatabase.CreateAsset(array, path);
            else AssetDatabase.SaveAssetIfDirty(array);
        }

        private static void EnsureFolder(string path) {
            if (AssetDatabase.IsValidFolder(path)) return;
            EnsureFolder(Path.GetDirectoryName(path).Replace('\\', '/'));
            AssetDatabase.CreateFolder(Path.GetDirectoryName(path).Replace('\\', '/'), Path.GetFileName(path));
        }

        private static Texture2DArray CreateArray(string name, IEnumerable<string> filenames, int size, bool linear) {
            string[] files = filenames.ToArray();
            Texture2DArray array = new Texture2DArray(size, size, files.Length, TextureFormat.DXT5, true, linear) {
                name = name, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4
            };
            for (int index = 0; index < files.Length; index++) {
                Texture2D texture = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear);
                if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(Root + "/Textures/" + files[index])))
                    throw new InvalidOperationException("Could not load texture: " + files[index]);
                // Texture arrays have one resolution per array. Resample with matching color space.
                if (texture.width != size || texture.height != size) {
                    RenderTexture temporary = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32,
                        linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB);
                    RenderTexture previous = RenderTexture.active;
                    bool previousSRGB = GL.sRGBWrite;
                    GL.sRGBWrite = !linear && QualitySettings.activeColorSpace == ColorSpace.Linear;
                    Graphics.Blit(texture, temporary);
                    RenderTexture.active = temporary;
                    Texture2D resized = new Texture2D(size, size, TextureFormat.RGBA32, true, linear);
                    resized.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                    resized.Apply(true, false);
                    RenderTexture.active = previous;
                    GL.sRGBWrite = previousSRGB;
                    RenderTexture.ReleaseTemporary(temporary);
                    UnityEngine.Object.DestroyImmediate(texture);
                    texture = resized;
                }
                texture.Apply(true, false);
                EditorUtility.CompressTexture(texture, TextureFormat.DXT5, TextureCompressionQuality.Best);
                Graphics.CopyTexture(texture, 0, array, index);
                UnityEngine.Object.DestroyImmediate(texture);
            }
            string path = Root + "/Textures/" + name + ".asset";
            Texture2DArray existing = AssetDatabase.LoadAssetAtPath<Texture2DArray>(path);
            if (existing) {
                EditorUtility.CopySerialized(array, existing);
                UnityEngine.Object.DestroyImmediate(array);
                EditorUtility.SetDirty(existing);
                SaveArray(existing, path, false);
                return existing;
            }
            SaveArray(array, path, true);
            return array;
        }

        private static Material CreateMaterial(string name, Shader shader, int mode) {
            string path = Root + "/Materials/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!material) {
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = shader;
            material.SetFloat("_SurfaceMode", mode);
            material.SetFloat("_Cull", 0);
            material.SetFloat("_Cutoff", .5f);
            material.enableInstancing = true;
            EditorUtility.SetDirty(material);
            return material;
        }

        [MenuItem("Arterra/Import/Rebuild MainMenuCopy")]
        public static void Build() {
            if (building || !File.Exists(ManifestPath)) return;
            building = true;
            Scene previousScene = SceneManager.GetActiveScene();
            Scene scene = default;
            try {
                Manifest manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(ManifestPath));
                EnsureFolder(Root + "/Materials");
                EnsureFolder(Root + "/Animations");
                Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(Root + "/MenuSurface.shader");
                if (!shader) throw new InvalidOperationException("MenuSurface shader is missing.");
                Material[] materials = MaterialNames.Select((name, index) => CreateMaterial(name, shader, index)).ToArray();
                materials[1].SetTexture("_BaseArray", CreateArray("MenuTextured_Base", manifest.textured.Select(x => x.baseColor), 1024, false));
                materials[2].SetTexture("_BaseArray", CreateArray("MenuPBR_Base", manifest.pbr.Select(x => x.baseColor), 1024, false));
                materials[2].SetTexture("_NormalArray", CreateArray("MenuPBR_Normal", manifest.pbr.Select(x => x.normal), 1024, true));
                materials[2].SetTexture("_SurfaceArray", CreateArray("MenuPBR_Surface", manifest.pbr.Select(x => x.surface), 1024, true));
                foreach (string file in manifest.models.Select(m => m.file).Concat(manifest.models.Where(m => m.animated).Select(m => m.windFile)).Append("SceneRig.fbx")) {
                    string path = Root + "/FBX/" + file;
                    ModelImporter importer = (ModelImporter)AssetImporter.GetAtPath(path);
                    if (!importer) throw new InvalidOperationException("FBX was not imported: " + path);
                    for (int i = 0; i < materials.Length; i++)
                        importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), MaterialNames[i]), materials[i]);
                    importer.SaveAndReimport();
                    if (Path.GetFileNameWithoutExtension(file).EndsWith("_WindClip", StringComparison.Ordinal)) {
                        AnimationClip animation = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
                            .FirstOrDefault(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal));
                        if (!animation) throw new InvalidOperationException("Missing wind take: " + file);
                        string take = importer.defaultClipAnimations.FirstOrDefault()?.takeName ?? "MainMenuCopy Unity Export";
                        importer.clipAnimations = new[] { new ModelImporterClipAnimation {
                            name = "Wind", takeName = take, firstFrame = 0,
                            lastFrame = animation.length * animation.frameRate, loopTime = true,
                            lockRootRotation = true, lockRootHeightY = true, lockRootPositionXZ = true
                        } };
                        importer.SaveAndReimport();
                    }
                }
                scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                SceneManager.SetActiveScene(scene);
                GameObject root = new GameObject("MainMenuCopy");
                // FBX importers may encode vertex RGB as sRGB. Detect this from an exported reference.
                Model reference = manifest.models.FirstOrDefault(m => m.name == "leaves" && m.hasVertexColorReference);
                if (reference != null) {
                    Mesh mesh = AssetDatabase.LoadAssetAtPath<GameObject>(Root + "/FBX/" + reference.file).GetComponentInChildren<MeshFilter>().sharedMesh;
                    Color actual = mesh.colors[0];
                    Color linear = reference.vertexColorReference;
                    Color gamma = linear.gamma;
                    float linearError = Mathf.Abs(actual.r - linear.r) + Mathf.Abs(actual.g - linear.g) + Mathf.Abs(actual.b - linear.b);
                    float gammaError = Mathf.Abs(actual.r - gamma.r) + Mathf.Abs(actual.g - gamma.g) + Mathf.Abs(actual.b - gamma.b);
                    materials[0].SetFloat("_VertexColorIsSRGB", gammaError < linearError ? 1 : 0);
                    EditorUtility.SetDirty(materials[0]);
                }
                int importedTriangles = 0;
                List<string> diagnostics = new List<string>();
                foreach (Model model in manifest.models) {
                    GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(Root + "/FBX/" + model.file);
                    if (!asset) throw new InvalidOperationException("Missing model: " + model.file);
                    GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(asset, scene);
                    instance.name = model.name;
                    instance.transform.SetParent(root.transform, false);
                    int triangles = 0;
                    IEnumerable<Mesh> meshes = instance.GetComponentsInChildren<MeshFilter>().Select(f => f.sharedMesh)
                        .Concat(instance.GetComponentsInChildren<SkinnedMeshRenderer>().Select(r => r.sharedMesh));
                    foreach (Mesh mesh in meshes) {
                        if (!mesh || mesh.vertexCount == 0 || mesh.normals.Length != mesh.vertexCount || mesh.colors.Length != mesh.vertexCount)
                            throw new InvalidOperationException("Incomplete mesh export: " + model.name);
                        List<Vector2> surface = new List<Vector2>();
                        mesh.GetUVs(2, surface);
                        if (surface.Count != mesh.vertexCount)
                            throw new InvalidOperationException("Missing surface metadata: " + model.name);
                        for (int sub = 0; sub < mesh.subMeshCount; sub++) triangles += (int)mesh.GetIndexCount(sub) / 3;
                        if (model.name == "leaves" || model.name == "Icosphere" || model.name == "Plane.001")
                            diagnostics.Add(model.name + " color=" + mesh.colors[0]);
                    }
                    if (triangles != model.triangles)
                        throw new InvalidOperationException($"Triangle mismatch for {model.name}: {triangles} vs {model.triangles}");
                    if (model.animated) {
                        AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(Root + "/FBX/" + model.windFile)
                            .OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal));
                        if (!clip || !clip.isLooping || clip.length < 1 || AnimationUtility.GetCurveBindings(clip).Length == 0)
                            throw new InvalidOperationException("Missing baked wind clip: " + model.file);
                        Animator animator = instance.GetComponent<Animator>();
                        if (!animator) animator = instance.AddComponent<Animator>();
                        string controllerPath = Root + "/Animations/" + model.name + ".controller";
                        AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
                        if (!controller) {
                            controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
                            controller.AddMotion(clip);
                        } else {
                            controller.layers[0].stateMachine.defaultState.motion = clip;
                        }
                        EditorUtility.SetDirty(controller);
                        AssetDatabase.SaveAssetIfDirty(controller);
                        animator.runtimeAnimatorController = controller;
                        animator.applyRootMotion = false;
                        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                        SkinnedMeshRenderer skin = instance.GetComponentsInChildren<SkinnedMeshRenderer>().FirstOrDefault();
                        if (!skin || skin.bones.Length == 0 || skin.sharedMesh.bindposes.Length == 0)
                            throw new InvalidOperationException("Missing skin/bind poses: " + model.file);
                        foreach (SkinnedMeshRenderer renderer in instance.GetComponentsInChildren<SkinnedMeshRenderer>())
                            renderer.updateWhenOffscreen = true;
                        Mesh firstPose = new Mesh();
                        Mesh secondPose = new Mesh();
                        clip.SampleAnimation(instance, 0);
                        skin.BakeMesh(firstPose);
                        clip.SampleAnimation(instance, clip.length * .43f);
                        skin.BakeMesh(secondPose);
                        Vector3[] firstVertices = firstPose.vertices;
                        Vector3[] secondVertices = secondPose.vertices;
                        float movement = 0;
                        for (int i = 0; i < firstVertices.Length; i++)
                            movement = Mathf.Max(movement, Vector3.Distance(firstVertices[i], secondVertices[i]));
                        UnityEngine.Object.DestroyImmediate(firstPose);
                        UnityEngine.Object.DestroyImmediate(secondPose);
                        clip.SampleAnimation(instance, 0);
                        if (movement < .00001f) throw new InvalidOperationException("Wind clip does not deform mesh: " + model.file);
                        diagnostics.Add(model.name + " wind=" + clip.length + "s bones=" + skin.bones.Length + " movement=" + movement);
                    }
                    importedTriangles += triangles;
                }
                GameObject rigAsset = AssetDatabase.LoadAssetAtPath<GameObject>(Root + "/FBX/SceneRig.fbx");
                GameObject rig = (GameObject)PrefabUtility.InstantiatePrefab(rigAsset, scene);
                rig.name = "Camera and Lighting";
                rig.transform.SetParent(root.transform, false);
                Camera camera = rig.GetComponentInChildren<Camera>();
                if (!camera) throw new InvalidOperationException("The Blender camera was not imported.");
                diagnostics.Add("Camera position=" + camera.transform.position + " rotation=" + camera.transform.rotation + " fov=" + camera.fieldOfView);
                diagnostics.AddRange(rig.GetComponentsInChildren<Light>().Select(l => l.name + " light=" + l.type + " intensity=" + l.intensity + " color=" + l.color));
                camera.tag = "MainCamera";
                camera.clearFlags = CameraClearFlags.Skybox;
                camera.nearClipPlane = .05f;
                camera.farClipPlane = 5000;
                camera.gameObject.AddComponent<UniversalAdditionalCameraData>();
                foreach (Light light in rig.GetComponentsInChildren<Light>()) {
                    if (light.type == LightType.Directional) {
                        RenderSettings.sun = light;
                        light.shadows = LightShadows.Soft;
                        light.shadowStrength = 1;
                        light.shadowBias = .03f;
                    }
                }
                string panoramaPath = Root + "/Textures/" + manifest.panorama;
                TextureImporter panoramaImporter = AssetImporter.GetAtPath(panoramaPath) as TextureImporter;
                if (panoramaImporter) {
                    panoramaImporter.maxTextureSize = 4096;
                    panoramaImporter.wrapMode = TextureWrapMode.Repeat;
                    panoramaImporter.SaveAndReimport();
                }
                Material sky = AssetDatabase.LoadAssetAtPath<Material>(Root + "/Materials/MenuSkybox.mat");
                if (!sky) {
                    sky = new Material(AssetDatabase.LoadAssetAtPath<Shader>(Root + "/MenuSkybox.shader"));
                    AssetDatabase.CreateAsset(sky, Root + "/Materials/MenuSkybox.mat");
                }
                sky.shader = AssetDatabase.LoadAssetAtPath<Shader>(Root + "/MenuSkybox.shader");
                sky.SetVector("_MapX", manifest.panoramaMapX);
                sky.SetVector("_MapY", manifest.panoramaMapY);
                sky.SetVector("_MapZ", manifest.panoramaMapZ);
                sky.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(panoramaPath));
                
                sky.SetFloat("_Exposure", 1);
                RenderSettings.skybox = sky;
                camera.gameObject.AddComponent<Skybox>().material = sky;
                RenderSettings.ambientMode = AmbientMode.Skybox;
                RenderSettings.ambientIntensity = Mathf.Max(.35f, manifest.environmentStrength);
                RenderSettings.fog = false;
                DynamicGI.UpdateEnvironment();
                ConfigurePanelLights(root, camera);
                ConfigureMenuWind();
                PrefabUtility.SaveAsPrefabAsset(root, Root + "/MainMenuCopy.prefab");
                EditorSceneManager.SaveScene(scene, "Assets/Scenes/MainMenuCopy.unity");
                foreach (Material material in materials) AssetDatabase.SaveAssetIfDirty(material);
                EditorUtility.SetDirty(sky);
                AssetDatabase.SaveAssetIfDirty(sky);
                // Compile the variants actually used by rendering the imported camera.
                RenderTexture target = new RenderTexture(1280, 720, 24);
                camera.targetTexture = target;
                camera.Render();
                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = target;
                Texture2D preview = new Texture2D(1280, 720, TextureFormat.RGB24, false);
                preview.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
                preview.Apply();
                Directory.CreateDirectory("Library/MainMenuCopy");
                File.WriteAllBytes("Library/MainMenuCopy/Preview.png", preview.EncodeToPNG());
                File.WriteAllLines("Library/MainMenuCopy/Diagnostics.txt", diagnostics);
                camera.targetTexture = null;
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(preview);
                var errors = ShaderUtil.GetShaderMessages(shader).Where(m => m.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error).ToArray();
                if (errors.Length != 0) throw new InvalidOperationException(string.Join("\n", errors.Select(e => e.message)));
                long windBytes = manifest.models.Where(m => m.animated).Sum(m => new FileInfo(Root + "/FBX/" + m.windFile).Length)
                    + Directory.GetFiles(Root + "/Animations", "*.controller").Sum(p => new FileInfo(p).Length);
                windBytes += manifest.windGeometryOverheadBytes;
                if (windBytes >= 10000000) throw new InvalidOperationException("Wind assets exceed 10 MB: " + windBytes);
                diagnostics.Add("Combined incremental skin, rig, clip and controller bytes=" + windBytes);
                File.WriteAllLines("Library/MainMenuCopy/Diagnostics.txt", diagnostics);
                File.WriteAllText("Library/MainMenuCopy/ImportSmallWindLoop.complete", "Complete");
                File.WriteAllText("Library/MainMenuCopy/ImportReport.txt",
                    $"Imported {manifest.models.Length} FBXs plus camera/light rig.\n" +
                    $"Triangles: {importedTriangles} (matches Blender).\nThree shared mesh materials.\n" +
                    "Imported normals, vertex colors, material UVs and texture-array metadata verified.\n" +
                    "Baked wind clips and skinned vertex movement verified.\nShader render has no compiler errors.\n");
                if (File.Exists("Library/MainMenuCopy/ImportError.txt")) File.Delete("Library/MainMenuCopy/ImportError.txt");
                Debug.Log("MainMenuCopy import completed: " + importedTriangles + " triangles.");
            } catch (Exception exception) {
                Directory.CreateDirectory("Library/MainMenuCopy");
                File.WriteAllText("Library/MainMenuCopy/ImportError.txt", exception.ToString());
                Debug.LogException(exception);
                throw;
            } finally {
                if (previousScene.IsValid() && previousScene.isLoaded) SceneManager.SetActiveScene(previousScene);
                if (scene.IsValid() && scene.isLoaded) EditorSceneManager.CloseScene(scene, true);
                building = false;
            }
        }

        [MenuItem("Arterra/Import/Place Environment in Main Menu")]
        public static void InstallInMainMenu() {
            const string scenePath = "Assets/Scenes/MainMenu.unity";
            Scene previous = SceneManager.GetActiveScene();
            Scene scene = SceneManager.GetSceneByPath(scenePath);
            bool opened = !scene.IsValid() || !scene.isLoaded;
            try {
                // UV1 was previously unused. Reimport once so cached meshes receive wind masks too.
                if (!File.Exists("Library/MainMenuCopy/WindWeightsImported.complete")) {
                    Manifest windManifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(ManifestPath));
                    foreach (Model model in windManifest.models)
                        AssetDatabase.ImportAsset(Root + "/FBX/" + model.file, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                    Directory.CreateDirectory("Library/MainMenuCopy");
                    File.WriteAllText("Library/MainMenuCopy/WindWeightsImported.complete", "Complete");
                }
                if (opened) scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                else if (scene.isDirty) {
                    Directory.CreateDirectory("Library/MainMenuCopy");
                    string temporaryBackup = Root + "/MainMenu-before-environment.unity";
                    if (!EditorSceneManager.SaveScene(scene, temporaryBackup, true))
                        throw new InvalidOperationException("Could not back up the open MainMenu scene.");
                    File.Copy(temporaryBackup, "Library/MainMenuCopy/MainMenu-before-environment.unity", true);
                    AssetDatabase.DeleteAsset(temporaryBackup);
                }
                SceneManager.SetActiveScene(scene);
                GameObject[] roots = scene.GetRootGameObjects();
                Camera camera = roots.SelectMany(o => o.GetComponentsInChildren<Camera>(true))
                    .FirstOrDefault(c => c.CompareTag("MainCamera"));
                if (!camera) throw new InvalidOperationException("Main menu camera is missing.");
                int controlsBefore = roots.Sum(o => o.GetComponentsInChildren<UnityEngine.UI.Selectable>(true).Length);
                GameObject environment = roots.FirstOrDefault(o => o.name == "MainMenuEnvironment" ||
                    PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(o) == Root + "/MainMenuCopy.prefab");
                if (!environment) {
                    GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Root + "/MainMenuCopy.prefab");
                    environment = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                    environment.name = "MainMenuEnvironment";
                }
                environment.name = "MainMenuEnvironment";
                environment.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                environment.transform.localScale = Vector3.one;
                Camera reference = environment.GetComponentInChildren<Camera>(true);
                if (!reference) throw new InvalidOperationException("The environment prefab has no Blender camera.");
                camera.transform.SetPositionAndRotation(reference.transform.position, reference.transform.rotation);
                camera.fieldOfView = reference.fieldOfView;
                camera.nearClipPlane = reference.nearClipPlane;
                camera.farClipPlane = reference.farClipPlane;
                camera.orthographic = false;
                camera.clearFlags = CameraClearFlags.Skybox;
                foreach (Camera duplicate in environment.GetComponentsInChildren<Camera>(true)) {
                    duplicate.enabled = false;
                    duplicate.tag = "Untagged";
                    PrefabUtility.RecordPrefabInstancePropertyModifications(duplicate);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(duplicate.gameObject);
                }
                foreach (AudioListener duplicate in environment.GetComponentsInChildren<AudioListener>(true))
                    duplicate.enabled = false;
                // Decorative geometry must not appear in the world-selection preview camera.
                int environmentLayer = LayerMask.NameToLayer("Ignore Raycast");
                foreach (Renderer renderer in environment.GetComponentsInChildren<Renderer>(true)) {
                    renderer.gameObject.layer = environmentLayer;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(renderer.gameObject);
                }
                foreach (Camera preview in roots.SelectMany(o => o.GetComponentsInChildren<Camera>(true)))
                    if (preview != camera && preview.targetTexture) preview.cullingMask &= ~(1 << environmentLayer);
                camera.cullingMask |= 1 << environmentLayer;
                foreach (Light oldLight in roots.SelectMany(o => o.GetComponentsInChildren<Light>(true))) {
                    if (oldLight.transform.IsChildOf(environment.transform)) continue;
                    if (oldLight.type == LightType.Directional) oldLight.enabled = false;
                }
                Light sun = environment.GetComponentsInChildren<Light>(true).FirstOrDefault(l => l.type == LightType.Directional);
                foreach (Light light in environment.GetComponentsInChildren<Light>(true)) {
                    light.cullingMask = ~0;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(light);
                }
                RenderSettings.sun = sun;
                ConfigurePanelLights(environment, camera);
                ConfigureMenuWind();
                Material sky = AssetDatabase.LoadAssetAtPath<Material>(Root + "/Materials/MenuSkybox.mat");
                Manifest manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(ManifestPath));
                foreach (string axis in new[] { "X", "Y", "Z" }) {
                    Vector4 expected = axis == "X" ? manifest.panoramaMapX : axis == "Y" ? manifest.panoramaMapY : manifest.panoramaMapZ;
                    if (Vector4.Distance(sky.GetVector("_Map" + axis), expected) > .00001f)
                        throw new InvalidOperationException("Panorama mapping differs from the Blender export.");
                }
                RenderSettings.skybox = sky;
                RenderSettings.ambientMode = AmbientMode.Trilight;
                RenderSettings.ambientIntensity = manifest.environmentStrength;
                RenderSettings.fog = false;
                Skybox cameraSky = camera.GetComponent<Skybox>();
                if (!cameraSky) cameraSky = camera.gameObject.AddComponent<Skybox>();
                cameraSky.material = sky;
                foreach (UnityEngine.Video.VideoPlayer video in roots.SelectMany(o => o.GetComponentsInChildren<UnityEngine.Video.VideoPlayer>(true))) {
                    video.Stop();
                    video.gameObject.SetActive(false);
                }
                int controlsAfter = scene.GetRootGameObjects().Sum(o => o.GetComponentsInChildren<UnityEngine.UI.Selectable>(true).Length);
                if (controlsBefore != controlsAfter) throw new InvalidOperationException("Existing menu controls changed.");
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                Directory.CreateDirectory("Library/MainMenuCopy");
                RenderTexture target = new RenderTexture(1280, 720, 24);
                RenderTexture oldTarget = camera.targetTexture;
                RenderTexture oldActive = RenderTexture.active;
                camera.targetTexture = target;
                Canvas.ForceUpdateCanvases();
                camera.Render();
                RenderTexture.active = target;
                Texture2D image = new Texture2D(1280, 720, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
                image.Apply();
                File.WriteAllBytes("Library/MainMenuCopy/MainMenuPreview.png", image.EncodeToPNG());
                camera.targetTexture = oldTarget;
                RenderTexture.active = oldActive;
                UnityEngine.Object.DestroyImmediate(image);
                UnityEngine.Object.DestroyImmediate(target);
                Shader menuShader = AssetDatabase.LoadAssetAtPath<Shader>(Root + "/MenuSurface.shader");
                var shaderErrors = ShaderUtil.GetShaderMessages(menuShader).Where(m => m.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error).ToArray();
                if (shaderErrors.Length != 0) throw new InvalidOperationException(string.Join("\n", shaderErrors.Select(e => e.message)));
                List<string> windReport = new List<string>();
                int totalWind = 0, totalPinned = 0;
                foreach (MeshFilter filter in environment.GetComponentsInChildren<MeshFilter>()) {
                    List<Vector2> wind = new List<Vector2>();
                    filter.sharedMesh.GetUVs(1, wind);
                    int moving = wind.Count(w => w.x > .00001f);
                    totalWind += moving; totalPinned += wind.Count - moving;
                    if (moving > 0) windReport.Add(filter.name + ": " + moving + " wind vertices");
                }
                if (totalWind == 0) throw new InvalidOperationException("No foliage wind weights were imported.");
                foreach (SkinnedMeshRenderer skin in environment.GetComponentsInChildren<SkinnedMeshRenderer>()) {
                    List<Vector2> wind = new List<Vector2>(); skin.sharedMesh.GetUVs(1, wind);
                    if (wind.Any(w => w.x > 0)) throw new InvalidOperationException("Rigged tree received duplicate shader wind.");
                }
                windReport.Add("Moving=" + totalWind + "; pinned=" + totalPinned + "; real-time panel spots=" + environment.GetComponentsInChildren<Light>().Count(l => l.enabled && l.type == LightType.Spot));
                File.WriteAllLines("Library/MainMenuCopy/WindLightingReport.txt", windReport);
                File.WriteAllText("Library/MainMenuCopy/MainMenuWindLighting.complete",
                    "Environment prefab placed in MainMenu.\nBlender camera and all panorama mapping rows verified.\n" +
                    "Existing UI controls preserved: " + controlsAfter + ".\nVideo backdrop disabled; selection preview camera excludes environment geometry.\n");
                if (File.Exists("Library/MainMenuCopy/MainMenuInstallError.txt")) File.Delete("Library/MainMenuCopy/MainMenuInstallError.txt");
                Debug.Log("MainMenu environment and Blender panorama installed.");
            } catch (Exception exception) {
                Directory.CreateDirectory("Library/MainMenuCopy");
                File.WriteAllText("Library/MainMenuCopy/MainMenuInstallError.txt", exception.ToString());
                Debug.LogException(exception);
            } finally {
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
                if (opened && scene.IsValid() && scene.isLoaded) EditorSceneManager.CloseScene(scene, true);
            }
        }
    }
}
