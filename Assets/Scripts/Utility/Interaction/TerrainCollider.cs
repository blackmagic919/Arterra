using UnityEngine;
using Unity.Mathematics;
using System;
using static EntityJob;
using Newtonsoft.Json;
using static Arterra.Core.Storage.CPUMapManager;
using Arterra.Data.Entity;
using System.Collections.Generic;
using Arterra.Data.Entity.Behavior;
using Arterra.Core.Events;
using Arterra.Utils;
using Arterra.Core.Network;

/*
Future Note: Make this done on a job system
(Someone good at math do this) ->
Sample from a simplex rather than a grid(should be faster)
*/
namespace Arterra.GamePlay.Interaction {
    [System.Serializable]
    public class TerrainCollider {
        public const float BaseFriction = 12.5f;
        private const int TerrainCubeSampleCount = 8;
        private const int TerrainQuadSampleCount = 4;
        public static readonly float3 VerticalCollisionBias = new(0, 0.0f, 0);
        public const string DefaultGravityState = "TerrainCollider::Default";
        public Transform transform;
        public StateStack<bool> gravityStack;

        [JsonIgnore]
        public bool UseGravity => gravityStack?.CurrentState ?? true;

        public bool useGravity {
            get => UseGravity;
            set => SetGravityState(DefaultGravityState, GravityPriority.Default, value);
        }

        public static class GravityPriority {
            public const int Default = 0;
            public const int StateMachine = 100;
            public const int Movement = 200;
            public const int Environment = 300;
            public const int Override = 400;
        }

        public void SetGravityState(string name, int priority, bool state) {
            EnsureGravityStack();
            gravityStack.Set(name, priority, state);
        }

        public bool RemoveGravityState(string name) {
            if (gravityStack == null) return false;
            return gravityStack.Remove(name);
        }

        private void EnsureGravityStack() {
            if (gravityStack != null) return;
            gravityStack = new StateStack<bool>(true, 8);
            gravityStack.Set(DefaultGravityState, GravityPriority.Default, true);
        }

        private unsafe static void SampleTerrainCube(in int3 lower, int* samples) {
            int3 upper = lower + 1;
            samples[0] = SampleTerrain(lower);
            samples[1] = SampleTerrain(new int3(lower.x, lower.y, upper.z));
            samples[2] = SampleTerrain(new int3(lower.x, upper.y, lower.z));
            samples[3] = SampleTerrain(new int3(lower.x, upper.y, upper.z));
            samples[4] = SampleTerrain(new int3(upper.x, lower.y, lower.z));
            samples[5] = SampleTerrain(new int3(upper.x, lower.y, upper.z));
            samples[6] = SampleTerrain(new int3(upper.x, upper.y, lower.z));
            samples[7] = SampleTerrain(upper);
        }

        private unsafe static void SampleTerrainQuad(in int2 lower, in int3x3 transform, int axis, int* samples) {
            int2 upper = lower + 1;
            samples[0] = SampleTerrain(math.mul(transform, new int3(lower.x, lower.y, axis)));
            samples[1] = SampleTerrain(math.mul(transform, new int3(upper.x, lower.y, axis)));
            samples[2] = SampleTerrain(math.mul(transform, new int3(lower.x, upper.y, axis)));
            samples[3] = SampleTerrain(math.mul(transform, new int3(upper.x, upper.y, axis)));
        }

        public unsafe static float3 TrilinearDisplacement(in float3 posGS) {
            //Calculate Density
            int3 lower = (int3)math.floor(posGS);
            float3 delta = posGS - lower;
            int* samples = stackalloc int[TerrainCubeSampleCount];
            SampleTerrainCube(lower, samples);

            float c00 = samples[0] * (1 - delta.x) + samples[4] * delta.x;
            float c01 = samples[1] * (1 - delta.x) + samples[5] * delta.x;
            float c10 = samples[2] * (1 - delta.x) + samples[6] * delta.x;
            float c11 = samples[3] * (1 - delta.x) + samples[7] * delta.x;

            float c0 = c00 * (1 - delta.y) + c10 * delta.y;
            float c1 = c01 * (1 - delta.y) + c11 * delta.y;
            float density = c0 * (1 - delta.z) + c1 * delta.z;
            if (density < IsoValue) return float3.zero;

            //Calculate the normal
            float xL = (samples[4] - samples[0]) * (1 - delta.y) + (samples[6] - samples[2]) * delta.y;
            float xU = (samples[5] - samples[1]) * (1 - delta.y) + (samples[7] - samples[3]) * delta.y;
            float yL = (samples[2] - samples[0]) * (1 - delta.z) + (samples[3] - samples[1]) * delta.z;
            float yU = (samples[6] - samples[4]) * (1 - delta.z) + (samples[7] - samples[5]) * delta.z;
            float zL = (samples[1] - samples[0]) * (1 - delta.x) + (samples[5] - samples[4]) * delta.x;
            float zU = (samples[3] - samples[2]) * (1 - delta.x) + (samples[7] - samples[6]) * delta.x;

            float xC = xL * (1 - delta.z) + xU * delta.z;
            float yC = yL * (1 - delta.x) + yU * delta.x;
            float zC = zL * (1 - delta.y) + zU * delta.y;

            //Because the density increases towards ground, we need to invert the normal
            float3 normal = -new float3(xC, yC, zC);
            if (math.all(normal == 0)) return normal;
            normal = math.normalize(normal);
            return normal * TrilinearGradientLength(density, posGS, normal);
        }

        public unsafe static float2 BilinearDisplacement(in float2 posGS, in int3x3 transform, int axis) {
            int2 lower = (int2)math.floor(posGS);
            float2 delta = posGS - lower;
            int* samples = stackalloc int[TerrainQuadSampleCount];
            SampleTerrainQuad(lower, transform, axis, samples);

            float c0 = samples[0] * (1 - delta.x) + samples[1] * delta.x;
            float c1 = samples[2] * (1 - delta.x) + samples[3] * delta.x;
            float density = c0 * (1 - delta.y) + c1 * delta.y;
            if (density < IsoValue) return float2.zero;

            //Bilinear Normal
            float xC = (samples[1] - samples[0]) * (1 - delta.y) + (samples[3] - samples[2]) * delta.y;
            float yC = (samples[2] - samples[0]) * (1 - delta.x) + (samples[3] - samples[1]) * delta.x;

            float2 normal = -new float2(xC, yC);
            if (math.all(normal == 0)) return normal;
            normal = math.normalize(normal);
            return normal * BilinearGradientLength(density, posGS, normal, transform, axis);
        }

        public static float LinearDisplacement(float t, in int3x3 transform, in int2 plane) {
            int t0 = (int)Math.Floor(t);
            int t1 = t0 + 1;

            int c0 = SampleTerrain(math.mul(transform, new int3(plane.x, plane.y, t0)));
            int c1 = SampleTerrain(math.mul(transform, new int3(plane.x, plane.y, t1)));
            float td = t - t0;

            float density = c0 * (1 - td) + c1 * td;
            if (density < IsoValue) return 0;
            float normal = math.sign(-(c1 - c0));
            return normal * LinearGradientLength(density, t, normal, transform, plane); //Normal
        }

        public static float LinearGradientLength(float density, float pos, float normal, in int3x3 transform, in int2 plane) {
            int corner = (int)(math.floor(pos) + math.max(normal, 0));
            float cDen = SampleTerrain(math.mul(transform, new int3(plane.x, plane.y, corner)));
            if (cDen >= density) return 0;
            return math.clamp((IsoValue - density) / (cDen - density), 0, 1) * math.abs(corner - pos);
        }

        public static float BilinearGradientLength(float density, float2 pos, float2 normal, in int3x3 transform, int axis) {
            float2 tMax = 1.0f / math.abs(normal); float eDen;
            tMax.x *= normal.x >= 0 ? 1 - math.frac(pos.x) : math.frac(pos.x);
            tMax.y *= normal.y >= 0 ? 1 - math.frac(pos.y) : math.frac(pos.y);

            float t = math.cmin(tMax);
            pos += normal * t;

            //xz-plane flips yz, flip xy component
            if (tMax.y >= tMax.x) eDen = LinearDensity(pos.y, math.mul(transform, YXZTrans), new int2((int)pos.x, axis));
            else eDen = LinearDensity(pos.x, transform, new int2((int)pos.y, axis));
            if (eDen >= density) return 0;

            return math.clamp((IsoValue - density) / (eDen - density), 0, 1) * t;
        }

        public static float TrilinearGradientLength(float density, float3 pos, float3 normal) {
            float3 tMax = 1.0f / math.abs(normal); float fDen;
            tMax.x *= normal.x >= 0 ? 1 - math.frac(pos.x) : math.frac(pos.x);
            tMax.y *= normal.y >= 0 ? 1 - math.frac(pos.y) : math.frac(pos.y);
            tMax.z *= normal.z >= 0 ? 1 - math.frac(pos.z) : math.frac(pos.z);

            float t = math.cmin(tMax);
            pos += normal * t;

            if (t == tMax.x) { fDen = BilinearDensity(pos.y, pos.z, YZPlane, (int)pos.x); } else if (t == tMax.y) { fDen = BilinearDensity(pos.x, pos.z, XZPlane, (int)pos.y); } else { fDen = BilinearDensity(pos.x, pos.y, XYPlane, (int)pos.z); }
            if (fDen >= density) return 0;

            return math.clamp((IsoValue - density) / (fDen - density), 0, 1) * t;
        }

        private static float LinearDensity(float t, in int3x3 transform, in int2 plane) {
            int t0 = (int)Math.Floor(t);
            int t1 = t0 + 1;

            int c0 = SampleTerrain(math.mul(transform, new int3(t0, plane.x, plane.y)));
            int c1 = SampleTerrain(math.mul(transform, new int3(t1, plane.x, plane.y)));
            float td = t - t0;

            return c0 * (1 - td) + c1 * td;
        }

        private unsafe static float BilinearDensity(float x, float y, in int3x3 transform, in int axis) {
            float2 pos = new(x, y);
            int2 lower = (int2)math.floor(pos);
            float2 delta = pos - lower;
            int* samples = stackalloc int[TerrainQuadSampleCount];
            SampleTerrainQuad(lower, transform, axis, samples);

            float c0 = samples[0] * (1 - delta.x) + samples[1] * delta.x;
            float c1 = samples[2] * (1 - delta.x) + samples[3] * delta.x;
            return c0 * (1 - delta.y) + c1 * delta.y;
        }


        /*z
        * ^     .---3----.
        * |    /|       /|
        * |   4 |      3 |    y
        * |  .--4-4---.  3   /\
        * |  |  |     |  |   /
        * |  1  .---2-2--.  /
        * |  | 1      | 2  /
        * | xyz___1___./  /
        * +---------> x  /
        * z
        * ^     8--------7
        * |    /|  2    /|
        * |   / |  4   / |    y
        * |  5--+-----6  |   /\
        * |  |5 |     | 6|   /
        * |  |  4-3---+--3  /
        * |  | /   1  | /  /
        * |  1________2/  /
        * +---------> x  /
        */
        private static int3x3 YXZTrans => new(0, 1, 0, 1, 0, 0, 0, 0, 1); //yxz, flips xz component
        private static int3x3 XZPlane => new(1, 0, 0, 0, 0, 1, 0, 1, 0);//xzy
        private static int3x3 XYPlane => new(1, 0, 0, 0, 1, 0, 0, 0, 1);//xyz
        private static int3x3 YZPlane => new(0, 0, 1, 1, 0, 0, 0, 1, 0); //zxy

        private static bool SampleFaceCollision(float3 originGS, float3 boundsGS, out float3 displacement) {
            float3 min = math.min(originGS, originGS + boundsGS);
            float3 max = math.max(originGS, originGS + boundsGS);
            int3 minC = (int3)math.ceil(min); float3 minDis = float3.zero;
            int3 maxC = (int3)math.floor(max); float3 maxDis = float3.zero;
            float dis;

            //3*2 = 6 faces
            for (int x = minC.x; x <= maxC.x; x++) {
                for (int y = minC.y; y <= maxC.y; y++) {
                    dis = LinearDisplacement(min.z, XYPlane, new int2(x, y));
                    maxDis.z = math.max(maxDis.z, dis); minDis.z = math.min(minDis.z, dis);
                    dis = LinearDisplacement(max.z, XYPlane, new int2(x, y));
                    maxDis.z = math.max(maxDis.z, dis); minDis.z = math.min(minDis.z, dis);
                }
            }

            for (int x = minC.x; x <= maxC.x; x++) {
                for (int z = minC.z; z <= maxC.z; z++) {
                    dis = LinearDisplacement(min.y, XZPlane, new int2(x, z));
                    maxDis.y = math.max(maxDis.y, dis); minDis.y = math.min(minDis.y, dis);
                    dis = LinearDisplacement(max.y, XZPlane, new int2(x, z));
                    maxDis.y = math.max(maxDis.y, dis); minDis.y = math.min(minDis.y, dis);
                }
            }

            for (int y = minC.y; y <= maxC.y; y++) {
                for (int z = minC.z; z <= maxC.z; z++) {
                    dis = LinearDisplacement(min.x, YZPlane, new int2(y, z));
                    maxDis.x = math.max(maxDis.x, dis); minDis.x = math.min(minDis.x, dis);
                    dis = LinearDisplacement(max.x, YZPlane, new int2(y, z));
                    maxDis.x = math.max(maxDis.x, dis); minDis.x = math.min(minDis.x, dis);
                }
            }

            displacement = maxDis + minDis;
            return math.any(displacement != float3.zero);
        }

        private static bool SampleEdgeCollision(float3 originGS, float3 boundsGS, out float3 displacement) {
            float3 min = math.min(originGS, originGS + boundsGS);
            float3 max = math.max(originGS, originGS + boundsGS);
            int3 minC = (int3)math.ceil(min); float3 minDis = float3.zero;
            int3 maxC = (int3)math.floor(max); float3 maxDis = float3.zero;
            float2 dis;

            //3*4 = 12 edges
            for (int x = minC.x; x <= maxC.x; x++) {
                for (int i = 0; i < 4; i++) {
                    int2 index = new(i % 2, i / 2 % 2);
                    float2 corner = min.yz * index + max.yz * (1 - index);
                    dis = BilinearDisplacement(corner, YZPlane, x);
                    maxDis.yz = math.max(maxDis.yz, dis); minDis.yz = math.min(minDis.yz, dis);
                }
            }

            for (int y = minC.y; y <= maxC.y; y++) {
                for (int i = 0; i < 4; i++) {
                    int2 index = new(i % 2, i / 2 % 2);
                    float2 corner = min.xz * index + max.xz * (1 - index);
                    dis = BilinearDisplacement(corner, XZPlane, y);
                    maxDis.xz = math.max(maxDis.xz, dis); minDis.xz = math.min(minDis.xz, dis);
                }
            }

            for (int z = minC.z; z <= maxC.z; z++) {
                for (int i = 0; i < 4; i++) {
                    int2 index = new(i % 2, i / 2 % 2);
                    float2 corner = min.xy * index + max.xy * (1 - index);
                    dis = BilinearDisplacement(corner, XYPlane, z);
                    maxDis.xy = math.max(maxDis.xy, dis); minDis.xy = math.min(minDis.xy, dis);
                }
            }

            displacement = maxDis + minDis;
            return math.any(displacement != float3.zero);
        }

        private static bool SampleCornerCollision(float3 originGS, float3 boundsGS, out float3 displacement) {
            float3 min = math.min(originGS, originGS + boundsGS);
            float3 max = math.max(originGS, originGS + boundsGS);
            float3 maxDis = float3.zero; float3 minDis = float3.zero;
            float3 dis;

            //8 corners
            for (int i = 0; i < 8; i++) {
                int3 index = new(i % 2, i / 2 % 2, i / 4);
                float3 corner = min * index + max * (1 - index);
                dis = TrilinearDisplacement(corner);
                maxDis = math.max(maxDis, dis); minDis = math.min(minDis, dis);
            }

            displacement = maxDis + minDis;
            return math.any(displacement != float3.zero);
        }

        static bool SampleBlockCollision(float3 originGS, float3 boundsGS, out float3 displacement) {
            float3 aMin = math.min(originGS, originGS + boundsGS);
            float3 aMax = math.max(originGS, originGS + boundsGS);

            int3 vMin = (int3)math.floor(aMin);
            int3 vMax = (int3)math.ceil(aMax); // inclusive cells

            float3 pushPos = float3.zero; // positive direction pushes
            float3 pushNeg = float3.zero; // negative direction pushes
            displacement = float3.zero;

            for (int z = vMin.z; z <= vMax.z; z++)
            for (int y = vMin.y; y <= vMax.y; y++)
            for (int x = vMin.x; x <= vMax.x; x++)
            {
                int den = SampleTerrain(new int3(x,y,z));
                if (den < IsoValue) continue; // not solid

                float3 bMin = new float3(x, y, z) - 0.5f;
                float3 bMax = bMin + 0.5f;
                aMin += displacement;
                aMax += displacement;

                // Overlap depths (positive means overlapping)
                float ox = math.min(aMax.x, bMax.x) - math.max(aMin.x, bMin.x);
                float oy = math.min(aMax.y, bMax.y) - math.max(aMin.y, bMin.y);
                float oz = math.min(aMax.z, bMax.z) - math.max(aMin.z, bMin.z);
                if (ox <= 0 || oy <= 0 || oz <= 0) continue;

                // Pick smallest overlap axis for MTV
                if (ox <= oy && ox <= oz)
                {
                    float s = (aMin.x + aMax.x) < (bMin.x + bMax.x) ? -ox : ox;
                    if (s > 0) pushPos.x = math.max(pushPos.x, s);
                    else       pushNeg.x = math.min(pushNeg.x, s);
                }
                else if (oy <= ox && oy <= oz)
                {
                    float s = (aMin.y + aMax.y) < (bMin.y + bMax.y) ? -oy : oy;
                    if (s > 0) pushPos.y = math.max(pushPos.y, s);
                    else       pushNeg.y = math.min(pushNeg.y, s);
                }
                else
                {
                    float s = (aMin.z + aMax.z) < (bMin.z + bMax.z) ? -oz : oz;
                    if (s > 0) pushPos.z = math.max(pushPos.z, s);
                    else       pushNeg.z = math.min(pushNeg.z, s);
                }
                
                displacement = pushPos + pushNeg;
            }

            return math.any(displacement != 0);
        }


        public static bool SampleCollision(float3 originGS, float3 boundsGS) => TerrainInteractor.TouchSolid(TerrainInteractor.SampleContact(originGS, boundsGS, out float friction, null));
        public void TriggerContact(Entity entity) => TerrainInteractor.SampleContact((float3)transform.position, transform.size, out float friction, entity);

        public static bool SampleCollision(in float3 originGS, in float3 boundsGS, out float3 displacement) {
            float3 origin = originGS;
            SampleCornerCollision(origin, boundsGS, out displacement);
            origin += displacement;
            SampleEdgeCollision(origin, boundsGS, out displacement);
            origin += displacement;
            SampleFaceCollision(origin, boundsGS, out displacement);
            displacement += origin - originGS;

            return math.any(displacement != float3.zero);
        }


        private const float MinNormalSq = 1E-10f;

        public static float3 CancelVel(in float3 vel, in float3 norm) {
            if (math.lengthsq(norm) < MinNormalSq) return vel;
            float3 dir = math.normalize(-norm);
            //So surface animals don't get stuck when only edge/face collision
            if (dir.y == 0) dir -= VerticalCollisionBias;
            float magnitude = math.dot(vel, dir);
            if (magnitude < 0) return vel; //Already moving out
            return vel - magnitude * dir;
        }

        private bool firstSweepAfterLoad;

        [System.Runtime.Serialization.OnDeserialized]
        private void OnDeserialized(System.Runtime.Serialization.StreamingContext _) => firstSweepAfterLoad = true;

        internal static float3 TerrainContactVelocity(float3 velocity, float3 displacement, double? restoredTravel, out float impactY) {
            float3 next = CancelVel(velocity, displacement);
            // Tiny, purely upward corrections can support a body indefinitely. Only a restored
            // body already on that support can carry old gravity drift instead of landing speed.
            if (velocity.y < 0 && displacement.y > 0 && math.all(displacement.xz == 0)
                && math.lengthsq(displacement) < MinNormalSq) {
                next.y = 0;
                impactY = restoredTravel is double travel && travel * travel < MinNormalSq ? 0 : -velocity.y;
                return next;
            }
            impactY = next.y - velocity.y;
            return next;
        }

        private bool TryResolveTerrainCollision(Entity self, ref float maxFriction, ref byte contactMask, double startY) {
            byte contact = TerrainInteractor.SampleContact((float3)transform.position, transform.size, out float friction, self);
            contactMask |= contact;
            maxFriction = math.max(maxFriction, friction);

            if (!TerrainInteractor.TouchSolid(contact))
                return false;

            if (!SampleCollision((float3)transform.position, transform.size, out float3 displacement))
                if (!SampleBlockCollision((float3)transform.position, transform.size, out displacement))
                    return false;

            double? restoredTravel = firstSweepAfterLoad ? startY - transform.position.y : null;
            transform.position += displacement;
            float3 nVelocity = TerrainContactVelocity(transform.velocity, displacement, restoredTravel, out float impactY);
            self?.eventCtrl.RaiseEvent(GameEvent.Entity_HitGround, self.info.rtEntityId, null, (UseGravity, impactY));
            transform.velocity = nVelocity;
            return true;
        }

        private bool SweepMoveVoxelBoundaries(float3 deltaPosition, Entity self, ref float maxFriction, ref byte contactMask) {
            double3 startPosition = transform.position;

            if (math.lengthsq(deltaPosition) <= 0)
                return false;
                
            float3 leadingCorner = GetLeadingCorner((float3)startPosition, transform.size, deltaPosition);
            float3 tDelta = new (
                math.abs(deltaPosition.x) < 1e-6f ? float.PositiveInfinity : 1.0f / math.abs(deltaPosition.x),
                math.abs(deltaPosition.y) < 1e-6f ? float.PositiveInfinity : 1.0f / math.abs(deltaPosition.y),
                math.abs(deltaPosition.z) < 1e-6f ? float.PositiveInfinity : 1.0f / math.abs(deltaPosition.z)
            );

            float3 tMax = new (
                GetFirstBoundaryProgress(leadingCorner.x, deltaPosition.x),
                GetFirstBoundaryProgress(leadingCorner.y, deltaPosition.y),
                GetFirstBoundaryProgress(leadingCorner.z, deltaPosition.z)
            );

            const float tEpsilon = 1e-5f;
            while (true) {
                float tCross = math.cmin(tMax);
                if (!float.IsFinite(tCross) || tCross > 1.0f)
                    break;

                float tProbe = math.clamp(tCross * 0.95f, 0, 1);
                transform.position = startPosition + deltaPosition * tProbe;
                if (TryResolveTerrainCollision(self, ref maxFriction, ref contactMask, startPosition.y))
                    return true; // first collision wins

                if (math.abs(tMax.x - tCross) <= tEpsilon) tMax.x += tDelta.x;
                if (math.abs(tMax.y - tCross) <= tEpsilon) tMax.y += tDelta.y;
                if (math.abs(tMax.z - tCross) <= tEpsilon) tMax.z += tDelta.z;
            }

            transform.position = startPosition + deltaPosition;
            return TryResolveTerrainCollision(self, ref maxFriction, ref contactMask, startPosition.y);

            static float3 GetLeadingCorner(float3 originGS, float3 boundsGS, float3 moveDelta) {
                float3 min = math.min(originGS, originGS + boundsGS);
                float3 max = math.max(originGS, originGS + boundsGS);
                float3 center = (max + min) / 2;
                return new float3(
                    moveDelta.x == 0 ? center.x : moveDelta.x > 0 ? max.x : min.x,
                    moveDelta.y == 0 ? center.y : moveDelta.y > 0 ? max.y : min.y,
                    moveDelta.z == 0 ? center.z : moveDelta.z > 0 ? max.z : min.z
                );
            }

            static float GetFirstBoundaryProgress(float originAxis, float deltaAxis) {
                if (math.abs(deltaAxis) < 1e-6f) return float.PositiveInfinity;
                float frac = originAxis - math.floor(originAxis);
                float edgeDist = deltaAxis >= 0 ? 1.0f - frac : frac;
                return edgeDist / math.abs(deltaAxis);
            }
        }

        public void Update(BehaviorEntity.Animal self, float baseFriction = BaseFriction, bool tangible = true) {
            Update(self.DeltaTime, self, baseFriction, tangible);
        }

        public void Update(Entity self = null, float baseFriction = BaseFriction, bool tangible = true) {
            Update(cxt.deltaTime, self, baseFriction, tangible);
        }

        internal static float FrictionDamping(float friction, float timeStep) => 1f / (1f + friction * timeStep);

        private void Update(float timeStep, Entity self = null, float baseFriction = BaseFriction, bool tangible = true) {
            float3 deltaPosition = transform.velocity * timeStep;
            float maxFriction = 0;
            byte contactMask = 0;

            if (tangible) SweepMoveVoxelBoundaries(deltaPosition, self, ref maxFriction, ref contactMask);
            else transform.position += deltaPosition;
            firstSweepAfterLoad = false;
            
            float friction = TerrainInteractor.IsTouching(contactMask) ? maxFriction : baseFriction;
            float damping = FrictionDamping(friction, timeStep);
            bool useGravityNow = UseGravity;
            if (useGravityNow) transform.velocity *= new float3(damping, 1, damping);
            else transform.velocity *= damping;

            if (useGravityNow) transform.velocity += cxt.gravity * math.min(timeStep, 0.25f);
        }


        public void EntityCollisionUpdate(Entity self, HashSet<Guid> ignores = null) {
            bool soft = Configuration.Config.CURRENT.GamePlay.Environment.value.useSoftCollisions;
            Bounds bounds = new ((float3)transform.position + transform.size / 2, transform.size);
            EntityManager.ESTree.Query(bounds, cEntity => {
                if (!CanCollideWith(self, cEntity)) return;
                if (ignores != null && ignores.Contains(cEntity.info.rtEntityId)) return;
                Bounds cBounds = new(cEntity.position, cEntity.transform.size);
                if (!TryGetMinimumTranslation(bounds, cBounds, out float3 mtv)) return;
                float totalWeight = self.weight + cEntity.weight;
                if (totalWeight == 0) {
                    // Both entities are weightless, split impact equally
                    transform.position += mtv * 0.5f;
                    cEntity.transform.position -= mtv * 0.5f;
                    return;
                }

                float myFactor = cEntity.weight / totalWeight;
                float otherFactor = self.weight / totalWeight;

                if (soft) {
                    transform.velocity += myFactor * mtv;
                    cEntity.transform.velocity -= otherFactor * mtv;
                } else {
                    transform.velocity = CancelVel(transform.velocity, mtv);
                    cEntity.velocity = CancelVel(cEntity.velocity, -mtv);

                    transform.position += myFactor * mtv;
                    cEntity.transform.position -= otherFactor * mtv;
                }
            });
        }

        internal bool HasEntityOverlap(Entity self) {
            Bounds bounds = new((float3)transform.position + transform.size / 2, transform.size);
            bool overlaps = false;
            EntityManager.ESTree.Query(bounds, other => {
                if (overlaps || !CanCollideWith(self, other)) return;

                Bounds otherBounds = new(other.position, other.transform.size);
                overlaps = TryGetMinimumTranslation(bounds, otherBounds, out _);
            });
            return overlaps;
        }

        private static bool CanCollideWith(Entity self, Entity other) =>
            other != null && other.ParticipatesInEntityCollisions && other.info.rtEntityId != self.info.rtEntityId;

        private static bool TryGetMinimumTranslation(Bounds first, Bounds second, out float3 mtv) {
            Vector3 delta = first.center - second.center;
            mtv = default;
            float dx = first.extents.x + second.extents.x - Mathf.Abs(delta.x);
            float dy = first.extents.y + second.extents.y - Mathf.Abs(delta.y);
            float dz = first.extents.z + second.extents.z - Mathf.Abs(delta.z);
            if (dx <= 0 || dy <= 0 || dz <= 0) return false;

            if (dx < dy && dx < dz)
                mtv = new Vector3(dx * Mathf.Sign(delta.x), 0, 0);
            else if (dy < dz)
                mtv = new Vector3(0, dy * Mathf.Sign(delta.y), 0);
            else
                mtv = new Vector3(0, 0, dz * Mathf.Sign(delta.z));
            return true;
        }

        public TerrainCollider(in Settings settings, double3 position, string prefix = null) {
            this.transform = new Transform(position, 0, settings.size, Quaternion.identity, prefix);
            this.gravityStack = new StateStack<bool>(true, 8);
            this.gravityStack.Set(DefaultGravityState, GravityPriority.Default, true);
        }

        [Serializable]
        public struct Transform {
            [JsonProperty] private NetworkVariable<double3> netPosition;
            [JsonProperty] private NetworkVariable<Quaternion> netRotation;
            [JsonProperty] private NetworkVariable<float3> netVelocity;
            [JsonIgnore] public double3 position {
                get => netPosition.Value;
                set {
                    if (!math.all(math.isfinite(value)))
                        throw new InvalidOperationException($"Non-finite collider position {value}; reference={netPosition.ReferenceId}");
                    netPosition.Value = value;
                }
            }
            [JsonIgnore] public Quaternion rotation { get => netRotation.Value; set => netRotation.Value = value; }
            [JsonIgnore] public float3 velocity {
                get => netVelocity.Value;
                set {
                    if (!math.all(math.isfinite(value)))
                        throw new InvalidOperationException($"Non-finite collider velocity {value}; reference={netVelocity.ReferenceId}");
                    netVelocity.Value = value;
                }
            }
            public float3 size;
            public Transform(double3 position, float3 velocity, float3 size, Quaternion rotation, string prefix) {
                netPosition = new($"{prefix}|Position", writePerm: NetworkPermission.Owner, initialValue: position, waitForDelivery: false);
                netRotation = new($"{prefix}|Rotation", writePerm: NetworkPermission.Owner, initialValue: rotation, waitForDelivery: false);
                netVelocity = new($"{prefix}|Velocity", writePerm: NetworkPermission.Owner, initialValue: velocity);
                this.size = size;
            }

            public void Register(Entity entity) {
                netPosition.WaitForDelivery = false;
                netRotation.WaitForDelivery = false;
                netPosition.Register(entity);
                netRotation.Register(entity);
                netVelocity.Register(entity);
            }

            public void Dispose() {
                netPosition?.Dispose();
                netRotation?.Dispose();
                netVelocity?.Dispose();
            }
        }

        [Serializable]
        public struct Settings {
            public float3 size;
        }
    }
}
