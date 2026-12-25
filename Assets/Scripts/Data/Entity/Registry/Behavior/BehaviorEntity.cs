using UnityEngine;
using Unity.Mathematics;
using System;
using Newtonsoft.Json;
using Arterra.Configuration;
using Arterra.Utils;
using TerrainCollider = Arterra.GamePlay.Interaction.TerrainCollider;
using System.Collections.Generic;
using System.Linq;
using Arterra.Core.Storage;
using UnityEngine.Profiling;
using Arterra.Core.Events;
using Arterra.GamePlay;

namespace Arterra.Data.Entity.Behavior {
    public interface IBehaviorSetting : ICloneable {
        public void Preset(uint entityType, BehaviorEntity.AnimalSetting setting) {
            
        }
        public void Unset(uint entityType, BehaviorEntity.AnimalSetting setting) {
            
        }

        public void OnValidate(BehaviorEntity.AnimalSetting setting) {}
    }

    /// <summary>Restores references between serialized behaviors without starting gameplay or presentation.</summary>
    public interface IBindAfterDeserialize {
        void BindAfterDeserialize(BehaviorEntity.Animal self);
    }

    public abstract class Behavior {
        public virtual void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 GCoord){}
        public virtual void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 GCoord){}
        public virtual void Update(BehaviorEntity.Animal self){}
        public virtual void InitializeVisual(BehaviorEntity.Animal self){}
        public virtual void DisposeVisual(BehaviorEntity.Animal self){}
        public virtual void Disable(BehaviorEntity.Animal self){}
        public virtual void OnDrawGizmos(BehaviorEntity.Animal self) {}
        public Guid Id;
    }

    public abstract class SpeciesBehavior : Behavior {
        public virtual void AddBehaviorDependencies(Dictionary<Behaviors, int> Behaviors){}
        public virtual void AddSettingsDependencies(Dictionary<Type, IBehaviorSetting> Settings){}
    }

    

    public abstract class TempBehavior : Behavior {
        public virtual bool CanApply(BehaviorEntity.Animal self) => true;
        //Create is called before CanApply is called with it
        public abstract TempBehavior Create(BehaviorEntity.Animal self = null);
    }


    public static class BehaviorTypes {
        public const int Base = 0;
        public const int Creature = 1000;
        public const int Hostile = 5000;
        public const int StateMachine = 10000;

        public const int Effects = 50000;
    }

    public enum Behaviors {
        None = -1,
        Animator = BehaviorTypes.Base + 0,
        MapInteraction = BehaviorTypes.Base + 1,
        StepSound = BehaviorTypes.Base + 2,
        Indicators = BehaviorTypes.Base + 3,
        Rideable = BehaviorTypes.Base + 4,
        Collider = BehaviorTypes.Base + 5,
        Modifiers = BehaviorTypes.Base + 6,
        AnimalSound = BehaviorTypes.Base + 7,
        EventModifier = BehaviorTypes.Base + 8,
        EventTransition = BehaviorTypes.Base + 9,
        Breathing = BehaviorTypes.Base + 10,
        PlayerRoot = BehaviorTypes.Base + 100,
        PlayerMovement = BehaviorTypes.Base + 101,
        PlayerCamera = BehaviorTypes.Base + 102,
        PlayerEffects = BehaviorTypes.Base + 103,
        PlayerInteraction = BehaviorTypes.Base + 104,
        PlayerInventories = BehaviorTypes.Base + 105,
        PlayerBaseLogicHandler = BehaviorTypes.Base + 106,
        PlayerCrafting = BehaviorTypes.Base + 107,
        PlayerArmor = BehaviorTypes.Base + 108,
        PlayerIdentity = BehaviorTypes.Base + 109,
        PlayerStats = BehaviorTypes.Base + 110,
        PlayerChat = BehaviorTypes.Base + 111,

        StateMachine = BehaviorTypes.Creature + 0,
        Attack = BehaviorTypes.Creature + 1,
        Genetics = BehaviorTypes.Creature + 2,
        Pathfinding = BehaviorTypes.Creature + 3,
        TransitionPathfinding = BehaviorTypes.Creature + 20,
        Reproduction = BehaviorTypes.Creature + 4,
        Vitality = BehaviorTypes.Creature + 5,
        Feedable = BehaviorTypes.Creature + 6,
        Relations = BehaviorTypes.Creature + 7,
        DefendFriend = BehaviorTypes.Creature + 8,
        FlapWing = BehaviorTypes.Creature + 9,
        Effector = BehaviorTypes.Creature + 10,
        Hunger = BehaviorTypes.Creature + 11,
        EntityItem = BehaviorTypes.Creature + 12,
        EntityItemDisplay = BehaviorTypes.Creature + 13,
        ProjectileTerrain = BehaviorTypes.Creature + 14,
        ProjectileFlight = BehaviorTypes.Creature + 15,
        ProjectileEffects = BehaviorTypes.Creature + 16,
        TestMerge = BehaviorTypes.Creature + 17,
        TimedDecay = BehaviorTypes.Creature + 18,
        ExplodedDecay = BehaviorTypes.Creature + 19,
        LimitedFlight = BehaviorTypes.Creature + 21,
        ContactDrive = BehaviorTypes.Creature + 22,
        DriveAnimation = BehaviorTypes.Creature + 23,
        SourceDamageVulnerability = BehaviorTypes.Creature + 24,
        Trap = BehaviorTypes.Creature + 25,
        Loot = BehaviorTypes.Creature + 26,

        ChaseEnemy = BehaviorTypes.Hostile + 0,
        LeadHead = BehaviorTypes.Hostile + 1,
        MultiAttack = BehaviorTypes.Hostile + 2,
        ProjectileFire = BehaviorTypes.Hostile + 3,
        MultiPedal = BehaviorTypes.Hostile + 4,
        SnakeTail = BehaviorTypes.Hostile + 5,
        Tentacles = BehaviorTypes.Hostile + 6,
        AnimatedHitboxes = BehaviorTypes.Hostile + 7,

        IdleState = BehaviorTypes.StateMachine + 0,
        RandomWalkState = BehaviorTypes.StateMachine + 10,
        BoidFollowState = BehaviorTypes.StateMachine + 11,
        RandomFlyBehavior = BehaviorTypes.StateMachine + 12,
        ChaseFriendsState = BehaviorTypes.StateMachine + 15,
        LandOnGround = BehaviorTypes.StateMachine + 16,
        SwimToSurface = BehaviorTypes.StateMachine + 17,
        ChaseMateState = BehaviorTypes.StateMachine + 20,
        RidedState = BehaviorTypes.StateMachine + 35,
        ChasePlantState = BehaviorTypes.StateMachine + 40,
        ChasePreyState = BehaviorTypes.StateMachine + 50,
        ChaseEnemyState = BehaviorTypes.StateMachine + 51,
        ConsumeMaterialState = BehaviorTypes.StateMachine + 60,
        ConsumeEntityState = BehaviorTypes.StateMachine + 70,
        AttackState = BehaviorTypes.StateMachine + 80,
        ChaseAttackerState = BehaviorTypes.StateMachine + 90,
        StepBackFromEntity = BehaviorTypes.StateMachine + 95,
        RunFromPredator = BehaviorTypes.StateMachine + 100,
        RunFromAttacker = BehaviorTypes.StateMachine + 110,
        BurrowUnderground = BehaviorTypes.StateMachine + 114,
        FlopOnGround = BehaviorTypes.StateMachine + 115,
        DeathState = BehaviorTypes.StateMachine + 120,
        
        Poison = BehaviorTypes.Effects + 0,
        Bleeding = BehaviorTypes.Effects + 1,
        Nausea = BehaviorTypes.Effects + 2,
        Dizziness = BehaviorTypes.Effects + 3,
        Blindness = BehaviorTypes.Effects + 4,
        Burning = BehaviorTypes.Effects + 5,
    }

    // つぎはぎの生物, stitchwork animal
    [CreateAssetMenu(menuName = "Generation/Entity/BehaviorEntity")]
    public class BehaviorEntity : Authoring
    {
        public Option<AnimalSetting> _Setting;

        [JsonIgnore]
        public override Entity Entity { get => new Animal(); }
        [JsonIgnore]
        public override EntitySetting Setting { get => _Setting.value; set => _Setting.value = (AnimalSetting)value; }

        public static Dictionary<Behaviors, Func<Behavior>> BehaviorTemplates = new Dictionary<Behaviors, Func<Behavior>> {
            { Behaviors.Animator, () => new AnimatedBehavior() },
            { Behaviors.MapInteraction, () => new MapInteractBehavior() },
            { Behaviors.Breathing, () => new BreathingBehavior() },
            { Behaviors.StepSound, () => new StepSoundBehavior() },
            { Behaviors.Indicators, () => new InidcatorsBehavior() },
            { Behaviors.Rideable, () => new RidableBehavior() },
            { Behaviors.Collider, () => new ColliderUpdateBehavior() },
            { Behaviors.Modifiers, () => new Modifier() },
            { Behaviors.AnimalSound, () => new AnimalSoundBehavior() },
            { Behaviors.EventModifier, () => new EventModifierBehavior() },
            { Behaviors.EventTransition, () => new EventTransitionBehavior() },

            { Behaviors.PlayerRoot, () => new PlayerBehavior() },
            { Behaviors.PlayerMovement, () => new PlayerMovementBehavior() },
            { Behaviors.PlayerCamera, () => new PlayerCameraBehavior() },
            { Behaviors.PlayerEffects, () => new PlayerEffectsBehavior() },
            { Behaviors.PlayerInteraction, () => new PlayerInteractionBehavior() },
            { Behaviors.PlayerInventories, () => new PlayerInventoriesBehavior() },
            { Behaviors.PlayerCrafting, () => new PlayerCraftingBehavior() },
            { Behaviors.PlayerArmor, () => new PlayerArmorBehavior() },
            { Behaviors.PlayerIdentity, () => new PlayerIdentityBehavior() },
            { Behaviors.PlayerStats, () => new PlayerStatsBehavior() },
            { Behaviors.PlayerChat, () => new PlayerChatBehavior() },
            { Behaviors.PlayerBaseLogicHandler, () => new PlayerBaseLogicHandler() },

            { Behaviors.StateMachine, () => new StateMachineManagerBehavior()},
            { Behaviors.Attack, () => new AttackBehavior()},
            { Behaviors.Genetics, () => new Genetics()},
            { Behaviors.Pathfinding, () => new PathFinderBehavior()},
            { Behaviors.TransitionPathfinding, () => new TransitionPathfinderBehavior()},
            { Behaviors.Reproduction, () => new ReproductionBehavior()},
            { Behaviors.Vitality, () => new VitalityBehavior()},
            { Behaviors.SourceDamageVulnerability, () => new SrcDmgVulnBehavior()},
            { Behaviors.Feedable, () => new FeedableBehavior()},
            { Behaviors.Relations, () => new RelationsBehavior()},
            { Behaviors.DefendFriend, () => new DefendFriendBehavior()},
            { Behaviors.FlapWing, () => new FlapWingsBehavior()},
            { Behaviors.Effector, () => new EffectorBehavior()},
            { Behaviors.Hunger, () => new HungerBehavior()},
            { Behaviors.EntityItem, () => new EntityItemBehavior()},
            { Behaviors.EntityItemDisplay, () => new EntityItemDisplayBehavior()},
            { Behaviors.ProjectileTerrain, () => new ProjectileTerrainBehavior()},
            { Behaviors.ProjectileFlight, () => new ProjectileFlightBehavior()},
            { Behaviors.LimitedFlight, () => new LimitedFlightBehavior()},
            { Behaviors.ContactDrive, () => new ContactDriveBehavior()},
            { Behaviors.DriveAnimation, () => new DriveAnimationBehavior()},
            { Behaviors.ProjectileEffects, () => new ProjectileEffectsBehavior()},
            { Behaviors.TestMerge, () => new TestMergeBehavior()},
            { Behaviors.TimedDecay, () => new TimedDecayBehavior()},
            { Behaviors.ExplodedDecay, () => new ExplodedDecayBehavior()},
            { Behaviors.Trap, () => new TrapBehavior()},
            { Behaviors.Loot, () => new LootBehavior() },

            { Behaviors.ChaseEnemy, () => new ChaseEnemyBehavior()},
            { Behaviors.LeadHead, () => new LeadHeadBehavior()},
            { Behaviors.MultiAttack, () => new MultiAttackBehavior()},
            { Behaviors.ProjectileFire, () => new ProjectileFireBehavior()},
            { Behaviors.MultiPedal, () => new MultiPedalBehavior()},
            { Behaviors.SnakeTail, () => new SnakeTailBehavior()},
            { Behaviors.Tentacles, () => new TentacleBehavior()},
            { Behaviors.AnimatedHitboxes, () => new AnimatedHitboxesBehavior()},

            { Behaviors.IdleState, () => new IdleStateBehavior()},
            { Behaviors.RandomWalkState, () => new RandomWalkBehavior()},
            { Behaviors.RandomFlyBehavior, () => new RandomFlyBehavior()},
            { Behaviors.BoidFollowState, () => new BoidFollowBehavior()},
            { Behaviors.ChaseFriendsState, () => new ChaseFriendsBehavior()},
            { Behaviors.ChaseEnemyState, () => new ChaseEnemyBehavior()},
            { Behaviors.LandOnGround, () => new LandOnGroundBehavior()},
            { Behaviors.SwimToSurface, () => new SwimToSurfaceBehavior()},
            { Behaviors.ChaseMateState, () => new ChaseMateBehavior()},
            { Behaviors.RidedState, () => new RidableStateBehavior()},
            { Behaviors.ChasePlantState, () => new ChasePlantBehavior()},
            { Behaviors.ChasePreyState, () => new ChasePreyBehavior()},
            { Behaviors.ConsumeMaterialState, () => new ConsumeMaterialBehavior()},
            { Behaviors.ConsumeEntityState, () => new ConsumeEntityBehavior()},
            { Behaviors.AttackState, () => new AttackTargetBehavior()},
            { Behaviors.ChaseAttackerState, () => new ChaseAttackerBehavior()},
            { Behaviors.StepBackFromEntity, () => new StepBackBehavior()},
            { Behaviors.RunFromPredator, () => new RunFromPredatorBehavior()},
            { Behaviors.RunFromAttacker, () => new RunFromAttackerBehavior()},
            { Behaviors.BurrowUnderground, () => new BurrowInGroundBehavior()},
            { Behaviors.FlopOnGround, () => new FlopOnLandBehavior()},
            { Behaviors.DeathState, () => new DeathBehavior()},

            { Behaviors.Poison, () => new PoisonEffect()},
            { Behaviors.Bleeding, () => new BleedingEffect()},
            { Behaviors.Nausea, () => new NauseaEffect()},
            { Behaviors.Dizziness, () => new DizzinessEffect()},
            { Behaviors.Blindness, () => new BlindnessEffect()},
            { Behaviors.Burning, () => new BurningEffect()},
        };

        public enum UpdateContext {
            // Authoritative gameplay and physics only.
            Simulation,
            ClientSimulation,
            Sync,
            Visual,
        }

        public override void OnValidate() {
            base.OnValidate();
        }

        [Serializable]
        public class AnimalSetting : EntitySetting, ISerializationCallbackReceiver, ICloneable{
            public Option<List<Behaviors> > BehaviorList;
            [TypeNameElementList("value",
                typeof(Movement),
                typeof(MMove),
                typeof(FleeBehaviorSettings),
                typeof(TargetPolicySettings),
                typeof(HuntBehaviorSettings),
                typeof(FindPlantBehaviorSettings),
                typeof(PhysicalitySetting),
                typeof(SourceDamageVulnerabilitySettings),
                typeof(AttackStats),
                typeof(AnimatedSettings),
                typeof(EventModifierSettings),
                typeof(EventTransitionSettings),
                typeof(GeneticsSettings),
                typeof(DefendFriendSetting),
                typeof(FeedableBehaviorSettings),
                typeof(HungerSettings),
                typeof(EntityItemSettings),
                typeof(EntityItemDisplaySettings),
                typeof(ProjectileTerrainSettings),
                typeof(ProjectileFlightSettings),
                typeof(LimitedFlightSettings),
                typeof(ContactDriveSettings),
                typeof(DriveAnimationSettings),
                typeof(AnimatedHitboxesSettings),
                typeof(TransitionPathfinderSettings),
                typeof(ProjectileEffectsSettings),
                typeof(TestMergeSettings),
                typeof(TimedDecaySettings),
                typeof(ExplodedDecaySettings),
                typeof(LootSettings),
                typeof(TrapSettings),
                typeof(MapInteractorSettings),
                typeof(BreathingSettings),
                typeof(RelationsBehaviorSettings),
                typeof(MateRecognition),
                typeof(RideableSettings),
                typeof(StateMachineManagerSettings),
                typeof(ConsumeBehaviorSettings),
                typeof(AttackTargetSettings),
                typeof(BoidFollowSetting),
                typeof(ChaseAttackerSettings),
                typeof(ChaseFriendsSetting),
                typeof(ChaseMateStateSettings),
                typeof(ChasePlantSettings),
                typeof(ChasePreySettings),
                typeof(ConsumeEntitySettings),
                typeof(ConsumeMaterialSettings),
                typeof(DeathSettings),
                typeof(IdleStateSettings),
                typeof(RandomWalkStateSettings),
                typeof(RandomFlyStateSettings),
                typeof(RideableStateSettings),
                typeof(RunFromAttackerSettings),
                typeof(RunFromPredatorSettings),
                typeof(PlayerMovementSettings),
                typeof(PlayerCameraSettings),
                typeof(PlayerEffectsSettings),
                typeof(PlayerInteractionSettings),
                typeof(PlayerInventorySettings),
                typeof(PlayerChatSettings),
                typeof(StepSoundBehaviorSettings),
                typeof(AnimalSoundBehaviorSettings)
            )]
            public DirtyOption<List<DirtyReferenceOption<IBehaviorSetting>>> Settings;

            [JsonIgnore][UISetting(Defaulting = true)]
            [UIHidden]
            public Dictionary <Type, object> DynamicTypes;

            public override void Preset(uint entityType) {
                DynamicTypes = new Dictionary<Type, object>();
                for (int i = 0; i < Settings.Value.Count; i++) {
                    IBehaviorSetting setting = Settings.Value[i].Value;
                    if (setting == null)
                        throw new InvalidOperationException($"Entity {Config.CURRENT.Generation.Entities.RetrieveName((int)entityType)} has a null behavior setting at index {i}.");
                    setting.Preset(entityType, this);
                    Register(setting.GetType(), setting);
                }

                base.Preset(entityType);
            }

            public void OnBeforeSerialize() {}

            public void OnAfterDeserialize() => OnValidate();

            [SerializeField, HideInInspector] private int _prevBehaviorCount = 0;
            //Verify dependencies and apply 
            public void OnValidate() {
                
                Dictionary<Behaviors, int> BehaviorHeirarchy = new ();
                Dictionary<Type, IBehaviorSetting> SettingsHeirarchy = new ();
                BehaviorHeirarchy.Add(Behaviors.Collider, 0);

                //Get full sorted behavior dependency heirarchy
                if (this.BehaviorList.value == null) return;
                //Make sure new elements are always added as None and don't get Deduped
                if (this.BehaviorList.value.Count > _prevBehaviorCount) {
                    HashSet<Behaviors> existingBehaviors = new HashSet<Behaviors>();
                    for (int i = 0; i < _prevBehaviorCount; i++) existingBehaviors.Add(this.BehaviorList.value[i]);
                    for(; _prevBehaviorCount < this.BehaviorList.value.Count; _prevBehaviorCount++)
                        if(existingBehaviors.Contains(this.BehaviorList.value[_prevBehaviorCount]))
                            this.BehaviorList.value[_prevBehaviorCount] = Behaviors.None - _prevBehaviorCount;
                } else _prevBehaviorCount = this.BehaviorList.value.Count;
                
                foreach(Behaviors name in this.BehaviorList.value) {
                    if (name <= Behaviors.None) BehaviorHeirarchy.Add(name, BehaviorHeirarchy.Count);
                    if (!BehaviorTemplates.TryGetValue(name, out var getBehavior))
                        continue;
                    Behavior behavior = getBehavior.Invoke();
                    if (behavior is SpeciesBehavior species)
                        species.AddBehaviorDependencies(BehaviorHeirarchy);
                    BehaviorHeirarchy.TryAdd(name, BehaviorHeirarchy.Count);
                }

                // Configurable pathfinding replaces the dependency requested by existing AI tasks.
                if (BehaviorHeirarchy.ContainsKey(Behaviors.TransitionPathfinding)
                    && BehaviorHeirarchy.TryGetValue(Behaviors.Pathfinding, out int pathOrder)) {
                    BehaviorHeirarchy[Behaviors.TransitionPathfinding] = Math.Min(
                        BehaviorHeirarchy[Behaviors.TransitionPathfinding], pathOrder);
                    BehaviorHeirarchy.Remove(Behaviors.Pathfinding);
                }

                var SortingList = BehaviorHeirarchy.ToList();
                SortingList.Sort((a, b) => a.Value.CompareTo(b.Value));
                var BehaviorList = SortingList.Select(a => a.Key).ToList();
                this.BehaviorList.value = BehaviorList;

                //Get all required settings
                foreach(Behaviors name in BehaviorList) {
                    if (!BehaviorTemplates.TryGetValue(name, out var getBehavior))
                        continue;
                    Behavior behavior = getBehavior.Invoke();
                    if (behavior is SpeciesBehavior species)
                        species.AddSettingsDependencies(SettingsHeirarchy);
                }

                //Merge Settings
                foreach (var setting in Settings.Value) {
                    SettingsHeirarchy[setting.Value.GetType()]
                        = setting.Value;
                }

                
                Settings.value = SettingsHeirarchy.Values
                    .Select(a => new DirtyReferenceOption<IBehaviorSetting>{
                        Value = a
                    }).ToList();
                
                foreach (var setting in Settings.value.value) {
                    setting.value.value.OnValidate(this);
                }
            }

            public void Register<TInterface>(TInterface instance) => DynamicTypes.TryAdd(typeof(TInterface), instance);

            public void Register(Type type, IBehaviorSetting instance) => DynamicTypes.TryAdd(type, instance);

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

            public object Clone() {
                return new AnimalSetting {
                    profile = profile,
                    collider = collider,
                    BehaviorList = BehaviorList,
                    Settings = Settings,
                    _prevBehaviorCount = _prevBehaviorCount,
                    DynamicTypes = DynamicTypes,
                };
            }
        }

        //NOTE: Do not Release Resources Here, Mark as Released and let Controller handle it
        //**If you release here the controller might still be accessing it
        public class Animal : Entity{
            [JsonIgnore] public AnimalSetting settings;
            [JsonIgnore] public Dictionary <Type, object> DynamicTypes;
            [JsonIgnore] public AnimalController controller;
            public Unity.Mathematics.Random random;
            public List<Behavior> Behaviors;
            [JsonIgnore] private Dictionary<Guid, Behavior> BehaviorIndex;

            private IMultiCollider colliderInfo;
            [JsonIgnore] public TerrainCollider Collider => colliderInfo.Collider;
            [JsonIgnore] public TerrainCollider PathCollider => colliderInfo.PathCollider;
            [JsonIgnore] public Quaternion Rotation {
                get => colliderInfo.Rotation;
                set => colliderInfo.Rotation = value;
            }

            [JsonIgnore] public override ref TerrainCollider.Transform transform => ref Collider.transform; 
            [JsonIgnore] public override float3 head => colliderInfo?.HeadPosition ?? default;
            [JsonIgnore] public override Quaternion Facing => Rotation;
            [JsonIgnore] public UpdateContext context = UpdateContext.Simulation;
            [JsonIgnore] public float DeltaTime => PlayerHandler.IsPlayer(this)
                ? (context == UpdateContext.Simulation || context == UpdateContext.ClientSimulation
                ? Time.fixedDeltaTime : Time.deltaTime)
                : EntityJob.cxt.deltaTime;
            [JsonIgnore] public float ExactDeltaTime => PlayerHandler.IsPlayer(this)
                ? (context == UpdateContext.Simulation || context == UpdateContext.ClientSimulation
                ? Time.fixedDeltaTime : Time.deltaTime)
                : EntityJob.cxt.totDeltaTime;


            // Authority retains animation for simulation; clients update it during presentation.
            public bool ShouldUpdateAnimations() => context == (IsAuthority ? UpdateContext.Sync : UpdateContext.Visual);

            public void Register<TInterface>(TInterface instance) {
                if (typeof(TInterface) == typeof(IMultiCollider))
                    colliderInfo = instance as IMultiCollider;
                DynamicTypes[typeof(TInterface)] = instance;
            }
            public void Register(Type type, Behavior instance) {
                if (type == typeof(IMultiCollider))
                    colliderInfo = instance as IMultiCollider;
                DynamicTypes[type] = instance;
                if (instance is PathFinderBehavior pathfinder)
                    DynamicTypes[typeof(PathFinderBehavior)] = pathfinder;
            }

            public void Unregister(Type type) {
                if (DynamicTypes.TryGetValue(type, out object instance) && instance is PathFinderBehavior
                    && DynamicTypes.TryGetValue(typeof(PathFinderBehavior), out object pathfinder)
                    && ReferenceEquals(instance, pathfinder))
                    DynamicTypes.Remove(typeof(PathFinderBehavior));
                if (DynamicTypes.ContainsKey(type))
                    DynamicTypes.Remove(type);
            }

            public override bool Is<TInstance>(out TInstance instance) {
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

            public override void Initialize(EntitySetting setting, GameObject Controller, float3 GCoord) {
                settings = (AnimalSetting)setting;
                eventCtrl.Register(this);

                this.random = new Unity.Mathematics.Random((uint)GetHashCode());
                this.controller = new AnimalController(Controller, this);
                
                Behaviors = new List<Behavior>();
                DynamicTypes = new Dictionary<Type, object>();
                BehaviorIndex = new Dictionary<Guid, Behavior>();
                foreach(Behaviors name in settings.BehaviorList.value) {
                    if (!BehaviorTemplates.TryGetValue(name, out var getBehavior))
                        continue;
                    AddBehavior(getBehavior.Invoke());
                }
                foreach(Behavior behavior in Behaviors) {
                    behavior.Initialize(this, settings, GCoord);
                }

                transform.Register(this);
                //Clear constructor
                this.Constructor = null;
                this.eventCtrl.AddContextlessEventHandler(GameEvent.Entity_AddBehavior, AddBehaviorEvent);
                this.eventCtrl.AddContextlessEventHandler(GameEvent.Entity_RemoveBehavior, RemoveBehaviorEvent);
                controller.Initialize(transform);
                controller.DisposeVisual();
            }

            [System.Runtime.Serialization.OnDeserialized]
            private void OnDeserialized(System.Runtime.Serialization.StreamingContext _) => BindDeserializedBehaviors();

            private void BindDeserializedBehaviors() {
                DynamicTypes = new Dictionary<Type, object>();
                BehaviorIndex = new Dictionary<Guid, Behavior>();
                Behaviors ??= new List<Behavior>();
                colliderInfo = null;

                foreach (Behavior behavior in Behaviors) {
                    Register(behavior.GetType(), behavior);
                    BehaviorIndex[behavior.Id] = behavior;
                }

                // Preserve the same provider/decorator order used during initialization.
                foreach (Behavior behavior in Behaviors)
                    if (behavior is IBindAfterDeserialize binding) binding.BindAfterDeserialize(this);
            }

            public override void Deserialize(EntitySetting setting, GameObject Controller, out int3 GCoord) {
                settings = (AnimalSetting)setting;
                eventCtrl.Register(this);

                if (DynamicTypes == null) BindDeserializedBehaviors();
                // Older player saves predate replicated identity.
                if (settings.BehaviorList.value.Contains(global::Arterra.Data.Entity.Behavior.Behaviors.PlayerIdentity)
                    && !Is(out PlayerIdentityBehavior identity))
                    AddBehavior(new PlayerIdentityBehavior());
                if ((Is(out PlayerBehavior root) || settings.BehaviorList.value.Contains(global::Arterra.Data.Entity.Behavior.Behaviors.PlayerChat))
                    && !Is(out PlayerChatBehavior chat))
                    AddBehavior(new PlayerChatBehavior());
                if (settings.BehaviorList.value.Contains(global::Arterra.Data.Entity.Behavior.Behaviors.SourceDamageVulnerability)
                    && !Is(out SrcDmgVulnBehavior _))
                    AddBehavior(new SrcDmgVulnBehavior());
                this.controller = new AnimalController(Controller, this);
                GCoord = default;

                foreach(Behavior behavior in Behaviors) 
                    behavior.Deserialize(this, settings, ref GCoord);
                
                transform.Register(this);
                this.eventCtrl.AddContextlessEventHandler(GameEvent.Entity_AddBehavior, AddBehaviorEvent);
                this.eventCtrl.AddContextlessEventHandler(GameEvent.Entity_RemoveBehavior, RemoveBehaviorEvent);
                controller.Initialize(transform);
                controller.DisposeVisual();
            }

            public void Update(UpdateContext ctx) {
                if (!active) return;
                if (ctx == UpdateContext.Sync && !IsAuthority) return;
                if (ctx == UpdateContext.Simulation && !IsAuthority) 
                    ctx = UpdateContext.ClientSimulation;
                if (ctx == UpdateContext.Visual && !VisualActive) return;
                context = ctx;
                foreach (Behavior behavior in Behaviors) {
                    Profiler.BeginSample(behavior.GetType().Name);
                    behavior.Update(this);
                    Profiler.EndSample();
                }
            }

            // PlayerHandler owns player fixed/frame scheduling on the main thread.
            public override void Update() {
                if (!PlayerHandler.IsPlayer(this))
                    Update(UpdateContext.Simulation);
            }

            public void UpdateSynchronous() {
                if (!active) return;
                if (IsAuthority || VisualActive)
                    controller?.Update();
                Update(UpdateContext.Sync);
                Update(UpdateContext.Visual);
            }

            public override void UpdateJobSync() {
                if (!PlayerHandler.IsPlayer(this)) 
                    UpdateSynchronous();
            }

            public override void OnDrawGizmos() {
                foreach(Behavior behavior in Behaviors) {
                    behavior.OnDrawGizmos(this);
                }
            }

            public override void Disable() {
                DisposeVisual();
                if (Behaviors != null)
                    foreach(Behavior behavior in Behaviors) behavior.Disable(this);
                eventCtrl.Dispose();
                controller?.Dispose();
                colliderInfo?.Collider?.transform.Dispose();
            }

            [JsonIgnore] public override bool VisualActive => controller?.VisualActive == true;

            public override void InitializeVisual() {
                if (VisualActive || !active) return;
                controller?.InitializeVisual();
                foreach (var behavior in Behaviors) behavior.InitializeVisual(this);
            }

            public override void DisposeVisual() {
                if (Behaviors != null)
                    foreach (var behavior in Behaviors) behavior.DisposeVisual(this);
                controller?.DisposeVisual();
            }
            
            public bool TryAddBehavior(TempBehavior behavior) {
                if (behavior == null) return false;
                behavior.Id = Guid.NewGuid();
                eventCtrl.EnqueueEvent(GameEvent.Entity_AddBehavior, 
                    info.rtEntityId, behavior);
                return true;
            }

            public void RemoveBehavior(Guid behaviorId) {
                eventCtrl.EnqueueEvent(GameEvent.Entity_RemoveBehavior, 
                    info.rtEntityId, behaviorId);
            }

            public bool TryGetBehavior(Guid behaviorId, out Behavior behavior) => 
                BehaviorIndex.TryGetValue(behaviorId, out behavior);

            private void AddBehaviorEvent(object caller, object target) {
                if (target is not TempBehavior behavior) return;
                if (!behavior.CanApply(this)) return;

                AddBehavior(behavior, false, false);
                if (!active) return;
                behavior.Initialize(this, settings, position);
                if (VisualActive) behavior.InitializeVisual(this);
            }

            private void RemoveBehaviorEvent(object caller, object target) {
                if (target is not Guid behaviorId) return;
                if (!BehaviorIndex.TryGetValue(behaviorId, out Behavior behavior))
                    return;
                int previousCount = Behaviors.Count;
                Behaviors = Behaviors.Where(b => b.Id != behaviorId).ToList();
                if (Behaviors.Count == previousCount) return;
                BehaviorIndex.Remove(behaviorId);
                if (!active) return;
                behavior.DisposeVisual(this);
                behavior.Disable(this);
            }

            private bool AddBehavior(Behavior behavior, bool register = true, bool createId = true) {
                if (behavior == null) return false;
                if (TryGetConstructor(behavior.GetType(), out object savedBehav))
                    behavior = savedBehav == null ? behavior :  (Behavior) savedBehav;

                if (createId) behavior.Id = Guid.NewGuid();
                Guid behaviorId = behavior.Id;
                
                if (register) Register(behavior.GetType(), behavior);
                Behaviors.Add(behavior);
                BehaviorIndex[behaviorId] = behavior;
                return true;
            }
        }

        public class AnimalController {
            public Entity entity;
            public GameObject gameObject;
            public Transform transform;
            [JsonIgnore]
            public bool active = false;

            public AnimalController(GameObject GameObject, Entity entity) {
                this.entity = entity;
                this.gameObject = GameObject.Instantiate(GameObject);
                this.transform = gameObject.transform;
                this.active = true;
            }

            public void Initialize(TerrainCollider.Transform transform) {
                this.transform.SetPositionAndRotation(
                    CPUMapManager.GSToWS(entity.position),
                    entity.transform.rotation
                );
            }

            public virtual void Update() => this.transform.SetPositionAndRotation(CPUMapManager.GSToWS(entity.position), entity.transform.rotation);

            public bool VisualActive { get; private set; }
            public bool KeepAnimatorOnDisposeVisual;

            public void InitializeVisual() {
                if (!active || VisualActive) return;
                VisualActive = true;
                SetPresentation(true);
            }

            public void DisposeVisual() {
                VisualActive = false;
                if (active) SetPresentation(false);
            }

            private void SetPresentation(bool visible) {
                if (gameObject == null) return;
                foreach (var renderer in gameObject.GetComponentsInChildren<Renderer>(true))
                    renderer.forceRenderingOff = !visible;
                foreach (var particles in gameObject.GetComponentsInChildren<ParticleSystem>(true)) {
                    if (!visible) particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    else if (particles.main.playOnAwake) particles.Play();
                }
                foreach (var animator in gameObject.GetComponentsInChildren<Animator>(true)) {
                    bool retained = entity.IsAuthority && KeepAnimatorOnDisposeVisual;
                    animator.enabled = visible || retained;
                    if (retained) animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                }
            }

            public void Dispose() {
                if (!active) return;
                DisposeVisual();
                active = false;
                entity = null;

                GameObject.Destroy(gameObject);
            }

        }
    }
}
