using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Arterra.GamePlay;
using Arterra.GamePlay.Interaction;

namespace Arterra.GamePlay.UI {
    public class GameOverHandler {
        private static GameObject EndMenu;
        private static Button RespawnButton => EndMenu.transform.Find("Respawn").gameObject.GetComponent<Button>();
        private static Button QuitButton => EndMenu.transform.Find("Quit").gameObject.GetComponent<Button>();
        private static uint Fence;

        public static void Initialize() {
            EndMenu = GameObject.Instantiate(Resources.Load<GameObject>("Prefabs/GameUI/GameOver"), GameUIManager.UIHandle.transform);
            EndMenu.SetActive(false);

            RespawnButton.AddClickListener(Deactivate);
            QuitButton.AddClickListener(Exit);
        }

        public static void Activate() {
            InputPoller.AddStackPoll(new ActionBind("Frame:GameOver", (float _) => InputPoller.SetCursorLock(false)), "CursorLock");
            InputPoller.AddContextFence("GameOver", "1.0::Menu", ActionBind.Exclusion.ExcludeAll);
            EndMenu.SetActive(true);
        }

        public static void Deactivate() {
            InputPoller.RemoveStackPoll("Frame:GameOver", "CursorLock");
            InputPoller.RemoveContextFence("GameOver", "1.0::Menu");
            EndMenu.SetActive(false);
            LoadingHandler.Show();
            PlayerHandler.CreatePlayer(LoadingHandler.Activate);
        }

        internal static void RestoreAfterFailedRespawn() {
            LoadingHandler.Dismiss();
            Activate();
        }

        public static void Exit() {
            PlayerHandler.CreatePlayer(() => {
                SceneManager.LoadScene("MainMenu");
            });
        }
    }
}
