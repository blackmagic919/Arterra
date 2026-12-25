using Unity.Mathematics;
using Newtonsoft.Json;
using System.Collections.Generic;
using System;
using UnityEngine;
using Arterra.Core.Events;

namespace Arterra.Data.Entity.Behavior {

    public class Modifier : SpeciesBehavior {
        public const int Base = 0;
        public const int Physicality = 1000;
        public const int Decision = 2000;
        public const int Mobility = 3000;
        public const int Interaction = 4000;
        public const int Effects = 5000;
        public const int Player = 6000;
        public const int GroupStep = -65536;

        public Dictionary<MSettings, List<SettingModifier>> ModifiedSettings;
        [JsonIgnore]
        private Dictionary<Guid, SettingModifier> ModifierIndex;
        [JsonIgnore]
        public Genetics genes;
        private BehaviorEntity.Animal self;
        private void Register(BehaviorEntity.Animal entity) {
            self = entity;
            entity.eventCtrl.AddEventHandler(GameEvent.Entity_AddModifier, AddModifierEvent);
            entity.eventCtrl.AddEventHandler(GameEvent.Entity_RemoveModifier, RemoveModifierEvent);
        }

        public override void Disable(BehaviorEntity.Animal self) {
            self.eventCtrl.RemoveEventHandler(GameEvent.Entity_AddModifier, AddModifierEvent);
            self.eventCtrl.RemoveEventHandler(GameEvent.Entity_RemoveModifier, RemoveModifierEvent);
            this.self = null;
        }

        public override void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 GCoord) {
            if (!self.Is(out genes)) genes = null;
            ModifiedSettings = new Dictionary<MSettings, List<SettingModifier>>();
            ModifierIndex = new Dictionary<Guid, SettingModifier>();
            Register(self);
        }

        public override void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 GCoord) {
            if (!self.Is(out genes)) genes = null;
            ModifiedSettings ??= new Dictionary<MSettings, List<SettingModifier>>();
            ModifierIndex = new Dictionary<Guid, SettingModifier>();
            foreach (var pair in ModifiedSettings) {
                if (pair.Value == null) continue;
                foreach (SettingModifier modifier in pair.Value) {
                    if (modifier == null) continue;
                    if (modifier.Id == Guid.Empty)
                        modifier._Create();
                    ModifierIndex[modifier.Id] = modifier;
                }
            }
            Register(self);
        }

        public static float Get(Modifier self, MSettings name, float defaultValue) {
            float value = defaultValue;
            if (self == null) return value;
            if (self.genes != null) value = self.genes.Get(name, value);
            return self.ApplyModifiedSettings(name, value);
        }

        public static int GetInt(Modifier self, MSettings name, float defaultValue) {
            float value = defaultValue;
            if (self == null) return Mathf.RoundToInt(defaultValue);
            if (self.genes != null) value = self.genes.Get(name, value);
            return Mathf.RoundToInt(self.ApplyModifiedSettings(name, value));
        }

        private float ApplyModifiedSettings(MSettings name, float value) {
            if (!ModifiedSettings.TryGetValue(name, out var mList)) return value;
            foreach (var modifier in mList) value = modifier.ApplyModiifer(value);
            return value;
        }

        public void ApplyModifier(MSettings name, SettingModifier modifier) {
            if (self?.IsAuthority != true) return;
            if (modifier.Id == Guid.Empty) modifier._Create();
            self.eventCtrl.RaiseEvent(GameEvent.Entity_AddModifier, self.info.rtEntityId, name, modifier);
        }

        private void AddModifierEvent(object source, object target, object context) {
            if (self?.active != true || target is not MSettings name || context is not SettingModifier modifier) return;
            if (!ModifiedSettings.TryGetValue(name, out var list))
                ModifiedSettings[name] = list = new List<SettingModifier>();
            int index = list.FindIndex(m => m.Id == modifier.Id);
            if (index < 0) list.Add(modifier);
            else list[index] = modifier;
            list.Sort((a, b) => a.type.CompareTo(b.type));
            ModifierIndex[modifier.Id] = modifier;
        }

        public void RemoveModifier(MSettings name, Guid id) {
            if (self?.IsAuthority != true) return;
            if (!ModifierIndex.ContainsKey(id)) return;
            self.eventCtrl.RaiseEvent(GameEvent.Entity_RemoveModifier, self.info.rtEntityId, name, id);
        }

        private void RemoveModifierEvent(object source, object target, object context) {
            if (self?.active != true || target is not MSettings name || context is not Guid id) return;
            if (!ModifiedSettings.TryGetValue(name, out var list)) return;
            if (list.RemoveAll(m => m.Id == id) == 0) return;
            ModifierIndex.Remove(id);
            if (list.Count == 0) ModifiedSettings.Remove(name);
        }

        public void SetDirty(MSettings name, Guid modifierId) {
            if (self?.IsAuthority != true) return;
            if (!ModifierIndex.TryGetValue(modifierId, out var modifier)) return;
            self.eventCtrl.RaiseEvent(GameEvent.Entity_AddModifier, self.info.rtEntityId, name, modifier);
        }

        public bool TryGetModifier(Guid Id, out SettingModifier m) {
            m = null; return ModifierIndex?.TryGetValue(Id, out m) ?? false;
        }
    }

    public enum MSettings {
        AttackDistance = Modifier.Physicality + 0,
        AttackDamage = Modifier.Physicality + 1,
        AttackCooldown = Modifier.Physicality + 2,
        KBStrength = Modifier.Physicality + 3,

        MaxHealth = Modifier.Physicality + 4,
        HoldBreathTime = Modifier.Physicality + 5,
        NaturalRegen = Modifier.Physicality + 6,
        InvincTime = Modifier.Physicality + 7,

        WalkSpeed = Modifier.Physicality + 8,
        RunSpeed = Modifier.Physicality + 9,

        BlindDist = Modifier.Physicality + 10,
        ChargeTime = Modifier.Physicality + 11,
        DecompositionTime = Modifier.Physicality + 12,

        DryOutTime = Modifier.Physicality + 13,
        FlopStrength = Modifier.Physicality + 14,
        StarveRate = Modifier.Physicality + 15,
        Buoyancy = Modifier.Physicality + 16,


        CallFriendRadius = Modifier.Decision + 0,
        HelpFriendAffection = Modifier.Decision + 1,
        HuntThreshold = Modifier.Decision + 2,
        StopHuntThreshold = Modifier.Decision + 3,

        OnFedAffection = Modifier.Decision + 4,
        OnProtectAffection = Modifier.Decision + 5,
        OnSaveAffection = Modifier.Decision + 6,
        OnMateAffection = Modifier.Decision + 7,
        OnBetrayalAffection = Modifier.Decision + 8,
        OnRivalMateAffection = Modifier.Decision + 9,
        OnAttackAffection = Modifier.Decision + 10,
        ForgetFalloff = Modifier.Decision + 11,
        BaseForgetRate = Modifier.Decision + 12,
        GossipCooldown = Modifier.Decision + 13,
        GossipRadius = Modifier.Decision + 14,
        GossipCloseness = Modifier.Decision + 15,
        GossipStrength = Modifier.Decision + 16,
        GossipAmount = Modifier.Decision + 17,

        AverageFlightTime = Modifier.Decision + 18,
        AverageFlightVariance = Modifier.Decision + 19,
        SeperationWeight = Modifier.Decision + 20,
        AlignmentWeight = Modifier.Decision + 21,
        CohesionWeight = Modifier.Decision + 22,
        BoidSightDistance = Modifier.Decision + 23,

        BurrowMinDist = Modifier.Decision + 24,
        BurrowMaxDist = Modifier.Decision + 25,
        UnburrowThresh = Modifier.Decision + 26,
        DigDist = Modifier.Decision + 27,


        SearchDistance = Modifier.Decision + 28,
        SearchChance = Modifier.Decision + 29,
        SearchEnemyDist = Modifier.Decision + 30,
        ChaseDistance = Modifier.Decision + 31,

        SearchFriendDist = Modifier.Decision + 32,
        ChaseFriendProbability = Modifier.Decision + 33,
        FightEnemyAffection = Modifier.Decision + 34,

        MateThreshold = Modifier.Decision + 35,
        MateSearchDist = Modifier.Decision + 36,
        SearchPlantDist = Modifier.Decision + 37,
        SearchPreyDist = Modifier.Decision + 38,

        AverageIdleTime = Modifier.Decision + 39,
        AverageIdleVariance = Modifier.Decision + 40,
        LandAngleMax = Modifier.Decision + 41,
        LandAngleFalloff = Modifier.Decision + 42,
        VerticalFlightFreedom = Modifier.Decision + 43,

        AverageWalkTime = Modifier.Decision + 44,
        AverageWalkVariance = Modifier.Decision + 45,
        AllowRideAffinity = Modifier.Decision + 46,
        
        SurfaceThresh = Modifier.Decision + 47,
        SurfaceAngleMax = Modifier.Decision + 48,
        SurfaceAngleFalloff = Modifier.Decision + 49,


        Nutrition = Modifier.Interaction + 0,
        MateCost = Modifier.Interaction + 1,
        AmountPerParent = Modifier.Interaction + 2,
        DropAmount = Modifier.Interaction + 3,

        Inflict_PoisonStrength = Modifier.Effects + 0,
        Recieve_PoisonStrength = Modifier.Effects + 1, 
        Inflict_PoisonDuration = Modifier.Effects + 2,
        Recieve_PoisonDuration = Modifier.Effects + 3, 
        Inflict_BleedingStrength = Modifier.Effects + 4,
        Recieve_BleedingStrength = Modifier.Effects + 5, 
        Inflict_BleedingDuration = Modifier.Effects + 6,
        Recieve_BleedingDuration = Modifier.Effects + 7, 
        Inflict_NauseaStrength = Modifier.Effects + 8,
        Recieve_NauseaStrength = Modifier.Effects + 9,
        Inflict_NauseaDuration = Modifier.Effects + 10,
        Recieve_NauseaDuration = Modifier.Effects + 11,
        Inflict_DizzinessStrength = Modifier.Effects + 12,
        Recieve_DizzinessStrength = Modifier.Effects + 13,
        Inflict_DizzinessDuration = Modifier.Effects + 14,
        Recieve_DizzinessDuration = Modifier.Effects + 15,
        Inflict_BlindnessStrength = Modifier.Effects + 16,
        Recieve_BlindnessStrength = Modifier.Effects + 17,
        Inflict_BlindnessDuration = Modifier.Effects + 18,
        Recieve_BlindnessDuration = Modifier.Effects + 19,
        Inflict_BurningStrength = Modifier.Effects + 20,
        Recieve_BurningStrength = Modifier.Effects + 21,
        Inflict_BurningDuration = Modifier.Effects + 22,
        Recieve_BurningDuration = Modifier.Effects + 23,
        Inflict_RegenerationStrength = Modifier.Effects + 24,
        Recieve_RegenerationStrength = Modifier.Effects + 25,
        Inflict_RegenerationDuration = Modifier.Effects + 26,
        Recieve_RegenerationDuration = Modifier.Effects + 27,
        Inflict_SpeedStrength = Modifier.Effects + 28,
        Recieve_SpeedStrength = Modifier.Effects + 29,
        Inflict_SpeedDuration = Modifier.Effects + 30,
        Recieve_SpeedDuration = Modifier.Effects + 31,
        Inflict_MaxHealthStrength = Modifier.Effects + 32,
        Recieve_MaxHealthStrength = Modifier.Effects + 33,
        Inflict_MaxHealthDuration = Modifier.Effects + 34,
        Recieve_MaxHealthDuration = Modifier.Effects + 35,
        Inflict_StaminaStrength = Modifier.Effects + 36,
        Recieve_StaminaStrength = Modifier.Effects + 37,
        Inflict_StaminaDuration = Modifier.Effects + 38,
        Recieve_StaminaDuration = Modifier.Effects + 39,
        Inflict_ShockedStrength = Modifier.Effects + 40,
        Recieve_ShockedStrength = Modifier.Effects + 41,
        Inflict_ShockedDuration = Modifier.Effects + 42,
        Recieve_ShockedDuration = Modifier.Effects + 43,

        CameraSensitivity = Modifier.Player + 0,
        MinimumX = Modifier.Player + 1,
        MaximumX = Modifier.Player + 2,
        TerraformRadius = Modifier.Player + 3,
        ReachDistance = Modifier.Player + 4,
        CylinderRadius = Modifier.Player + 5,
        PickupRate = Modifier.Player + 6,
        RecoverRate = Modifier.Player + 7,
        FlightSpeedMult = Modifier.Player + 8,
        JumpForce = Modifier.Player + 9,
        AccelTime = Modifier.Player + 10,
    }

    public class SettingModifier {
        [JsonProperty] public Guid Id { get; private set; }
        public MType type;
        public float value;
        public enum MType {
            Set = 0, //Defining order of application
            //Scales away from origin (regular multiply)
            Multiply = 1,
            //Always scales in positive direction when value is positive (and vice versa)
            MultiplyPositive = 3,
            //Always scales in negative direction when value is positive (and vice versa)
            MultiplyNegative = 4,
            Add = 5, 
            Override = 6,
        }


        public void _Create() => Id = Guid.NewGuid();

        public float ApplyModiifer(float input) {
            return type switch {
                MType.Add => input + value,
                MType.Multiply => input * value,
                MType.MultiplyPositive => input * (input >= 0 ?  value : (2 - value)),
                MType.MultiplyNegative => input * (input <= 0 ? value : (2 - value)),
                _ => value,
            };
        }
    }

}
