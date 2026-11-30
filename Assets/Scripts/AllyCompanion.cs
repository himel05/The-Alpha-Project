using UnityEngine;
using UnityEngine.InputSystem;

namespace AlphaProject
{
    // SWAT NPC near the outside house. Talk to recruit; once recruited it follows the player
    // and shoots HostileNpc targets it can see. Movement mirrors HostileNpc (CharacterController,
    // no NavMesh bake needed).
    [RequireComponent(typeof(CharacterController))]
    public sealed class AllyCompanion : MonoBehaviour
    {
        private const float TalkDistance = 2.8f;
        private const float FollowDistance = 3.5f;
        private const float RunDistance = 9f;
        private const float CatchUpDistance = 70f;
        private const int MagazineSize = 30;

        private AllyNpcSettings settings;
        private FirstPersonController player;
        private CharacterController motor;
        private Transform visual;
        private HostileAnimationFeedback animationFeedback;
        private HostileNpc target;
        private bool recruited;
        private bool waiting;
        private bool hiddenForVehicle;
        private float verticalSpeed;
        private float nextTargetScan;
        private float nextShot;
        private float reloadUntil;
        private int magazine = MagazineSize;
        private float strafeSign = 1f;
        private float nextStrafeFlip;
        private static Material tracerMaterial;

        public bool IsRecruited => recruited;
        public bool IsWaiting => waiting;

        public void Configure(AllyNpcSettings config, FirstPersonController playerController, Transform characterVisual)
        {
            settings = config;
            player = playerController;
            visual = characterVisual;
            motor = GetComponent<CharacterController>();
            animationFeedback = HostileAnimationFeedback.Attach(visual, true);
        }

        public void RestoreState(bool wasRecruited, bool wasWaiting, Vector3 position)
        {
            recruited = wasRecruited;
            waiting = wasWaiting;
            if (recruited) Teleport(position);
        }

        private void Update()
        {
            if (GameMenu.IsBlockingGameplay || player == null || Time.timeScale <= 0f) return;

            if (recruited && player.IsInVehicle)
            {
                // Rides along: hide and stay with the player until they get out.
                if (!waiting)
                {
                    if (!hiddenForVehicle) SetHidden(true);
                    transform.position = player.transform.position;
                }
                return;
            }
            if (hiddenForVehicle)
            {
                SetHidden(false);
                Teleport(player.transform.position - player.transform.forward * 2.5f);
            }

            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.eKey.wasPressedThisFrame
                && NpcDialogue.CanStartTalking(player, transform, TalkDistance))
            {
                Talk();
                return;
            }

            if (recruited && Time.time >= nextTargetScan)
            {
                target = FindTarget();
                nextTargetScan = Time.time + .3f;
            }
            if (target != null && target.IsDead) target = null;

            Move();
            if (target != null) TryFire();
        }

        private void Talk()
        {
            string speaker = settings.CompanionName;
            if (!recruited)
            {
                NpcDialogue.Show(player,
                    new NpcDialogue.Page(speaker, GameLanguage.T("멈춰. ...정착지 쪽 사람인가? 요즘 이 근처는 강도들 때문에 혼자 다니기 위험해.", "Hold it. ...You from the settlement? It's not safe to wander around here alone, not with these bandits.")),
                    new NpcDialogue.Page(speaker, GameLanguage.T("부대랑 연락이 끊긴 지 꽤 됐어. 나도 갈 곳이 필요하던 참이고. 어때, 같이 움직일까?", "I lost contact with my unit a while ago, and I could use somewhere to go. What do you say, want to team up?"), null,
                        new NpcDialogue.Choice(GameLanguage.T("같이 가자", "Let's go together"), () =>
                        {
                            recruited = true;
                            waiting = false;
                            NpcDialogue.Show(player, new NpcDialogue.Page(speaker, GameLanguage.T("좋아. 등 뒤는 내가 맡지. [동료가 되었다]", "Good. I'll watch your back. [SWAT Officer joined you]")));
                        }),
                        new NpcDialogue.Choice(GameLanguage.T("지금은 됐어", "Not right now"), () =>
                            NpcDialogue.Show(player, new NpcDialogue.Page(speaker, GameLanguage.T("마음 바뀌면 여기로 와. 당분간은 이 집 근처에 있을 테니까.", "If you change your mind, come find me. I'll be around this house for a while."))))));
                return;
            }

            NpcDialogue.Show(player, new NpcDialogue.Page(speaker, waiting ? GameLanguage.T("다시 움직일까?", "Ready to move again?") : GameLanguage.T("무슨 일이야?", "What do you need?"), null,
                new NpcDialogue.Choice(waiting ? GameLanguage.T("따라와", "Follow me") : GameLanguage.T("여기서 기다려", "Wait here"), () => waiting = !waiting),
                new NpcDialogue.Choice(GameLanguage.T("동료에서 해제", "Part ways"), () =>
                {
                    recruited = false;
                    waiting = false;
                    target = null;
                    NpcDialogue.Show(player, new NpcDialogue.Page(speaker, GameLanguage.T("알겠어. 필요하면 다시 불러.", "Understood. Come get me if you need me.")));
                }),
                new NpcDialogue.Choice(GameLanguage.T("아무것도 아니야", "Never mind"), null)));
        }

        private HostileNpc FindTarget()
        {
            HostileNpc best = null;
            float bestDistance = settings.companionRange * settings.companionRange;
            foreach (HostileNpc hostile in FindObjectsByType<HostileNpc>())
            {
                if (hostile == null || hostile.IsDead) continue;
                float distance = (hostile.transform.position - transform.position).sqrMagnitude;
                if (distance >= bestDistance || !CanSee(hostile)) continue;
                bestDistance = distance;
                best = hostile;
            }
            return best;
        }

        private bool CanSee(HostileNpc hostile)
        {
            Vector3 eye = transform.position + Vector3.up * 1.5f;
            Vector3 aim = hostile.transform.position + Vector3.up * 1.1f - eye;
            if (!Physics.Raycast(eye, aim.normalized, out RaycastHit hit, aim.magnitude + .5f,
                ~(1 << 2), QueryTriggerInteraction.Ignore)) return false;
            return hit.collider.GetComponentInParent<HostileNpc>() == hostile;
        }

        private void Move()
        {
            Vector3 direction = Vector3.zero;
            float speed = 2.8f;
            if (recruited && !waiting)
            {
                Vector3 toPlayer = player.transform.position - transform.position;
                toPlayer.y = 0f;
                float distance = toPlayer.magnitude;
                if (distance > CatchUpDistance)
                {
                    Teleport(player.transform.position - player.transform.forward * 3f);
                    return;
                }
                if (distance > FollowDistance) direction = toPlayer / distance;
                if (distance > RunDistance) speed = 5.2f;
                else if (target != null && distance < FollowDistance + 2f)
                {
                    // Side-step a little while shooting so it does not stand like a target dummy.
                    if (Time.time >= nextStrafeFlip)
                    {
                        strafeSign = Random.value < .5f ? -1f : 1f;
                        nextStrafeFlip = Time.time + Random.Range(1.2f, 2.5f);
                    }
                    Vector3 toTarget = target.transform.position - transform.position;
                    toTarget.y = 0f;
                    direction = Vector3.Cross(Vector3.up, toTarget.normalized) * strafeSign * .5f;
                }
            }

            if (direction.sqrMagnitude > .01f)
            {
                Vector3 ahead = transform.position + Vector3.up * .9f;
                if (Physics.SphereCast(ahead, .35f, direction.normalized, out RaycastHit obstacle, 1.5f,
                    ~(1 << 2), QueryTriggerInteraction.Ignore)
                    && obstacle.collider.GetComponentInParent<PrototypeInventory>() == null)
                    direction = Vector3.Cross(Vector3.up, direction).normalized;
            }
            if (motor.isGrounded && verticalSpeed < 0f) verticalSpeed = -2f;
            verticalSpeed += Physics.gravity.y * Time.deltaTime;
            motor.Move((direction * speed + Vector3.up * verticalSpeed) * Time.deltaTime);

            Vector3 facing = target != null ? target.transform.position - transform.position
                : direction.sqrMagnitude > .01f ? direction
                : player.transform.position - transform.position;
            facing.y = 0f;
            bool facePlayer = target == null && direction.sqrMagnitude <= .01f
                && (player.transform.position - transform.position).sqrMagnitude > 64f;
            if (facing.sqrMagnitude > .01f && !facePlayer)
                transform.rotation = Quaternion.RotateTowards(transform.rotation,
                    Quaternion.LookRotation(facing), 360f * Time.deltaTime);
            if (animationFeedback != null)
            {
                Vector3 velocity = motor.velocity;
                animationFeedback.Move(new Vector2(velocity.x, velocity.z).magnitude, target != null);
            }
        }

        private void TryFire()
        {
            if (Time.time < reloadUntil || Time.time < nextShot) return;
            if (magazine <= 0)
            {
                magazine = MagazineSize;
                reloadUntil = Time.time + 1.8f;
                GameplayFeedback.Sound("ReloadRifle", transform.position);
                if (animationFeedback != null) animationFeedback.Reload(1.8f);
                return;
            }
            Vector3 toTarget = target.transform.position - transform.position;
            toTarget.y = 0f;
            if (Vector3.Angle(transform.forward, toTarget) > 20f) return; // still turning

            Vector3 eye = transform.position + Vector3.up * 1.45f;
            Vector3 aim = target.transform.position + Vector3.up * 1.1f - eye;
            Vector3 direction = (aim.normalized + Random.insideUnitSphere * .03f).normalized;
            float range = settings.companionRange;
            Vector3 end = eye + direction * range;
            if (Physics.Raycast(eye, direction, out RaycastHit hit, range, ~(1 << 2), QueryTriggerInteraction.Ignore))
            {
                // Never shoot through the player.
                if (hit.collider.GetComponentInParent<PrototypeInventory>() != null) return;
                end = hit.point;
                HostileNpc hostile = hit.collider.GetComponentInParent<HostileNpc>();
                if (hostile != null) hostile.ApplyDamage(settings.companionDamage);
                GameplayFeedback.Hit(hit, hostile != null);
            }
            magazine--;
            nextShot = Time.time + settings.companionFireInterval * Random.Range(.9f, 1.4f);
            Vector3 muzzle = eye + transform.right * .2f + transform.forward * .35f;
            GameplayFeedback.Shot(false, muzzle, direction);
            if (animationFeedback != null) animationFeedback.Fire();
            DrawTracer(muzzle, end);
        }

        private void Teleport(Vector3 near)
        {
            if (!AllyNpcBootstrap.TryGround(near, out Vector3 point)) point = near;
            bool wasEnabled = motor.enabled;
            motor.enabled = false;
            transform.position = point;
            motor.enabled = wasEnabled;
            verticalSpeed = 0f;
        }

        private void SetHidden(bool hidden)
        {
            hiddenForVehicle = hidden;
            if (visual != null) visual.gameObject.SetActive(!hidden);
            motor.enabled = !hidden;
            if (hidden) target = null;
        }

        private void OnGUI()
        {
            if (GameMenu.IsBlockingGameplay || player == null || NpcDialogue.IsOpen || hiddenForVehicle || HoundGarageStation.AnyOpen || BasicBuildingMode.AnyActive) return;
            if (NpcDialogue.CanStartTalking(player, transform, TalkDistance))
                NpcDialogue.DrawPrompt(GameLanguage.T("E: " + settings.CompanionName + "에게 말 걸기", "E: Talk to " + settings.CompanionName));
        }

        private static void DrawTracer(Vector3 start, Vector3 end)
        {
            if (tracerMaterial == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
                if (shader == null) shader = Shader.Find("Sprites/Default");
                tracerMaterial = new Material(shader);
                tracerMaterial.color = new Color(.45f, .8f, 1f);
            }
            GameObject tracer = new GameObject("Ally Shot Tracer");
            LineRenderer line = tracer.AddComponent<LineRenderer>();
            line.sharedMaterial = tracerMaterial;
            line.positionCount = 2;
            line.SetPosition(0, start);
            line.SetPosition(1, end);
            line.startWidth = .03f;
            line.endWidth = .005f;
            line.useWorldSpace = true;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            Destroy(tracer, .08f);
        }
    }
}
