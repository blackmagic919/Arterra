using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Arterra.Configuration;
using Arterra.Engine.Audio;
using static Arterra.Core.ArterraRuntime;
using Arterra.Core;
using System;

namespace Arterra.GamePlay.UI {
    public static class LoadingHandler {
        public static GameObject LoadingScreen;
        public static Image Background;
        public static Slider slider;
        public static TextMeshProUGUI taskText;
        private static IUpdateSubscriber eventTask;
        private static int backgroundIndex;
        private static float finishedLoad;
        private static float progress;
        public static Action OnStartupTasksFinished;
        public static string[] taskDescriptions = {
            "Generating Surface Data",
            "Planning Structures",
            "Combining Map Infomation",
            "Filling Hills and Clouds",
            "Generating Terrain",
            "Facilitating Generation",
            "Plating Grass and Growing Leaves"
        };

        public static void Initialize() {
            // Show immediately; startup begins completion tracking after the player and terrain are ready.
            backgroundIndex = UnityEngine.Random.Range(1, 10);
            Show();
        }

        internal static void Show() {
            if (LoadingScreen != null) {
                LoadingScreen.transform.SetAsLastSibling();
                return;
            }
            LoadingScreen = GameObject.Instantiate(Resources.Load<GameObject>("Prefabs/GameUI/Loading"), GameUIManager.UIHandle.transform);
            Background = LoadingScreen.transform.GetComponent<Image>();
            slider = LoadingScreen.transform.GetChild(0).GetComponent<Slider>();
            taskText = LoadingScreen.transform.GetChild(1).GetComponent<TextMeshProUGUI>();
            Background.sprite = Resources.Load<Sprite>($"Textures/BackgroundImages/Background_{backgroundIndex}");
            slider.value = 0;
            LoadingScreen.SetActive(true);
        }

        public static void Activate() {
            Show();
            PlayerHandler.WaitForLocalTerrain();
            if (eventTask != null) eventTask.Active = false;

            var loadTask = new IndirectUpdate(Update);
            eventTask = loadTask;
            Register(new () {
                id = (int)Utils.priorities.propogation,
                cancelToken = () => !loadTask.Active,
                processToken = () => !PlayerHandler.LocalSpawnPending,
                task = () => RegisterFence(new () {
                    OnReached = () => {
                        if (!loadTask.Active) return;
                        OnStartupTasksFinished?.Invoke();
                        if (loadTask.Active) Dismiss();
                    },
                    IsBlocking = false
                })
            });

            finishedLoad = 0;
            progress = 0;
            MainLoopUpdateTasks.Enqueue(loadTask);
        }

        internal static void Dismiss() {
            if (eventTask != null) eventTask.Active = false;
            eventTask = null;
            if (LoadingScreen == null) return;
            LoadingScreen.SetActive(false);
            GameObject.Destroy(LoadingScreen);
            LoadingScreen = null;
            Background = null;
            slider = null;
            taskText = null;
            MainCoroutines.Enqueue(UnloadUnusedLoadingAssets());
        }

        private static IEnumerator UnloadUnusedLoadingAssets() {
            // Let Unity finish destroying the UI before checking for unused assets.
            yield return null;
            if (LoadingScreen == null) yield return Resources.UnloadUnusedAssets();
        }

        public static void Update(MonoBehaviour mono) {
            float totalRemainingLoad = 0;
            int firstTaskId = -1;
            foreach (RuntimeTaskEl el in EventTaskQueue) {
                //Assume first fence is 
                if (el.type != RuntimeTaskEl.ElType.Task)
                    break;

                totalRemainingLoad += taskLoadTable[el.task.id];
                if (firstTaskId < 0) firstTaskId = el.task.id;
            }

            if (firstTaskId >= 0) taskText.text = taskDescriptions[firstTaskId];
            progress = finishedLoad / (totalRemainingLoad + finishedLoad);
            AudioManager.Instance.UpdateAmbience(progress);

            slider.value = progress;
            finishedLoad += Config.CURRENT.Quality.Terrain.value.maxFrameLoad;
        }
    }
}
