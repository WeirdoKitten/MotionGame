using System;
using UnityEngine;
using UnityEngine.UI;

namespace FamilyAdventure.Presentation
{
    // Who draws the child while playing: one of the 3D characters (the original kid or CH_ChibiBoy), or the live
    // camera video itself (no character at all). Remembered between runs. Every PoseAvatar3D listens to Changed and
    // moves its pose driver to the chosen character at once, mid-game too; in video mode the last 3D character stays
    // loaded (hidden), so switching back is instant.
    public static class CharacterSwitcher
    {
        const string Key = "motion.character", VideoKey = "motion.character.video";
        public static event Action Changed;

        public static AvatarCharacter Current
        {
            get => (AvatarCharacter)Mathf.Clamp(PlayerPrefs.GetInt(Key, (int)AvatarCharacter.Kid), 0, 1);
            set
            {
                if (value == Current && !Video) return;
                PlayerPrefs.SetInt(Key, (int)value); PlayerPrefs.SetInt(VideoKey, 0); PlayerPrefs.Save();
                Changed?.Invoke();
            }
        }

        // True when the child sees their own camera video while playing instead of a character.
        public static bool Video
        {
            get => PlayerPrefs.GetInt(VideoKey, 0) == 1;
            set
            {
                if (value == Video) return;
                PlayerPrefs.SetInt(VideoKey, value ? 1 : 0); PlayerPrefs.Save();
                Changed?.Invoke();
            }
        }

        // Anak -> Chibi -> Video -> Anak.
        public static void Next()
        {
            if (Video) Current = AvatarCharacter.Kid;
            else if (Current == AvatarCharacter.Kid) Current = AvatarCharacter.Chibi;
            else Video = true;
        }

        // For logs: Kid, Chibi or Video.
        public static string Name => Video ? "Video" : Current.ToString();

        public static string Label(AvatarCharacter c) => c == AvatarCharacter.Chibi ? "Karakter: Chibi" : "Karakter: Anak";
        public static string CurrentLabel => Video ? "Karakter: Video" : Label(Current);

        /// <summary>A "Ganti Karakter" button that shows the current choice and switches on click.</summary>
        public static Button CreateButton(Transform parent, float height = 60)
        {
            var button = UiKit.Button(parent, CurrentLabel, () => { }, false, height);
            button.name = "Character";
            var label = button.GetComponentInChildren<Text>();
            button.onClick.AddListener(() => { Next(); label.text = CurrentLabel; });
            button.gameObject.AddComponent<CharacterLabel>().Bind(label);
            return button;
        }
    }

    // Keeps a character button's label right when the character is changed elsewhere (menu, other button).
    sealed class CharacterLabel : MonoBehaviour
    {
        Text label;
        public void Bind(Text text) { label = text; CharacterSwitcher.Changed += Refresh; }
        void Refresh() { if (label != null) label.text = CharacterSwitcher.CurrentLabel; }
        void OnDestroy() => CharacterSwitcher.Changed -= Refresh;
    }
}
