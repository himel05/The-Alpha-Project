using UnityEngine;
using UnityEngine.InputSystem;

namespace AlphaProject
{
    // Main settlement NPC: gives the first quest, hands over the pistol and pistol ammo,
    // then accepts the scrap when the player comes back.
    [RequireComponent(typeof(CharacterController))]
    public sealed class QuestGiverNpc : MonoBehaviour
    {
        // Completed = materials job done (the garage job is offered on the next talk).
        // New values are appended so older saves keep their meaning.
        public enum Stage { NotStarted, Active, Completed, GarageActive, GarageCompleted }

        private const float TalkDistance = 2.8f;
        private const float WanderRadius = 7f;
        private const float WanderSpeed = 1.3f;
        private const float GarageRadius = 200f;              // must be built around the settlement

        private AllyNpcSettings settings;
        private FirstPersonController player;
        private PrototypeInventory inventory;
        private PrototypeWeapon weapon;
        private CharacterController motor;
        private HostileAnimationFeedback animationFeedback;
        private Transform materialsArea;
        private Vector3 materialsPoint;
        private Stage stage;
        private float verticalSpeed;
        private Vector3 home;
        private Vector3 wanderTarget;
        private float idleUntil;
        private float wanderGiveUpAt;

        public Stage CurrentStage => stage;
        // Read by QuestTrackerHud (top-right quest display).
        public string KeeperName => settings != null ? settings.QuestGiverName : "";
        public string MaterialsAreaLabel => settings != null ? settings.MaterialsAreaLabel : "";
        public int RequiredScrap => settings != null ? settings.requiredScrap : 10;
        public int ScrapCount => inventory != null ? inventory.Count(PrototypeInventory.ItemType.Scrap) : 0;
        public bool HasEnoughScrap => stage == Stage.Active && ScrapCount >= RequiredScrap;
        public Vector3 MaterialsPoint => materialsPoint;
        public Vector3 HomePoint => home;
        public bool IsGarageJob => stage == Stage.Completed || stage == Stage.GarageActive
            || stage == Stage.GarageCompleted;
        public bool GarageBuilt => stage == Stage.GarageCompleted
            || (stage == Stage.GarageActive && garageBuiltCached);
        private bool garageBuiltCached;
        private float nextGarageCheck;

        public void Configure(AllyNpcSettings config, FirstPersonController playerController, Transform visual)
        {
            settings = config;
            player = playerController;
            inventory = player.GetComponent<PrototypeInventory>();
            weapon = player.GetComponent<PrototypeWeapon>();
            motor = GetComponent<CharacterController>();
            animationFeedback = HostileAnimationFeedback.Attach(visual, false);
            materialsArea = FindPath(settings.materialsArea);
            materialsPoint = AreaCentre(materialsArea);
            home = transform.position;
            wanderTarget = home;
        }

        public void RestoreStage(Stage saved) { stage = saved; }

        private void Update()
        {
            if (GameMenu.IsBlockingGameplay || player == null || Time.timeScale <= 0f) return;
            if (stage == Stage.GarageActive && Time.time >= nextGarageCheck)
            {
                garageBuiltCached = FindBuiltGarage();
                nextGarageCheck = Time.time + 1f;
            }

            Vector3 toPlayer = player.transform.position - transform.position;
            toPlayer.y = 0f;
            bool playerClose = toPlayer.sqrMagnitude < 4f * 4f;

            // Before the first talk the keeper waits at the door. Afterwards they stroll around the
            // house, stopping to face the player whenever the player comes close.
            Vector3 direction = Vector3.zero;
            if (stage != Stage.NotStarted && !playerClose) direction = Wander();

            if (motor.isGrounded && verticalSpeed < 0f) verticalSpeed = -2f;
            verticalSpeed += Physics.gravity.y * Time.deltaTime;
            motor.Move((direction * WanderSpeed + Vector3.up * verticalSpeed) * Time.deltaTime);

            Vector3 facing = direction.sqrMagnitude > .01f ? direction
                : toPlayer.sqrMagnitude < 64f ? toPlayer : Vector3.zero;
            if (facing.sqrMagnitude > .01f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation,
                    Quaternion.LookRotation(facing), 240f * Time.deltaTime);
            if (animationFeedback != null)
            {
                Vector3 velocity = motor.velocity;
                animationFeedback.Move(new Vector2(velocity.x, velocity.z).magnitude, false);
            }

            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.eKey.wasPressedThisFrame
                && NpcDialogue.CanStartTalking(player, transform, TalkDistance))
                Talk();
        }

        private Vector3 Wander()
        {
            if (Time.time < idleUntil) return Vector3.zero;
            Vector3 toTarget = wanderTarget - transform.position;
            toTarget.y = 0f;
            if (toTarget.sqrMagnitude < .36f || Time.time > wanderGiveUpAt)
            {
                PickNextSpot(); // arrived or stuck
                return Vector3.zero;
            }
            Vector3 direction = toTarget.normalized;
            Vector3 chest = transform.position + Vector3.up * .9f;
            if (Physics.SphereCast(chest, .3f, direction, out RaycastHit obstacle, 1.2f,
                ~(1 << 2), QueryTriggerInteraction.Ignore)
                && obstacle.collider.GetComponentInParent<PrototypeInventory>() == null)
            {
                PickNextSpot(); // a wall or prop is in the way
                return Vector3.zero;
            }
            return direction;
        }

        // Pause for a moment, then head for another random spot near the door.
        private void PickNextSpot()
        {
            idleUntil = Time.time + Random.Range(2f, 5f);
            Vector2 offset = Random.insideUnitCircle * WanderRadius;
            wanderTarget = home + new Vector3(offset.x, 0f, offset.y);
            wanderGiveUpAt = idleUntil + 8f;
        }

        private void Talk()
        {
            string speaker = settings.QuestGiverName;
            switch (stage)
            {
                case Stage.NotStarted:
                {
                    string[] lines = settings.QuestIntroLines;
                    var pages = new NpcDialogue.Page[lines.Length + 1];
                    for (int i = 0; i < lines.Length; i++)
                        pages[i] = new NpcDialogue.Page(speaker, lines[i]);
                    pages[lines.Length] = new NpcDialogue.Page("", GiveReward());
                    NpcDialogue.Show(player, pages);
                    stage = Stage.Active;
                    break;
                }
                case Stage.Active:
                {
                    int scrap = inventory != null ? inventory.Count(PrototypeInventory.ItemType.Scrap) : 0;
                    if (scrap >= settings.requiredScrap)
                    {
                        inventory.Take(PrototypeInventory.ItemType.Scrap, settings.requiredScrap);
                        stage = Stage.GarageActive;
                        NpcDialogue.Show(player,
                            new NpcDialogue.Page(speaker, GameLanguage.T("벌써 다녀왔어? 이 정도면 당분간 버틸 수 있겠어.", "Back already? With this much we can hold out for a while.")),
                            GarageIntro(speaker)[0], GarageIntro(speaker)[1], GarageIntro(speaker)[2]);
                    }
                    else
                        NpcDialogue.Show(player, new NpcDialogue.Page(speaker,
                            GameLanguage.T(
                                $"{settings.MaterialsAreaLabel}에 자재가 있을 거야. 고철 {settings.requiredScrap}개는 있어야 해. (지금 {scrap}/{settings.requiredScrap}) 강도들 조심하고.",
                                $"The materials should be in {settings.MaterialsAreaLabel}. We need at least {settings.requiredScrap} scrap. (You have {scrap}/{settings.requiredScrap}) Watch out for bandits.")));
                    break;
                }
                case Stage.Completed: // save from before the garage job existed
                    stage = Stage.GarageActive;
                    NpcDialogue.Show(player, GarageIntro(speaker));
                    break;
                case Stage.GarageActive:
                    if (FindBuiltGarage(out bool garageTooFar))
                    {
                        stage = Stage.GarageCompleted;
                        GameplayFeedback.Sound("Pickup", player.transform.position, true);
                        NpcDialogue.Show(player,
                            new NpcDialogue.Page(speaker, GameLanguage.T("차고가 생겼네! 이제 차를 제대로 손볼 수 있겠어.",
                                "A garage! Now we can actually look after that car.")),
                            new NpcDialogue.Page(speaker, GameLanguage.T("역시 보스가 사람 보는 눈은 있다니까. 앞으로 잘 부탁해, 책임자.",
                                "Guess the boss knows how to pick people. Glad to have you in charge.")),
                            new NpcDialogue.Page("", GameLanguage.T("[퀘스트 완료: 차고 짓기]", "[Quest complete: Build a Garage]")));
                    }
                    else if (garageTooFar)
                        NpcDialogue.Show(player, new NpcDialogue.Page(speaker, GameLanguage.T(
                            $"차고를 지었다고? 여기서 너무 멀어. 정착지에서 {GarageRadius:0}m 안에 지어 줘야 우리가 쓸 수 있어.",
                            $"You built one? That's too far out. It needs to be within {GarageRadius:0}m of the settlement for us to use it.")));
                    else
                        NpcDialogue.Show(player, new NpcDialogue.Page(speaker, GameLanguage.T(
                            "차고는 아직이야? 건설 모드(B)에서 Garage를 고른 다음, 정착지 근처 평평한 땅에 지으면 돼.",
                            "No garage yet? Open build mode (B), pick Garage, and put it on flat ground near the settlement.")));
                    break;
                default:
                    NpcDialogue.Show(player, new NpcDialogue.Page(speaker,
                        GameLanguage.T("덕분에 한숨 돌렸어. 정착지 일은 이제 네 몫이야.", "Thanks to you we can breathe a little. The settlement is in your hands now.")));
                    break;
            }
        }

        private static NpcDialogue.Page[] GarageIntro(string speaker) => new[]
        {
            new NpcDialogue.Page(speaker, GameLanguage.T(
                "다음은 차고야. 차를 고치고 정비할 곳이 있어야 더 멀리 나갈 수 있거든.",
                "Next up is a garage. We need somewhere to fix and service the car if we want to go further out.")),
            new NpcDialogue.Page(speaker, GameLanguage.T(
                "정착지 근처에 차고를 하나 지어 줘. 건설 모드(B)를 열고 Garage를 고르면 돼. 다 지으면 알려 주고.",
                "Build one near the settlement. Open build mode (B) and pick Garage. Let me know when it's up.")),
            new NpcDialogue.Page("", GameLanguage.T("[새 퀘스트: 차고 짓기]", "[New quest: Build a Garage]"))
        };

        // A garage the player placed (not the build-mode preview) near the settlement.
        // The garage piece is the HoundGarage prefab; its root carries HoundGarageStation.
        private bool FindBuiltGarage() => FindBuiltGarage(out bool _);

        private bool FindBuiltGarage(out bool builtTooFar)
        {
            builtTooFar = false;
            foreach (BuildingPlacedPart part in FindObjectsByType<BuildingPlacedPart>())
            {
                if (part == null || part.gameObject.layer == 2 || !part.gameObject.activeInHierarchy) continue;
                bool isGarage = part.GetComponent<HoundGarageStation>() != null
                    || part.name == "HoundGarage" || part.name == "Hound Garage";
                if (!isGarage) continue;
                Vector3 delta = part.transform.position - home;
                if (delta.x * delta.x + delta.z * delta.z <= GarageRadius * GarageRadius) return true;
                builtTooFar = true;
            }
            return false;
        }

        // Runs as the intro dialogue is built, so the reward is in the inventory by the time the box closes.
        private string GiveReward()
        {
            bool gotWeapon = weapon != null && weapon.GrantWeapon(settings.rewardWeapon);
            int ammo = inventory != null ? inventory.Add(PrototypeInventory.ItemType.PistolAmmo,
                settings.rewardPistolAmmo) : 0;
            GameplayFeedback.Sound("Pickup", player.transform.position, true);
            string area = settings.MaterialsAreaLabel;
            return GameLanguage.T(
                $"[{(gotWeapon ? "권총과 " : "")}권총 탄약 {ammo}발을 받았다]\n퀘스트: {area}에서 자재(고철 {settings.requiredScrap}개) 가져오기",
                $"[Received {(gotWeapon ? "a pistol and " : "")}{ammo} pistol rounds]\nQuest: Bring back materials ({settings.requiredScrap} scrap) from {area}");
        }

        private void OnGUI()
        {
            if (GameMenu.IsBlockingGameplay || player == null || NpcDialogue.IsOpen || HoundGarageStation.AnyOpen || BasicBuildingMode.AnyActive) return;
            if (!player.IsInVehicle && NpcDialogue.CanStartTalking(player, transform, TalkDistance))
                NpcDialogue.DrawPrompt(GameLanguage.T("E: " + settings.QuestGiverName + "에게 말 걸기", "E: Talk to " + settings.QuestGiverName));
            // The quest objective panel is drawn by QuestTrackerHud.
        }

        private static Transform FindPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            string[] parts = path.Split('/');
            GameObject root = GameObject.Find(parts[0]);
            if (root == null) return null;
            Transform current = root.transform;
            for (int i = 1; i < parts.Length && current != null; i++) current = current.Find(parts[i]);
            return current;
        }

        private static Vector3 AreaCentre(Transform area)
        {
            if (area == null) return Vector3.zero;
            Renderer[] renderers = area.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return area.position;
            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
            return bounds.center;
        }
    }
}
