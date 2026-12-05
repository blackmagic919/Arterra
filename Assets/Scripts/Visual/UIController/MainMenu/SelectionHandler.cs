using System;
using Arterra.Core.Network.Service;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Arterra.Core.Storage;
using static Arterra.Core.Storage.World;
using Arterra.Utils;
using Arterra.GamePlay.UI;
using System.Threading;
using System.Collections.Generic;
using System.Threading.Tasks;


public class SelectionHandler : MonoBehaviour
{
    [SerializeField] private CanvasGroup panel;
    [SerializeField] private ScrollRect selectionsScroll;
    [SerializeField] private TextMeshProUGUI title;
    [SerializeField] private GameObject addWorldButton;
    [SerializeField] private GameObject reloadGalaxyButton;
    [SerializeField] private TextMeshProUGUI placeholderName;
    private static SelectionHandler instance;
    private static RectTransform infoContent;
    private static Sprite DefaultChunkIcon;
    private static TextMeshProUGUI TitleButton;
    private static CancellationTokenSource cancel;
    private static CancellationTokenSource previewLoads;
    private static readonly List<Sprite> previewSprites = new();
    private static bool active = false;
    private bool prepareHome;
    private bool hasDisplay;
    private int lifecycleVersion;

    static readonly Dictionary<GalaxyType, string> GalaxyTitles = new Dictionary<GalaxyType, string>{
        {GalaxyType.Local, "Private Worlds"},
        {GalaxyType.DirectWAN, "Personal Realms"},
        {GalaxyType.DedicatedServer, "Nexus Realms"},
    };

    private void Reset() => ResolveReferences();
    private void OnValidate() => ResolveReferences();

    private void ResolveReferences() {
        if (!panel) panel = GetComponent<CanvasGroup>();
        if (!selectionsScroll) selectionsScroll = GetComponentInChildren<ScrollRect>(true);
        if (!title) title = transform.Find("Title")?.GetComponent<TextMeshProUGUI>();
        if (!addWorldButton) addWorldButton = transform.Find("Add")?.gameObject;
        if (!reloadGalaxyButton) reloadGalaxyButton = transform.Find("Reload")?.gameObject;
        if (!placeholderName) placeholderName = transform.Find("Placeholder")?.GetComponent<TextMeshProUGUI>();
    }

    private void OnEnable() {
        ResolveReferences();
        if (!panel) panel = gameObject.AddComponent<CanvasGroup>();
        if (!selectionsScroll || !selectionsScroll.content || !title) {
            Debug.LogError("SelectionHandler requires a ScrollRect with content and a Title text.", this);
            enabled = false;
            return;
        }
        HaltPendingTasks();
        lifecycleVersion++;
        prepareHome = true;
        hasDisplay = false;
        instance = this;
        infoContent = selectionsScroll.content;
        TitleButton = title;
        MenuHandler.SetVisible(panel, false);
        DefaultChunkIcon = Resources.Load<Sprite>("Prefabs/SelectScreen/DefaultChunk");
        active = false;
    }


    private void OnDisable() {
        prepareHome = false;
        Release();
        if (instance == this) instance = null;
    }

    private async void LateUpdate() {
        if (!prepareHome) return;
        prepareHome = false;
        if (await PrepareDisplayAsync(preserveExisting: true) && !MenuHandler.IsTransitioning)
            OnCameraArrived(MenuHandler.CurrentView);
    }

    public static async Task<bool> PrepareDisplayAsync(bool preserveExisting = false) {
        var owner = instance;
        if (!owner) return false;
        int version = owner.lifecycleVersion;
        try { await World.EnsureInitializedAsync(); }
        catch (Exception exception) { Debug.LogException(exception); return false; }
        if (!owner || owner != instance || !owner.isActiveAndEnabled || version != owner.lifecycleVersion) return false;
        if (!preserveExisting || !owner.hasDisplay) CreateSelections();
        MenuHandler.SetVisible(owner.panel, true);
        SetInput(false);
        return true;
    }

    private static void CreateSelections(){
        ReleaseSelectionInfo();
        TitleButton.text = GalaxyTitles[GALAXY_TYPE];
        previewLoads = new CancellationTokenSource();
        foreach(WorldMeta meta in WORLD_SELECTION) 
            CreateWorldSelection(meta, infoContent);
        SetPlaceholders();
        instance.hasDisplay = true;
    }

    private static void SetPlaceholders() {
        if (instance.addWorldButton != null)
            instance.addWorldButton.SetActive(GALAXY_TYPE == GalaxyType.Local);
        if (instance.reloadGalaxyButton != null)
            instance.reloadGalaxyButton.SetActive(GALAXY_TYPE == GalaxyType.DirectWAN);
        if (instance.placeholderName == null) return;
        if (WORLD_SELECTION == null || WORLD_SELECTION.Count == 0) {
            instance.placeholderName.gameObject.SetActive(true);
            switch (GALAXY_TYPE) {
                case GalaxyType.Local:
                    instance.placeholderName.text = "Add A New World By Clicking '+' to begin playing";
                    break;
                case GalaxyType.DirectWAN:
                    instance.placeholderName.text = "Nobody is hosting a game in your area, To host a session, create a private world and enable multiplayer under gamemodes";
                    break;
                case GalaxyType.DedicatedServer:
                    instance.placeholderName.text = "IP based hosting of Arterra is not currently supported,";
                    break;
            }
        }
        else instance.placeholderName.gameObject.SetActive(false);
    }

    public static async void Activate(Action callback = null){
        if(active || MenuHandler.IsTransitioning) return;
        active = true;
        var owner = instance;
        if (!await PrepareDisplayAsync(preserveExisting: true)) {
            active = false;
            MenuHandler.Activate();
            return;
        }
        if (!active || !owner || owner != instance) return;
        MenuHandler.Focus(MenuHandler.MenuView.Selection, owner.panel, callback);
    }
    public static void SetInput(bool enabled) {
        if (instance) MenuHandler.SetInput(instance.panel, enabled);
    }

    public static void OnCameraArrived(MenuHandler.MenuView view) {
        if (view == MenuHandler.MenuView.Options) { Release(); return; }
        active = view == MenuHandler.MenuView.Selection;
        if (instance && instance.hasDisplay) MenuHandler.SetVisible(instance.panel, true);
        SetInput(active);
    }

    public static void Release() {
        active = false;
        HaltPendingTasks();
        if (instance) {
            instance.lifecycleVersion++;
            MenuHandler.SetVisible(instance.panel, false);
        }
        ReleaseSelectionInfo();
    }

    public static void Deactivate(Action callback = null){
        HaltPendingTasks();
        active = false;
        SetInput(false);
        callback?.Invoke();
    }

    public static async void Return() {
        if (!active || MenuHandler.IsTransitioning) return;
        HaltPendingTasks();

        var request = new CancellationTokenSource();
        cancel = request;
        try {
            if (WORLD_SELECTION.Count == 0) {
                await LoadGalaxy(GalaxyType.Local, request.Token);
                request.Token.ThrowIfCancellationRequested();
                if (!active || cancel != request) return;
                CreateSelections();
            }
        } catch (OperationCanceledException) when (request.IsCancellationRequested) {
            return;
        } catch (Exception exception) {
            CreateMessageScreen(request, "Could not load Private Worlds. Please try again.");
            Debug.LogException(exception);
            return;
        } finally {
            if (cancel == request) cancel = null;
            request.Dispose();
        }

        Deactivate(() => MenuHandler.Activate());
    }

    // Unity UI event entry point; await resumes on Unity's main thread.
    public static void SwitchGalaxy() => SwitchGalaxy(NextGalaxy(GALAXY_TYPE));
    public static void ReloadGalaxy() => SwitchGalaxy(GALAXY_TYPE);

    public static async void SwitchGalaxy(GalaxyType galaxy) {
        if (!active || MenuHandler.IsTransitioning) return;
        HaltPendingTasks();
        var request = new CancellationTokenSource();
        cancel = request;
        CreateMessageScreen(request, "Loading Worlds");

        try {
            await LoadGalaxy(galaxy, request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (!active || cancel != request) return;
            CreateSelections();
        } catch (OperationCanceledException) when (request.IsCancellationRequested) {
            // A newer request or menu closure superseded this load.
        } catch (Exception exception) {
            CreateMessageScreen(request, $"Encountered error: {exception} when trying to Load Worlds");
            Debug.LogException(exception);
        } finally {
            if (cancel == request) cancel = null;
            request.Dispose();
        }
    }

    public static void CreateMessageScreen(CancellationTokenSource request, string message) {
        if (!ReferenceEquals(request, cancel) || !instance || !instance.placeholderName) return;

        ReleaseSelectionInfo();
        instance.placeholderName.gameObject.SetActive(true);
        instance.placeholderName.text = message;
    }

    private static void ReleaseSelectionInfo(){
        if (instance) instance.hasDisplay = false;
        CancelPreviewLoads();
        foreach (var sprite in previewSprites) {
            Destroy(sprite.texture);
            Destroy(sprite);
        }
        previewSprites.Clear();
        if (!infoContent) return;
        foreach(Transform child in infoContent){ 
            Destroy(child.gameObject); 
        }
        infoContent.sizeDelta = new Vector2(infoContent.sizeDelta.x, 0);
    }

    public static void AddWorld(){
        if (!active || MenuHandler.IsTransitioning) return;
        CreateWorld();
        CreateSelections();
        SetPlaceholders();
    }

    public static void DeleteSelected(){
        DeleteWorld();
        if(active) CreateSelections();
    }

    private static GameObject CreateWorldSelection(WorldMeta meta, RectTransform content){
        GameObject newSelection = Instantiate(Resources.Load<GameObject>("Prefabs/SelectScreen/WorldSelect"), content);
        RectTransform transform = newSelection.GetComponent<RectTransform>();

        Button info = newSelection.GetComponent<Button>();
        transform.Find("Name").GetComponent<TextMeshProUGUI>().text = meta.Name;

        transform.Find("PrimaryText").GetComponent<TextMeshProUGUI>().text = meta.Type == GalaxyType.Local
            ? TimeTextUtilty.ToTimeAgo(meta.Local.LastAccessTime)
            : $"{meta.Remote.ConnectedPlayers}/{meta.Remote.MaximumPlayers}";
        transform.Find("SecondaryText").GetComponent<TextMeshProUGUI>().text = meta.Type == GalaxyType.Local
            ? meta.Local.CreationTime.ToString("dd/MM/yyyy HH:mm")
            : meta.Remote.HostUserName;

        Sprite chunkIcon = meta.Type == GalaxyType.Local
            ? SaveTextureToFileUtility.LoadImageToSprite(meta.Local.Path + DisplayChunkPath) : null;
        if (chunkIcon != null) previewSprites.Add(chunkIcon);
        var image = transform.Find("ChunkDisplay").GetComponent<Image>();
        image.sprite = chunkIcon != null ? chunkIcon : DefaultChunkIcon;
        if (meta.Type != GalaxyType.Local && !string.IsNullOrEmpty(meta.Remote.PreviewInfoUrl))
            _ = LoadPreviewImageAsync(meta.Remote.PreviewInfoUrl, image, previewLoads.Token);

        newSelection.GetComponent<Button>().onClick.AddListener(async () => {
            if (!active || MenuHandler.IsTransitioning) return;
            HaltPendingTasks();
            if (meta.Type == GalaxyType.DirectWAN) {
                string message = GetVersionMismatchMessage(meta.Remote, Application.version);
                if (message != null) {
                    if (PopupHandler.Instance) {
                        PopupHandler.Instance.CreatePopup(new PopupHandler.TextPopupConfig {
                            Text = message,
                            Priority = PopupPriority.High
                        });
                    } else Debug.LogWarning(message);
                    return;
                }
            }
            var request = new CancellationTokenSource();
            cancel = request;
            try {
                await SelectWorld(meta, request.Token);
                request.Token.ThrowIfCancellationRequested();
                if (!active || cancel != request) return;
                Deactivate(() => {
                    OptionsHandler.Activate();
                });
            } catch (OperationCanceledException) 
            when (request.IsCancellationRequested) {
            } catch (Exception exception) {
                Debug.LogException(exception);
            } finally {
                if (cancel == request) cancel = null;
                request.Dispose();
            }
        });
        
        return newSelection;
    }

    private static string GetVersionMismatchMessage(WorldMeta.RemoteConfig remote, string localVersion) {
        if (remote == null || !Version.TryParse(remote.GameVersion, out var host)
            || !Version.TryParse(remote.FirstSupportedVersion, out var first)
            || !Version.TryParse(remote.LastSupportedVersion, out var last)
            || !Version.TryParse(localVersion, out var client) || first > last)
            return null;

        if (client < first) return $"This world is running Arterra {host}. Update to at least Arterra {first} to join.";
        if (client > last) return $"This world is running Arterra {host}. Downgrade to Arterra {last} or earlier to join.";
        return null;
    }

    private static async Task LoadPreviewImageAsync(string url, Image image, CancellationToken token) {
        try {
            byte[] bytes = await GameServiceClient.DownloadAsync(url, token);
            token.ThrowIfCancellationRequested();
            if (!image) return;
            var sprite = SaveTextureToFileUtility.LoadImageToSprite(bytes);
            if (sprite == null) return;
            previewSprites.Add(sprite);
            image.sprite = sprite;
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
        } catch (Exception) {
            // A preview failure must not prevent selecting the world or expose its signed URL.
            Debug.LogWarning("Could not load a world preview image; using the default icon.");
        }
    }

    private static void CancelPreviewLoads() {
        previewLoads?.Cancel();
        previewLoads?.Dispose();
        previewLoads = null;
    }

    private static void HaltPendingTasks() {
        var pending = cancel;
        cancel = null;
        pending?.Cancel(); // The owning request disposes its source in finally.
    }
}
