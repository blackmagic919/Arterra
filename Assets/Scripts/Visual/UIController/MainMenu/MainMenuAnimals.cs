using System;
using System.Collections.Generic;
using UnityEngine;

namespace Arterra.GamePlay.UI {
    public class MainMenuAnimals : MonoBehaviour {
        [Serializable] public class Pose {
            public Vector3 position;
            public Quaternion rotation = Quaternion.identity;
            public Vector3 scale = Vector3.one;
        }
        [Serializable] public class Parameter { public string name; public bool value; }
        [Serializable] public class Cue {
            public string action, state;
            public AnimationClip animation;
            public float time, end, cycle;
            [Min(0)] public float blendTime;
            public Parameter[] parameters;
        }
        [Serializable] public class Actor {
            public string name;
            public GameObject prefab;
            public AnimationClip motion;
            public Cue[] cues;
            public Pose alignment;
        }
        [Serializable] public class AnimalSet {
            public string name;
            [Range(0, 1)] public float chancePerSecond = 1f / 80;
            public Actor[] actors;
        }
        [SerializeField] private MainMenuAnimalSettings choreography;
        private float nextRoll;
        private bool ready;
        private int generation;
        private readonly List<PlayingSet> playing = new();
        private readonly Dictionary<Material, Material> textureMaterials = new();
        private class PlayingActor {
            public Actor data;
            public Transform root;
            public Animator animator;
            public int cue = -1, cycle = -1;
        }
        private class PlayingSet { public string name; public float time; public List<PlayingActor> actors = new(); }

        private async void OnEnable() {
            int version = ++generation;
            ready = false;
            if (!choreography) return;
            nextRoll = 1;
            try { await Core.Storage.World.EnsureInitializedAsync(); }
            catch (Exception exception) { Debug.LogException(exception); return; }
            if (this && isActiveAndEnabled && version == generation) ready = choreography != null;
        }

        [ContextMenu("Preview All Animal Sets")]
        private void PreviewAllSets() {
            if (!Application.isPlaying || !ready) return;
            foreach (var set in choreography.sets)
                if (!playing.Exists(p => p.name == set.name)) PlaySet(set);
        }

        private void Update() {
            if (!ready || choreography == null) return;
            float delta = Time.unscaledDeltaTime;
            nextRoll -= delta;
            if (nextRoll <= 0) {
                // One roll per set, never a burst of catch-up rolls after a stalled frame.
                nextRoll = 1;
                foreach (var set in choreography.sets) {
                    if (playing.Exists(p => p.name == set.name) || UnityEngine.Random.value >= set.chancePerSecond) continue;
                    PlaySet(set);
                }
            }
            for (int i = playing.Count - 1; i >= 0; i--) {
                var set = playing[i];
                set.time += delta;
                for (int a = set.actors.Count - 1; a >= 0; a--) {
                    var actor = set.actors[a];
                    if (set.time >= actor.data.motion.length) { Destroy(actor.root.gameObject); set.actors.RemoveAt(a); continue; }
                    UpdateActor(actor, set.time);
                }
                if (set.actors.Count == 0) playing.RemoveAt(i);
            }
        }

        private void PlaySet(AnimalSet set) {
            var run = new PlayingSet { name = set.name };
            foreach (var actor in set.actors) {
                GameObject prefab = actor.prefab;
                if (!prefab || !actor.motion) { Debug.LogError("Missing menu animal prefab or movement clip: " + actor.name, this); continue; }
                var root = new GameObject(actor.name).transform;
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root.gameObject, gameObject.scene);
                var alignment = new GameObject("Prefab Alignment").transform;
                alignment.SetParent(root, false);
                alignment.localPosition = actor.alignment.position;
                alignment.localRotation = actor.alignment.rotation;
                alignment.localScale = actor.alignment.scale;
                var model = Instantiate(prefab, alignment);
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;
                model.transform.localScale = Vector3.one;
                foreach (Transform child in root.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = 2;
                ApplyMenuMaterials(model);
                var animator = model.GetComponentInChildren<Animator>();
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.updateMode = AnimatorUpdateMode.UnscaledTime;
                var instance = new PlayingActor { data = actor, root = root, animator = animator };
                UpdateActor(instance, 0);
                run.actors.Add(instance);
            }
            if (run.actors.Count != 0) playing.Add(run);
        }

        private static void UpdateActor(PlayingActor actor, float time) {
            actor.data.motion.SampleAnimation(actor.root.gameObject, time);
            var cues = actor.data.cues;
            int cue = 0;
            while (cue + 1 < cues.Length && cues[cue + 1].time <= time) cue++;
            Cue current = cues[cue];
            float elapsed = Mathf.Max(0, time - current.time);
            int cycle = Mathf.FloorToInt(elapsed / current.cycle);
            bool held = time >= current.end;
            if (held) { elapsed = Mathf.Max(0, current.end - current.time - .0001f); cycle = Mathf.FloorToInt(elapsed / current.cycle); }
            if (actor.cue != cue || actor.cycle != cycle || held) {
                bool blend = actor.cue >= 0 && actor.cue != cue && current.blendTime > 0;
                actor.cue = cue; actor.cycle = cycle;
                foreach (var p in current.parameters) actor.animator.SetBool(p.name, p.value);
                float phase = (elapsed / current.cycle) % 1;
                if (blend) actor.animator.CrossFadeInFixedTime(current.state, current.blendTime, 0, phase * current.animation.length);
                else actor.animator.Play(current.state, 0, phase);
            }
            actor.animator.speed = held ? 0 : current.animation.length / current.cycle;
        }

        private void ApplyMenuMaterials(GameObject model) {
            foreach (var renderer in model.GetComponentsInChildren<Renderer>(true)) {
                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++) {
                    Material source = materials[i];
                    if (!source || !source.shader) continue;
                    string shader = source.shader.name;
                    if (shader == "Unlit/ColorDisplay" || shader == "Unlit/EntityColor") {
                        if (choreography.vertexColorMaterial) materials[i] = choreography.vertexColorMaterial;
                    } else if ((shader == "Unlit/TextureDisplay" || shader == "Unlit/EntityTexture") && choreography.textureMaterial) {
                        if (!textureMaterials.TryGetValue(source, out Material material)) {
                            material = new Material(choreography.textureMaterial) { name = source.name + " (Menu)" };
                            material.SetTexture("_BaseMap", source.GetTexture("_MainTexture"));
                            textureMaterials.Add(source, material);
                        }
                        materials[i] = material;
                    }
                }
                renderer.sharedMaterials = materials;
            }
        }

        private void OnDisable() {
            generation++; ready = false;
            foreach (var set in playing) foreach (var actor in set.actors) if (actor.root) Destroy(actor.root.gameObject);
            playing.Clear();
            foreach (var material in textureMaterials.Values) Destroy(material);
            textureMaterials.Clear();
        }
    }
}
