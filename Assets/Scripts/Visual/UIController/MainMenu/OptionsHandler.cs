using UnityEngine;
using System;
using System.Threading.Tasks;
using UnityEngine.UI;
using TMPro;
using static SegmentedUIEditor;
using Arterra.Configuration;
using GpuProfile = Arterra.Configuration.Quality.GpuProfile;
using Unity.Mathematics;
using Arterra.Engine.Terrain;
using Arterra.Core.Storage;
using System.Collections;
using System.Collections.Generic;
using static Arterra.Core.Storage.World;
using Arterra.Utils;
using Arterra.Editor;
using static Arterra.Core.Storage.SharedResourceManager;
using Arterra.Core.Network;

namespace Arterra.Data.Intrinsic {
    /// <summary> Settings controlling how the world appears in
    /// the menu when selecting and viewing the world
    /// before entering </summary>
    [Serializable]
    public struct WorldApperance {
        /// <summary> The coordinate in Chunk Space of the chunk that will be
        /// used to generate the chunk display. If this chunk is not saved,
        /// any arbitrary saved chunk will be selected to be displayed. </summary>
        public int3 DisplayedChunk;
        /// <summary> The speed at which the camera rotates around this display chunk. </summary>
        public float3 RotateSpeed;
        /// <summary>
        /// The amount of
        /// </summary>
        public float GridScale;
        public float GridThickness;
    }
}

namespace Arterra.GamePlay.UI {
    public class OptionsHandler : MonoBehaviour {
        private sealed class DeviceOptions {
            [UISetting(Alias = "GPU Profile", Message = "This device only. Applies on world load.")]
            public GpuProfile.Mode Profile = GpuProfile.Preference;
        }

        [SerializeField] private CanvasGroup panel;
        [SerializeField] private ScrollRect settingsScroll;
        [SerializeField] private TMP_InputField worldNameField;
        [SerializeField] private Button saveDefaultButton;
        [SerializeField] private Button resetFactoryButton;
        private static OptionsHandler instance;
        private static GameObject infoContent;
        private static TMP_InputField WorldName;
        private static SingleChunkDisplay spinChunk;
        private static bool active = false;
        private static WorldMeta displayedWorld;
        private bool prepareHome;
        private bool confirmingReset;
        private int lifecycleVersion;
        private void Reset() => ResolveReferences();
        private void OnValidate() => ResolveReferences();

        private void ResolveReferences() {
            if (!panel) panel = GetComponent<CanvasGroup>();
            if (!settingsScroll) settingsScroll = GetComponentInChildren<ScrollRect>(true);
            if (!worldNameField) worldNameField = GetComponentInChildren<TMP_InputField>(true);
        }

        private void OnEnable() {
            ResolveReferences();
            if (!panel) panel = gameObject.AddComponent<CanvasGroup>();
            if (!settingsScroll || !settingsScroll.content || !worldNameField) {
                Debug.LogError("OptionsHandler requires a ScrollRect with content and a world name input.", this);
                enabled = false;
                return;
            }
            SystemProtocol.Reset();
            lifecycleVersion++;
            prepareHome = true;
            instance = this;
            infoContent = settingsScroll.content.gameObject;
            WorldName = worldNameField;
            MenuHandler.SetVisible(panel, false);
            spinChunk = new SingleChunkDisplay();
            active = false;
            displayedWorld = null;
        }

        private async void PrepareHomeDisplay() {
            if (await PrepareDisplayAsync() && !MenuHandler.IsTransitioning)
                OnCameraArrived(MenuHandler.CurrentView);
        }

        private void OnDisable() {
            lifecycleVersion++;
            prepareHome = false;
            active = false;
            spinChunk?.Dispose();
            displayedWorld = null;
            if (instance == this) instance = null;
        }

        public static async Task<bool> PrepareDisplayAsync(bool preserveExisting = false) {
            var owner = instance;
            if (!owner) return false;
            int version = owner.lifecycleVersion;
            try { await EnsureInitializedAsync(); }
            catch (Exception exception) { Debug.LogException(exception); return false; }
            if (!owner || owner != instance || !owner.isActiveAndEnabled || version != owner.lifecycleVersion || WORLD_SELECTION.First == null) return false;
            if (!preserveExisting || displayedWorld == null) InitializeDisplay();
            MenuHandler.SetVisible(owner.panel, true);
            SetInput(false);
            return true;
        }

        public static async void Activate(Action callback = null) {
            if (MenuHandler.IsTransitioning) return;
            active = false;
            SetInput(false);
            if (!await PrepareDisplayAsync()) { MenuHandler.Activate(); return; }
            active = true;
            MenuHandler.Focus(MenuHandler.MenuView.Options, instance.panel, callback);
        }

        internal static bool HasInput => active && instance && instance.panel.interactable;

        public static void SetInput(bool enabled) {
            if (!instance) return;
            MenuHandler.SetInput(instance.panel, enabled);
            if (!enabled) instance.SetResetConfirmation(false);
        }

        public static void OnCameraArrived(MenuHandler.MenuView view) {
            if (view == MenuHandler.MenuView.Selection) { Release(); return; }
            active = instance && displayedWorld != null;
            if (!active) return;
            MenuHandler.SetVisible(instance.panel, true);
        }

        public static void Release() {
            active = false;
            if (instance) MenuHandler.SetVisible(instance.panel, false);
            if (infoContent) ReleaseDisplay(infoContent);
            spinChunk?.Dispose();
            displayedWorld = null;
        }

        public static void Deactivate(Action callback = null) {
            if (active) _ = SaveOptions();
            active = false;
            SetInput(false);
            callback?.Invoke();
        }

        public void Return() {
            if (!active || MenuHandler.IsTransitioning) return;
            Deactivate(() => MenuHandler.Activate());
        }

        public void SaveAsDefault() {
            if (!HasInput || displayedWorld?.Type != GalaxyType.Local) return;
            if (confirmingReset) {
                SetResetConfirmation(false);
                return;
            }

            try { SaveDefaultOptions(); }
            catch (Exception exception) { ReportOptionsError(exception); }
        }

        public void ResetFactorySettings() {
            if (!HasInput || displayedWorld?.Type != GalaxyType.Local) return;
            if (!confirmingReset) {
                SetResetConfirmation(true);
                return;
            }

            SetResetConfirmation(false);
            spinChunk.Dispose();
            try { ResetFactoryOptions(); }
            catch (Exception exception) { ReportOptionsError(exception); }
            displayedWorld = null;
            InitializeDisplay();
        }

        private void SetResetConfirmation(bool confirming) {
            if (confirmingReset == confirming) return;
            confirmingReset = confirming;
            saveDefaultButton.GetComponentInChildren<TextMeshProUGUI>().text = confirming ? "Cancel" : "Save as Default";
            resetFactoryButton.GetComponentInChildren<TextMeshProUGUI>().text = confirming
                ? "Reset Default and World Settings?" : "Reset Factory Settings";
        }

        private static void ReportOptionsError(Exception exception) {
            Debug.LogException(exception);
            PopupHandler.Instance?.CreatePopup(new PopupHandler.TextPopupConfig { Text = "Could not save settings." });
        }

        public static void EditName() {
            WORLD_SELECTION.First.Value.Name = WorldName.text;
            Task.Run(() => SaveMeta());
        }

        public static void Delete() {
            if (!active || MenuHandler.IsTransitioning) return;
            SelectionHandler.DeleteSelected();
            active = false;
            SetInput(false);
            // Keep the old display intact until the return trip has finished.
            MenuHandler.Activate(() => {
                if (WORLD_SELECTION.First != null) InitializeDisplay();
                else Release();
            });
        }

        public static void InitializeDisplay() {
            WorldMeta cWorld = WORLD_SELECTION.First.Value;
            if (ReferenceEquals(displayedWorld, cWorld)) return;
            bool isLocal = cWorld.Type == GalaxyType.Local;
            if (instance.saveDefaultButton) instance.saveDefaultButton.gameObject.SetActive(isLocal);
            if (instance.resetFactoryButton) instance.resetFactoryButton.gameObject.SetActive(isLocal);
            WorldName.text = cWorld.Name;
            WorldName.onEndEdit.RemoveAllListeners();
            WorldName.onEndEdit.AddListener((string value) => {
                cWorld.Name = value;
                WorldName.text = value;
            });

            spinChunk.InitializeDisplay();
            ReleaseDisplay(infoContent);
            var displayFlags = new HashSet<string>(SegmentedUIEditor.flags);
            if (cWorld.Type != GalaxyType.Local) displayFlags.Add("RemoteClient");
            else displayFlags.Remove("RemoteClient");

            object device = new DeviceOptions();
            CreateOptionDisplay(device, infoContent, cb => {
                cb(ref device);
                GpuProfile.Preference = ((DeviceOptions)device).Profile;
            }, displayFlags: displayFlags);
            CreateOptionDisplay(Config.CURRENT, infoContent, (ChildUpdate cb) => {
                object wo = Config.CURRENT;
                cb.Invoke(ref wo);
            }, displayFlags: displayFlags);
            infoContent.GetComponent<VerticalLayoutGroup>().padding.left = 0;
            displayedWorld = cWorld;
        }

        public void LateUpdate() {
            if (prepareHome) {
                prepareHome = false;
                PrepareHomeDisplay();
            }
            if (displayedWorld != null) spinChunk?.Render(this);
        }

        // Called after host chunk storage initializes, even when no preview UI is open.
        public static MapData[] GetDisplayMap() => SingleChunkDisplay.DisplayMap;
        public static void RefreshDisplayMap() => SingleChunkDisplay.RefreshDisplayMap();
        public static void SetRawDisplayMap(byte[] chunk) => SingleChunkDisplay.RawSerializedDisplay = chunk;

        private class SingleChunkDisplay {
            public static MapData[] DisplayMap;
            public static byte[] RawSerializedDisplay;

            // The material registry must be initialized; local worlds also require chunk storage.
            public static void RefreshDisplayMap() {
                if (WORLD_SELECTION.First.Value.Type != GalaxyType.Local) {
                    DisplayMap = ChunkMapCodec.DecodePreview(RawSerializedDisplay ?? Array.Empty<byte>());
                    return;
                }

                var coord = Config.CURRENT.System.WorldApperance.value.DisplayedChunk;
                var map = Chunk.ReadChunkMap(coord).map;
                if (map == null && Chunk.TryFindSavedMapChunk(out coord)) {
                    Config.CURRENT.System.WorldApperance.value.DisplayedChunk = coord;
                    Config.CURRENT.System.WorldApperance.IsDirty = true;
                    map = Chunk.ReadChunkMap(coord).map;
                }
                DisplayMap = map;
            }

            private int loadVersion;

            private WorldMeta shownWorld;
            private GameObject ChunkDisplay;
            private GameObject CameraController;
            private Camera previewCamera;
            private ModelManager ChunkModel;
            private GridManager ChunkGrid;
            private bool active = false;
            private bool updatedIcon = false;
            public SingleChunkDisplay() {
                ChunkDisplay = GameObject.Find("ChunkDisplay");
                CameraController = ChunkDisplay.transform.Find("Controller").gameObject;
                previewCamera = CameraController.GetComponentInChildren<Camera>();
                int previewLayer = LayerMask.NameToLayer("MenuPreview");
                int previewMask = 1 << previewLayer;
                foreach (Transform child in ChunkDisplay.GetComponentsInChildren<Transform>(true))
                    child.gameObject.layer = previewLayer;
                previewCamera.cullingMask = previewMask;
                if (Camera.main) Camera.main.cullingMask &= ~previewMask;
                shownWorld = null;
                updatedIcon = false;
                active = false;
            }

            public async void InitializeDisplay() {
                var meta = WORLD_SELECTION.First.Value;
                if (ReferenceEquals(meta, shownWorld) && active) return;
                int version = ++loadVersion;
                Release();

                try {
                    await SystemProtocol.ShutdownTask;
                    if (version != loadVersion) return;
                    SystemProtocol.MinimalStartup();
                    RefreshDisplayMap();
                    if (version != loadVersion || !ChunkDisplay ||
                        !ReferenceEquals(meta, WORLD_SELECTION.First.Value)) return;

                    LoadWorldChunkDisplay(DisplayMap);
                    shownWorld = meta;
                } catch (Exception exception) {
                    if (version == loadVersion) Debug.LogException(exception);
                }
            }

            public void CancelLoad() => ++loadVersion;
            public void Dispose() {
                CancelLoad();
                Release();
            }

            private void Release() {
                if (!active) return;
                active = false;
                updatedIcon = false;

                SystemProtocol.Shutdown();
                if (CameraController != null)
                    CameraController.transform.localRotation = Quaternion.identity;
                if (ChunkDisplay != null) {
                    Transform grid = ChunkDisplay.transform.Find("Grid");
                    grid.localPosition = Vector3.zero;
                    grid.localScale = Vector3.one;

                    Transform model = ChunkDisplay.transform.Find("Model");
                    model.localPosition = Vector3.one;
                }

                ChunkModel?.Release();
                ChunkGrid?.Release();
                ChunkModel = null;
                ChunkGrid = null;
            }

            public void Render(MonoBehaviour self) {
                if (!active) return;

                float3 rotSpeed = Config.CURRENT?.System.WorldApperance.value.RotateSpeed 
                    ?? Config.TEMPLATE.System.WorldApperance.value.RotateSpeed;
                CameraController.transform.Rotate(rotSpeed * Time.deltaTime);
                ChunkModel?.Render();
                ChunkGrid?.Render();

                if (updatedIcon || shownWorld?.Type != GalaxyType.Local) return;
                updatedIcon = true;
                self.StartCoroutine(CaptureAtEndOfFrame());
            }

            private IEnumerator CaptureAtEndOfFrame() {
                var meta = shownWorld;
                int version = loadVersion;
                yield return new WaitForEndOfFrame();
                if (!active || version != loadVersion || !ReferenceEquals(meta, WORLD_SELECTION.First.Value)) yield break;

                var cam = CameraController.GetComponentInChildren<Camera>();
                string savePath = meta.Local.Path + DisplayChunkPath;

                SaveTextureToFileUtility.SaveRenderTextureToFile(
                    cam.targetTexture,
                    savePath
                );
            }


            private void LoadWorldChunkDisplay(MapData[] chunk) {
                Release();
                SystemProtocol.MinimalStartup();
                active = true;

                GraphicsResourceContext gpuContext = GraphicsGeneration;
                Configuration.Quality.Terrain rSettings = Config.CURRENT.Quality.Terrain;
                Data.Intrinsic.WorldApperance wSettings = Config.CURRENT.System.WorldApperance;
                uint chunkSize = (uint)rSettings.mapChunkSize + 2;

                uint3 gridSize = (uint3)Mathf.CeilToInt(chunkSize * wSettings.GridScale);
                Transform grid = ChunkDisplay.transform.Find("Grid");
                grid.position -= (Vector3)(float3)chunkSize / 2.0f;
                grid.localScale = chunkSize / (float3)(gridSize - 1);

                ChunkGrid = new GridManager(gridSize, grid.transform, gpuContext.Work.Scratch, 0);
                ChunkGrid.GridMaterial.SetFloat("_WireframeWidth", ChunkGrid.GridMaterial.GetFloat("_WireframeWidth") * wSettings.GridThickness);
                ChunkGrid.GridMaterial.SetFloat("_VertexSize", ChunkGrid.GridMaterial.GetFloat("_VertexSize") * wSettings.GridThickness);
                ChunkGrid.GenerateModel(previewCamera);

                if (chunk == null) return;
                chunk = CustomUtility.RescaleLinearMap(chunk, rSettings.mapChunkSize, 2, 1);
                Transform model = ChunkDisplay.transform.Find("Model");
                model.position -= (Vector3)(float3)chunkSize / 2.0f;
                const int customModelCapacity = 1_000_000;
                ChunkModel = new ModelManager(
                    chunkSize, model,
                    rSettings.IsoLevel, gpuContext.Work.Transfer,
                    gpuContext.Work.Scratch, ChunkGrid.offsets.bufferEnd,
                    customVertexCapacity: customModelCapacity, customTriangleCapacity: customModelCapacity
                );

                ChunkModel.SetModelData(null, chunk);
                ChunkModel.GenerateModel(previewCamera);
            }

        }

    }
}
