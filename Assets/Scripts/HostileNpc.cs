using UnityEngine;

namespace AlphaProject
{
    [RequireComponent(typeof(CharacterController))]
    public sealed class HostileNpc : MonoBehaviour
    {
        public enum WeaponKind { Pistol, Rifle }
        private enum State { Patrol, Investigate, Combat, Retreat }
        private enum Tactic { Hold, Advance, Strafe, FallBack }

        [SerializeField, Min(1f)] private float maxHealth = 100f;
        [SerializeField, Min(1f)] private float sightRange = 42f;
        [SerializeField, Min(0f)] private float safeRadius = 180f;

        private CharacterController motor;
        private Transform player;
        private Transform safeSettlement;
        private Transform visual;
        private WeaponKind weapon;
        private State state;
        private Tactic tactic;
        private Vector3 home;
        private Vector3 destination;
        private Vector3 lastKnownPlayer;
        private float health;
        private float nextDecision;
        private float lastSeen = -100f;
        private float nextShot;
        private float reloadUntil;
        private float verticalSpeed;
        private float patrolUntil;
        private int magazine;
        private int reserveAmmo;
        private int foodCount;
        private int medkitCount;
        private bool dead;
        private float strafeSign;
        private static Material tracerMaterial;
        private HostileAnimationFeedback animationFeedback;

        public float Health => health;
        public float MaxHealth => maxHealth;
        public WeaponKind EquippedWeapon => weapon;
        public int AppearanceIndex { get; set; }
        public bool RoadsideEncounter { get; set; }
        public bool IsDead => dead;
        public Vector3 SpawnPosition => home;
        public const float RespawnDelay = 30f * 60f;
        private float respawnAt;
        public float RespawnRemaining => dead ? Mathf.Max(0f, respawnAt - Time.time) : RespawnDelay;

        [System.Serializable]
        public sealed class SaveState
        {
            public Vector3 position, spawnPosition;
            public Quaternion rotation;
            public WeaponKind weapon;
            public int appearance, magazine, reserve, food, medkits;
            public float health, respawnRemaining;
            public bool dead, hasLootWeapon, roadside;
        }

        public SaveState CaptureState()
        {
            var loot = GetComponent<HostileLoot>();
            return new SaveState { position = transform.position, rotation = transform.rotation,
                weapon = weapon, appearance = AppearanceIndex, health = health, dead = dead,
                magazine = loot != null ? loot.LoadedRounds : magazine,
                reserve = loot != null ? loot.ReserveRounds : reserveAmmo,
                food = loot != null ? loot.Food : foodCount, medkits = loot != null ? loot.Medkits : medkitCount,
                hasLootWeapon = loot != null && loot.HasWeapon, spawnPosition = home,
                respawnRemaining = RespawnRemaining, roadside = RoadsideEncounter };
        }

        public void RestoreState(SaveState saved)
        {
            transform.rotation = saved.rotation;
            home = saved.spawnPosition;
            RoadsideEncounter = saved.roadside;
            health = Mathf.Clamp(saved.health, 0f, maxHealth);
            magazine = saved.magazine;
            reserveAmmo = saved.reserve;
            foodCount = saved.food;
            medkitCount = saved.medkits;
            if (saved.dead)
            {
                Die();
                respawnAt = Time.time + Mathf.Clamp(saved.respawnRemaining, 0f, RespawnDelay);
                var loot = GetComponent<HostileLoot>();
                if (loot != null) loot.RestoreWeaponPresence(saved.hasLootWeapon);
            }
        }

        public void Configure(Transform playerTransform, Transform settlement, Transform characterVisual,
            WeaponKind kind, int rounds, int food, int medkits, float exclusionRadius)
        {
            player = playerTransform;
            safeSettlement = settlement;
            visual = characterVisual;
            weapon = kind;
            magazine = kind == WeaponKind.Rifle ? 30 : 15;
            reserveAmmo = Mathf.Max(0, rounds);
            foodCount = Mathf.Max(0, food);
            medkitCount = Mathf.Max(0, medkits);
            safeRadius = exclusionRadius;
            health = maxHealth;
            home = transform.position;
            destination = home;
            patrolUntil = Time.time;
            strafeSign = Random.value < 0.5f ? -1f : 1f;
            animationFeedback = HostileAnimationFeedback.Attach(visual, kind == WeaponKind.Rifle);
        }

        private void Awake()
        {
            motor = GetComponent<CharacterController>();
            health = maxHealth;
        }

        public void ApplyDamage(float amount)
        {
            if (dead || amount <= 0f) return;
            health = Mathf.Max(0f, health - amount);
            if (animationFeedback != null) animationFeedback.Hit();
            if (health <= 0f)
            {
                Die();
                return;
            }
            if (player != null)
            {
                lastKnownPlayer = player.position;
                lastSeen = Time.time;
                nextDecision = 0f;
            }
        }

        private void Update()
        {
            if (GameMenu.IsBlockingGameplay) return;
            if (dead || player == null || Time.timeScale <= 0f) return;
            if (Time.time >= nextDecision)
            {
                Decide();
                nextDecision = Time.time + 0.2f;
            }
            Move();
            if (state == State.Combat || state == State.Retreat) TryFire();
        }

        private void Decide()
        {
            Vector3 toPlayer = player.position - transform.position;
            float distance = new Vector2(toPlayer.x, toPlayer.z).magnitude;
            bool playerSafe = IsSafe(player.position);
            bool visible = !playerSafe && distance <= sightRange && CanSeePlayer();
            if (visible)
            {
                lastSeen = Time.time;
                lastKnownPlayer = player.position;
                state = State.Combat;
                tactic = SelectTactic(distance);
                if (tactic == Tactic.FallBack) state = State.Retreat;
                return;
            }
            if (!playerSafe && Time.time - lastSeen < 7f)
            {
                state = State.Investigate;
                destination = lastKnownPlayer;
                return;
            }
            state = State.Patrol;
            if (Time.time >= patrolUntil || Vector3.Distance(transform.position, destination) < 2f)
            {
                Vector2 offset = Random.insideUnitCircle * 11f;
                destination = home + new Vector3(offset.x, 0f, offset.y);
                if (IsSafe(destination)) destination = home;
                patrolUntil = Time.time + Random.Range(3f, 7f);
            }
        }

        private Tactic SelectTactic(float distance)
        {
            float ideal = weapon == WeaponKind.Rifle ? 20f : 12f;
            float retreatScore = health < maxHealth * 0.3f && distance < 14f ? 1f : 0f;
            float advanceScore = distance > ideal * 1.5f ? distance / sightRange : 0f;
            float strafeScore = distance <= ideal * 1.5f && distance > 5f ? 0.65f : 0f;
            if (retreatScore > advanceScore && retreatScore > strafeScore) return Tactic.FallBack;
            if (advanceScore > strafeScore) return Tactic.Advance;
            return strafeScore > 0f ? Tactic.Strafe : Tactic.Hold;
        }

        private bool CanSeePlayer()
        {
            Vector3 eye = transform.position + Vector3.up * 1.5f;
            Vector3 target = player.position + Vector3.up * 1.1f;
            Vector3 direction = target - eye;
            if (Vector3.Angle(transform.forward, direction) > 110f &&
                Time.time - lastSeen > 2f) return false;
            if (!Physics.Raycast(eye, direction.normalized, out RaycastHit hit,
                direction.magnitude + 0.5f, ~0, QueryTriggerInteraction.Ignore)) return false;
            return hit.collider.GetComponentInParent<PrototypeInventory>() != null;
        }

        private void Move()
        {
            Vector3 direction = Vector3.zero;
            if (state == State.Patrol || state == State.Investigate)
                direction = destination - transform.position;
            else if (state == State.Combat || state == State.Retreat)
            {
                Vector3 toward = player.position - transform.position;
                toward.y = 0f;
                if (toward.sqrMagnitude > 0.01f)
                {
                    toward.Normalize();
                    if (tactic == Tactic.Advance) direction = toward;
                    else if (tactic == Tactic.FallBack) direction = -toward;
                    else if (tactic == Tactic.Strafe)
                        direction = Vector3.Cross(Vector3.up, toward) * strafeSign;
                }
            }
            direction.y = 0f;
            if (direction.sqrMagnitude > 1f) direction.Normalize();
            if (direction.sqrMagnitude > 0.01f)
            {
                Vector3 ahead = transform.position + Vector3.up * 0.9f;
                if (Physics.SphereCast(ahead, 0.35f, direction.normalized,
                    out RaycastHit obstacle, 1.5f, ~0, QueryTriggerInteraction.Ignore) &&
                    obstacle.collider.GetComponentInParent<HostileNpc>() == null &&
                    obstacle.collider.GetComponentInParent<PrototypeInventory>() == null)
                    direction = Vector3.Cross(Vector3.up, direction).normalized;
                Vector3 next = transform.position + direction * 2.5f * Time.deltaTime;
                if (IsSafe(next)) direction = Vector3.zero;
            }
            if (motor.isGrounded && verticalSpeed < 0f) verticalSpeed = -2f;
            verticalSpeed += Physics.gravity.y * Time.deltaTime;
            motor.Move((direction * (state == State.Patrol ? 1.6f : 2.8f) +
                Vector3.up * verticalSpeed) * Time.deltaTime);

            Vector3 facing = state == State.Combat || state == State.Retreat
                ? player.position - transform.position : direction;
            facing.y = 0f;
            if (facing.sqrMagnitude > 0.01f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation,
                    Quaternion.LookRotation(facing), 360f * Time.deltaTime);
            if (animationFeedback != null)
            {
                Vector3 velocity = motor.velocity;
                animationFeedback.Move(new Vector2(velocity.x, velocity.z).magnitude,
                    state == State.Combat || state == State.Retreat);
            }
            else if (visual != null)
            {
                Vector3 local = visual.localPosition;
                local.y = direction.sqrMagnitude > 0.01f
                    ? Mathf.Sin(Time.time * 9f) * 0.025f : 0f;
                visual.localPosition = local;
            }
        }

        private void TryFire()
        {
            if (IsSafe(player.position) || !CanSeePlayer()) return;
            if (magazine <= 0)
            {
                if (reserveAmmo <= 0 || Time.time < reloadUntil) return;
                int capacity = weapon == WeaponKind.Rifle ? 30 : 15;
                int loaded = Mathf.Min(capacity, reserveAmmo);
                magazine = loaded;
                reserveAmmo -= loaded;
                reloadUntil = Time.time + (weapon == WeaponKind.Rifle ? 1.7f : 1.2f);
                GameplayFeedback.Sound(weapon == WeaponKind.Rifle ? "ReloadRifle" : "ReloadPistol", transform.position);
                if (animationFeedback != null) animationFeedback.Reload(reloadUntil - Time.time);
                return;
            }
            if (Time.time < nextShot || Time.time < reloadUntil) return;
            magazine--;
            nextShot = Time.time + (weapon == WeaponKind.Rifle ? 0.18f : 0.55f);
            Vector3 eye = transform.position + Vector3.up * 1.45f;
            Vector3 aim = player.position + Vector3.up * 1.1f - eye;
            Vector3 direction = (aim.normalized + Random.insideUnitSphere *
                (weapon == WeaponKind.Rifle ? 0.035f : 0.055f)).normalized;
            Vector3 end = eye + direction * sightRange;
            if (Physics.Raycast(eye, direction, out RaycastHit hit, sightRange,
                ~0, QueryTriggerInteraction.Ignore))
            {
                end = hit.point;
                PrototypeInventory inventory = hit.collider.GetComponentInParent<PrototypeInventory>();
                if (inventory != null) inventory.ApplyDamage(weapon == WeaponKind.Rifle ? 9 : 12);
                GameplayFeedback.Hit(hit, inventory != null);
            }
            GameplayFeedback.Shot(weapon == WeaponKind.Pistol,
                eye + transform.right * .2f + transform.forward * .35f, direction);
            if (animationFeedback != null) animationFeedback.Fire();
            DrawTracer(eye + transform.right * 0.2f, end);
        }

        private static void DrawTracer(Vector3 start, Vector3 end)
        {
            if (tracerMaterial == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
                if (shader == null) shader = Shader.Find("Sprites/Default");
                tracerMaterial = new Material(shader);
                tracerMaterial.color = new Color(1f, 0.34f, 0.12f);
            }
            GameObject tracer = new GameObject("Enemy Shot Tracer");
            LineRenderer line = tracer.AddComponent<LineRenderer>();
            line.sharedMaterial = tracerMaterial;
            line.positionCount = 2;
            line.SetPosition(0, start);
            line.SetPosition(1, end);
            line.startWidth = 0.03f;
            line.endWidth = 0.005f;
            line.useWorldSpace = true;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            Destroy(tracer, 0.08f);
        }

        private bool IsSafe(Vector3 point)
        {
            if (safeSettlement == null) return false;
            Vector3 delta = point - safeSettlement.position;
            return delta.x * delta.x + delta.z * delta.z < safeRadius * safeRadius;
        }

        private void Die()
        {
            dead = true;
            respawnAt = Time.time + RespawnDelay;
            if (animationFeedback != null) animationFeedback.Die();
            gameObject.name = "Hostile Corpse";
            gameObject.AddComponent<HostileLoot>().Configure(
                weapon, visual, magazine, reserveAmmo, foodCount, medkitCount);
            if (motor != null) motor.enabled = false;
            if (visual != null && animationFeedback == null)
            {
                visual.localRotation = Quaternion.Euler(0f, 0f, 80f);
                visual.localPosition = Vector3.up * 0.35f;
            }
            enabled = false;
        }
    }
}
