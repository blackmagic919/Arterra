using Arterra.Configuration;
using Arterra.Engine.Audio;
using UnityEngine.Events;
using UnityEngine.UI;

internal static class ProceduralButtonExtensions {
    internal static void AddClickListener(this Button button, UnityAction listener) {
        button.onClick.AddListener(() => {
            AudioManager.CreateEvent(Config.CURRENT.System.AudioSystem.value.UIClick);
            listener();
        });
    }
}
