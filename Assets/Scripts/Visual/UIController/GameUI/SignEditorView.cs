using System;
using Arterra.GamePlay.Interaction;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arterra.GamePlay.UI {
    internal sealed class SignEditorView : PanelNavbarManager.INavPanel {
        internal const int TextLimit = 120;
        private const string TypingFence = "Sign:Typing";
        private const string TypingLayer = "1.5::SignInput";

        private readonly TMP_InputField input;
        private readonly Sprite icon;
        private bool typing;
        internal GameObject Root { get; }

        internal SignEditorView(GameObject prefab, Sprite icon, string text, Action<string> save, Action close) {
            this.icon = icon;
            Root = UnityEngine.Object.Instantiate(prefab);
            input = Root.GetComponentInChildren<TMP_InputField>();
            input.characterLimit = TextLimit;
            input.SetTextWithoutNotify(text ?? string.Empty);
            input.onSelect.AddListener(_ => SetTyping(true));
            input.onDeselect.AddListener(_ => SetTyping(false));

            var board = input.transform.parent;
            board.Find("Save").GetComponent<Button>().AddClickListener(() => save(input.text));
            board.Find("Close").GetComponent<Button>().AddClickListener(() => close());
        }

        public Sprite GetNavIcon() => icon;
        public GameObject GetDispContent() => Root;
        public void Activate() => Root.SetActive(true);

        public void Deactivate() {
            input.DeactivateInputField();
            SetTyping(false);
            Root.SetActive(false);
        }

        public void Release() {
            Deactivate();
            UnityEngine.Object.Destroy(Root);
        }

        private void SetTyping(bool focused) {
            if (typing == focused) return;
            typing = focused;
            if (focused) InputPoller.AddContextFence(TypingFence, TypingLayer, ActionBind.Exclusion.ExcludeAll);
            else InputPoller.RemoveContextFence(TypingFence, TypingLayer);
        }
    }
}
