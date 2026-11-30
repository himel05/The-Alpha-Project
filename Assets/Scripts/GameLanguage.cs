using UnityEngine;

namespace AlphaProject
{
    public enum GameLanguageId { Korean, English }

    // Game-wide language setting (Options > Language). Stored in PlayerPrefs like the other options.
    public static class GameLanguage
    {
        private const string PrefsKey = "Settings.Language";
        private static bool loaded;
        private static GameLanguageId current;

        public static GameLanguageId Current
        {
            get
            {
                if (!loaded)
                {
                    GameLanguageId fallback = Application.systemLanguage == SystemLanguage.Korean
                        ? GameLanguageId.Korean : GameLanguageId.English;
                    current = (GameLanguageId)PlayerPrefs.GetInt(PrefsKey, (int)fallback);
                    loaded = true;
                }
                return current;
            }
            set
            {
                current = value;
                loaded = true;
                PlayerPrefs.SetInt(PrefsKey, (int)value);
            }
        }

        public static bool IsKorean => Current == GameLanguageId.Korean;

        // Picks the text for the current language.
        public static string T(string korean, string english) => IsKorean ? korean : english;

        public static string[] T(string[] korean, string[] english)
        {
            string[] chosen = IsKorean ? korean : english;
            return chosen != null && chosen.Length > 0 ? chosen : (IsKorean ? english : korean);
        }
    }
}
