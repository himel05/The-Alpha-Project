using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlphaProject
{
    [Serializable]
    public sealed class AllyNpcSaveState
    {
        public QuestGiverNpc.Stage questStage;
        public bool companionRecruited;
        public bool companionWaiting;
        public Vector3 companionPosition;
    }

    // Spawns the quest giver and the SWAT companion when the open-world scene loads,
    // the same way ExplorationEnemyBootstrap spawns hostiles (no scene edits needed).
    public static class AllyNpcBootstrap
    {
        public const string SceneName = "ExplorationBlockout";
        public const string QuestGiverSpawnName = "Quest Giver Spawn";
        public const string CompanionSpawnName = "SWAT Companion Spawn";

        // In the open world the pistol comes from the quest giver instead of the starting loadout.
        public static bool PlayerStartsUnarmed(string sceneName) => sceneName == SceneName;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != SceneName) return;
            AllyNpcSettings settings = Resources.Load<AllyNpcSettings>("AllyNpcSettings");
            GameObject playerObject = GameObject.Find("Player");
            FirstPersonController player = playerObject != null ? playerObject.GetComponent<FirstPersonController>() : null;
            if (settings == null || player == null)
            {
                Debug.LogError("Ally NPC setup needs Resources/AllyNpcSettings and the Player object.");
                return;
            }

            GameObject giverModel = settings.questGiverCharacter;
            if (giverModel == null && GameplayFeedback.Library != null
                && GameplayFeedback.Library.hostileCharacters != null
                && GameplayFeedback.Library.hostileCharacters.Length > 0)
                giverModel = GameplayFeedback.Library.hostileCharacters[0];
            Vector3 giverFacing = Vector3.zero;
            bool giverPlaced = GameObject.Find(QuestGiverSpawnName) == null
                && FindDoorFront(settings, out Vector3 giverPoint, out giverFacing)
                || FindSpawn(QuestGiverSpawnName, settings.questGiverAnchor,
                    settings.questGiverOffset, false, out giverPoint);
            if (giverModel != null && giverPlaced)
            {
                Vector3 lookAt = giverFacing.sqrMagnitude > .01f ? giverPoint + giverFacing : player.transform.position;
                GameObject giver = CreateBody("Quest Giver", giverModel, null,
                    null, giverPoint, lookAt, out Transform visual);
                SceneManager.MoveGameObjectToScene(giver, scene);
                giver.AddComponent<QuestGiverNpc>().Configure(settings, player, visual);
            }
            else Debug.LogWarning("Quest giver was not spawned: missing model or '" + settings.questGiverAnchor + "'.");

            if (settings.companionCharacter != null && FindSpawn(CompanionSpawnName, settings.companionAnchor,
                settings.companionOffset, true, out Vector3 companionPoint))
            {
                GameObject companion = CreateBody("SWAT Companion",
                    settings.companionCharacter, settings.companionAvatar, settings.companionWeapon,
                    companionPoint, companionPoint + Vector3.forward, out Transform visual);
                SceneManager.MoveGameObjectToScene(companion, scene);
                companion.AddComponent<AllyCompanion>().Configure(settings, player, visual);
            }
            else Debug.LogWarning("SWAT companion was not spawned: missing model or '" + settings.companionAnchor + "'.");
        }

        public static AllyNpcSaveState Capture()
        {
            var state = new AllyNpcSaveState();
            QuestGiverNpc giver = UnityEngine.Object.FindAnyObjectByType<QuestGiverNpc>();
            if (giver != null) state.questStage = giver.CurrentStage;
            AllyCompanion companion = UnityEngine.Object.FindAnyObjectByType<AllyCompanion>();
            if (companion != null)
            {
                state.companionRecruited = companion.IsRecruited;
                state.companionWaiting = companion.IsWaiting;
                state.companionPosition = companion.transform.position;
            }
            return state;
        }

        public static void Restore(AllyNpcSaveState state)
        {
            if (state == null) return; // saves made before the allies existed
            QuestGiverNpc giver = UnityEngine.Object.FindAnyObjectByType<QuestGiverNpc>();
            if (giver != null) giver.RestoreStage(state.questStage);
            AllyCompanion companion = UnityEngine.Object.FindAnyObjectByType<AllyCompanion>();
            if (companion != null)
                companion.RestoreState(state.companionRecruited, state.companionWaiting, state.companionPosition);
        }

        // Stands the quest giver a few metres outside the anchor building's door, facing out.
        private static bool FindDoorFront(AllyNpcSettings settings, out Vector3 point, out Vector3 outward)
        {
            point = default;
            outward = Vector3.zero;
            GameObject building = GameObject.Find(settings.questGiverAnchor);
            if (building == null || string.IsNullOrEmpty(settings.questGiverDoor)) return false;
            Transform door = null;
            Vector3 centre = Vector3.zero;
            int count = 0;
            foreach (Transform child in building.transform)
            {
                centre += child.position;
                count++;
                if (door == null && child.name == settings.questGiverDoor) door = child;
            }
            if (door == null || count == 0) return false;
            centre /= count;

            // The door faces along the wall's thin axis. Measure the wall mesh in the wall's own space.
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            foreach (MeshFilter filter in door.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                Bounds b = filter.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = b.center + Vector3.Scale(b.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 local = door.InverseTransformPoint(filter.transform.TransformPoint(corner));
                    min = Vector3.Min(min, local);
                    max = Vector3.Max(max, local);
                }
            }
            Vector3 size = max - min;
            Vector3 normal = float.IsFinite(size.x) && size.x < size.z ? door.right : door.forward;
            normal.y = 0f;
            normal.Normalize();
            Vector3 away = door.position - centre;
            away.y = 0f;
            outward = Vector3.Dot(normal, away) >= 0f ? normal : -normal;

            // Measure from the middle of the door wall, not its pivot.
            Vector3 doorCentre = float.IsFinite(size.x) ? door.TransformPoint((min + max) * .5f) : door.position;
            doorCentre.y = door.position.y;
            Vector3 front = doorCentre + outward * settings.questGiverDoorDistance + settings.questGiverOffset;
            return TryGround(front, out point, door.position.y);
        }

        // Override object first, then the named area. Area markers in this scene keep their
        // real centre on their first child (e.g. "out side house/area (1)").
        private static bool FindSpawn(string overrideName, string anchorName, Vector3 offset,
            bool useFirstChild, out Vector3 point)
        {
            point = default;
            GameObject marker = GameObject.Find(overrideName);
            Vector3 centre;
            if (marker != null) centre = marker.transform.position;
            else
            {
                marker = GameObject.Find(anchorName);
                if (marker == null) return false;
                centre = useFirstChild && marker.transform.childCount > 0
                    ? marker.transform.GetChild(0).position : marker.transform.position;
                centre += offset;
            }
            return TryGround(centre, out point);
        }

        // Searches outward in rings for free, walkable ground. Uses the lowest walkable hit so
        // the NPC lands on the terrain and not on a roof.
        // preferredHeight: pick the walkable surface nearest to this height (e.g. the door's floor).
        public static bool TryGround(Vector3 centre, out Vector3 point, float preferredHeight = float.NaN)
        {
            for (int ring = 0; ring <= 8; ring++)
            {
                int steps = ring == 0 ? 1 : 8 + ring * 2;
                for (int i = 0; i < steps; i++)
                {
                    float angle = i * Mathf.PI * 2f / steps;
                    Vector3 candidate = centre + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * ring * .75f;
                    if (GroundAt(candidate, out point, preferredHeight) && !Physics.CheckCapsule(point + Vector3.up * .5f,
                        point + Vector3.up * 1.5f, .32f, ~(1 << 2), QueryTriggerInteraction.Ignore))
                        return true;
                }
            }
            return GroundAt(centre, out point, preferredHeight);
        }

        // Without a preferred height it uses the lowest walkable hit, so NPCs land on terrain, not roofs.
        private static bool GroundAt(Vector3 candidate, out Vector3 point, float preferredHeight)
        {
            point = candidate;
            RaycastHit[] hits = Physics.RaycastAll(candidate + Vector3.up * 150f, Vector3.down, 400f,
                ~(1 << 2), QueryTriggerInteraction.Ignore);
            bool found = false;
            float lowest = float.PositiveInfinity;
            foreach (RaycastHit hit in hits)
            {
                if (hit.normal.y < .7f || hit.point.y < -30f) continue;
                if (hit.collider.GetComponentInParent<CharacterController>() != null) continue;
                float score = float.IsNaN(preferredHeight) ? hit.point.y : Mathf.Abs(hit.point.y - preferredHeight);
                if (score >= lowest) continue;
                lowest = score;
                point = hit.point + Vector3.up * .08f;
                found = true;
            }
            return found;
        }

        private static GameObject CreateBody(string name, GameObject model, Avatar avatar, GameObject weapon,
            Vector3 position, Vector3 lookAt, out Transform visual)
        {
            GameObject npc = new GameObject(name);
            Vector3 facing = lookAt - position;
            facing.y = 0f;
            npc.transform.SetPositionAndRotation(position,
                facing.sqrMagnitude > .01f ? Quaternion.LookRotation(facing) : Quaternion.identity);
            CharacterController controller = npc.AddComponent<CharacterController>();
            controller.height = 1.8f;
            controller.radius = .32f;
            controller.center = Vector3.up * .9f;
            controller.stepOffset = .3f;

            GameObject character = UnityEngine.Object.Instantiate(model, npc.transform);
            character.name = "Character";
            character.transform.localPosition = Vector3.zero;
            character.transform.localRotation = Quaternion.identity;
            foreach (Collider collider in character.GetComponentsInChildren<Collider>(true))
                collider.enabled = false;
            if (avatar != null && character.GetComponentInChildren<Animator>() == null)
            {
                Animator animator = character.AddComponent<Animator>();
                animator.avatar = avatar;
            }

            if (weapon != null)
            {
                // Same hold position the hostile rifle uses (ExplorationEnemySpawner).
                GameObject gun = UnityEngine.Object.Instantiate(weapon, character.transform);
                gun.name = "Equipped Weapon";
                gun.transform.localPosition = new Vector3(.22f, 1.12f, .32f);
                gun.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
                gun.transform.localScale = Vector3.one * .7f;
                foreach (Collider collider in gun.GetComponentsInChildren<Collider>(true))
                    collider.enabled = false;
            }
            visual = character.transform;
            return npc;
        }
    }
}
