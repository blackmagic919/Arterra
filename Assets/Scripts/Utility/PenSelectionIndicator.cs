using Arterra.Core.Storage;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Arterra.GamePlay.UI {
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    internal sealed class PenSelectionIndicator : MonoBehaviour {
        private const float CrossRadius = 4.5f;
        private const float CornerRadius = 8.5f;
        private const float RingMinRadius = 13f;
        private const float RingMaxRadius = 21f;
        private const float PulsePeriod = 1.1f;

        private static readonly Color32 Outline = new(13, 24, 28, 216);
        private static readonly Color32 GridColor = new(191, 230, 226, 230);
        private static readonly Color32 EdgeColor = new(191, 230, 226, 178);
        private static readonly Color32 CornerColor = new(220, 255, 247, 255);
        private static readonly Color32 SelectedColor = new(255, 211, 127, 255);
        private static readonly Color32 LimitGlow = new(255, 32, 45, 92);
        private static readonly Vector2[] Diamond = { Vector2.up, Vector2.right, Vector2.down, Vector2.left };
        private static readonly Vector2[] Circle = CreateCircle();

        private readonly Vector3[] boxCorners = new Vector3[8];
        private readonly List<Vector3> vertices = new();
        private readonly List<Color32> colors = new();
        private readonly List<int> triangles = new();
        private Vector3Int min;
        private Vector3Int max;
        private uint selected;
        private float pulseStart;
        private int volumeLimitFrame = -1;
        private bool showVolumeLimit;
        private Camera playerCamera;
        private Vector3 rightPerPixel;
        private Vector3 upPerPixel;
        private Mesh mesh;
        private Material material;

        private Color32 OutlineTint => showVolumeLimit ? LimitGlow : Outline;
        private float OutlineScale => showVolumeLimit ? 1.8f : 1f;

        public static PenSelectionIndicator Create() {
            var indicator = new GameObject("Pen Selection");
            indicator.SetActive(false);
            return indicator.AddComponent<PenSelectionIndicator>();
        }

        private void Awake() {
            var shader = Resources.Load<Shader>("Prefabs/GameUI/Effects/PenSelectionOverlay");
            if (shader == null) {
                Debug.LogError("Pen selection overlay shader is missing.", this);
                enabled = false;
                return;
            }

            mesh = new Mesh { name = "Pen Selection", indexFormat = IndexFormat.UInt32 };
            mesh.MarkDynamic();
            GetComponent<MeshFilter>().sharedMesh = mesh;
            material = new Material(shader);
            var renderer = GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.allowOcclusionWhenDynamic = false;

            var cameraMount = PlayerHandler.Camera;
            if (cameraMount != null && cameraMount.childCount > 0)
                playerCamera = cameraMount.GetChild(0).GetComponent<Camera>();
        }

        private void OnDestroy() {
            Destroy(mesh);
            Destroy(material);
        }

        public static float3 GetPreviewCorner(Bounds bounds, uint corner) {
            float3 lower = (float3)bounds.min - 0.5f;
            float3 upper = (float3)bounds.max + 0.5f;
            return new float3((corner & 1) == 0 ? lower.x : upper.x,
                (corner & 2) == 0 ? lower.y : upper.y, (corner & 4) == 0 ? lower.z : upper.z);
        }

        public void Show(Bounds bounds, uint activeCorner, bool restartPulse) {
            min = Vector3Int.RoundToInt(bounds.min);
            max = Vector3Int.RoundToInt(bounds.max);
            selected = activeCorner;
            transform.position = CPUMapManager.GSToWS((float3)bounds.center);
            for (uint corner = 0; corner < boxCorners.Length; corner++)
                boxCorners[corner] = CPUMapManager.GSToWS(GetPreviewCorner(bounds, corner));
            if (restartPulse) pulseStart = Time.unscaledTime;
            gameObject.SetActive(true);
        }

        // The drag callback renews the warning only while it rejects the proposed bounds.
        public void ShowVolumeLimit() => volumeLimitFrame = Time.frameCount;

        private void LateUpdate() {
            mesh.Clear();
            Camera view = playerCamera != null && playerCamera.isActiveAndEnabled ? playerCamera : Camera.main;
            if (view == null || view.pixelWidth == 0 || view.pixelHeight == 0) return;

            vertices.Clear();
            colors.Clear();
            triangles.Clear();
            showVolumeLimit = volumeLimitFrame == Time.frameCount;

            // Perspective strokes use their view depth to keep a constant width on screen.
            Matrix4x4 projection = view.projectionMatrix;
            rightPerPixel = view.transform.right * (2f / (Mathf.Abs(projection.m00) * view.pixelWidth));
            upPerPixel = view.transform.up * (2f / (Mathf.Abs(projection.m11) * view.pixelHeight));
            BuildPreview(view);
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
        }

        private void BuildPreview(Camera view) {
            Rect rect = view.pixelRect;
            const float margin = RingMaxRadius + 5f;
            rect.Set(rect.x - margin, rect.y - margin, rect.width + 2 * margin, rect.height + 2 * margin);

            for (int corner = 0; corner < boxCorners.Length; corner++) {
                // Each unset bit gives one edge to the adjacent corner on that axis.
                for (int axis = 1; axis <= 4; axis <<= 1) {
                    if ((corner & axis) == 0)
                        DrawEdge(view, boxCorners[corner], boxCorners[corner | axis]);
                }
            }

            for (int x = min.x; x <= max.x; x++) {
                for (int y = min.y; y <= max.y; y++) {
                    for (int z = min.z; z <= max.z; z++) {
                        Vector3 world = CPUMapManager.GSToWS(new float3(x, y, z));
                        if (TryGetMarker(view, rect, world, out Marker center))
                            DrawCross(center);
                    }
                }
            }

            for (uint corner = 0; corner < boxCorners.Length; corner++) {
                if (corner != selected && TryGetMarker(view, rect, boxCorners[corner], out Marker center))
                    DrawOutline(center, Diamond, CornerRadius, CornerColor);
            }

            if (!TryGetMarker(view, rect, boxCorners[selected], out Marker active)) return;
            DrawOutline(active, Diamond, CornerRadius, SelectedColor);
            float progress = Mathf.Repeat((Time.unscaledTime - pulseStart) / PulsePeriod, 1f);
            float pulse = 0.5f - 0.5f * Mathf.Cos(progress * Mathf.PI * 2f);
            DrawOutline(active, Circle, Mathf.Lerp(RingMinRadius, RingMaxRadius, pulse), SelectedColor);
        }

        private bool TryGetMarker(Camera view, Rect rect, Vector3 point, out Marker marker) {
            marker = default;
            Vector3 screen = view.WorldToScreenPoint(point);
            if (screen.z < view.nearClipPlane || screen.z > view.farClipPlane || !rect.Contains(screen)) return false;
            marker = MakeMarker(view, point, screen.z);
            return true;
        }

        private Marker MakeMarker(Camera view, Vector3 point, float depth) {
            float scale = view.orthographic ? 1f : depth;
            return new Marker(point - transform.position, rightPerPixel * scale, upPerPixel * scale);
        }

        private void DrawEdge(Camera view, Vector3 start, Vector3 end) {
            Vector3 screenStart = view.WorldToScreenPoint(start);
            Vector3 screenEnd = view.WorldToScreenPoint(end);
            float near = view.nearClipPlane;
            float far = view.farClipPlane;
            float minDepth = Mathf.Min(screenStart.z, screenEnd.z);
            float maxDepth = Mathf.Max(screenStart.z, screenEnd.z);
            if (maxDepth < near || minDepth > far) return;

            // Clip in world space to keep edges in front of the camera from flipping across the screen.
            if (minDepth < near || maxDepth > far) {
                float startDepth = screenStart.z;
                float endDepth = screenEnd.z;
                float startT = (Mathf.Clamp(startDepth, near, far) - startDepth) / (endDepth - startDepth);
                float endT = (Mathf.Clamp(endDepth, near, far) - startDepth) / (endDepth - startDepth);
                Vector3 clippedStart = Vector3.LerpUnclamped(start, end, startT);
                end = Vector3.LerpUnclamped(start, end, endT);
                start = clippedStart;
                screenStart = view.WorldToScreenPoint(start);
                screenEnd = view.WorldToScreenPoint(end);
            }

            Vector2 direction = ((Vector2)screenEnd - (Vector2)screenStart).normalized;
            Vector2 perpendicular = new Vector2(-direction.y, direction.x);
            Marker a = MakeMarker(view, start, screenStart.z);
            Marker b = MakeMarker(view, end, screenEnd.z);
            Vector2 outline = perpendicular * (2.2f * OutlineScale);
            AddQuad(a.Offset(outline), b.Offset(outline), b.Offset(-outline), a.Offset(-outline), OutlineTint);
            Vector2 stroke = perpendicular * 1.15f;
            AddQuad(a.Offset(stroke), b.Offset(stroke), b.Offset(-stroke), a.Offset(-stroke), StrokeTint(EdgeColor));
        }

        private void DrawCross(Marker center) {
            DrawCrossStroke(center, CrossRadius + OutlineScale, 2.1f * OutlineScale, OutlineTint);
            DrawCrossStroke(center, CrossRadius, 1.1f, StrokeTint(GridColor));
        }

        private void DrawCrossStroke(Marker center, float radius, float halfWidth, Color32 tint) {
            AddQuad(center.Offset(-radius, halfWidth), center.Offset(radius, halfWidth),
                center.Offset(radius, -halfWidth), center.Offset(-radius, -halfWidth), tint);
            AddQuad(center.Offset(-halfWidth, radius), center.Offset(halfWidth, radius),
                center.Offset(halfWidth, -radius), center.Offset(-halfWidth, -radius), tint);
        }

        private void DrawOutline(Marker center, Vector2[] directions, float radius, Color32 tint) {
            DrawLoop(center, directions, radius, 2.4f * OutlineScale, OutlineTint);
            DrawLoop(center, directions, radius, 1.25f, StrokeTint(tint));
        }

        private Color32 StrokeTint(Color32 tint) => showVolumeLimit ? new Color32(255, 70, 75, tint.a) : tint;

        private void DrawLoop(Marker center, Vector2[] directions, float radius, float halfWidth, Color32 tint) {
            Vector2 previous = directions[directions.Length - 1];
            foreach (Vector2 next in directions) {
                AddQuad(center.Offset(previous * (radius + halfWidth)), center.Offset(next * (radius + halfWidth)),
                    center.Offset(next * (radius - halfWidth)), center.Offset(previous * (radius - halfWidth)), tint);
                previous = next;
            }
        }

        private void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color32 tint) {
            int start = vertices.Count;
            vertices.Add(a);
            vertices.Add(b);
            vertices.Add(c);
            vertices.Add(d);
            for (int i = 0; i < 4; i++) colors.Add(tint);
            triangles.Add(start);
            triangles.Add(start + 1);
            triangles.Add(start + 2);
            triangles.Add(start + 2);
            triangles.Add(start + 3);
            triangles.Add(start);
        }

        private readonly struct Marker {
            private readonly Vector3 center;
            private readonly Vector3 right;
            private readonly Vector3 up;

            public Marker(Vector3 center, Vector3 right, Vector3 up) {
                this.center = center;
                this.right = right;
                this.up = up;
            }

            public Vector3 Offset(float x, float y) => center + right * x + up * y;
            public Vector3 Offset(Vector2 offset) => Offset(offset.x, offset.y);
        }

        private static Vector2[] CreateCircle() {
            var directions = new Vector2[40];
            for (int index = 0; index < directions.Length; index++) {
                float angle = index * (Mathf.PI * 2f / directions.Length);
                directions[index] = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
            }
            return directions;
        }
    }
}
