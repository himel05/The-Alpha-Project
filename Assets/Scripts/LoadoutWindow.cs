using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace AlphaProject
{
    // L key: loadout window. Three equip slots (keys 1-3 and the three arcs of the Tab wheel)
    // plus every weapon the player owns. Click a slot, then a weapon (or drag a weapon onto a slot).
    // Right click a slot to empty it. Weapons left out of the loadout stay in storage.
    // Styled like CyberHud (neon cyan frame, terminal green data, amber warnings). Pauses the game
    // like the inventory. Created automatically on scene load, no scene edits.
    [DefaultExecutionOrder(-40)]
    public sealed class LoadoutWindow : MonoBehaviour
    {
        public static LoadoutWindow Instance { get; private set; }
        // True while the window is open, and until the mouse button that closed it is released
        // (so the closing click does not fire the gun).
        public static bool IsOpen => Instance != null && (Instance.open || Instance.holdAfterClose);

        // Closes the window if it is open. Returns true when it was open (GameMenu uses it for Esc).
        public static bool CloseIfOpen()
        {
            if (Instance == null || !Instance.open) return false;
            Instance.SetOpen(false);
            return true;
        }

        private static readonly Color Cyan = new Color(.28f, .93f, 1f);
        private static readonly Color Green = new Color(.36f, 1f, .48f);
        private static readonly Color Amber = new Color(1f, .7f, .18f);
        private static readonly Color Danger = new Color(1f, .22f, .3f);
        private static readonly Color Slate = new Color(.27f, .35f, .44f);
        private static readonly Color Ink = new Color(.02f, .06f, .05f);
        private static readonly Color Panel = new Color(.015f, .045f, .05f, .93f);

        private PrototypeWeapon weapon;
        private PrototypeInventory inventory;
        private FirstPersonController controller;
        private float nextLookup;

        private bool open;
        private bool holdAfterClose;
        private int closedFrame;
        private bool previousBuildingMode;
        private CursorLockMode previousCursorLock;
        private bool previousCursorVisible;
        private float previousTimeScale = 1f;

        private int targetSlot;          // equip slot (0-2) the next clicked weapon goes into
        private int hoverWeapon = -1;    // loadout index under the mouse (for the stats panel)
        private int dragWeapon = -1;     // loadout index being dragged
        private int dragFromSlot = -1;   // equip slot it was dragged out of, or -1 from storage
        private Vector2 dragStart;
        private bool dragging;
        private float openedAt;
        private string notice;
        private float noticeUntil;

        private readonly ModelPreviewCache previews = new ModelPreviewCache();
        private Texture2D scanlines;
        private Font monoFont;
        private GUIStyle text, textCenter, textRight, small, smallRight, smallCenter, mono, monoRight, title;
        private int styleSize = -1;
        private float k = 1f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (Instance != null) { Instance.ForceClose(); return; }
            GameObject host = new GameObject("Loadout Window");
            DontDestroyOnLoad(host);
            host.AddComponent<LoadoutWindow>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            scanlines = new Texture2D(1, 3, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
            scanlines.SetPixels(new[] { Color.clear, Color.clear, Color.white });
            scanlines.Apply();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            previews.Dispose();
        }

        private void ForceClose()
        {
            // A new scene brings a new player: drop references and never restore stale state.
            if (open && Time.timeScale <= 0f) Time.timeScale = previousTimeScale;
            open = false;
            holdAfterClose = false;
            weapon = null;
            inventory = null;
            controller = null;
            previews.Dispose();
        }

        private void Update()
        {
            if (Time.unscaledTime >= nextLookup && weapon == null)
            {
                nextLookup = Time.unscaledTime + 1f;
                weapon = FindAnyObjectByType<PrototypeWeapon>();
                inventory = weapon != null ? weapon.GetComponent<PrototypeInventory>() : null;
                controller = weapon != null ? weapon.GetComponent<FirstPersonController>() : null;
            }

            Mouse mouse = Mouse.current;
            if (holdAfterClose && Time.frameCount > closedFrame + 1
                && (mouse == null || (!mouse.leftButton.isPressed && !mouse.rightButton.isPressed)))
                holdAfterClose = false;

            Keyboard keyboard = Keyboard.current;
            if (keyboard == null) return;

            if (open)
            {
                previews.RenderPending();
                if (weapon == null || weapon.IsInVehicle) { SetOpen(false); return; }
                if (keyboard.lKey.wasPressedThisFrame || keyboard.tabKey.wasPressedThisFrame
                    || (GameMenu.Instance == null && keyboard.escapeKey.wasPressedThisFrame))
                {
                    SetOpen(false);
                    return;
                }
                if (keyboard.digit1Key.wasPressedThisFrame) targetSlot = 0;
                else if (keyboard.digit2Key.wasPressedThisFrame) targetSlot = 1;
                else if (keyboard.digit3Key.wasPressedThisFrame) targetSlot = 2;
                else if (keyboard.deleteKey.wasPressedThisFrame || keyboard.backspaceKey.wasPressedThisFrame)
                    weapon.ClearEquip(targetSlot);
                return;
            }

            if (keyboard.lKey.wasPressedThisFrame && CanOpen()) SetOpen(true);
        }

        private bool CanOpen()
        {
            if (weapon == null || weapon.SlotCount == 0 || weapon.IsInVehicle) return false;
            if (GameMenu.IsBlockingGameplay || SettlementArrivalIntro.IsPlaying) return false;
            if (CyberHud.WheelOpen || NpcDialogue.IsOpen || Time.timeScale <= 0f) return false;
            // Inventory, building mode and NPC dialogue all set BuildingMode while they are open.
            if (controller != null && (controller.BuildingMode || controller.IsInVehicle)) return false;
            if (inventory != null && inventory.IsOpen) return false;
            foreach (HoundGarageStation garage in FindObjectsByType<HoundGarageStation>())
                if (garage.IsOpen) return false;
            return true;
        }

        private void SetOpen(bool value)
        {
            if (open == value) return;
            open = value;
            if (open)
            {
                previousBuildingMode = controller != null && controller.BuildingMode;
                previousCursorLock = Cursor.lockState;
                previousCursorVisible = Cursor.visible;
                previousTimeScale = Time.timeScale > 0f ? Time.timeScale : 1f;
                if (controller != null) controller.BuildingMode = true;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                Time.timeScale = 0f;
                openedAt = Time.unscaledTime;
                targetSlot = FirstEmptySlotOr(Mathf.Max(0, weapon.EquipPositionOf(weapon.ActiveSlot)));
                hoverWeapon = -1;
                CancelDrag();
                GameplayFeedback.Sound("EquipRifle", weapon.transform.position, true);
            }
            else
            {
                if (controller != null) controller.BuildingMode = previousBuildingMode;
                Time.timeScale = previousTimeScale;
                Cursor.lockState = previousCursorLock;
                Cursor.visible = previousCursorVisible;
                CancelDrag();
                holdAfterClose = true;
                closedFrame = Time.frameCount;
            }
        }

        private void OnDisable()
        {
            if (open) SetOpen(false);
        }

        private int FirstEmptySlotOr(int fallback)
        {
            for (int i = 0; i < PrototypeWeapon.EquipCount; i++)
                if (weapon.EquippedLoadoutIndex(i) < 0) return i;
            return Mathf.Clamp(fallback, 0, PrototypeWeapon.EquipCount - 1);
        }

        private void CancelDrag()
        {
            dragWeapon = -1;
            dragFromSlot = -1;
            dragging = false;
        }

        private void Notice(string message)
        {
            notice = message;
            noticeUntil = Time.unscaledTime + 2.2f;
        }

        // ------------------------------------------------------------------ text helpers

        private static string Role(PrototypeWeapon w, int index)
        {
            string name = w.SlotName(index);
            if (name == "Pistol" || !w.SlotTwoHanded(index)) return GameLanguage.T("권총 · 보조", "SIDEARM");
            if (name == "M107") return GameLanguage.T("대물 저격총 · 정밀사격", "ANTI-MATERIEL · PRECISION");
            if (w.SlotAimFieldOfView(index) < 30f) return GameLanguage.T("정밀사격", "PRECISION");
            if (w.SlotAmmoType(index) == PrototypeInventory.ItemType.RifleAmmo)
                return GameLanguage.T("돌격소총", "ASSAULT RIFLE");
            return GameLanguage.T("소총", "RIFLE");
        }

        private static string AmmoName(PrototypeInventory.ItemType item)
        {
            switch (item)
            {
                case PrototypeInventory.ItemType.PistolAmmo: return GameLanguage.T("권총탄", "Pistol Ammo");
                case PrototypeInventory.ItemType.SniperAmmo: return GameLanguage.T("저격탄", "Sniper Ammo");
                case PrototypeInventory.ItemType.RifleAmmo: return GameLanguage.T("소총탄", "Rifle Ammo");
                default: return PrototypeInventory.DisplayName(item);
            }
        }

        // ------------------------------------------------------------------ drawing

        private void EnsureStyles()
        {
            int size = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 50f * GameMenu.HudScale), 11, 40);
            if (text != null && size == styleSize) return;
            styleSize = size;
            k = size / 22f;
            if (monoFont == null)
                monoFont = Font.CreateDynamicFontFromOSFont(new[] { "Consolas", "Lucida Console", "Courier New" }, 16);
            // Korean text uses the default skin font, which has Hangul fallback.
            text = new GUIStyle(GUI.skin.label)
            {
                fontSize = size, fontStyle = FontStyle.Bold, clipping = TextClipping.Overflow,
                wordWrap = false, padding = new RectOffset(0, 0, 0, 0), alignment = TextAnchor.MiddleLeft
            };
            text.normal.textColor = Color.white;
            textCenter = new GUIStyle(text) { alignment = TextAnchor.MiddleCenter };
            textRight = new GUIStyle(text) { alignment = TextAnchor.MiddleRight };
            small = new GUIStyle(text) { fontSize = Mathf.RoundToInt(size * .72f), fontStyle = FontStyle.Normal };
            smallRight = new GUIStyle(small) { alignment = TextAnchor.MiddleRight };
            smallCenter = new GUIStyle(small) { alignment = TextAnchor.MiddleCenter };
            title = new GUIStyle(text) { fontSize = Mathf.RoundToInt(size * 1.45f) };
            mono = new GUIStyle(text) { font = monoFont };
            monoRight = new GUIStyle(mono) { alignment = TextAnchor.MiddleRight };
        }

        private static void Fill(Rect r, Color c)
        {
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
        }

        private static void Outline(Rect r, Color c, float t)
        {
            Fill(new Rect(r.x, r.y, r.width, t), c);
            Fill(new Rect(r.x, r.yMax - t, r.width, t), c);
            Fill(new Rect(r.x, r.y + t, t, r.height - t * 2f), c);
            Fill(new Rect(r.xMax - t, r.y + t, t, r.height - t * 2f), c);
        }

        // Neon frame: soft glow copies plus a cut-corner accent, like the HUD frames.
        private void Frame(Rect r, Color c, float strength)
        {
            float t = Mathf.Max(1f, 1.5f * k);
            for (int i = 3; i >= 1; i--)
            {
                float g = i * 2f * k;
                Outline(new Rect(r.x - g, r.y - g, r.width + g * 2f, r.height + g * 2f),
                    new Color(c.r, c.g, c.b, .06f * strength), t);
            }
            Outline(r, new Color(c.r, c.g, c.b, .85f * strength), t);
            float notch = 14f * k;
            Fill(new Rect(r.x, r.y, notch, t * 2.5f), new Color(c.r, c.g, c.b, strength));
            Fill(new Rect(r.x, r.y, t * 2.5f, notch), new Color(c.r, c.g, c.b, strength));
            Fill(new Rect(r.xMax - notch, r.yMax - t * 2.5f, notch, t * 2.5f), new Color(c.r, c.g, c.b, strength));
            Fill(new Rect(r.xMax - t * 2.5f, r.yMax - notch, t * 2.5f, notch), new Color(c.r, c.g, c.b, strength));
        }

        private void Label(Rect r, string value, GUIStyle style, Color c)
        {
            GUI.color = new Color(c.r * .5f, c.g * .5f, c.b * .5f, .5f * c.a);
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), value, style);
            GUI.color = c;
            GUI.Label(r, value, style);
        }

        private void Scanlines(Rect r, float alpha)
        {
            GUI.color = new Color(0f, 0f, 0f, alpha);
            float scroll = Time.unscaledTime * .5f;
            GUI.DrawTextureWithTexCoords(r, scanlines, new Rect(0f, scroll, 1f, r.height / 3f));
        }

        private void Preview(Rect r, int index, bool owned)
        {
            Texture preview = previews.Get(index, weapon.SlotPreviewModel(index));
            if (preview == null) return;
            GUI.color = owned ? Color.white : new Color(.12f, .14f, .16f, .9f);
            GUI.DrawTexture(r, preview, ScaleMode.ScaleToFit);
        }

        private void OnGUI()
        {
            if (!open || weapon == null) return;
            GUI.depth = -5;
            EnsureStyles();
            Color previous = GUI.color;
            Event e = Event.current;
            float appear = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((Time.unscaledTime - openedAt) / .14f));

            Fill(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0f, .02f, .02f, .62f * appear));
            Scanlines(new Rect(0f, 0f, Screen.width, Screen.height), .14f * appear);

            float w = Mathf.Min(Screen.width - 32f, 1240f * k);
            float h = Mathf.Min(Screen.height - 32f, 700f * k);
            Rect win = new Rect((Screen.width - w) * .5f, (Screen.height - h) * .5f + (1f - appear) * 18f, w, h);
            Fill(win, Panel);
            Scanlines(win, .22f);
            Frame(win, Cyan, appear);

            float pad = 22f * k;
            float lineH = 30f * k;
            // Header
            Rect header = new Rect(win.x + pad, win.y + pad * .6f, win.width - pad * 2f, lineH * 1.5f);
            Label(header, GameLanguage.T("로드아웃", "LOADOUT"), title, Cyan);
            int filled = 0;
            for (int i = 0; i < PrototypeWeapon.EquipCount; i++) if (weapon.EquippedLoadoutIndex(i) >= 0) filled++;
            Label(new Rect(header.x + 220f * k, header.y, 400f * k, header.height),
                "// " + GameLanguage.T("장착", "EQUIPPED") + " " + filled + "/" + PrototypeWeapon.EquipCount,
                mono, Green * .9f);
            Rect close = new Rect(header.xMax - 130f * k, header.y + 4f * k, 130f * k, header.height - 8f * k);
            bool closeHover = close.Contains(e.mousePosition);
            Fill(close, closeHover ? new Color(Cyan.r, Cyan.g, Cyan.b, .25f) : new Color(0f, 0f, 0f, .3f));
            Outline(close, Cyan * .8f, Mathf.Max(1f, k));
            Label(close, GameLanguage.T("[L] 닫기", "[L] CLOSE"), textCenter, Cyan);
            Fill(new Rect(win.x + pad, header.yMax + 4f * k, win.width - pad * 2f, Mathf.Max(1f, k)), Cyan * .45f);

            float top = header.yMax + 16f * k;
            float footerH = lineH * 1.1f;
            float bodyH = win.yMax - pad - footerH - top;
            float leftW = (win.width - pad * 3f) * .42f;
            float rightW = win.width - pad * 3f - leftW;
            Rect left = new Rect(win.x + pad, top, leftW, bodyH);
            Rect right = new Rect(left.xMax + pad, top, rightW, bodyH);

            hoverWeapon = -1;
            Rect[] slotRects = DrawEquipSlots(left, e);
            Rect statsRect;
            Rect[] storageRects = DrawStorage(right, e, out statsRect);

            // Stats of the weapon under the mouse, else the one in the selected slot.
            int statsWeapon = dragging ? dragWeapon : hoverWeapon >= 0 ? hoverWeapon : weapon.EquippedLoadoutIndex(targetSlot);
            DrawStats(statsRect, statsWeapon);

            // Footer: controls, or the last notice.
            Rect footer = new Rect(win.x + pad, win.yMax - pad - footerH + 6f * k, win.width - pad * 2f, footerH);
            if (Time.unscaledTime < noticeUntil)
                Label(footer, notice, text, Amber);
            else
                Label(footer, GameLanguage.T(
                    "슬롯 선택 → 무기 클릭(또는 끌어다 놓기)으로 장착   ·   1-3: 슬롯 선택   ·   우클릭/Del: 비우기   ·   장착한 3개가 1·2·3 키와 Tab 휠에 들어갑니다",
                    "Pick a slot, then click (or drag) a weapon   ·   1-3: select slot   ·   Right click/Del: empty   ·   The 3 equipped weapons go on keys 1-3 and the Tab wheel"),
                    small, Green * .85f);

            HandleMouse(e, slotRects, storageRects, close);

            // Dragged weapon follows the mouse.
            if (dragging && dragWeapon >= 0)
            {
                Rect ghost = new Rect(e.mousePosition.x - 80f * k, e.mousePosition.y - 34f * k, 160f * k, 68f * k);
                Fill(ghost, new Color(Ink.r, Ink.g, Ink.b, .85f));
                Outline(ghost, Cyan, Mathf.Max(1f, 1.5f * k));
                Preview(new Rect(ghost.x + 4f * k, ghost.y + 2f * k, ghost.width - 8f * k, ghost.height - 24f * k), dragWeapon, true);
                Label(new Rect(ghost.x, ghost.yMax - 22f * k, ghost.width, 20f * k), weapon.SlotName(dragWeapon), textCenter, Cyan);
            }
            GUI.color = previous;
        }

        private Rect[] DrawEquipSlots(Rect area, Event e)
        {
            Label(new Rect(area.x, area.y, area.width, 24f * k), GameLanguage.T("장착 슬롯", "EQUIP SLOTS"), small, Cyan * .9f);
            float gap = 12f * k;
            float y0 = area.y + 30f * k;
            float cardH = (area.yMax - y0 - gap * (PrototypeWeapon.EquipCount - 1)) / PrototypeWeapon.EquipCount;
            Rect[] rects = new Rect[PrototypeWeapon.EquipCount];
            for (int i = 0; i < PrototypeWeapon.EquipCount; i++)
            {
                Rect card = new Rect(area.x, y0 + i * (cardH + gap), area.width, cardH);
                rects[i] = card;
                int index = weapon.EquippedLoadoutIndex(i);
                bool selected = i == targetSlot;
                bool hovered = card.Contains(e.mousePosition);
                bool dropTarget = dragging && hovered;
                bool active = index >= 0 && index == weapon.ActiveSlot && weapon.HasEquippedWeapon;
                if (hovered && index >= 0 && !dragging) hoverWeapon = index;

                Fill(card, selected ? new Color(.03f, .13f, .14f, .95f) : new Color(.02f, .06f, .07f, .9f));
                if (dropTarget) Fill(card, new Color(Cyan.r, Cyan.g, Cyan.b, .14f));
                Frame(card, dropTarget || selected ? Cyan : hovered ? Cyan * .7f : Slate, selected ? 1f : .75f);

                // Big slot number (the key that equips it).
                Rect number = new Rect(card.x + 12f * k, card.y + 8f * k, 46f * k, card.height - 16f * k);
                Fill(number, selected ? new Color(Cyan.r, Cyan.g, Cyan.b, .9f) : new Color(Slate.r, Slate.g, Slate.b, .5f));
                Label(number, (i + 1).ToString(), title, selected ? Ink : Color.white);

                float x = number.xMax + 14f * k;
                float innerW = card.xMax - x - 12f * k;
                if (index < 0)
                {
                    Label(new Rect(x, card.y, innerW, card.height * .5f), GameLanguage.T("비어 있음", "EMPTY"), text, new Color(.6f, .66f, .66f));
                    Label(new Rect(x, card.y + card.height * .45f, innerW, card.height * .3f),
                        selected ? GameLanguage.T("오른쪽에서 무기를 고르세요", "Pick a weapon on the right")
                                 : GameLanguage.T("클릭해서 이 슬롯 선택", "Click to select this slot"),
                        small, selected ? Amber : Slate * 1.6f);
                    continue;
                }

                Rect preview = new Rect(x, card.y + 6f * k, Mathf.Min(innerW * .42f, card.height * 1.9f), card.height - 12f * k);
                Preview(preview, index, true);
                float tx = preview.xMax + 12f * k;
                float tw = card.xMax - tx - 12f * k;
                Label(new Rect(tx, card.y + 8f * k, tw, 28f * k), weapon.SlotName(index), text, hovered ? Cyan : Color.white);
                Label(new Rect(tx, card.y + 34f * k, tw, 20f * k), Role(weapon, index), small, Green * .85f);
                int reserve = weapon.ReserveRounds(index);
                Label(new Rect(tx, card.yMax - 34f * k, tw, 26f * k),
                    weapon.SlotRounds(index) + " / " + weapon.SlotMagazine(index) + (reserve >= 0 ? "  +" + reserve : ""),
                    mono, reserve == 0 && weapon.SlotRounds(index) == 0 ? Danger : Green);
                if (active)
                {
                    Rect tag = new Rect(card.xMax - 96f * k, card.y + 8f * k, 84f * k, 22f * k);
                    Fill(tag, new Color(Green.r, Green.g, Green.b, .85f));
                    Label(tag, GameLanguage.T("사용 중", "IN HAND"), smallCenter, Ink);
                }
            }
            return rects;
        }

        private Rect[] DrawStorage(Rect area, Event e, out Rect statsRect)
        {
            Label(new Rect(area.x, area.y, area.width, 24f * k), GameLanguage.T("보유 무기", "ARMORY"), small, Cyan * .9f);
            int count = weapon.SlotCount;
            int columns = count <= 4 ? 2 : 3;
            int rows = Mathf.Max(1, Mathf.CeilToInt(count / (float)columns));
            float gap = 12f * k;
            float y0 = area.y + 30f * k;
            float gridH = Mathf.Min((area.height - 30f * k) * .58f, rows * 150f * k);
            float cellW = (area.width - gap * (columns - 1)) / columns;
            float cellH = (gridH - gap * (rows - 1)) / rows;
            Rect[] rects = new Rect[count];
            for (int i = 0; i < count; i++)
            {
                int col = i % columns, row = i / columns;
                Rect cell = new Rect(area.x + col * (cellW + gap), y0 + row * (cellH + gap), cellW, cellH);
                rects[i] = cell;
                bool owned = weapon.IsSlotOwned(i);
                int pos = weapon.EquipPositionOf(i);
                bool hovered = cell.Contains(e.mousePosition);
                if (hovered && !dragging) hoverWeapon = i;
                bool beingDragged = dragging && dragWeapon == i;

                Fill(cell, owned ? new Color(.02f, .07f, .08f, .9f) : new Color(.03f, .03f, .035f, .9f));
                Color frame = !owned ? new Color(.2f, .22f, .24f) : hovered ? Cyan : pos >= 0 ? Green * .7f : Slate;
                Frame(cell, frame, owned ? (hovered ? 1f : .8f) : .6f);
                if (beingDragged) Fill(cell, new Color(0f, 0f, 0f, .45f));

                Rect preview = new Rect(cell.x + 10f * k, cell.y + 8f * k, cell.width - 20f * k, cell.height - 60f * k);
                Preview(preview, i, owned);
                Label(new Rect(cell.x + 12f * k, cell.yMax - 50f * k, cell.width - 24f * k, 24f * k),
                    owned ? weapon.SlotName(i) : "???", text, owned ? Color.white : new Color(.45f, .5f, .5f));
                Label(new Rect(cell.x + 12f * k, cell.yMax - 26f * k, cell.width - 24f * k, 20f * k),
                    owned ? Role(weapon, i) : GameLanguage.T("미발견 - 월드에서 찾기", "NOT FOUND - search the world"),
                    small, owned ? Green * .75f : new Color(.45f, .5f, .5f));

                // Status tag: which slot it sits in, or storage.
                string tagText = !owned ? GameLanguage.T("잠김", "LOCKED")
                    : pos >= 0 ? GameLanguage.T("장착 ", "SLOT ") + (pos + 1) : GameLanguage.T("보관", "STORED");
                Color tagColor = !owned ? new Color(.3f, .32f, .34f) : pos >= 0 ? Green : Amber;
                Rect tag = new Rect(cell.xMax - 86f * k, cell.y + 8f * k, 76f * k, 22f * k);
                Fill(tag, new Color(tagColor.r, tagColor.g, tagColor.b, .85f));
                Label(tag, tagText, smallCenter, Ink);
            }
            float statsTop = y0 + gridH + 16f * k;
            statsRect = new Rect(area.x, statsTop, area.width, area.yMax - statsTop);
            return rects;
        }

        private void DrawStats(Rect area, int index)
        {
            if (area.height < 40f * k) return;
            Fill(area, new Color(.01f, .035f, .04f, .9f));
            Frame(area, Slate, .8f);
            float x = area.x + 16f * k, w = area.width - 32f * k;
            if (index < 0 || !weapon.IsSlotOwned(index))
            {
                Label(new Rect(x, area.y, w, area.height), index < 0
                    ? GameLanguage.T("무기에 마우스를 올리면 성능이 보입니다", "Hover a weapon to see its stats")
                    : GameLanguage.T("아직 찾지 못한 무기입니다", "You have not found this weapon yet"),
                    small, Slate * 1.8f);
                return;
            }

            float maxDamage = 1f, maxRate = .1f, maxMag = 1f;
            for (int i = 0; i < weapon.SlotCount; i++)
            {
                maxDamage = Mathf.Max(maxDamage, weapon.SlotDamage(i));
                maxRate = Mathf.Max(maxRate, weapon.SlotFireRate(i));
                maxMag = Mathf.Max(maxMag, weapon.SlotMagazine(i));
            }
            Label(new Rect(x, area.y + 8f * k, w, 26f * k), weapon.SlotName(index) + "  ·  " + Role(weapon, index), text, Cyan);
            float rowH = Mathf.Min(26f * k, (area.height - 48f * k) / 5f);
            float y = area.y + 40f * k;
            StatBar(new Rect(x, y, w, rowH), GameLanguage.T("피해량", "DAMAGE"), weapon.SlotDamage(index) / maxDamage,
                Mathf.RoundToInt(weapon.SlotDamage(index)).ToString());
            y += rowH;
            StatBar(new Rect(x, y, w, rowH), GameLanguage.T("연사력", "FIRE RATE"), weapon.SlotFireRate(index) / maxRate,
                Mathf.RoundToInt(weapon.SlotFireRate(index) * 60f) + " RPM");
            y += rowH;
            StatBar(new Rect(x, y, w, rowH), GameLanguage.T("탄창", "MAGAZINE"), weapon.SlotMagazine(index) / maxMag,
                weapon.SlotMagazine(index).ToString());
            y += rowH;
            float reload = weapon.SlotReloadSeconds(index);
            StatBar(new Rect(x, y, w, rowH), GameLanguage.T("재장전", "RELOAD"), Mathf.Clamp01(1.2f / Mathf.Max(.1f, reload)),
                reload.ToString("0.0") + "s");
            y += rowH;
            int reserve = weapon.ReserveRounds(index);
            Label(new Rect(x, y, w * .5f, rowH), GameLanguage.T("탄약", "AMMO"), small, Green * .8f);
            Label(new Rect(x, y, w, rowH), AmmoName(weapon.SlotAmmoType(index)) + (reserve >= 0 ? "  x" + reserve : ""),
                monoRight, reserve == 0 ? Danger : Green);
        }

        private void StatBar(Rect r, string name, float value, string amount)
        {
            float labelW = 120f * k, amountW = 110f * k;
            Label(new Rect(r.x, r.y, labelW, r.height), name, small, Green * .8f);
            Rect bar = new Rect(r.x + labelW, r.y + r.height * .3f, r.width - labelW - amountW - 10f * k, r.height * .4f);
            Fill(bar, new Color(Slate.r, Slate.g, Slate.b, .35f));
            int segments = 20;
            float segW = bar.width / segments;
            int lit = Mathf.RoundToInt(Mathf.Clamp01(value) * segments);
            for (int i = 0; i < lit; i++)
                Fill(new Rect(bar.x + i * segW + 1f, bar.y, segW - 2f, bar.height), Green);
            Label(new Rect(r.xMax - amountW, r.y, amountW, r.height), amount, monoRight, Color.white);
        }

        // ------------------------------------------------------------------ input

        private void HandleMouse(Event e, Rect[] slotRects, Rect[] storageRects, Rect close)
        {
            if (e.type == EventType.MouseDown)
            {
                if (e.button == 0 && close.Contains(e.mousePosition)) { SetOpen(false); e.Use(); return; }
                for (int i = 0; i < slotRects.Length; i++)
                {
                    if (!slotRects[i].Contains(e.mousePosition)) continue;
                    if (e.button == 1)
                    {
                        if (weapon.EquippedLoadoutIndex(i) >= 0)
                        {
                            Notice(weapon.SlotName(weapon.EquippedLoadoutIndex(i)) + GameLanguage.T(" → 보관함", " → storage"));
                            weapon.ClearEquip(i);
                        }
                        targetSlot = i;
                    }
                    else if (e.button == 0)
                    {
                        targetSlot = i;
                        int index = weapon.EquippedLoadoutIndex(i);
                        if (index >= 0) { dragWeapon = index; dragFromSlot = i; dragStart = e.mousePosition; }
                    }
                    e.Use();
                    return;
                }
                for (int i = 0; i < storageRects.Length; i++)
                {
                    if (!storageRects[i].Contains(e.mousePosition) || e.button != 0) continue;
                    if (!weapon.IsSlotOwned(i))
                    {
                        Notice(GameLanguage.T("아직 찾지 못한 무기입니다", "You have not found this weapon yet"));
                        GameplayFeedback.Sound("DryFire", weapon.transform.position, true);
                    }
                    else { dragWeapon = i; dragFromSlot = -1; dragStart = e.mousePosition; }
                    e.Use();
                    return;
                }
            }
            else if (e.type == EventType.MouseDrag && dragWeapon >= 0)
            {
                if (!dragging && (e.mousePosition - dragStart).sqrMagnitude > 64f * k * k) dragging = true;
                e.Use();
            }
            else if (e.type == EventType.MouseUp && e.button == 0 && dragWeapon >= 0)
            {
                int drop = -1;
                for (int i = 0; i < slotRects.Length; i++)
                    if (slotRects[i].Contains(e.mousePosition)) drop = i;
                if (dragging)
                {
                    if (drop >= 0) Equip(drop, dragWeapon);
                    else if (dragFromSlot >= 0)
                    {
                        // Dragged out of the slots: back to storage.
                        Notice(weapon.SlotName(dragWeapon) + GameLanguage.T(" → 보관함", " → storage"));
                        weapon.ClearEquip(dragFromSlot);
                    }
                }
                else if (dragFromSlot < 0) Equip(targetSlot, dragWeapon); // plain click on a weapon
                CancelDrag();
                e.Use();
            }
        }

        private void Equip(int slot, int index)
        {
            int from = weapon.EquipPositionOf(index);
            int replaced = weapon.EquippedLoadoutIndex(slot);
            if (!weapon.AssignEquip(slot, index)) return;
            GameplayFeedback.Sound(weapon.SlotTwoHanded(index) ? "EquipRifle" : "EquipPistol", weapon.transform.position, true);
            if (from == slot) Notice(weapon.SlotName(index) + GameLanguage.T(" - 이미 이 슬롯에 있습니다", " is already in this slot"));
            else if (from >= 0 && replaced >= 0)
                Notice(GameLanguage.T("슬롯 " + (from + 1) + " ↔ " + (slot + 1) + " 교체", "Swapped slots " + (from + 1) + " and " + (slot + 1)));
            else if (replaced >= 0)
                Notice(weapon.SlotName(index) + GameLanguage.T(" 장착, ", " equipped, ") + weapon.SlotName(replaced)
                    + GameLanguage.T(" → 보관함", " → storage"));
            else Notice(weapon.SlotName(index) + GameLanguage.T(" → 슬롯 " + (slot + 1), " → slot " + (slot + 1)));
            // Move the selection on to the next empty slot so filling the loadout is quick.
            targetSlot = FirstEmptySlotOr(slot);
        }
    }
}
