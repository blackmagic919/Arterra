using System;
using Newtonsoft.Json;
using Unity.Mathematics;
using UnityEngine;
using Arterra.Data.Material;
using Arterra.Core.Storage;
using static Arterra.Data.Entity.Behavior.PlayerInteractionBehavior;
using Arterra.GamePlay;
using Arterra.Core.Events;
using Arterra.GamePlay.Interaction;
using Arterra.Configuration;
using Arterra.GamePlay.UI;
using Arterra.Data.Entity.Behavior;
using Arterra.Utils;


namespace Arterra.Data.Item
{
    //This type inherits ToolItemAuthoring which inherits AuthoringTemplate<ToolItem>  which
    //inherits Authoring which inherits Category<Authoring>
    [CreateAssetMenu(menuName = "Generation/Items/ConverterTool")]
    public class MatConverterToolAuthoring : ToolItemAuthoring {
        /// <summary> The tag used to determine what a material is converted to and how 
        /// to convert it. </summary>
        public TagRegistry.Tags ConverterTag;
        public override IItem Item => new MatConverterToolItem();
    }

    [Serializable]
    public class MatConverterToolItem : ToolItem
    {
        private MatConverterToolAuthoring settings => ItemInfo.Retrieve(Index) as MatConverterToolAuthoring;
        public override object Clone() => new MatConverterToolItem { data = data, durability = durability };
        public override void OnEnter(ItemContext cxt) {
            cxt.RegisterEvent(this, GameEvent.Apply_ConvertToolMaterial, PlayerModifyTerrain);
            cxt.RegisterEvent(this, GameEvent.Apply_ToolRemove, PlayerRemoveTerrain);

            if (!cxt.IsOwner || cxt.scenario != ItemContext.Scenario.ActivePlayerSelected) return;
            if (cxt.TryGetHolder(out IEventControlled effect) && settings.Model.Enabled) 
                effect.RaiseEvent(GameEvent.Item_HoldTool, this, ref settings.Model.Value);
            
                InputPoller.AddBinding(new ActionBind("ConvertMaterial", _ => RequestModifyTerrain(cxt)),
                    "ITEM::MCTool:CNV", "5.0::GamePlay");
                InputPoller.AddBinding(new ActionBind("Remove", _ => RequestRemoveTerrain(cxt)),
                    "ITEM::MCTool:RM", "5.0::GamePlay");
            
        }

        public override void OnLeave(ItemContext cxt) {
            cxt.UnregisterEvent(GameEvent.Apply_ConvertToolMaterial);
            cxt.UnregisterEvent(GameEvent.Apply_ToolRemove);

            if (!cxt.IsOwner || cxt.scenario != ItemContext.Scenario.ActivePlayerSelected) return;
            if (cxt.TryGetHolder(out IEventControlled effect) && settings.Model.Enabled) 
                effect.RaiseEvent(GameEvent.Item_UnholdTool, this, ref settings.Model.Value);
            
            InputPoller.RemoveBinding("ITEM::MCTool:CNV", "5.0::GamePlay");
            InputPoller.RemoveBinding("ITEM::MCTool:RM", "5.0::GamePlay");
            
        }

        private void RequestModifyTerrain(ItemContext cxt) {
            if (!cxt.TryGetHolder(out BehaviorEntity.Animal player) || !player.Is(out PlayerInteractionBehavior interact)) return;
            if (!interact.RayTestSolid(out float3 hitPt)) return;
            if (EntityManager.ESTree.FindClosestAlongRay(player.head, hitPt, player.info.rtEntityId, out _, out _)) return;
            bool CanConvert(int3 GCoord) {
                MapData map = CPUMapManager.SampleMap(GCoord);
                return IMaterialConverting.CanConvert(map, GCoord, settings.ConverterTag, out ConverterToolTag _);
            }
            if (!Terraforming.FindTerraformable(hitPt, settings.TerraformRadius, CanConvert, out _)) return;
            InputPoller.SuspendKeybindPropogation("ConvertMaterial", ActionBind.Exclusion.ExcludeLayer);
            cxt.RaiseEvent(GameEvent.Apply_ConvertToolMaterial);
        }

        private void PlayerModifyTerrain(ItemContext cxt) {
            if (!cxt.TryGetHolder(out BehaviorEntity.Animal player)) return;
            if (!player.Is(out PlayerInteractionBehavior interact)) return;
            if (!interact.RayTestSolid(out float3 hitPt)) return;
            if (EntityManager.ESTree.FindClosestAlongRay(player.head, hitPt, player.info.rtEntityId, out _, out _))
                return;
            

            MapData Propose(int3 coord, float _, MapData current) {
                if (!IMaterialConverting.CanConvert(current, coord, settings.ConverterTag, out ConverterToolTag tag)
                    || UnityEngine.Random.Range(0f, 1f) >= tag.TerraformSpeed) return current;
                MapData desired = current;
                desired.material = MatInfo.RetrieveIndex(tag.ConvertTarget);
                return desired;
            }

            void Commit(MaterialEdit edit) {
                if (!IMaterialConverting.CanConvert(edit.Current, edit.Coord, settings.ConverterTag, out ConverterToolTag tag)
                    || !edit.Commit(null, out IItem drop)) return;
                if (tag.GivesItem) PlayerInventoriesBehavior.SpawnDrop(drop, edit.Coord);
                durability -= tag.ToolDamage * (edit.Current.density / 255f);
            }

            if (settings.OnUseAnim.Enabled && player is IEventControlled effectable)
                effectable.RaiseEvent(GameEvent.Item_UseTool, this, ref settings.OnUseAnim.Value);

            var previousValue = durability;
            Terraforming.Terraform(hitPt, settings.TerraformRadius, player, Propose, Commit);
            UpdateDisplay();

            if (durability > 0) {
                if (durability != previousValue) cxt.SetDirty();
                return;
            }
            //Removes itself
            cxt.TryRemove();
        }
    }
}
