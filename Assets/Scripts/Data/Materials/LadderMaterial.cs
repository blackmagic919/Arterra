using System.Runtime.CompilerServices;
using Arterra.Configuration;
using Arterra.Core.Events;
using Arterra.Core.Storage;
using Arterra.Data.Item;
using Arterra.Utils;
using Unity.Mathematics;
using UnityEngine;

namespace Arterra.Data.Material {
    [CreateAssetMenu(menuName = "Generation/MaterialData/Behaviors/LadderMaterial")]
    public class LadderMaterial : AttachablePlacedStructMat, IStructurePlacementSnap {
        [Min(0)] public float ClimbSpeed = 2.5f;
        [Min(0)] public float SlideSpeed = 0.75f;

        private const float FullApproachSpeed = 0.25f;
        private const float ContactTolerance = 0.025f;
        private readonly ConditionalWeakTable<Entity.Entity, Contact> contacts = new();

        public bool TrySnapPlacement(float3 hitPoint, out int3 keystone, out int3 rotation, out int layout) {
            keystone = default;
            rotation = default;
            layout = -1;

            // Resolve the dominant solid sample at the ray hit before looking for a ladder.
            int3 cell = (int3)math.floor(hitPoint);
            int3 source = default;
            MapData hitSample = MapData.Null;
            float bestWeight = 0;
            for (int i = 0; i < 8; i++) {
                int3 corner = cell + new int3(i >> 2, (i >> 1) & 1, i & 1);
                MapData sample = CPUMapManager.SampleMap(corner);
                if (sample.IsNull || !sample.IsSolid) continue;

                float3 weight = 1 - math.abs(hitPoint - corner);
                float contribution = weight.x * weight.y * weight.z * sample.SolidDensity;
                if (contribution <= bestWeight) continue;
                bestWeight = contribution;
                source = corner;
                hitSample = sample;
            }

            if (!IsLadder(hitSample)) return false;
            if (!CPUMapManager.TryGetExistingMapMeta(source, out StructurePartInfo part)) return false;

            layout = GetPlacedLayout(source);
            if (layout < 0 || layout >= LayoutCount) return false;
            rotation = part.Rotation;
            StructureLayout placement = GetLayout(layout);
            if (!placement.AllowsRotation(rotation)) return false;

            int3 offset = new(0, hitPoint.y >= source.y ? 1 : -1, 0);
            for (int end = 0; end < 2; end++, offset = -offset) {
                int3 target = source + offset;
                MapData sample = CPUMapManager.SampleMap(target);
                if (sample.IsNull || sample.IsSolid) continue;
                if (!CanPlaceLayout(placement.GetOrigin(target, rotation), rotation, layout)) continue;

                keystone = target;
                return true;
            }
            return false;
        }

        public override void OnEntityTouchSolid(int3 GCoord, Entity.Entity entity) {
            if (entity == null) return;
            if (!entity.IsAuthority) return;

            float3 velocity = entity.velocity;
            float targetY = -SlideSpeed;
            MapData sample = CPUMapManager.SampleMap(GCoord);
            if (IsLadder(sample) && CPUMapManager.TryGetExistingMapMeta(GCoord, out StructurePartInfo part)) {
                int3 rotation = part.Rotation;
                int3x3 basis = CustomUtility.RotationLookupTable[rotation.y, rotation.x, rotation.z];
                float3 intoWall = math.mul(basis, Attachments.value[GetPlacedLayout(GCoord)].SupportDirection);
                float2 approach = velocity.xz / math.max(FullApproachSpeed, math.length(velocity.xz));
                float pressure = math.saturate(math.dot(approach, intoWall.xz));
                targetY = math.lerp(targetY, ClimbSpeed, pressure);

                if (!contacts.TryGetValue(entity, out Contact contact))
                    contact = contacts.GetValue(entity, actor => new Contact(this, actor));
                contact.Coord = GCoord;
                contact.IntoWall = intoWall.xz;
                contact.Rotation = rotation;
                contact.MaterialIndex = sample.material;
            }

            // Several samples can touch the ladder in one collision query.
            if (velocity.y >= targetY) return;
            velocity.y = targetY;
            entity.velocity = velocity;
        }

        private bool IsLadder(MapData sample) {
            if (sample.IsNull) return false;
            if (!sample.IsSolid) return false;
            var materials = Config.CURRENT.Generation.Materials.value.MaterialDictionary;
            return materials.Retrieve(sample.material).Is(out LadderMaterial ladder) && ladder == this;
        }

        private sealed class Contact {
            private static readonly GameEvent[] MediumEvents = {
                GameEvent.Entity_InGas, GameEvent.Entity_InSolid, GameEvent.Entity_InLiquid
            };

            private readonly LadderMaterial ladder;
            private readonly Entity.Entity entity;
            public int3 Coord;
            public float2 IntoWall;
            public int3 Rotation;
            public int MaterialIndex;

            public Contact(LadderMaterial ladder, Entity.Entity entity) {
                this.ladder = ladder;
                this.entity = entity;
                foreach (GameEvent medium in MediumEvents)
                    entity.Events.AddEventHandler(medium, OnMedium);
            }

            // The terrain solver can leave the collider just outside the isosurface after a hit.
            private void OnMedium(object source, object target, object context) {
                if (!entity.IsAuthority || !StillTouching()) {
                    foreach (GameEvent medium in MediumEvents)
                        entity.Events.RemoveEventHandler(medium, OnMedium);
                    ladder.contacts.Remove(entity);
                    return;
                }

                float3 velocity = entity.velocity;
                if (velocity.y >= -ladder.SlideSpeed) return;
                velocity.y = -ladder.SlideSpeed;
                entity.velocity = velocity;
            }

            private bool StillTouching() {
                float3 halfSize = math.abs(entity.transform.size) * 0.5f;
                float3 center = entity.position;
                float3 offset = center - Coord;
                float wallDistance = -math.dot(offset.xz, IntoWall);
                if (wallDistance < 0) return false;
                if (wallDistance > math.dot(halfSize.xz, math.abs(IntoWall)) + 0.5f + ContactTolerance)
                    return false;

                float2 alongWall = new(-IntoWall.y, IntoWall.x);
                if (math.abs(math.dot(offset.xz, alongWall)) > math.dot(halfSize.xz, math.abs(alongWall)) + 0.5f)
                    return false;

                int firstY = (int)math.ceil(center.y - halfSize.y - 0.5f);
                int lastY = (int)math.floor(center.y + halfSize.y + 0.5f);
                for (int y = firstY; y <= lastY; y++) {
                    int3 coord = new(Coord.x, y, Coord.z);
                    MapData sample = CPUMapManager.SampleMap(coord);
                    if (sample.IsNull || !sample.IsSolid || sample.material != MaterialIndex) continue;
                    if (!CPUMapManager.TryGetExistingMapMeta(coord, out StructurePartInfo part)) continue;
                    if (math.all(part.Rotation == Rotation)) return true;
                }
                return false;
            }
        }
    }
}
