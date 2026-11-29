using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Arterra.Editor {
    // Required on fresh imports: Unity does not retain generated UV1 wind masks in source FBXs.
    public class MainMenuCopyImporter : AssetPostprocessor {
        private const string Root = "Assets/Prefabs/MainMenu";
        [Serializable] private class Layer { public string name; }
        [Serializable] private class Manifest { public Layer[] textured; }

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
            Manifest manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(Path.Combine(Application.dataPath, "Prefabs/MainMenu/Export.json")));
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

    }
}
