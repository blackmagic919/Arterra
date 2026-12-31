using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using Newtonsoft.Json;
using Unity.Mathematics;
using UnityEngine;
using Arterra.Configuration;
using Arterra.Core.Storage;
using Arterra.Data.Entity;
using Arterra.GamePlay.UI.ToolTips;
using Arterra.Core.Events;
using Arterra.Engine.Audio;
using Arterra.Editor;
using System.Linq;
using Arterra.Data.Entity.Behavior;


namespace Arterra.Configuration {
    [Serializable]
    public class ToolTag : ICloneable {
        /// <summary> The speed at which the user can terraform the terrain. As terraforming is a 
        /// continuous process, the speed is measured in terms of change in density per frame. </summary>
        public float TerraformSpeed;
        /// <summary> Scales how much a tool is damaged when removing this material. Damaging
        /// a tool decreases its durability. If this is a material, this usually scales
        /// the amount of material used up instead </summary>
        public float ToolDamage = 0;
        /// <summary> Whether or not the material removed by this tool will give 
        /// the player the corresponding item. </summary>
        public bool GivesItem;
        public virtual object Clone() {
            return new ToolTag {
                TerraformSpeed = TerraformSpeed,
                ToolDamage = ToolDamage,
                GivesItem = GivesItem
            };
        }
    }


    [Serializable]
    public class ConvertibleTag : IMaterialConverting {
        public Arterra.Data.Structure.StructureData.CheckInfo _convertBounds;
        /// <summary> The <see cref="MapData"/> requirements of at least one neighbor of the material that the grass can spread onto.  </summary>
        public ProfileE _neighborBounds;
        [JsonIgnore]
        public Arterra.Data.Structure.StructureData.CheckInfo ConvertBounds => _convertBounds;
        [JsonIgnore]
        public ProfileE NeighborBounds => _neighborBounds;

        public bool GivesItem;

        public virtual object Clone() {
            return new ConvertibleTag {
                _convertBounds = _convertBounds,
                _neighborBounds = _neighborBounds,
                GivesItem = GivesItem
            };
        }
    }

    [Serializable]
    public class ConvertibleToolTag : ToolTag, IMaterialConverting {
        public Arterra.Data.Structure.StructureData.CheckInfo _convertBounds;
        /// <summary> The <see cref="MapData"/> requirements of at least one neighbor of the material that the grass can spread onto.  </summary>
        public ProfileE _neighborBounds;
        [JsonIgnore]
        public Arterra.Data.Structure.StructureData.CheckInfo ConvertBounds => _convertBounds;
        [JsonIgnore]
        public ProfileE NeighborBounds => _neighborBounds;

        public override object Clone() {
            return new ConvertibleToolTag {
                TerraformSpeed = TerraformSpeed,
                ToolDamage = ToolDamage,
                GivesItem = GivesItem,
                _convertBounds = _convertBounds,
                _neighborBounds = _neighborBounds,
            };
        }
    }

    [Serializable]
    public class ConverterToolTag : ConvertibleToolTag {
        [RegistryReference("Materials")]
        public string ConvertTarget;
        public override object Clone() {
            return new ConverterToolTag {
                TerraformSpeed = TerraformSpeed,
                ToolDamage = ToolDamage,
                GivesItem = GivesItem,
                _convertBounds = _convertBounds,
                _neighborBounds = _neighborBounds,
                ConvertTarget = ConvertTarget
            };
        }
    }

    [Serializable]
    public class MinimalProjectileTag : ICloneable {
        public float LaunchSpeedMultiplier = 1.0f;
        [RegistryReference("AudioEvents")]
        public string FireSound;
        public virtual object Clone() {
            return new MinimalProjectileTag {
                LaunchSpeedMultiplier = LaunchSpeedMultiplier,
                FireSound = FireSound
            };
        }

        public virtual void LaunchProjectile(Entity entity, float3 position, float3 velocity) {
            LaunchProjectile(entity, null, position, velocity, null);
        }

        public virtual void LaunchProjectile(Entity entity, Entity parent, float3 velocity, Action<Entity> cb = null) {
            float3 dir = math.normalizesafe(velocity);
            if (!math.all(math.isfinite(dir)) || !math.any(dir != 0f)) return;

            float3 rayOrigin = parent.position;
            float3 min = parent.origin;
            float3 max = parent.origin + parent.transform.size;
            float3 exitFace = math.select(min, max, dir > 0f);
            bool3 parallel = dir == 0f;
            float3 divisor = math.select(dir, new float3(1f), parallel);
            // Parallel axes do not constrain the exit distance, even on a collider face.
            float3 exitDistances = math.select((exitFace - rayOrigin) / divisor, new float3(float.PositiveInfinity), parallel);
            float tExit = math.cmin(exitDistances);
            rayOrigin += dir * (tExit + 0.05f);
            LaunchProjectile(entity, parent, rayOrigin, velocity, cb);
        }

        protected void LaunchProjectile(Entity entity, Entity parent, float3 position, float3 velocity, Action<Entity> cb) {
            float3 direction = math.normalizesafe(velocity);
            float3 launchVelocity = velocity * LaunchSpeedMultiplier;
            if (!math.all(math.isfinite(position)) || !math.all(math.isfinite(launchVelocity)) ||
                !math.all(math.isfinite(direction)) || !math.any(direction != 0f)) return;

            if(parent != null) entity.RegisterConstructor(ProjectileFlightBehavior.Build(parent.info.rtEntityId));
            EntityManager.AddHandlerEvent(() => AudioManager.CreateEvent(FireSound, position));
            EntityManager.CreateEntity(position, (uint)entity.Index, entity, () => {
                entity.transform.position = position;
                entity.transform.velocity = launchVelocity;
                entity.transform.rotation = Quaternion.LookRotation(direction);
                entity.position = position;
                cb?.Invoke(entity);
            });
        }

    }
    [Serializable]
    public class ProjectileTag : MinimalProjectileTag {
        [RegistryReference("Entities")]
        public string ProjectileEntity;
        public override object Clone() {
            return new ProjectileTag {
                ProjectileEntity = ProjectileEntity,
                LaunchSpeedMultiplier = LaunchSpeedMultiplier,
                FireSound = FireSound
            };
        }

        public void LaunchProjectile(float3 position, float3 velocity) {
            int entityType = Config.CURRENT.Generation.Entities.RetrieveIndex(ProjectileEntity);
            var entity = Config.CURRENT.Generation.Entities.Retrieve(entityType).Entity;
            entity.Index = entityType;
            LaunchProjectile(entity, null, position, velocity, null);
        }

        public void LaunchProjectile(Entity parent, float3 velocity, Action<Entity> construct = null, Action<Entity> cb = null) {
            int entityType = Config.CURRENT.Generation.Entities.RetrieveIndex(ProjectileEntity);
            var entity = Config.CURRENT.Generation.Entities.Retrieve(entityType).Entity;
            entity.Index = entityType;
            construct?.Invoke(entity);
            LaunchProjectile(entity, parent, velocity, cb);
        }
    }
    [Serializable]
    public class CombustibleTag : ICloneable {

        public float Temperature; // The temperature the item can provide

        public float BurningRate; // How fate the item burns in terms of amount per second

        public object Clone() {
            return new CombustibleTag {
                Temperature = Temperature,
                BurningRate = BurningRate
            };
        }
    }


    /// <summary>
    /// Tooltip Tag defining the configurations for tooltips associated with an entity/item or other game elements.
    /// </summary>
    [Serializable]
    public class TooltipTag : ICloneable {

        // List of tooltip configurations associated with this tag.
        public Option<List<TooltipConfig>> Tooltips;

        public object Clone() {
            ;
            Option<List<TooltipConfig>> cloneTooltips = Tooltips;
            cloneTooltips.Clone();
            return new TooltipTag {
                Tooltips = cloneTooltips
            };
        }
    }

    [Serializable]
    public struct ContactSoundTag : ICloneable{
        [RegistryReference("AudioEvents")]
        public string OnTouchEvent;
        [RegistryReference("AudioEvents")]
        public string OnRemoveEvent;
        public object Clone() {
            return new ContactSoundTag {
                OnTouchEvent = OnTouchEvent,
                OnRemoveEvent = OnRemoveEvent
            };
        }
    }

    [Serializable]
    public class TooltipConfig : GamePlay.UI.PopupHandler.PopupConfig, ICloneable {

        // Once the event is enqueued(potentially displayed), the event that when triggered will auto-acknowledge
        // this popup (i.e. dequeuing it). If the popup is only auto-acknowledged after a certain time, 
        // set this to EventType.None
        public GameEvent AcknowledgeEvent;

        // Used to distinguish, for example, between OnInteractEntity and OnAttackEntity since they both read this tag.
        // If the tag is EventType.None then trigger on any of these.
        public GameEvent TriggerEvent;

        //The time since the trigger event occurred before the popup can be enqueued(potentially displayed). 
        // Set this to TimeSpan.Zero to consider it immediately.
        public float TriggerTime; // in seconds

        public string PrefabPath;

        // Whether, once this tooltip is auto-acknowledged, its name is put into a blacklist hash preventing it 
        // from ever triggering again. This should almost always be true (maybe except for some ondeath/startup msg 
        // or something)

        public bool BlockingTooltips;

        public object Clone() => MemberwiseClone();
        public override void CreateContent(Transform slot) {
            GameObject.Instantiate(Resources.Load<GameObject>(PrefabPath), slot);
        }
    }

    // Tooltip dismissor tag data
    [Serializable]
    public class TooltipDismissorTag : ICloneable {
        // List of tooltip dismissor configurations associated with this tag.
        public Option<List<TooltipDismissorConfig>> Dismissors;

        public object Clone() {
            Option<List<TooltipDismissorConfig>> cloneDismissors = Dismissors;
            cloneDismissors.Clone();
            return new TooltipDismissorTag {
                Dismissors = cloneDismissors
            };
        }
    }

    [Serializable]
    public struct TooltipDismissorConfig : ICloneable {
        // The event that will dismiss the tooltip.
        public GameEvent DismissEvent;

    public string PrefabPath; // The prefab path of the tooltip to be dismissed.
    // Whether, once this tooltip is dismissor is triggered, to block the prefab path of this tooltip
    public DismissTypes DismissType;
    public object Clone() {
        return new TooltipDismissorConfig {
            DismissType = DismissType,
            DismissEvent = DismissEvent,
            PrefabPath = PrefabPath
        };
    }

    public enum DismissTypes {
        Dismiss,
        Ignore
    }
}


    public interface IMaterialConverting : ICloneable {
        public Arterra.Data.Structure.StructureData.CheckInfo ConvertBounds { get; }
        public ProfileE NeighborBounds { get; }

        static readonly Unity.Mathematics.int3[] dP = new Unity.Mathematics.int3[6]{
        new (0,1,0),
        new (0,-1,0),
        new (1,0,0),
        new (0,0,-1),
        new (-1,0,0),
        new (0,0,1),
    };
        public static bool CanConvert<T>(MapData neighbor, int3 GCoord, TagRegistry.Tags tag, out T TagInfo)
            where T : class, IMaterialConverting {
            var matInfo = Config.CURRENT.Generation.Materials.value.MaterialDictionary;
            TagInfo = null;

            if (matInfo.GetMostSpecificTag(tag, neighbor.material, out object prop))
                TagInfo = prop as T; //matInfo.RetrieveIndex((prop as ConverterToolTag).ConvertTarget);
            return CanConvert(TagInfo, neighbor, GCoord);
        }

        public static bool CanConvert(IMaterialConverting convert, MapData neighbor, int3 GCoord) {
            if (convert == null) return false;
            if (!convert.ConvertBounds.Contains(neighbor)) return false;
            //No neighbor bounds, so always valid
            ProfileE profile = convert.NeighborBounds;
            if (profile.bounds.IsNull) return true;
            bool allC = true; bool anyC = false; bool any0 = false;
            for (int i = 0; i < 6; i++) {
                if(profile.ExFlag) continue;
                 MapData data = CPUMapManager.SampleMap(GCoord + dP[i]);
                bool valid = profile.bounds.Contains(data);
                if (valid && data.IsNull) valid = false;

                allC = allC && (valid || !profile.AndFlag);
                anyC = anyC || (valid && profile.OrFlag);
                any0 = any0 || profile.OrFlag;
            }
            return allC && (!any0 || anyC);
        }
    }

    [Serializable]
    public struct TagRegistry {
        public static readonly Dictionary<Tags, ICloneable> TagTemplates = new(){
            //Tool Tags
            { Tags.None, null },
            { Tags.BareHand, new ToolTag() },
            { Tags.WoodAxe, new ToolTag() },
            { Tags.WoodShovel, new ToolTag() },
            { Tags.WoodPickaxe, new ToolTag() },
            { Tags.WoodHoe, new ToolTag() },
            { Tags.StoneAxe, new ToolTag() },
            { Tags.StoneShovel, new ToolTag() },
            { Tags.StonePickaxe, new ToolTag() },
            { Tags.StoneHoe, new ToolTag() },
            { Tags.SteelAxe, new ToolTag() },
            { Tags.SteelShovel, new ToolTag() },
            { Tags.SteelPickaxe, new ToolTag() },
            { Tags.SteelHoe, new ToolTag() },
            { Tags.BronzeHoe, new ToolTag() },
            { Tags.BronzeAxe, new ToolTag() },
            { Tags.BronzeShovel, new ToolTag() },
            { Tags.BronzePickaxe, new ToolTag() },
            //Converter Tags
            { Tags.Flammable, new ConverterToolTag() },
            { Tags.Tillable, new ConverterToolTag() },
            { Tags.Seedable, new ConvertibleToolTag() },
            //Convertable Tags
            { Tags.GrassSpreadable, new ConvertibleTag() },
            { Tags.VegetativeSpreadable, new ConvertibleTag() },
            { Tags.AquaMicrobialSpreadable, new ConvertibleTag() },
            { Tags.Combustible, new CombustibleTag() },
            //Material Types
            { Tags.Soft, null },
            { Tags.Organic, null },
            { Tags.Coral, null }, { Tags.Coral1, null }, { Tags.Coral2, null },
            { Tags.Grassy, null }, { Tags.Flowering, null }, { Tags.Leafy, null },
            { Tags.PlainStone, null }, { Tags.PlainIcy, null },
            { Tags.VillageCrop, null },
            { Tags.Coal, null },
            { Tags.Meat, null }, { Tags.CookedMeat, null },
            { Tags.Aquatic, null }, { Tags.Terrestrial, null }, { Tags.Aerial, null },
            { Tags.GargantuanAnimal, null }, { Tags.LargeAnimal, null }, { Tags.MidSizedAnimal, null },
            { Tags.SmallAnimal, null }, { Tags.TinyAnimal, null },
            { Tags.Carnivore, null }, { Tags.Herbivore, null }, { Tags.SelectDiet, null },
            //Interaction 
            { Tags.FocusedPlace, null },
            { Tags.Tooltip, new TooltipTag() },
            { Tags.TooltipDismissor, new TooltipDismissorTag() },
            { Tags.ContactSound, new ContactSoundTag() },
            // Projectiles
            { Tags.ArrowTag, new ProjectileTag() },
            { Tags.BaitTag, null },

            //Entities
            { Tags.Butterflies, null },
            { Tags.Lions, null },
        };

        public enum Tags {
            //Tools
            None = 0, BareHand = 1, WoodAxe = 2, WoodShovel = 3, WoodPickaxe = 4, WoodHoe = 5,
            StoneAxe = 12, StoneShovel = 13, StonePickaxe = 14, StoneHoe = 15,
            SteelAxe = 22, SteelShovel = 23, SteelPickaxe = 24, SteelHoe = 25,
            BronzeAxe = 32, BronzeShovel = 33, BronzePickaxe = 34, BronzeHoe = 35,
            //Converters
            Flammable = 1000, Tillable = 1001, Seedable = 1002, Combustible = 1003,
            //Convertables
            GrassSpreadable = 2000, VegetativeSpreadable = 2001, AquaMicrobialSpreadable = 2002, 
            //Groups
            Soft = 5000, 
            Organic = 6001, Coral = 6050, Coral1 = 6051, Coral2 = 6052, Grassy = 6053,
            Flowering = 6054, Leafy = 6055, PlainStone = 6056, PlainIcy = 6057,
            VillageCrop = 6058,
            Coal = 6059,
            Meat = 6100, CookedMeat = 6101,
            Aquatic = 6150, Terrestrial = 6151, Aerial = 6152, 
            //MidSizedAnimal -> Large Dog Size
            GargantuanAnimal = 6153, LargeAnimal = 6154, MidSizedAnimal = 6155,
            SmallAnimal = 6156, TinyAnimal = 6157,
            Carnivore = 6160, Herbivore = 6161, SelectDiet = 6162,

            //Interactions
            FocusedPlace = 9000, Tooltip = 9001, TooltipDismissor = 9002,
            ContactSound = 9100,
            // Projectiles 
            ArrowTag = 10000, BaitTag = 10001,

            //Entities
            Butterflies = 21000, Lions = 21001,
        }

        public Option<List<Pair>> Reg;
        [HideInInspector]
        [UIHidden]
        [JsonIgnore]
        private Dictionary<Tags, int> Index;

        public void Construct() {
            Index = new Dictionary<Tags, int>();
            Reg.value ??= new List<Pair>();
            for (int i = 0; i < Reg.value.Count; i++) {
                Index.TryAdd(Reg.value[i].Tag, i);//
            }
        }

        public void OnValidate() {
            if (Reg.value == null) return;
            for (int i = 0; i < Reg.value.Count; i++) {
                Tags tag = Reg.value[i].Tag;
                var pair = Reg.value[i];
                if (tag == Tags.None) pair.value.value = null;
                else {
                    if (pair.value.value != null && pair.value.value.GetType() == TagTemplates[tag]?.GetType())
                        continue;
                    pair.value.value = TagTemplates[tag]?.Clone() as ICloneable;

                }
                Reg.value[i] = pair;//
            }
        }

        public int RetrieveIndex(Tags tag) {
            return Index[tag];
        }
        public Tags RetrieveName(int index) {
            return Reg.value[index].Tag;
        }

        public ICloneable Retrieve(Tags tag) {
            return Reg.value[Index[tag]].value.value;
        }
        public ICloneable Retrieve(int index) {
            return Reg.value[index].value.value;
        }
        public bool Contains(Tags tag) {
            if (Index == null) return false;
            return Index.ContainsKey(tag);
        }
        public bool Contains(int index) {
            return index >= 0 && index < Reg.value.Count;
        }
        public void Add(Tags tag, ICloneable value) {
            Reg.value ??= new List<Pair>();
            Index ??= new Dictionary<Tags, int>();

            Reg.value.Add(new Pair { Tag = tag, value = new ReferenceOption<ICloneable> { value = value } });
            Index.Add(tag, Reg.value.Count - 1);
        }

        public bool TryRemove(Tags tag) {
            if (Reg.value == null || Index == null) return false;
            if (!Index.ContainsKey(tag)) return false;

            Reg.value.RemoveAt(Index[tag]);
            Index.Remove(tag);
            Construct(); //Rebuild the index
            return true;
        }

        public bool TrySet(Tags tag, ICloneable value) {
            if (Reg.value == null || Index == null) return false;
            if (!Index.ContainsKey(tag)) return false;

            int index = Index[tag];
            var tPair = Reg.value[index];
            tPair.value.value = value;
            Reg.value[index] = tPair;
            return true;
        }

        public object Clone() {
            return new TagRegistry { Reg = Reg };
        }

        [Serializable]
        public struct Pair : ICloneable {
            public Tags Tag;
            [UISetting(Alias = "Value")]
            public ReferenceOption<ICloneable> value;

            public object Clone() {
                return new Pair {
                    Tag = Tag,
                    value = value
                };
            }
        }

    }
}
