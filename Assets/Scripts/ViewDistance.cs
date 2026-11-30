using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlphaProject
{
    // Widens the in-world draw distance so the far terrain shows as scenery.
    // Runtime only (no scene edits): on every scene load it measures all Terrains,
    // then keeps every on-screen perspective camera's far clip at the chosen range
    // and stretches linear fog to match, so the horizon fades into haze instead of
    // being cut off. Shadow distance and terrain basemap/detail distances are left
    // alone on purpose so far scenery stays cheap.
    // Options > View distance picks the level (PlayerPrefs "Settings.ViewDistance").
    public static class ViewDistance
    {
        public static readonly string[] LevelNamesKo = { "가까이", "보통", "멀리", "맵 전체" };
        public static readonly string[] LevelNamesEn = { "Near", "Medium", "Far", "Whole map" };
        private static readonly float[] FixedMeters = { 300f, 800f, 1500f, 0f }; // 0 = whole map

        private const string PrefKey = "Settings.ViewDistance";
        private const float WholeMapFallback = 4500f;
        private const float MaxFarClip = 8000f;

        private static int level = -1;
        private static float wholeMapMeters = WholeMapFallback;
        private static bool fogCaptured;
        private static float originalFogStart, originalFogEnd;

        public static int Level
        {
            get
            {
                if (level < 0) level = Mathf.Clamp(PlayerPrefs.GetInt(PrefKey, 3), 0, FixedMeters.Length - 1);
                return level;
            }
            set
            {
                value = Mathf.Clamp(value, 0, FixedMeters.Length - 1);
                if (value == Level) return;
                level = value;
                PlayerPrefs.SetInt(PrefKey, level);
                ApplyFog();
                ViewDistanceDriver.ApplyNow();
            }
        }

        public static string LevelName(int i) => GameLanguage.T(LevelNamesKo[i], LevelNamesEn[i]);

        public static float Meters
        {
            get
            {
                float m = FixedMeters[Level];
                return Mathf.Min(m > 0f ? m : wholeMapMeters, MaxFarClip);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Init()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            MeasureMap();
            fogCaptured = false;
            ApplyFog();
            ViewDistanceDriver.Ensure();
            ViewDistanceDriver.ApplyNow();
        }

        // Whole map = diagonal of the combined terrain bounds (plus a margin), so the
        // far corner is still drawn when standing in the opposite corner.
        private static void MeasureMap()
        {
            Terrain[] terrains = Terrain.activeTerrains;
            if (terrains == null || terrains.Length == 0) { wholeMapMeters = WholeMapFallback; return; }
            Bounds b = default;
            bool any = false;
            foreach (Terrain t in terrains)
            {
                if (t == null || t.terrainData == null) continue;
                Bounds tb = new Bounds(t.GetPosition() + t.terrainData.size * .5f, t.terrainData.size);
                if (!any) { b = tb; any = true; } else b.Encapsulate(tb);
            }
            if (!any) { wholeMapMeters = WholeMapFallback; return; }
            Vector3 s = b.size;
            wholeMapMeters = Mathf.Sqrt(s.x * s.x + s.z * s.z) * 1.05f + 100f;
        }

        private static void ApplyFog()
        {
            if (!RenderSettings.fog || RenderSettings.fogMode != FogMode.Linear) return;
            if (!fogCaptured)
            {
                originalFogStart = RenderSettings.fogStartDistance;
                originalFogEnd = RenderSettings.fogEndDistance;
                fogCaptured = true;
            }
            float far = Meters;
            // Keep the scene's own fog look when it already reaches past the far clip;
            // otherwise scale it out so the haze ends just beyond the far clip.
            if (originalFogEnd <= far * 1.02f)
            {
                float ratio = originalFogEnd > 0f ? Mathf.Clamp01(originalFogStart / originalFogEnd) : .15f;
                RenderSettings.fogEndDistance = far * 1.02f;
                RenderSettings.fogStartDistance = far * Mathf.Max(ratio, .15f);
            }
            else
            {
                RenderSettings.fogStartDistance = originalFogStart;
                RenderSettings.fogEndDistance = originalFogEnd;
            }
        }
    }

    // Keeps the far clip applied, including cameras created later (vehicle camera
    // etc.). Skips cameras that render into a texture (minimap, previews) and
    // orthographic ones.
    public sealed class ViewDistanceDriver : MonoBehaviour
    {
        private static ViewDistanceDriver instance;
        private float nextCheck;

        public static void Ensure()
        {
            if (instance != null) return;
            var go = new GameObject("ViewDistanceDriver");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<ViewDistanceDriver>();
        }

        public static void ApplyNow()
        {
            float far = ViewDistance.Meters;
            foreach (Camera cam in Camera.allCameras)
            {
                if (cam == null || cam.orthographic || cam.targetTexture != null) continue;
                if (!Mathf.Approximately(cam.farClipPlane, far)) cam.farClipPlane = far;
            }
        }

        private void Update()
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + .5f;
            ApplyNow();
        }
    }
}
