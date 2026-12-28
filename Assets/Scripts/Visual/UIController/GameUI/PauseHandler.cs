using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using Arterra.Configuration;
using Arterra.GamePlay.Interaction;
using Arterra.Core.Network;
using Arterra.Editor;
using Arterra.Engine.Audio;
using System.Collections.Generic;
using System.Reflection;

namespace Arterra.GamePlay.UI {
    public class PauseHandler : MonoBehaviour {
        [SerializeField, RegistryReference("AudioEvents")] private string openSound;
        [SerializeField, RegistryReference("AudioEvents")] private string closeSound;

        private static readonly FieldInfo gamemodesField = typeof(Config.GamePlaySettings)
            .GetField(nameof(Config.GamePlaySettings.Gamemodes));
        private GameObject PauseContent => transform.Find("Content").gameObject;
        public static void Initialize() {
            var menu = GameObject.Instantiate(Resources.Load<GameObject>("Prefabs/GameUI/Pause"), GameUIManager.UIHandle.transform);
            var handler = menu.GetComponent<PauseHandler>();
            menu.SetActive(false);

            InputPoller.AddBinding(new ActionBind("Pause", handler.Activate, policy: ActionBind.Policy.Down), "PauseMenu:OPN", "1.0::Menu");
        }

        private void Activate(float _) {
            gameObject.SetActive(true);
            AudioManager.CreateEvent(openSound);

            InputPoller.AddStackPoll(new ActionBind("Frame:Pause", _ => InputPoller.SetCursorLock(false)), "CursorLock");
            InputPoller.AddContextFence("PauseMenu", "1.0::Menu", ActionBind.Exclusion.ExcludeAll);
            InputPoller.AddBinding(new ActionBind("Pause", Deactivate, policy: ActionBind.Policy.Down), "PauseMenu:CLS", "1.0::Menu");
            

            DirtyOption<Config.GamePlaySettings> settings = Config.CURRENT._GamePlay;
            var displayFlags = new HashSet<string>(PaginatedUIEditor.flags);
            if (!NetworkManager.IsActingServer) displayFlags.Add("RemoteClient");
            else displayFlags.Remove("RemoteClient");

            PaginatedUIEditor.CreateProceduralPagination(settings.Value, PauseContent, (ChildUpdate cb) => {
                var previousModes = settings.Value.Gamemodes.value;
                settings.Clone(); object obj = settings.Value;
                cb.Invoke(ref obj);
                settings.Value = (Config.GamePlaySettings)obj;
                //Change locally only during gameplay
                Config.CURRENT._GamePlay = settings; 
                var modes = settings.Value.Gamemodes.value;
                if (!previousModes.Equals(modes)) {
                    object changed = modes;
                    PaginatedUIEditor.VerifyUpdateHooks(gamemodesField, ref changed);
                }
                Arterra.Core.Storage.World.SaveOptionsSync();
            }, () => { Exit(); }, displayFlags: displayFlags);

            GameObject ExitButton = PauseContent.transform.GetChild(0).Find("TopPanel").Find("Return").GetChild(0).gameObject;
            TextMeshProUGUI ExitText = ExitButton.GetComponent<TextMeshProUGUI>();
            ExitText.text = "Quit";
            ExitText.color = Color.red;

        }

        private void Deactivate(float _) {
            PaginatedUIEditor.ReleaseAllChildren(PauseContent);
            InputPoller.RemoveStackPoll("Frame:Pause", "CursorLock");
            InputPoller.RemoveContextFence("PauseMenu", "1.0::Menu");
            gameObject.SetActive(false);
            AudioManager.CreateEvent(closeSound);
        }

        public static void Exit() {
            SceneManager.LoadScene("MainMenu");
        }
    }
}
