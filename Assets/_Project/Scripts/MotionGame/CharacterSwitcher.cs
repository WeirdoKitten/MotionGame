using System;
using UnityEngine;
using UnityEngine.UI;

namespace FamilyAdventure.Presentation
{
    // Which 3D character draws the child (the original kid or CH_ChibiBoy), remembered between runs. Every
    // PoseAvatar3D listens to Changed and moves its pose driver to the chosen character at once, mid-game too.
    public static class CharacterSwitcher
    {
        const string Key = "motion.character";
        public static event Action Changed;

        public static AvatarCharacter Current
        {
            get => (AvatarCharacter)Mathf.Clamp(PlayerPrefs.GetInt(Key, (int)AvatarCharacter.Kid), 0, 1);
            set
            {
                if (value == Current) return;
                PlayerPrefs.SetInt(Key, (int)value); PlayerPrefs.Save();
                Changed?.Invoke();
            }
        }

        public static void Next() => Current = Current == AvatarCharacter.Kid ? AvatarCharacter.Chibi : AvatarCharacter.Kid;

        public static string Label(AvatarCharacter c) => c == AvatarCharacter.Chibi ? "Karakter: Chibi" : "Karakter: Anak";

        /// <summary>A "Ganti Karakter" button that shows the current character and switches on click.</summary>
        public static Button CreateButton(Transform parent, float height = 60)
        {
            var button = UiKit.Button(parent, Label(Current), () => { }, false, height);
            button.name = "Character";
            var label = button.GetComponentInChildren<Text>();
            button.onClick.AddListener(() => { Next(); label.text = Label(Current); });
            button.gameObject.AddComponent<CharacterLabel>().Bind(label);
            return button;
        }
    }

    // Keeps a character button's label right when the character is changed elsewhere (menu, other button).
    sealed class CharacterLabel : MonoBehaviour
    {
        Text label;
        public void Bind(Text text) { label = text; CharacterSwitcher.Changed += Refresh; }
        void Refresh() { if (label != null) label.text = CharacterSwitcher.Label(CharacterSwitcher.Current); }
        void OnDestroy() => CharacterSwitcher.Changed -= Refresh;
    }
}
