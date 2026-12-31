using UnityEngine;

namespace Arterra.Engine.Rendering {
    public struct FrustumLightVolumeCpuData {
        public Matrix4x4 wsToFs;
        public Matrix4x4 fsToWs;
        public Vector3Int size;
        public float depthStep;
    }

    public static class FrustumLightVolumeBuilder {
        const float DirectionEpsilon = 1e-6f;
        const float RectExtentEpsilon = 1e-5f;

        public static Vector3 GetGridSpacing(Camera camera, Vector3 lightDirection, float atmosphereRadius, int columns, int layers) {
            Matrix4x4 worldToLight = GetLightFrame(lightDirection).inverse;
            Bounds bounds = GetProjectedBounds(camera, worldToLight, atmosphereRadius);
            float cameraDepth = worldToLight.MultiplyPoint3x4(camera.transform.position).z;
            return new Vector3(
                Mathf.Max(bounds.size.x, RectExtentEpsilon) / Mathf.Max(columns, 1),
                Mathf.Max(bounds.size.y, RectExtentEpsilon) / Mathf.Max(columns, 1),
                Mathf.Max(cameraDepth + atmosphereRadius - bounds.min.z, RectExtentEpsilon) / Mathf.Max(layers - 1, 1)
            );
        }

        public static FrustumLightVolumeCpuData Build(Camera camera, Vector3 lightDirection, float atmosphereRadius, Vector3 spacing, int maxSize) {
            Matrix4x4 lightToWorld = GetLightFrame(lightDirection);
            Matrix4x4 worldToLight = lightToWorld.inverse;
            Bounds bounds = GetProjectedBounds(camera, worldToLight, atmosphereRadius);
            float cameraDepth = worldToLight.MultiplyPoint3x4(camera.transform.position).z;
            float farDepth = cameraDepth + atmosphereRadius;

            // Widen the spacing if needed to fit the footprint and its boundary padding in the texture.
            var extent = new Vector3(bounds.size.x, bounds.size.y, farDepth - bounds.min.z);
            spacing = Vector3.Max(spacing, extent / (maxSize - 3));

            // Include the neighboring column centers needed to interpolate at the footprint edges.
            int minX = Mathf.FloorToInt(bounds.min.x / spacing.x - 0.5f);
            int minY = Mathf.FloorToInt(bounds.min.y / spacing.y - 0.5f);
            int maxX = Mathf.CeilToInt(bounds.max.x / spacing.x - 0.5f);
            int maxY = Mathf.CeilToInt(bounds.max.y / spacing.y - 0.5f);
            int minDepth = Mathf.FloorToInt(bounds.min.z / spacing.z);
            int maxDepth = Mathf.CeilToInt(farDepth / spacing.z);
            var size = new Vector3Int(maxX - minX + 1, maxY - minY + 1, maxDepth - minDepth + 1);

            // XY are footprint UVs; Z is the layer coordinate, increasing away from the light.
            Matrix4x4 lightToFs = Matrix4x4.identity;
            lightToFs.m00 = 1.0f / (size.x * spacing.x);
            lightToFs.m11 = 1.0f / (size.y * spacing.y);
            lightToFs.m03 = -(float)minX / size.x;
            lightToFs.m13 = -(float)minY / size.y;
            lightToFs.m22 = -1.0f / spacing.z;
            lightToFs.m23 = maxDepth;

            return new FrustumLightVolumeCpuData {
                wsToFs = lightToFs * worldToLight,
                fsToWs = lightToWorld * lightToFs.inverse,
                size = size,
                depthStep = spacing.z
            };
        }

        static Matrix4x4 GetLightFrame(Vector3 lightDirection) {
            Vector3 dir = lightDirection.sqrMagnitude > DirectionEpsilon ? lightDirection.normalized : Vector3.up;
            return BuildLightToWorld(Vector3.zero, dir);
        }

        public static void DrawFrustumShadowFootprintGizmos(Camera camera, Vector3 lightDirection, float atmosphereRadius, Color color) {
            if (camera == null) {
                return;
            }

            Matrix4x4 lightToWorld = GetLightFrame(lightDirection);
            Bounds bounds = GetProjectedBounds(camera, lightToWorld.inverse, atmosphereRadius);
            Vector3 p00 = lightToWorld.MultiplyPoint3x4(bounds.min);
            Vector3 p10 = lightToWorld.MultiplyPoint3x4(new Vector3(bounds.max.x, bounds.min.y, bounds.min.z));
            Vector3 p11 = lightToWorld.MultiplyPoint3x4(new Vector3(bounds.max.x, bounds.max.y, bounds.min.z));
            Vector3 p01 = lightToWorld.MultiplyPoint3x4(new Vector3(bounds.min.x, bounds.max.y, bounds.min.z));

            Color prevColor = Gizmos.color;
            Gizmos.color = color;
            Gizmos.DrawLine(p00, p10);
            Gizmos.DrawLine(p10, p11);
            Gizmos.DrawLine(p11, p01);
            Gizmos.DrawLine(p01, p00);

            float marker = Mathf.Max(atmosphereRadius * 0.01f, 1.0f);
            Gizmos.DrawWireSphere(p00, marker);
            Gizmos.DrawWireSphere(p10, marker);
            Gizmos.DrawWireSphere(p11, marker);
            Gizmos.DrawWireSphere(p01, marker);
            Gizmos.color = prevColor;
        }

        static Matrix4x4 BuildLightToWorld(Vector3 origin, Vector3 forward) {
            Vector3 upHint = Mathf.Abs(Vector3.Dot(forward, Vector3.up)) > 0.99f ? Vector3.right : Vector3.up;
            Vector3 right = Vector3.Cross(upHint, forward).normalized;
            Vector3 up = Vector3.Cross(forward, right).normalized;
            Quaternion rotation = Quaternion.LookRotation(forward, up);
            return Matrix4x4.TRS(origin, rotation, Vector3.one);
        }

        static Bounds GetProjectedBounds(Camera camera, Matrix4x4 worldToLight, float radius) {
            Vector3 center = worldToLight.MultiplyPoint3x4(camera.transform.position);
            var bounds = new Bounds(center, Vector3.zero);
            if (camera.orthographic) {
                for (int y = 0; y <= 1; y++) {
                    for (int x = 0; x <= 1; x++) {
                        Ray ray = camera.ViewportPointToRay(new Vector3(x, y, 0));
                        Vector3 origin = ray.origin - camera.transform.forward * camera.nearClipPlane;
                        bounds.Encapsulate(worldToLight.MultiplyPoint3x4(origin));
                        bounds.Encapsulate(worldToLight.MultiplyPoint3x4(origin + ray.direction * radius));
                    }
                }
                return bounds;
            }

            Vector3 bottomLeft = camera.transform.InverseTransformDirection(camera.ViewportPointToRay(Vector3.zero).direction);
            Vector3 topRight = camera.transform.InverseTransformDirection(camera.ViewportPointToRay(Vector3.one).direction);
            var minSlope = new Vector2(bottomLeft.x / bottomLeft.z, bottomLeft.y / bottomLeft.z);
            var maxSlope = new Vector2(topRight.x / topRight.z, topRight.y / topRight.z);
            Vector3 min = center;
            Vector3 max = center;
            for (int axis = 0; axis < 3; axis++) {
                Vector3 direction = camera.transform.InverseTransformDirection(worldToLight.GetRow(axis));
                min[axis] -= radius * Mathf.Max(ProjectedMaximum(-direction, minSlope, maxSlope), 0f);
                max[axis] += radius * Mathf.Max(ProjectedMaximum(direction, minSlope, maxSlope), 0f);
            }
            bounds.SetMinMax(min, max);
            return bounds;
        }

        // The spherical frustum can reach its projected extrema between its four corner rays.
        static float ProjectedMaximum(Vector3 axis, Vector2 min, Vector2 max) {
            float result = float.NegativeInfinity;
            for (int i = 0; i < 4; i++) {
                float x = (i & 1) == 0 ? min.x : max.x;
                float y = (i & 2) == 0 ? min.y : max.y;
                result = Mathf.Max(result, Vector3.Dot(axis, new Vector3(x, y, 1).normalized));
                float denominator = axis.x * x + axis.z;
                if (Mathf.Abs(denominator) > DirectionEpsilon) {
                    float edgeY = axis.y * (1 + x * x) / denominator;
                    if (edgeY >= min.y && edgeY <= max.y)
                        result = Mathf.Max(result, Vector3.Dot(axis, new Vector3(x, edgeY, 1).normalized));
                }
                denominator = axis.y * y + axis.z;
                if (Mathf.Abs(denominator) > DirectionEpsilon) {
                    float edgeX = axis.x * (1 + y * y) / denominator;
                    if (edgeX >= min.x && edgeX <= max.x)
                        result = Mathf.Max(result, Vector3.Dot(axis, new Vector3(edgeX, y, 1).normalized));
                }
            }
            if (axis.z > DirectionEpsilon) {
                var slope = new Vector2(axis.x / axis.z, axis.y / axis.z);
                if (slope.x >= min.x && slope.x <= max.x && slope.y >= min.y && slope.y <= max.y)
                    result = Mathf.Max(result, axis.magnitude);
            }
            return result;
        }

    }
}
