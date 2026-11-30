using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlphaProject
{
    // Top-right quest tracker in the CyberHud style (dark panel, neon cyan frame, green data,
    // amber for the current step). Follows the settlement keeper's first quest:
    //   1. talk to the keeper  2. collect scrap in the ruins  3. report back.
    // Also draws a small diamond marker over the current objective in the world.
    public sealed class QuestTrackerHud : MonoBehaviour
    {
        private static readonly Color Cyan = new Color(.28f, .93f, 1f);
        private static readonly Color Green = new Color(.36f, 1f, .48f);
        private static readonly Color Amber = new Color(1f, .7f, .18f);
        private static readonly Color Ink = new Color(.02f, .06f, .05f);
        private static readonly Color Dim = new Color(.55f, .62f, .62f);

        private const float CompletedVisibleFor = 10f;   // seconds the finished quest stays on screen
        private const float NewTagFor = 6f;

        private static QuestTrackerHud instance;
        private QuestGiverNpc giver;
        private FirstPersonController player;
        private float nextLookup;
        private int lastSignature = -1;
        private float changedAt = -100f;
        private float completedAt = -1000f;
        private Texture2D scanlines;
        private Font monoFont;
        private GUIStyle mono, monoRight, text, title;
        private float styleKey = -1f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => instance = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != AllyNpcBootstrap.SceneName || instance != null) return;
            GameObject host = new GameObject("Quest Tracker HUD");
            SceneManager.MoveGameObjectToScene(host, scene);
            instance = host.AddComponent<QuestTrackerHud>();
        }

        // Flash the panel with a NEW tag (used when the opening drive ends).
        public static void AnnounceNewQuest()
        {
            if (instance != null) instance.changedAt = Time.unscaledTime;
        }

        private void Awake()
        {
            scanlines = new Texture2D(1, 3, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
            scanlines.SetPixels(new[] { Color.clear, Color.clear, Color.white });
            scanlines.Apply();
        }

        private void OnDestroy()
        {
            if (instance == this) instance = null;
            if (scanlines != null) Destroy(scanlines);
            if (monoFont != null) Destroy(monoFont);
        }

        private void Update()
        {
            if ((giver == null || player == null) && Time.unscaledTime >= nextLookup)
            {
                nextLookup = Time.unscaledTime + 1f;
                if (giver == null) giver = FindAnyObjectByType<QuestGiverNpc>();
                if (player == null) player = FindAnyObjectByType<FirstPersonController>();
            }
            if (giver == null) return;

            // Flash whenever the stage or the "enough scrap" state changes.
            int signature = (int)giver.CurrentStage * 2 + (giver.HasEnoughScrap || giver.GarageBuilt ? 1 : 0);
            if (signature != lastSignature)
            {
                if (lastSignature >= 0) changedAt = Time.unscaledTime;
                if (giver.CurrentStage == QuestGiverNpc.Stage.GarageCompleted)
                    completedAt = lastSignature >= 0 ? Time.unscaledTime : -1000f; // loaded as done: stay hidden
                lastSignature = signature;
            }
        }

        // ------------------------------------------------------------------ data

        private struct Step
        {
            public string label;
            public bool done;
            public Vector3 target;
        }

        private int BuildSteps(Step[] steps)
        {
            QuestGiverNpc.Stage stage = giver.CurrentStage;
            string keeper = giver.KeeperName;
            if (giver.IsGarageJob)
            {
                // Second job: build a garage near the settlement, then report.
                steps[0] = new Step
                {
                    label = GameLanguage.T(keeper + WaOrGwa(keeper) + " 대화하기", "Talk to the " + keeper),
                    done = stage != QuestGiverNpc.Stage.Completed, target = giver.transform.position
                };
                steps[1] = new Step
                {
                    label = GameLanguage.T("건설 모드(B)로 정착지에 차고 짓기", "Build a Garage at the settlement (B)"),
                    done = giver.GarageBuilt, target = giver.HomePoint
                };
                steps[2] = new Step
                {
                    label = GameLanguage.T(keeper + "에게 보고하기", "Report to the " + keeper),
                    done = stage == QuestGiverNpc.Stage.GarageCompleted, target = giver.transform.position
                };
                int shown = 1;
                while (shown < steps.Length && steps[shown - 1].done) shown++;
                return shown;
            }
            int scrap = giver.ScrapCount, need = giver.RequiredScrap;
            steps[0] = new Step
            {
                label = GameLanguage.T(keeper + WaOrGwa(keeper) + " 대화하기", "Talk to the " + keeper),
                done = stage != QuestGiverNpc.Stage.NotStarted, target = giver.transform.position
            };
            steps[1] = new Step
            {
                label = GameLanguage.T($"{giver.MaterialsAreaLabel}에서 고철 모으기  {Mathf.Min(scrap, need)}/{need}",
                    $"Collect scrap in {giver.MaterialsAreaLabel}  {Mathf.Min(scrap, need)}/{need}"),
                done = stage == QuestGiverNpc.Stage.Completed || giver.HasEnoughScrap,
                target = giver.MaterialsPoint
            };
            steps[2] = new Step
            {
                label = GameLanguage.T(keeper + "에게 보고하기", "Report to the " + keeper),
                done = stage == QuestGiverNpc.Stage.Completed, target = giver.transform.position
            };
            // Later steps stay hidden until the one before is reached.
            int visible = 1;
            while (visible < steps.Length && steps[visible - 1].done) visible++;
            return visible;
        }

        // Current (first unfinished) objective, for the CyberHud minimap navigation.
        public static bool TryGetCurrentObjective(out Vector3 target, out string label)
        {
            target = Vector3.zero;
            label = null;
            if (instance == null || instance.giver == null) return false;
            var steps = new Step[3];
            int visible = instance.BuildSteps(steps);
            for (int i = 0; i < visible; i++)
            {
                if (steps[i].done) continue;
                target = steps[i].target;
                label = steps[i].label;
                return true;
            }
            return false;
        }

        // Korean particle: "과" after a final consonant, "와" otherwise.
        private static string WaOrGwa(string word)
        {
            if (string.IsNullOrEmpty(word)) return "와";
            char last = word[word.Length - 1];
            if (last < 0xAC00 || last > 0xD7A3) return "와";
            return (last - 0xAC00) % 28 != 0 ? "과" : "와";
        }

        // ------------------------------------------------------------------ drawing

        private void OnGUI()
        {
            if (giver == null || Event.current.type == EventType.Layout) return;
            if (GameMenu.IsBlockingGameplay || SettlementArrivalIntro.IsPlaying || HoundGarageStation.AnyOpen || BasicBuildingMode.AnyActive) return;
            bool completed = giver.CurrentStage == QuestGiverNpc.Stage.GarageCompleted;
            float sinceComplete = Time.unscaledTime - completedAt;
            if (completed && sinceComplete > CompletedVisibleFor) return;

            float s = Mathf.Max(.5f, Screen.height / 1080f) * GameMenu.HudScale;
            EnsureStyles(s);
            Color previous = GUI.color;
            var steps = new Step[3];
            int visible = BuildSteps(steps);
            int current = -1;
            for (int i = 0; i < visible; i++) if (!steps[i].done) { current = i; break; }

            float fadeOut = completed ? Mathf.Clamp01((CompletedVisibleFor - sinceComplete) / 1.2f) : 1f;
            float sinceChange = Time.unscaledTime - changedAt;
            bool fresh = sinceChange < NewTagFor;
            float flash = fresh ? Mathf.Clamp01(1f - sinceChange / 1.2f) : 0f;
            float pulse = fresh ? .6f + .4f * Mathf.Sin(Time.unscaledTime * 7f) : 1f;

            // Panel geometry.
            float width = 400f * s, pad = 14f * s, rowH = 27f * s;
            float headerH = 24f * s, titleH = 32f * s;
            float height = pad + headerH + titleH + 8f * s + rowH * visible + pad * .6f;
            float x = Screen.width - width - 22f * s, y = 22f * s;
            Rect panel = new Rect(x, y, width, height);

            Fill(panel, new Color(Ink.r, Ink.g, Ink.b, .74f * fadeOut));
            DrawScanlines(panel, .18f * fadeOut);
            if (flash > 0f) Fill(panel, new Color(Cyan.r, Cyan.g, Cyan.b, .22f * flash * fadeOut));
            Color frame = new Color(Cyan.r, Cyan.g, Cyan.b, (.55f + .45f * flash) * fadeOut);
            Fill(new Rect(x, y, width, 1.5f * s), frame);
            Fill(new Rect(x, y + height - 1.5f * s, width, 1.5f * s), new Color(frame.r, frame.g, frame.b, frame.a * .5f));
            // Corner brackets and the left accent bar.
            float c = 14f * s, t = 3f * s;
            Fill(new Rect(x + width - c, y, c, t), frame);
            Fill(new Rect(x + width - t, y, t, c), frame);
            Fill(new Rect(x + width - c, y + height - t, c, t), frame);
            Fill(new Rect(x + width - t, y + height - c, t, c), frame);
            Color accent = completed ? Green : Amber;
            Fill(new Rect(x, y, t, height), new Color(accent.r, accent.g, accent.b, .95f * fadeOut));

            // Header: label and status tag.
            float cx = x + pad + t, cw = width - pad * 2f - t;
            float cy = y + pad * .7f;
            Label(new Rect(cx, cy, cw, headerH), "// QUEST", mono, new Color(Cyan.r, Cyan.g, Cyan.b, .9f * fadeOut));
            string tag = completed ? GameLanguage.T("완료", "COMPLETE")
                : fresh ? GameLanguage.T("새 임무", "NEW") : GameLanguage.T("진행 중", "ACTIVE");
            Color tagColor = completed ? Green : fresh ? Amber : Cyan;
            Vector2 tagSize = text.CalcSize(new GUIContent(tag));
            Rect tagRect = new Rect(cx + cw - tagSize.x - 12f * s, cy + 2f * s, tagSize.x + 12f * s, headerH - 4f * s);
            Fill(tagRect, new Color(tagColor.r, tagColor.g, tagColor.b, .2f * fadeOut * pulse));
            Fill(new Rect(tagRect.x, tagRect.yMax - 1.5f * s, tagRect.width, 1.5f * s),
                new Color(tagColor.r, tagColor.g, tagColor.b, fadeOut * pulse));
            GUIStyle tagStyle = new GUIStyle(text) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.RoundToInt(13f * s) };
            Label(tagRect, tag, tagStyle, new Color(tagColor.r, tagColor.g, tagColor.b, fadeOut));
            cy += headerH;

            // Title.
            Label(new Rect(cx, cy, cw, titleH), giver.IsGarageJob
                    ? GameLanguage.T("두 번째 임무: 차고 짓기", "Second Job: Build a Garage")
                    : GameLanguage.T("첫 임무: 자재 확보", "First Job: Secure Materials"),
                title, new Color(.94f, .97f, .97f, fadeOut));
            cy += titleH;
            Fill(new Rect(cx, cy + 2f * s, cw, 1f * s), new Color(Cyan.r, Cyan.g, Cyan.b, .35f * fadeOut));
            cy += 8f * s;

            // Objectives.
            Vector3 origin = CyberHud.PlayerPosition(player); // follows the car while driving
            for (int i = 0; i < visible; i++)
            {
                Step step = steps[i];
                bool isCurrent = i == current;
                float box = 11f * s;
                Rect boxRect = new Rect(cx + 2f * s, cy + (rowH - box) * .5f, box, box);
                if (step.done)
                {
                    Fill(boxRect, new Color(Green.r, Green.g, Green.b, .9f * fadeOut));
                }
                else
                {
                    Color bc = new Color(Amber.r, Amber.g, Amber.b, (isCurrent ? pulse : .5f) * fadeOut);
                    float b = 1.5f * s;
                    Fill(new Rect(boxRect.x, boxRect.y, box, b), bc);
                    Fill(new Rect(boxRect.x, boxRect.yMax - b, box, b), bc);
                    Fill(new Rect(boxRect.x, boxRect.y, b, box), bc);
                    Fill(new Rect(boxRect.xMax - b, boxRect.y, b, box), bc);
                }
                Color lineColor = step.done ? Dim : isCurrent ? Color.white : Dim;
                float textX = cx + box + 12f * s;
                Rect row = new Rect(textX, cy, cw - box - 12f * s, rowH);
                Label(row, step.label, text, new Color(lineColor.r, lineColor.g, lineColor.b, fadeOut));
                if (step.done)
                {
                    float lw = Mathf.Min(row.width, text.CalcSize(new GUIContent(step.label)).x);
                    Fill(new Rect(textX, cy + rowH * .5f, lw, 1f * s), new Color(Dim.r, Dim.g, Dim.b, .8f * fadeOut));
                }
                else if (isCurrent && player != null)
                {
                    float distance = Vector3.Distance(origin, step.target);
                    Label(row, distance >= 1000f ? (distance / 1000f).ToString("0.0") + "km" : distance.ToString("0") + "m",
                        monoRight, new Color(Green.r, Green.g, Green.b, fadeOut));
                }
                cy += rowH;
            }

            if (current >= 0 && player != null && !NpcDialogue.IsOpen) DrawMarker(steps[current].target, s);
            GUI.color = previous;
        }

        // Diamond over the objective, clamped to the screen edge when it is off to the side.
        private void DrawMarker(Vector3 world, float s)
        {
            Camera view = Camera.main;
            if (view == null) return;
            Vector3 anchor = world + Vector3.up * 2.4f;
            float distance = Vector3.Distance(CyberHud.PlayerPosition(player), world);
            if (distance < 5f) return;
            Vector3 screen = view.WorldToScreenPoint(anchor);
            bool behind = screen.z < 0f;
            if (behind) screen = -screen;
            float margin = 40f * s;
            float sx = Mathf.Clamp(screen.x, margin, Screen.width - margin);
            float sy = Mathf.Clamp(Screen.height - screen.y, margin, Screen.height - margin);
            if (behind) sy = Screen.height - margin;

            float size = 14f * s;
            Matrix4x4 old = GUI.matrix;
            GUIUtility.RotateAroundPivot(45f, new Vector2(sx, sy));
            Fill(new Rect(sx - size * .5f - 2f * s, sy - size * .5f - 2f * s, size + 4f * s, size + 4f * s), new Color(0f, 0f, 0f, .55f));
            Fill(new Rect(sx - size * .5f, sy - size * .5f, size, size), new Color(Amber.r, Amber.g, Amber.b, .95f));
            Fill(new Rect(sx - size * .22f, sy - size * .22f, size * .44f, size * .44f), new Color(Ink.r, Ink.g, Ink.b, .9f));
            GUI.matrix = old;
            GUIStyle centre = new GUIStyle(mono) { alignment = TextAnchor.UpperCenter };
            Label(new Rect(sx - 60f * s, sy + size, 120f * s, 20f * s), distance.ToString("0") + "m", centre,
                new Color(Amber.r, Amber.g, Amber.b, .95f));
        }

        private static void Fill(Rect rect, Color color)
        {
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
        }

        private void DrawScanlines(Rect rect, float alpha)
        {
            GUI.color = new Color(0f, 0f, 0f, alpha);
            GUI.DrawTextureWithTexCoords(rect, scanlines,
                new Rect(0f, Time.unscaledTime * .5f, rect.width / 4f, rect.height / 3f));
        }

        private static void Label(Rect rect, string content, GUIStyle style, Color color)
        {
            GUI.color = new Color(0f, 0f, 0f, color.a * .6f);
            GUI.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), content, style);
            GUI.color = color;
            GUI.Label(rect, content, style);
        }

        private void EnsureStyles(float s)
        {
            if (mono != null && Mathf.Approximately(styleKey, s)) return;
            styleKey = s;
            if (monoFont == null)
                monoFont = Font.CreateDynamicFontFromOSFont(new[] { "Consolas", "Lucida Console", "Courier New" }, 16);
            mono = new GUIStyle(GUI.skin.label)
            {
                font = monoFont, fontSize = Mathf.RoundToInt(13f * s), fontStyle = FontStyle.Bold,
                clipping = TextClipping.Overflow, wordWrap = false, alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(0, 0, 0, 0)
            };
            mono.normal.textColor = Color.white;
            monoRight = new GUIStyle(mono) { alignment = TextAnchor.MiddleRight, fontSize = Mathf.RoundToInt(14f * s) };
            // Hangul needs the default skin font (same as CyberHud's text style).
            text = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(15f * s), clipping = TextClipping.Overflow, wordWrap = false,
                alignment = TextAnchor.MiddleLeft, padding = new RectOffset(0, 0, 0, 0)
            };
            text.normal.textColor = Color.white;
            title = new GUIStyle(text) { fontSize = Mathf.RoundToInt(20f * s), fontStyle = FontStyle.Bold };
        }
    }
}
