#if UNITY_EDITOR
using System;
using Unity.Mathematics;

namespace Arterra.GamePlay.Interaction {
    internal static class TerrainColliderChecks {
        [UnityEditor.MenuItem("Tools/Arterra/Check Terrain Collider")]
        internal static void Run() {
            static void Check(bool ok, string message) {
                if (!ok) throw new InvalidOperationException(message);
            }

            // Repeated two-ULP upward corrections at grid height 59 previously accumulated gravity.
            float3 correction = new(0, 1f / 131072, 0);
            float3 falling = new(.5f, -2440.21265f, -.25f);
            for (int i = 0; i < 100; i++) {
                double? restoredTravel = i == 0 ? correction.y : null;
                falling = TerrainCollider.TerrainContactVelocity(falling, correction, restoredTravel, out float impact);
                Check(impact == (i == 0 ? 0 : 9.81f * .02f) && math.all(falling == new float3(.5f, 0, -.25f)),
                    "Unstable support or false impact");
                falling.y -= 9.81f * .02f;
            }
            foreach (double? travel in new double?[] { null, .24 }) {
                Check(TerrainCollider.TerrainContactVelocity(new float3(0,-12,0), correction, travel,
                    out float landing).y == 0 && landing == 12, "Tiny correction suppressed a real landing");
            }
            Check(TerrainCollider.TerrainContactVelocity(falling, default, null, out _).y == falling.y
                && TerrainCollider.TerrainContactVelocity(-falling, correction, null, out _).y == -falling.y,
                "No contact or upward motion was changed");

            Console.WriteLine("Terrain collider checks passed.");
        }
    }
}
#endif
