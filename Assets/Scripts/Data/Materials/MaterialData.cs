using UnityEngine;
using Unity.Mathematics;
using System;
using System.Collections.Generic;
using UnityEditor;
using Arterra.Core.Storage;
using Arterra.Configuration.Quality;
using Arterra.Configuration;
using TerrainCollider = Arterra.GamePlay.Interaction.TerrainCollider;
using Arterra.Editor;
using Newtonsoft.Json;
using System.Runtime.Serialization;
using Arterra.Utils;


namespace Arterra.Data.Material
{
    /// <summary> Brush filters match the source or destination material of the primary edit. </summary>
    public enum MaterialEditAction { Allow, TargetOnly, ExcludeTarget, Consume }

    public interface IMaterial {
        public virtual string RetrieveKey(int index) => null;
        public virtual void Preset(MaterialData self){}
        public virtual void PropogateMaterialUpdate(int3 GCoord, ref Unity.Mathematics.Random prng){}
        public virtual void RandomMaterialUpdate(int3 GCoord, ref Unity.Mathematics.Random prng){}
        public virtual MaterialEditAction OnRemoving(int3 coord, Entity.Entity caller, in MapData current, ref MapData desired)
            => MaterialEditAction.Allow;
        public virtual MaterialEditAction OnPlacing(int3 coord, Entity.Entity caller, in MapData current, ref MapData desired)
            => MaterialEditAction.Allow;
        public virtual Item.IItem OnRemoved(int3 coord, in MapData current, in MapData desired) => null;
        public virtual void OnPlaced(int3 coord, in MapData current, in MapData desired) {}
        public virtual void OnEntityTouchSolid(Entity.Entity entity){}
        public virtual void OnEntityTouchLiquid(Entity.Entity entity){}
        public virtual void ConstructMetaData(int3 GCoord, MaterialData.MetaConstructor constructor) { }
    }
    /// <summary> All settings related to the apperance and interaction of 
    /// materials in the game world. Different materials are allowed
    /// to define their own subclass of <see cref="MaterialData"/> to define 
    /// different interaction behaviors. </summary>
    public abstract class MaterialData : Category<MaterialData>, IMaterial
    {
        /// <summary>
        /// The registry names of all entries referencing registries within <see cref="MaterialData"/>. When an element needs to 
        /// reference an entry in an external registry, they can indicate the index within this list of the name of the entry 
        /// within the registry that they are referencing. This allows for the material module to be decoupled from the rest 
        /// of the world's configuration. 
        /// </summary>
        public Option<List<string> > Names;

        /// <summary> Settings controlling the appearance of the terrain when the material is solid. See <see cref="TerrainData"/> for more info. </summary>
        public TerrainData terrainData;
        /// <summary> Settings controlling the apperance of the terrain when the material is atmospheric. See <see cref="AtmosphericData"/> for more info. </summary>
        public AtmosphericData AtmosphereScatter;
        /// <summary> Settings controlling the appearance of the terrain when the material is liquid. See <see cref="LiquidData"/> for more info. </summary>
        public LiquidData liquidData;
        [JsonIgnore][UISetting(Defaulting = true)]
        [UIHidden]
        public Dictionary <Type, object> DynamicTypes;

        public void Register<TInterface>(TInterface instance) => DynamicTypes.TryAdd(typeof(TInterface), instance);

        public void Register(Type type, IMaterial instance) => DynamicTypes.TryAdd(type, instance);

        public bool Is<TInstance>(out TInstance instance) {
            if (DynamicTypes == null) {instance = default; return false;}
            if (DynamicTypes.TryGetValue(typeof(TInstance), out object value)) {
                instance = (TInstance) value;
            } else if (this is TInstance i1){
                instance = i1;
            } else {
                instance = default;
                return false;
            } return true;
        } 
        /// <summary> The friction damping rate per second for entities touching this material. </summary>
        public float Roughness = TerrainCollider.BaseFriction;
        /// <summary>Gets the material registry, Implementation of <see cref="IRegistered.GetRegistry"/>. </summary>
        /// <returns></returns>
        public IRegister GetRegistry() => Config.CURRENT.Generation.Materials.value.MaterialDictionary;
        
        ///<summary>Called once per material type on startup. Note this is not every instance,
        /// but every TYPE of material (i.e. once for all sand not every sand block).</summary>
        public virtual void Preset(MaterialData self) {}
        /// <summary>
        /// Called whenever a map entry of this material has been modified. This method can be
        /// overrided to provide specific behavior when a certain material has been modified. See
        /// <see cref="Core.Terrain.TerrainUpdate"/> for more information.
        /// </summary>
        /// <param name="GCoord">The coordinate in grid space of the entry that has been updated. It is guaranteed
        /// that the map entry at GCoord will be of the same material as the instance that recieves the update. </param>
        /// <param name="prng">Optional per-thread pseudo-random seed, to use for randomized behaviors</param>
        public abstract void PropogateMaterialUpdate(int3 GCoord, Unity.Mathematics.Random prng = default);
        /// <summary> Called whenever a map entry of this material has been randomly updated. Random updates are used to
        /// simulate the natural changes of the material over time. They cannot be added externally and
        /// are sampled at random from an internal system. See <see cref="Core.Terrain.TerrainUpdate"/> 
        /// for more information </summary>
        /// <param name="GCoord">The coordinate in grid space of the entry that has been updated. It is guaranteed
        /// that the map entry at GCoord will be of the same material as the instance that recieves the update.</param>
        /// <param name="prng">Optional per-thread pseudo-random seed, to use for randomized behaviors</param>
        public abstract void RandomMaterialUpdate(int3 GCoord, Unity.Mathematics.Random prng = default);


        /// <summary> Reviews a proposed removal before any voxel is written. Assign current to
        /// desired to skip this edit. Only the primary hit can set the brush's material filter.
        /// Consume discards the pending brush so the material can handle the action itself. </summary>
        public virtual MaterialEditAction OnRemoving(int3 coord, Entity.Entity caller, in MapData current, ref MapData desired)
            => MaterialEditAction.Allow;

        /// <summary> Reviews the proposed placement after removal has been reviewed. </summary>
        public virtual MaterialEditAction OnPlacing(int3 coord, Entity.Entity caller, in MapData current, ref MapData desired)
            => MaterialEditAction.Allow;

        /// <summary> Notifies the outgoing material after an edit commits and returns its loot. </summary>
        public virtual Item.IItem OnRemoved(int3 coord, in MapData current, in MapData desired) => null;

        /// <summary> Notifies the incoming material after an edit commits. </summary>
        public virtual void OnPlaced(int3 coord, in MapData current, in MapData desired) {}

        /// <summary> Called whenever an entity touches the solid form of this material.
        /// Specifically, when an entity's collider overlaps a point that <see cref="MapData.IsSolid"/>
        /// and this material is the main contributor to that point's density </summary>
        /// <param name="entity">The entity that is touching the solid ground</param>
        public virtual void OnEntityTouchSolid(int3 GCoord, Entity.Entity entity) { }

        /// <summary> Called whenever an entity touches the liquid form of this material.
        /// Specifically, when an entity's collider overlaps a point that <see cref="MapData.IsLiquid"/>
        /// and this material is the main contributor to that point's density </summary>
        /// <param name="entity">The entity that is touching the solid ground</param>
        public virtual void OnEntityTouchLiquid(int3 GCoord, Entity.Entity entity) { }

        /// <summary>Called to generate material-specific meta data at the given location
        /// based on the specifications given within <paramref name="constructor"/> </summary>
        /// <param name="GCoord">The coordinate in grid space of the material which will be populated with meta data </param> 
        /// <param name="constructor">The <see cref="MetaConstructor"/> containing settings dictating how meta data should be generated</param>
        public virtual void ConstructMetaData(int3 GCoord, MetaConstructor constructor) {
            if (constructor.ModelData.Enabled)
                CPUMapManager.SetExistingMapMeta(GCoord, constructor.ModelData.Value);
        }

        /// <summary> A static utility function to swap a mapData's material with another material
        /// handling all the necessary handler calls to <see cref="OnPlacing"/>, <see cref="OnRemoved"/>,
        /// etc., that this requires. </summary>
        /// <param name="GCoord">The coordinate in grid space of the mapEntry whose material is being swapped</param>
        /// <param name="newMaterial">The new material that is being put at this location</param>
        /// <param name="ReplacedItem"> The item produced as a result of removing the original material at this location 
        /// given for the caller to decide how to handle </param>
        /// <param name="caller">The caller who is making this request; given to material handles </param>
        /// <returns>Whether or not the material was successfully swapped.</returns>
        public static bool SwapMaterial(int3 GCoord, int newMaterial, out Item.IItem ReplacedItem, Entity.Entity caller = null) {
            MapData current = CPUMapManager.SampleMap(GCoord);
            MapData desired = current;
            desired.material = newMaterial;
            var edit = new MaterialEdit(GCoord, current, desired);
            ReplacedItem = null;
            return edit.PrepareSingle(caller) && edit.Commit(caller, out ReplacedItem);
        }

        private static Catalogue<Item.Authoring> ItemInfo => Config.CURRENT.Generation.Items;

        /// <summary>
        /// The apperance of the terrain when the material <see cref="MapData.IsSolid">is solid</see>. 
        /// When a material is solid, it will be under or adjacent to a mesh. If it is adjacent, the mesh will display the 
        /// material of the closest solid map entry with the apperance defined below.
        /// </summary>
        [System.Serializable]
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        public struct TerrainData {
            /// <summary>
            /// The index within the <see cref="Names"> Name Registry </see> of the name within the external <see cref="Config.GenerationSettings.Textures"/> registry,
            /// of the texture that is displayed when a mesh primitive is rendered with this material. This index must always refer to a valid texture if it can be solid.
            /// </summary>
            [RegistryReference("Textures")]
            public int Texture;
            /// <summary>
            /// The scale of the texture when it is drawn to the terrain. The scale difference between world space and 
            /// the UV space of the texture when it is being sampled. A larger value will result in a larger texture on the terrain.
            /// </summary>
            public float textureScale;
            /// <summary>Index in the separate model catalogue. Slots 0 and 1 retain regular and
            /// flipped terrain rendering; subsequent slots select a custom voxel mesh.</summary>
            [Tooltip("Index in the model catalogue: 0 = regular terrain, 1 = flipped terrain, 2+ = custom mesh.")]
            [RegistryReference("Models")]
            public uint ModelIndex;
            /// <summary> The information describing what type of <see cref="Quality.GeoShader"/> to render the current 
            /// material with if it is responsible for creating a mesh triangle. See <see cref="GeoShaderInfo"/> for more info.</summary>
            public GeoShaderInfo GeoShaderIndex;

            /// <summary> Information about how the material should be handled by <see cref="Quality.GeoShader">Geoshaders</see> which
            /// are responsible for an assortment of mildly performance intensive mesh-based visual effects. </summary>
            [Serializable]
            public struct GeoShaderInfo {
                /// <summary> The raw data described by these settings. This is the raw 
                /// compacted information recieved by the GPU </summary>
                [HideInInspector]
                public uint data;
                /// <summary> The index within the <see cref="Names"> Name Registry </see> of the name within the external <see cref="Config.QualitySettings.GeoShaders"/> registry,
                /// of the geometry shader that is generated ontop of the mesh when it is solid. If the index is -1, no extra geoshader will be
                /// generated for this material. </summary>
                public uint MajorIndex {
                    get => (data >> 16) & 0x7FFF;
                    set => data = (value & 0x7FFF) << 16 | (data & 0xFFFF);
                }
                /// <summary> The index within the specific registry at the <see cref="MajorIndex"/> within the <see cref="Config.QualitySettings.GeoShaders"/> registry
                /// containing variant settings describing how to generate/render the geoshader. Simply put, materials with the 
                /// same <see cref="MajorIndex"/> utilize the same source logic during rendering/generation, but may possess 
                /// unique settings effecting each process. </summary>
                public uint MinorIndex {
                    get => data & 0xFFFF;
                    set => data = (value & 0xFFFF) | (data & 0xFFFF0000);
                }

                /// <summary> Whether or not the material possesses a geoshader and is processed by the geoshader system.
                /// If a material does not possess a geoshader, it is filtered out at an early stage 
                /// and does not tax the geoshader/rendering system.  </summary>
                public bool HasGeoShader {
                    get => (data & 0x80000000) != 0;
                    set => data = (value ? 0x80000000 : 0) | (data & 0x7FFFFFFF);
                }
            }
        }

        /// <summary>
        /// The apperance of the terrain when the material <see cref="MapData.IsGaseous">is gaseous</see>.
        /// A gaseous material will be rendered by the <see cref="AtmosphereBake">atmosphere </see> post process and must describe
        /// its optical interactions since light is permitted to pass through it. See <see href="https://blackmagic919.github.io/AboutMe/2024/09/07/Atmospheric-Scattering/">
        /// here </see> for more information.
        /// </summary>
        [System.Serializable]
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        public struct AtmosphericData
        {
            /// <summary>
            /// How much this gaseous material reflects light traveling through it towards the viewer. The channels, ordered rgb, and each describe how 
            /// much of that wavelength is reflected when light encounters the material. As light travels through the material,
            /// lower wavelengths will be more prominent with a thinner optical density (the amount of atmosphere the light travels through)
            /// while higher wavelengths will be more prominent with a thicker optical density.
            /// </summary> <remarks>as a percentage, between 0 and 1</remarks>
            public Vector3 InScatterCoeffs;
            /// <summary>RGB absorption coefficients. Extinction is absorption plus scattering.</summary>
            public Vector3 AbsorptionCoeffs;
            /// <summary>
            /// Controls how much light is emitted from this block as both a solid and liquid.
            /// Divided into 2 15 bit sections; 0x7FFF controls light emitted as a solid; 0x7FFF0000
            /// controls the light emitted as a liquid and gas. Each 15 bit section is divided into 3 
            /// 5 bit regions, each controlling on a scale from 0->31 the intensity of the RGB channels.
            /// </summary>
            public uint LightIntensity;
        }

        /// <summary>  The apperance of the terrain when the material <see cref="MapData.IsLiquid">is liquid</see>.
        /// A liquid material is under or adjacent to a seperate liquid mesh that displays the surface of the liquid terrain.
        /// If it is adjacent, the mesh will display the material of the closest liquid map entry with the apperance defined below.
        /// </summary> <remarks>If the liquid mesh borders the solid mesh, the liquid mesh will adopt the solid mesh's vertices</remarks>
        [System.Serializable]
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        public struct LiquidData
        {
            /// <summary> The color, ordered rgb, of the liquid as the view depth through it approaches zero. That is,
            /// as the depth of the liquid approaches zero relative to the viewer's perspective. </summary>
            public Color shallowCol;
            /// <summary> The color, ordered rgb, of the liquid as the view depth through it approaches infinity. That is,
            /// as the depth of the liquid approaches infinity relative to the viewer's perspective. </summary>
            public Color deepCol;
            /// <summary> How quickly does the color transition from <see cref="shallowCol"/> to <see cref="deepCol"/> as the
            /// depth increases. </summary>
            [Range(0, 1)]
            public float colFalloff;
            /// <summary> How large/coarse are the waves. Specifically, how much the waves are blended between a <see cref="Generation.liquidCoarseWave">coarse</see> wave
            /// map and a <see cref="Generation.liquidFineWave">fine</see> wave map. </summary>
            [Range(0, 1)]
            public float waveBlend;
            /// <summary> How noticeable are waves on the liquid's surface. </summary>
            [Range(0, 1)]
            public float waveStrength;
            /// <summary> The scale of each wave map when they are sampled.  The x component describes the scale of <see cref="Generation.liquidCoarseWave"/> while the y component
            /// describes the scale of <see cref="Generation.liquidFineWave"/>. A smaller scale will result in larger features (zooming in) while a larger scale will result 
            /// in smaller features (zooming out). </summary>
            public Vector2 waveScale;
            /// <summary>
            /// The speed at which the waves move across the liquid's surface. The x component describes the speed of the <see cref="Generation.liquidCoarseWave"/> while the y component
            /// describes the speed of the <see cref="Generation.liquidFineWave"/>. A higher speed will result in faster waves of that respective wave map.
            /// </summary>
            public Vector2 waveSpeed;
        }
        
        /// <summary> An optional handler for most materials that handles how items
        /// are given in return for removing a specified amount of material
        /// depending on the state of the material removed. </summary>
        [Serializable]
        public struct ItemLooter {
            
            /// <summary> The default loot to give when the material is picked up in solid form. </summary>
            public MultiLooter.DefaultLoot SolidItem;
            /// <summary> The default loot to give when the material is picked up in liquid form. </summary>
            public MultiLooter.DefaultLoot LiquidItem;

            /// <summary>  Creates a generic item from map information of what has been removed. 
            /// This is the standard logic for item acquirement for most materials. Returns a 
            /// solid item if <see cref="MapData.SolidDensity"/> is nonzero, a liquid material otherwise,
            /// or null if a suitable item cannot be found. </summary>
            /// <param name="mapData">The map data indicating the amount of material removed
            /// and the state it was removed as</param>
            /// <param name="Names">The <see cref="Names"> name registry </see> specific to the material
            /// holding this object. </param>
            /// <returns>The item that was created from this operation, or null.</returns>
            public Item.IItem LootItem(in MapData mapData, in List<string> Names) {
                if (mapData.IsNull) return null;
                if (mapData.density == 0) return null;
                Item.IItem item;
                if (mapData.SolidDensity > 0) {
                    if (SolidItem.DropItem < 0 || SolidItem.DropItem > Names.Count) return null;
                    int SIndex = ItemInfo.RetrieveIndex(Names[SolidItem.DropItem]);
                    if (SIndex < 0) return null;
                    int amount = Mathf.RoundToInt(mapData.SolidDensity * SolidItem.DropMultiplier);
                    if (amount <= 0) return null;
                    item = ItemInfo.Retrieve(SIndex).Item;
                    item.Create(SIndex, amount);
                } else {
                    if (LiquidItem.DropItem < 0 || LiquidItem.DropItem > Names.Count) return null;
                    int LIndex = ItemInfo.RetrieveIndex(Names[LiquidItem.DropItem]);
                    if (LIndex < 0) return null;
                    int amount = Mathf.RoundToInt(mapData.LiquidDensity * LiquidItem.DropMultiplier);
                    if (amount <= 0) return null;
                    item = ItemInfo.Retrieve(LIndex).Item;
                    item.Create(LIndex, amount);
                }
                return item;
            }
        }
    
        /// <summary>Information determining how meta-data of a single 
        /// map data point is generated</summary>
        [Serializable]
        public class MetaConstructor {
            /// <summary> The index within the <see cref="Config.GenerationSettings.Materials"/> registry
            /// of the material with meta-data to place at the given offset from the structure's origin </summary>
            [RegistryReference("Materials")]
            public string Material;
            /// <summary>The offset from the structure's origin to place the new material </summary>
            public int3 offset;
            /// <summary>Items to supply as map metadata. DropItem indexes the structure's Names list.</summary>
            public Option<List<MultiLooter.LootInfo>> LootTable;
            public Optional<Models.ModelRenderInfo> ModelData;
            /// <summary> Other config information that may be used depending on the type of meta data the <see cref="Material"/> expects. </summary>
            public Option<List<string>> ConfigSettings;

            [JsonIgnore] public int3 PlacementRotation { get; private set; }
            [NonSerialized] private IReadOnlyList<string> itemNames;

            public MetaConstructor Rotate(int3 rotation, int3 gridSize, IReadOnlyList<string> names) {
                var placed = (MetaConstructor)MemberwiseClone();
                int3x3 basis = CustomUtility.RotationLookupTable[rotation.y, rotation.x, rotation.z];
                // StructureChunkGenerator measures rotated voxel coordinates from the minimum corner.
                placed.offset = math.mul(basis, offset) - math.min(math.mul(basis, gridSize - 1), 0);
                if (ModelData.Enabled)
                    placed.ModelData.Value = ModelData.Value.Rotate(rotation);
                placed.PlacementRotation = rotation;
                placed.itemNames = names;
                return placed;
            }

            internal Item.IItem RollLoot(ref Unity.Mathematics.Random random) {
                if (LootTable.value == null) return null;

                foreach (var loot in LootTable.value) {
                    if (random.NextFloat() >= loot.DropChance) continue;

                    int index = loot.DropItem;
                    if (itemNames != null) {
                        if ((uint)index >= (uint)itemNames.Count) continue;
                        string name = itemNames[index];
                        if (string.IsNullOrEmpty(name) || !ItemInfo.Contains(name)) continue;
                        index = ItemInfo.RetrieveIndex(name);
                    }

                    if (!ItemInfo.Contains(index)) continue;
                    var item = ItemInfo.Retrieve(index).Item;
                    if (item == null) continue;
                    int amount = (int)math.round(random.NextFloat() * item.UnitSize * loot.DropMultiplier * 2);
                    amount = math.min(amount, item.StackLimit);
                    if (amount <= 0) continue;

                    item.Create(index, amount);
                    return item;
                }
                return null;
            }
        }

        /// <summary> An optional handler for materials which are capable of dropping
        /// multiple types of items on a probabilistic basis. </summary>
        [Serializable]
        public struct MultiLooter {
            /// <summary> The list of materials that can optionally be
            /// dropped if the material being removed is solid. </summary>
            public Option<List<LootInfo>> SolidLootTable;
            /// <summary> The index within the <see cref="Names"> name registry </see> of the name within the external registry, 
            /// <see cref="Config.GenerationSettings.Items"/>, of the item to be given when the material is picked up when it is solid
            /// and no other material in <see cref="SolidLootTable"/> is selected. If the index does not point to a valid name 
            /// (e.g. -1), no item will be picked up when the material is removed. </summary>
            public DefaultLoot DefaultSolidLoot;
            /// <summary> The list of materials that can optionally be
            /// dropped if the material being removed is liquid. </summary>
            public Option<List<LootInfo>> LiquidLootTable;
            /// <summary> The index within the <see cref="Names"> name registry </see> of the name within the external registry, 
            /// <see cref="Config.GenerationSettings.Items"/>, of the item to be given when the material is picked up when it is liquid
            /// and no other material in <see cref="LiquidLootTable"/> is selected. If the index does not point to a valid name 
            /// (e.g. -1), no item will be picked up when the material is removed. </summary>
            public DefaultLoot DefaultLiquidLoot;

            /// <summary>  Creates a generic item from map information of what has been removed. 
            /// This is the standard logic for item acquirement for most materials. Returns a 
            /// solid item if <see cref="MapData.SolidDensity"/> is nonzero, a liquid material otherwise,
            /// or null if a suitable item cannot be found. </summary>
            /// <param name="mapData">The map data indicating the amount of material removed
            /// and the state it was removed as</param>
            /// <param name="Names">The <see cref="Names"> name registry </see> specific to the material
            /// holding this object. </param>
            /// <returns>The item that was created from this operation, or null.</returns>
            public Item.IItem LootItem(in MapData mapData, in List<string> Names) {
                Unity.Mathematics.Random random = new Unity.Mathematics.Random(
                    (uint)Environment.TickCount ^ mapData.data
                );
                if (mapData.SolidDensity > 0)
                     return GetTableItem(mapData.SolidDensity, DefaultSolidLoot, SolidLootTable,
                    Names, ref random);
                else
                    return GetTableItem(mapData.LiquidDensity, DefaultLiquidLoot, LiquidLootTable,
                    Names, ref random);
            }
            private readonly Item.IItem GetTableItem(
                int amount,
                DefaultLoot DefaultLoot,
                List<LootInfo> LootTable,
                List<string> Names,
                ref Unity.Mathematics.Random random
            ) {
                if (amount <= 0) return null;
                int dropAmount;

                if (LootTable != null) {
                    foreach (LootInfo info in LootTable) {
                        if (random.NextFloat() > info.DropChance)
                            continue;
                        dropAmount = Mathf.RoundToInt(amount * info.DropMultiplier);
                        return CreateItem(Names, info.DropItem, amount * info.DropMultiplier);
                    }
                }
                
                dropAmount = Mathf.RoundToInt(amount * DefaultLoot.DropMultiplier);
                return CreateItem(Names, DefaultLoot.DropItem, dropAmount);
            }

            private static Item.IItem CreateItem(List<string> Names, int DropItem, float amount) {
                if (DropItem < 0 || DropItem > Names.Count) return null;
                if (amount == 0) return null;

                int Index = ItemInfo.RetrieveIndex(Names[DropItem]);
                if (Index < 0) return null;
                Item.IItem item = ItemInfo.Retrieve(Index).Item;
                int dropAmount = Mathf.RoundToInt(amount * item.UnitSize / MapData.MaxDensity);
                item.Create(Index, dropAmount);
                return item;
            }
            /// <summary> The settings describing an optional material that can be dropped
            /// and how often it should be dropped. </summary>
            [Serializable]
            public struct LootInfo {
                /// <summary> The name within the external registry <see cref="Config.GenerationSettings.Items"/> 
                /// of the item to be given when the material is randomly selected.
                /// If the name is null or empty, no item will be picked up when the material is removed. </summary>
                [RegistryReference("Items")]
                public int DropItem;
                /// <summary> The chance the material is dropped. This is resampled 
                /// only once everytime any amount of material is removed. </summary>
                public float DropChance;
                /// <summary> How much the material is multiplied by when it is dropped. </summary>
                public float DropMultiplier;
            }

            /// <summary> Settings describing the default loot that is dropped when no other loot is selected.
            /// The only difference between this and the <see cref="LootInfo"/> is that it does not
            /// specify a drop chance as it will always be dropped if no other loot is dropped. </summary>
            [Serializable]
            public struct DefaultLoot {
                /// <summary> The name within the external registry <see cref="Config.GenerationSettings.Items"/> 
                /// of the item to be given when the material is randomly selected.
                /// If the name is null or empty, no item will be picked up when the material is removed. </summary>
                [RegistryReference("Items")]
                public int DropItem;
                /// <summary> How much the material is multiplied by when it is dropped. </summary>
                public float DropMultiplier;
            }
        }

        /// <summary> Returns the registry entry's name of a registry reference coupled with the <see cref="Names">name register</see> </summary>
        /// <param name="index">The index within the <see cref="Names">name register</see> of the name of the reference</param>
        /// <returns>The name of the reference in an external registry or null if a name for <paramref name="index"/> cannot be found. </returns>
        public string RetrieveKey(int index) {
            if (index < 0 || index >= Names.value.Count) return null;
            return Names.value[index];
        }
    }

    internal struct MaterialEdit {
        public readonly int3 Coord;
        public readonly MapData Current;
        public MapData Desired;

        public MaterialEdit(int3 coord, MapData current, MapData desired) {
            Coord = coord;
            Current = current;
            Desired = desired;
        }

        private static Catalogue<MaterialData> Materials => Config.CURRENT.Generation.Materials.value.MaterialDictionary;
        public readonly bool HasChanges => !Current.IsNull && !Desired.IsNull
            && ((Current.data ^ Desired.data) & 0x7FFFFFFFu) != 0;

        // A paint or replacement edit transfers the existing contents. A growing
        // sub-iso sample acquires its material index when it crosses the surface.
        private readonly bool ReplacesMaterial => Current.material != Desired.material
            && (!Current.IsGaseous || Desired.density <= Current.density);

        private readonly MapData Delta(bool removal) {
            MapData from = removal ? Desired : Current;
            MapData to = removal ? Current : Desired;
            if (ReplacesMaterial) return to;
            int solid = math.max(to.SolidDensity - from.SolidDensity, 0);
            int liquid = math.max(to.LiquidDensity - from.LiquidDensity, 0);
            return new MapData { material = to.material, viscosity = solid, density = solid + liquid };
        }

        public readonly MapData Removed => Delta(true);
        public readonly MapData Placed => Delta(false);

        public bool Prepare(Entity.Entity caller, out MaterialEditAction removal, out MaterialEditAction placement,
            bool bypassRemoval = false) {
            removal = MaterialEditAction.Allow;
            placement = MaterialEditAction.Allow;
            if (!HasChanges) return true;

            if (!bypassRemoval && (ReplacesMaterial || Removed.density > 0))
                removal = Materials.Retrieve(Current.material).OnRemoving(Coord, caller, Current, ref Desired);
            if (removal == MaterialEditAction.Consume) return false;

            if (HasChanges && (ReplacesMaterial || Placed.density > 0))
                placement = Materials.Retrieve(Desired.material).OnPlacing(Coord, caller, Current, ref Desired);
            return placement != MaterialEditAction.Consume;
        }

        public bool PrepareSingle(Entity.Entity caller) => Prepare(caller, out var removal, out var placement)
            && removal != MaterialEditAction.ExcludeTarget && placement != MaterialEditAction.ExcludeTarget;

        public readonly bool TryWrite() {
            if (!HasChanges) return false;
            MapData live = CPUMapManager.SampleMap(Coord);
            return !live.IsNull && ((live.data ^ Current.data) & 0x7FFFFFFFu) == 0
                && CPUMapManager.SetMap(Desired, Coord);
        }

        public readonly bool Commit(Entity.Entity caller, out Item.IItem drop) {
            drop = null;
            if (!TryWrite()) return false;
            drop = NotifyCommitted(caller);
            return true;
        }

        public readonly Item.IItem NotifyCommitted(Entity.Entity caller) {
            Item.IItem drop = null;
            MapData removed = Removed;
            if (ReplacesMaterial || removed.density > 0) {
                if (caller != null) {
                    var source = new MaterialInstance(Coord, Current.material);
                    caller.eventCtrl.RaiseEvent(Core.Events.GameEvent.Entity_RemoveMaterial, caller.info.rtEntityId, source, removed);
                }
                drop = Materials.Retrieve(Current.material).OnRemoved(Coord, Current, Desired);
            }

            MapData placed = Placed;
            if (ReplacesMaterial || placed.density > 0) {
                if (caller != null) {
                    var source = new MaterialInstance(Coord, Desired.material);
                    caller.eventCtrl.RaiseEvent(Core.Events.GameEvent.Entity_PlaceMaterial, caller.info.rtEntityId, source, placed);
                }
                Materials.Retrieve(Desired.material).OnPlaced(Coord, Current, Desired);
            }
            return drop;
        }
    }

    /// <summary>
    /// A generic instance of a material at a given position. These are created
    /// to represent a material at one specific position and are not always persisted.
    /// </summary>
    public class MaterialInstance : IRegistered {
        [JsonProperty] public Guid Id { get; private set; } = Guid.NewGuid();
        public virtual void Initialize() { }
        public virtual void Dispose() { }


        /// <summary>The material authoring controlling generic logic of the material.
        /// This is logic that does not require metadata and is applied to all materials </summary>
        [JsonIgnore] public MaterialData Authoring;
        [JsonProperty] private string name;
        [JsonProperty] private int index;
        /// <summary> Obtains the material registry </summary>
        /// <returns>The material registry</returns>
        public IRegister GetRegistry() => Config.CURRENT.Generation.Materials.value.MaterialDictionary;
        /// <summary>The index within the material registry of this material.</summary>
        [JsonIgnore] public int Index { get => index; set => index = Index; }
        /// <summary>The coordinate in grid space of this instance. </summary>
        public int3 position;

        [OnDeserialized]
        private void OnDeserialized(StreamingContext context) {
            Catalogue<MaterialData> registry = (Catalogue<MaterialData>)GetRegistry();
            index = registry.RetrieveIndex(name);
            Authoring = registry.Retrieve(index);
        }

        /// <summary>Default Json Constructor</summary>
        [JsonConstructor]
        public MaterialInstance(){}
         /// <summary>Sets up the material instance.</summary>
        /// <param name="GCoord">The position of the material</param>
        public MaterialInstance(int3 GCoord) {
            this.index = CPUMapManager.SampleMap(GCoord).material;
            this.name = GetRegistry().RetrieveName(index);
            this.position = GCoord;

            this.Authoring = Config.CURRENT.Generation.Materials.value.MaterialDictionary.Retrieve(index);
        }
        /// <summary>Sets up the material instance.</summary>
        /// <param name="GCoord">The position of the material</param>
        /// <param name="index">The index of the material type</param>
        public MaterialInstance(int3 GCoord, int index) {
            this.Authoring = Config.CURRENT.Generation.Materials.value.MaterialDictionary.Retrieve(index);
            this.name = GetRegistry().RetrieveName(index);
            this.position = GCoord;
            this.index = index;
        }
    }


    /// <summary> A utility class to override serialization of <see cref="Structure.StructureData.PointInfo"/> into a Unity Inspector format.
    /// It exposes the internal components of the bitmap so it can be more easily understood by the developer. </summary>
#if UNITY_EDITOR
    [CustomPropertyDrawer(typeof(MaterialData.TerrainData.GeoShaderInfo))]
    public class GeoShaderIndexDrawer : PropertyDrawer {
        /// <summary>  Callback for when the GUI needs to be rendered for the property. </summary>
        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label) {
            SerializedProperty dataProp = property.FindPropertyRelative("data");

            bool hasGeoShader = ( dataProp.uintValue & 0x80000000) != 0;

            Rect rect = new(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
            
            hasGeoShader = EditorGUI.Toggle(rect, "HasShader", hasGeoShader);
            rect.y += EditorGUIUtility.singleLineHeight;

            if (hasGeoShader) {
                RegistryReferenceDrawer.SetupRegistries();
                RegistryReferenceDrawer batchRefDrawer = new RegistryReferenceDrawer { BitMask = 0x7FFF, BitShift = 16 };
                Catalogue<GeoShader> GeoShaderRegistry = Config.TEMPLATE.Quality.GeoShaders.value.Categories;

                batchRefDrawer.DrawRegistryDropdown(rect, dataProp, new GUIContent("Batch#"), GeoShaderRegistry);
                rect.y += EditorGUIUtility.singleLineHeight;

                RegistryReferenceDrawer variantRefDrawer = new RegistryReferenceDrawer { BitMask = 0xFFFF, BitShift = 0 };
                string BatchName = batchRefDrawer.GetReferenceName(dataProp);
                if (GeoShaderRegistry.Contains(BatchName)) {
                    IRegister VariantShaderRegistry = GeoShaderRegistry.Retrieve(BatchName).GetRegistry();
                    variantRefDrawer.DrawRegistryDropdown(rect, dataProp, new GUIContent("Variant#"), VariantShaderRegistry);
                    rect.y += EditorGUIUtility.singleLineHeight;   
                }
            }

            dataProp.uintValue = hasGeoShader ?
                dataProp.uintValue | 0x80000000 :
                dataProp.uintValue & 0x7FFFFFFF;
        }

        /// <summary>  Callback for when the GUI needs to know the height of the Inspector element. </summary>
        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            SerializedProperty dataProp = property.FindPropertyRelative("data");
            uint data = dataProp.uintValue;
            return EditorGUIUtility.singleLineHeight * ((data & 0x80000000) != 0 ? 3 : 1);
        }
    }
#endif
}
