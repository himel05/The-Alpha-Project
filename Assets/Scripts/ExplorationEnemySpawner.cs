using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Splines;
using UnityEngine.SceneManagement;

namespace AlphaProject
{
    public sealed class ExplorationEnemySpawner : MonoBehaviour
    {
        [Header("Scene landmarks")]
        [SerializeField] private Transform explorationRuins;
        [SerializeField] private SplineContainer road;
        [SerializeField] private Transform mainSettlement;
        [SerializeField] private FirstPersonController player;

        [Header("Assets")]
        [SerializeField] private GameObject[] heistCharacters;
        [SerializeField] private GameObject rifleModel;
        [SerializeField] private GameObject pistolModel;

        [Header("Encounters")]
        [SerializeField, Min(1)] private int minimumRuinEnemies = 5;
        [SerializeField, Min(1)] private int maximumRuinEnemies = 7;
        [SerializeField, Range(0f, 1f)] private float roadsideEncounterChance = 0.15f;
        [SerializeField, Min(1f)] private float settlementExclusionRadius = 180f;

        private readonly List<Vector3> spawnedPositions = new List<Vector3>();
        private float nextRespawnCheck;

        private void Update()
        {
            if (GameMenu.IsBlockingGameplay || Time.time < nextRespawnCheck) return;
            nextRespawnCheck = Time.time + 1f;
            foreach (HostileNpc enemy in GetComponentsInChildren<HostileNpc>())
            {
                if (!enemy.IsDead || enemy.RespawnRemaining > 0f) continue;
                // Replace the old corpse and its loot together, preserving this encounter's slot.
                enemy.gameObject.SetActive(false);
                Spawn(enemy.SpawnPosition, enemy.EquippedWeapon, enemy.RoadsideEncounter, enemy.AppearanceIndex);
                Destroy(enemy.gameObject);
            }
        }

        public void ConfigureScene(Transform ruins, SplineContainer roadSpline,
            Transform settlement, FirstPersonController playerController)
        {
            explorationRuins = ruins;
            road = roadSpline;
            mainSettlement = settlement;
            player = playerController;
        }

        private void Start()
        {
            if (GameplayFeedback.Library != null && GameplayFeedback.Library.hostileCharacters != null
                && GameplayFeedback.Library.hostileCharacters.Length > 0)
                heistCharacters = GameplayFeedback.Library.hostileCharacters;
            if (player == null || explorationRuins == null || mainSettlement == null ||
                heistCharacters == null || heistCharacters.Length == 0)
            {
                Debug.LogError("Exploration enemy spawner is missing a scene landmark or HEIST model.", this);
                return;
            }

            int ruinCount = Random.Range(minimumRuinEnemies, maximumRuinEnemies + 1);
            SpawnRuins(ruinCount);
            if (road != null && Random.value < roadsideEncounterChance)
                SpawnRoadsideTrio();
        }

        private void SpawnRuins(int requested)
        {
            Renderer[] renderers = explorationRuins.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                Debug.LogWarning("Exploration ruins have no renderer bounds for enemy spawning.", this);
                return;
            }
            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);

            int spawned = 0;
            int attempts = 0;
            while (spawned < requested && attempts++ < 400)
            {
                Vector3 candidate = new Vector3(
                    Random.Range(bounds.min.x, bounds.max.x), bounds.center.y,
                    Random.Range(bounds.min.z, bounds.max.z));
                if (!TryGroundPosition(candidate, 7f, out Vector3 point)) continue;
                Spawn(point, spawned < 2 ? HostileNpc.WeaponKind.Rifle : HostileNpc.WeaponKind.Pistol,
                    false);
                spawned++;
            }
            if (spawned < requested)
                Debug.LogWarning($"Only {spawned}/{requested} ruin enemies found valid ground.", this);
        }

        private void SpawnRoadsideTrio()
        {
            if (road.Splines.Count == 0) return;
            for (int attempt = 0; attempt < 100; attempt++)
            {
                Spline spline = road.Splines[Random.Range(0, road.Splines.Count)];
                if (spline.Count < 2) continue;
                float t = Random.Range(0.08f, 0.92f);
                Vector3 center = road.transform.TransformPoint((Vector3)spline.EvaluatePosition(t));
                Vector3 tangent = road.transform.TransformDirection((Vector3)spline.EvaluateTangent(t));
                tangent.y = 0f;
                if (tangent.sqrMagnitude < 0.01f) continue;
                Vector3 across = Vector3.Cross(Vector3.up, tangent.normalized);
                Vector3[] points = new Vector3[3];
                bool valid = true;
                for (int i = 0; i < 3; i++)
                {
                    Vector3 candidate = center + tangent.normalized * ((i - 1) * 3.2f)
                        + across * (i == 1 ? 1.5f : -1.5f);
                    if (!TryGroundPosition(candidate, 2f, out points[i]))
                    {
                        valid = false;
                        break;
                    }
                }
                if (!valid) continue;
                for (int i = 0; i < 3; i++)
                    Spawn(points[i], HostileNpc.WeaponKind.Pistol, true);
                return;
            }
            Debug.LogWarning("Roadside encounter was rolled but no safe road position was found.", this);
        }

        private bool TryGroundPosition(Vector3 candidate, float minimumSeparation, out Vector3 point)
        {
            point = default;
            if (IsNearSettlement(candidate)) return false;
            foreach (Vector3 placed in spawnedPositions)
            {
                Vector3 delta = placed - candidate;
                if (delta.x * delta.x + delta.z * delta.z <
                    minimumSeparation * minimumSeparation) return false;
            }

            RaycastHit[] hits = Physics.RaycastAll(candidate + Vector3.up * 120f,
                Vector3.down, 300f, ~0, QueryTriggerInteraction.Ignore);
            bool found = false;
            float highest = float.NegativeInfinity;
            foreach (RaycastHit hit in hits)
            {
                if (hit.normal.y < 0.7f || hit.point.y < -30f || hit.point.y <= highest)
                    continue;
                highest = hit.point.y;
                point = hit.point + Vector3.up * 0.08f;
                found = true;
            }
            if (!found || IsNearSettlement(point)) return false;
            return !Physics.CheckCapsule(point + Vector3.up * 0.48f,
                point + Vector3.up * 1.5f, 0.32f, ~0, QueryTriggerInteraction.Ignore);
        }

        private bool IsNearSettlement(Vector3 point)
        {
            Vector3 delta = point - mainSettlement.position;
            return delta.x * delta.x + delta.z * delta.z <
                settlementExclusionRadius * settlementExclusionRadius;
        }

        public void RestoreEnemies(HostileNpc.SaveState[] states)
        {
            foreach (var enemy in GetComponentsInChildren<HostileNpc>(true))
            { enemy.gameObject.SetActive(false); Destroy(enemy.gameObject); }
            spawnedPositions.Clear();
            foreach (var state in states)
                Spawn(state.position, state.weapon, false, state.appearance).RestoreState(state);
        }

        private HostileNpc Spawn(Vector3 position, HostileNpc.WeaponKind kind, bool roadside, int appearance = -1)
        {
            GameObject npc = new GameObject(roadside ? "Roadside Hostile" : "Ruin Hostile");
            npc.transform.position = position;
            npc.transform.rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
            npc.transform.SetParent(transform, true);
            CharacterController controller = npc.AddComponent<CharacterController>();
            controller.height = 1.8f;
            controller.radius = 0.32f;
            controller.center = Vector3.up * 0.9f;
            controller.stepOffset = 0.3f;

            int modelIndex = appearance < 0 ? Random.Range(0, heistCharacters.Length)
                : Mathf.Clamp(appearance, 0, heistCharacters.Length - 1);
            GameObject character = Instantiate(heistCharacters[modelIndex],
                npc.transform);
            character.name = "HEIST Character";
            character.transform.localPosition = Vector3.zero;
            character.transform.localRotation = Quaternion.identity;
            foreach (Collider collider in character.GetComponentsInChildren<Collider>(true))
                collider.enabled = false;

            GameObject equipped = kind == HostileNpc.WeaponKind.Rifle ? rifleModel : pistolModel;
            if (equipped != null)
            {
                GameObject model = Instantiate(equipped, character.transform);
                model.name = "Equipped Weapon";
                model.transform.localPosition = kind == HostileNpc.WeaponKind.Rifle
                    ? new Vector3(0.22f, 1.12f, 0.32f) : new Vector3(0.24f, 1.05f, 0.28f);
                model.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
                model.transform.localScale = Vector3.one * 0.7f;
                foreach (Collider collider in model.GetComponentsInChildren<Collider>(true))
                    collider.enabled = false;
            }

            HostileNpc hostile = npc.AddComponent<HostileNpc>();
            hostile.AppearanceIndex = modelIndex;
            hostile.RoadsideEncounter = roadside;
            hostile.Configure(player.transform, mainSettlement,
                character.transform, kind, kind == HostileNpc.WeaponKind.Rifle ? 60 : 30,
                roadside ? 2 : 1, roadside ? 2 : 1, settlementExclusionRadius);
            if (!spawnedPositions.Contains(position)) spawnedPositions.Add(position);
            return hostile;
        }
    }

    public static class ExplorationEnemyBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != "ExplorationBlockout") return;
            GameObject prefab = Resources.Load<GameObject>("ExplorationEnemySpawner");
            GameObject map = GameObject.Find("Exploration Map");
            GameObject road = GameObject.Find("Spline");
            GameObject settlement = GameObject.Find("main settlement");
            GameObject player = GameObject.Find("Player");
            if (prefab == null || map == null || road == null ||
                settlement == null || player == null)
            {
                Debug.LogError("Exploration enemy setup is missing its prefab or scene landmarks.");
                return;
            }
            Transform ruins = map.transform.Find("03 Ruins");
            SplineContainer roadSpline = road.GetComponent<SplineContainer>();
            FirstPersonController controller = player.GetComponent<FirstPersonController>();
            if (ruins == null || roadSpline == null || controller == null)
            {
                Debug.LogError("Exploration enemy setup could not find ruins, road spline, or player controller.");
                return;
            }
            GameObject spawned = Object.Instantiate(prefab);
            spawned.name = "Exploration Enemies";
            SceneManager.MoveGameObjectToScene(spawned, scene);
            spawned.GetComponent<ExplorationEnemySpawner>().ConfigureScene(
                ruins, roadSpline, settlement.transform, controller);
        }
    }
}
