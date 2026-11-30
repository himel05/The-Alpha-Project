using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace AlphaProject
{
    // Small IMGUI dialogue box. Pauses the world (like the inventory) while it is open.
    public sealed class NpcDialogue : MonoBehaviour
    {
        public sealed class Choice
        {
            public string label;
            public Action chosen;
            public Choice(string label, Action chosen) { this.label = label; this.chosen = chosen; }
        }

        public sealed class Page
        {
            public string speaker;
            public string text;
            public Choice[] choices;
            public Action shown;
            public Page(string speaker, string text, Action shown = null, params Choice[] choices)
            {
                this.speaker = speaker; this.text = text; this.shown = shown; this.choices = choices;
            }
        }

        private static NpcDialogue instance;
        public static bool IsOpen => instance != null && instance.hasPages;
        private static int closedFrame = -10;

        private readonly List<Page> pages = new List<Page>();
        private bool hasPages;
        private int index;
        private int openedFrame;
        private FirstPersonController player;
        private bool previousBuildingMode;
        private float previousTimeScale = 1f;
        private CursorLockMode previousCursor;
        private bool previousCursorVisible;
        private Font font;
        private GUIStyle speakerStyle, textStyle, buttonStyle;

        public static void Show(FirstPersonController player, params Page[] content)
        {
            if (player == null || content == null || content.Length == 0) return;
            if (instance == null)
                instance = new GameObject("NPC Dialogue").AddComponent<NpcDialogue>();
            instance.Open(player, content);
        }

        public static void Close() { if (instance != null) instance.CloseInternal(); }

        private void Open(FirstPersonController target, Page[] content)
        {
            if (hasPages) CloseInternal();
            player = target;
            pages.Clear();
            pages.AddRange(content);
            hasPages = true;
            index = 0;
            openedFrame = Time.frameCount;
            previousBuildingMode = player.BuildingMode;
            previousTimeScale = Time.timeScale;
            previousCursor = Cursor.lockState;
            previousCursorVisible = Cursor.visible;
            player.BuildingMode = true; // stops the controller re-locking the cursor on click
            Time.timeScale = 0f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            pages[0].shown?.Invoke();
        }

        private void CloseInternal()
        {
            if (!hasPages) return;
            hasPages = false;
            closedFrame = Time.frameCount;
            pages.Clear();
            if (player != null) player.BuildingMode = previousBuildingMode;
            Time.timeScale = previousTimeScale <= 0f ? 1f : previousTimeScale;
            Cursor.lockState = previousCursor;
            Cursor.visible = previousCursorVisible;
        }

        private void Advance()
        {
            if (!hasPages) return;
            if (index >= pages.Count - 1) { CloseInternal(); return; }
            index++;
            pages[index].shown?.Invoke();
        }

        private void Choose(Choice choice)
        {
            CloseInternal();
            choice.chosen?.Invoke(); // may open the next dialogue
        }

        private void Update()
        {
            if (!hasPages || GameMenu.IsBlockingGameplay || Time.frameCount == openedFrame) return;
            Page page = pages[index];
            if (page.choices != null && page.choices.Length > 0) return;
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && (keyboard.eKey.wasPressedThisFrame || keyboard.spaceKey.wasPressedThisFrame
                || keyboard.enterKey.wasPressedThisFrame))
                Advance();
        }

        private void OnDisable() => CloseInternal();
        private void OnDestroy() { if (font != null) Destroy(font); }

        private void EnsureStyles()
        {
            if (textStyle != null) return;
            font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "맑은 고딕", "Segoe UI", "Arial" }, 20);
            speakerStyle = new GUIStyle(GUI.skin.label) { font = font, fontSize = 20, fontStyle = FontStyle.Bold };
            speakerStyle.normal.textColor = new Color(.95f, .72f, .32f);
            textStyle = new GUIStyle(GUI.skin.label) { font = font, fontSize = 19, wordWrap = true };
            textStyle.normal.textColor = Color.white;
            buttonStyle = new GUIStyle(GUI.skin.button) { font = font, fontSize = 17 };
        }

        private void OnGUI()
        {
            if (!hasPages || GameMenu.IsBlockingGameplay) return;
            EnsureStyles();
            Page page = pages[index];
            float width = Mathf.Min(760f, Screen.width - 40f);
            Rect box = new Rect((Screen.width - width) * .5f, Screen.height - 230f, width, 200f);
            GUI.Box(box, "");
            GUI.Box(box, "");
            GUI.Label(new Rect(box.x + 20f, box.y + 14f, width - 40f, 28f), page.speaker, speakerStyle);
            GUI.Label(new Rect(box.x + 20f, box.y + 48f, width - 40f, 90f), page.text, textStyle);
            if (page.choices != null && page.choices.Length > 0)
            {
                float buttonWidth = Mathf.Min(220f, (width - 40f) / page.choices.Length - 10f);
                for (int i = 0; i < page.choices.Length; i++)
                {
                    Rect button = new Rect(box.x + 20f + i * (buttonWidth + 10f), box.y + 148f, buttonWidth, 36f);
                    if (GUI.Button(button, page.choices[i].label, buttonStyle))
                    {
                        Choose(page.choices[i]);
                        return;
                    }
                }
            }
            else if (GUI.Button(new Rect(box.xMax - 160f, box.y + 148f, 140f, 36f),
                index >= pages.Count - 1 ? GameLanguage.T("닫기 (E)", "Close (E)") : GameLanguage.T("다음 (E)", "Next (E)"), buttonStyle))
                Advance();
        }

        // Shared helpers for the ally NPCs.
        public static bool CanStartTalking(FirstPersonController player, Transform npc, float distance)
        {
            if (player == null || npc == null || IsOpen || GameMenu.IsBlockingGameplay) return false;
            if (Time.frameCount <= closedFrame + 1) return false; // the key that closed a box must not reopen it
            if (player.IsInVehicle || player.BuildingMode || Time.timeScale <= 0f) return false;
            PrototypeInventory inventory = player.GetComponent<PrototypeInventory>();
            if (inventory != null && inventory.IsOpen) return false;
            Vector3 delta = npc.position - player.transform.position;
            return delta.sqrMagnitude <= distance * distance && Mathf.Abs(delta.y) < 2.5f;
        }

        public static void DrawPrompt(string text)
        {
            GUI.Box(new Rect(Screen.width * .5f - 145f, Screen.height - 198f, 290f, 32f), text);
        }
    }
}
