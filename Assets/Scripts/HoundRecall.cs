using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;

namespace AlphaProject
{
    // Press T on foot to call the Hound. The car is moved to a spot well away from the player
    // (on the road nearest the player when there is one), then drives itself over using the same
    // autopilot as the New Game opening and parks a few metres away. If it gets stuck, flips or
    // takes too long it is placed next to the player instead. Short cooldown after each call.
    // Created at runtime in any scene that has a HoundV2DriverSeat, so no scene edits are needed.
    public sealed class HoundRecall : MonoBehaviour
    {
        // ---- Tunables (first-pass values, change freely) ----
        private const float SummonDistance = 110f;      // metres of road the car drives in from
        private const float OffRoadDistance = 80f;      // straight-line start distance when no road is near
        private const float MaxRoadGap = 45f;           // player farther than this from a road -> off-road approach
        private const float AlreadyNearDistance = 25f;  // closer than this: no call needed
        private const float FinalApproachDistance = 30f;// switch to heading straight for the player
        private const float StopDistance = 7f;          // parks this far from the player
        private const float CruiseSpeed = 14f;          // m/s on the road (~50 km/h)
        private const float FinalSpeed = 7f;            // m/s cap for the last stretch
        private const float StopDecel = 3f;             // m/s^2 easing into the stop
        private const float Cooldown = 15f;             // seconds after the car arrives
        private const float HintDistance = 60f;         // show the "[T] call vehicle" hint past this

        public static HoundRecall Instance { get; private set; }
        public static bool IsRecalling => Instance != null && Instance.recalling;

        private HoundV2Controller vehicle;
        private HoundV2DriverSeat seat;
        private FirstPersonController player;
        private Rigidbody body;

        private readonly List<Vector3> path = new List<Vector3>();
        private readonly List<float> distances = new List<float>();
        private float pathLength;
        private int pathCursor;
        private float clearance = .5f;

        private bool recalling;
        private bool finalApproach;
        private bool arrivedHold;
        private float holdUntil;
        private float startTime;
        private float timeLimit;
        private float slowSince = -1f;
        private float cooldownUntil;
        private string message = "";
        private float messageUntil;
        private GUIStyle hintStyle, statusStyle, markerStyle;
        private float styleScale = -1f;

        // ------------------------------------------------------------------ bootstrap

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Instance = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (Instance != null) return;
            if (FindFirstObjectByType<HoundV2DriverSeat>() == null) return;
            new GameObject("Hound Recall").AddComponent<HoundRecall>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            if (recalling) StopRecall(false);
            Instance = null;
        }

        private bool FindParts()
        {
            if (seat == null) seat = FindFirstObjectByType<HoundV2DriverSeat>();
            if (seat == null) return false;
            if (vehicle == null) vehicle = seat.GetComponent<HoundV2Controller>();
            if (body == null && vehicle != null) body = vehicle.GetComponent<Rigidbody>();
            if (player == null) player = FindFirstObjectByType<FirstPersonController>();
            return vehicle != null && body != null && player != null;
        }

        // ------------------------------------------------------------------ input / state

        private void Update()
        {
            if (!FindParts()) return;

            // Someone else took the car: the opening drive owns the autopilot, the driver owns the wheel.
            if (recalling && (SettlementArrivalIntro.IsPlaying || seat.IsDriving || seat.InGarage || body.isKinematic))
            {
                StopRecall(!SettlementArrivalIntro.IsPlaying);
                return;
            }

            if (recalling && arrivedHold && Time.time >= holdUntil) FinishRecall();

            if (GameMenu.IsBlockingGameplay || SettlementArrivalIntro.IsPlaying || Time.timeScale <= 0f) return;
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.tKey.wasPressedThisFrame) return;
            if (player.BuildingMode) return;
            TryRecall();
        }

        private void TryRecall()
        {
            if (seat.IsDriving || seat.InGarage) return;
            if (recalling)
            {
                Say(GameLanguage.T("하운드가 오는 중입니다", "The Hound is on its way"));
                return;
            }
            if (Time.time < cooldownUntil)
            {
                Say(GameLanguage.T("차량 호출 대기 중 · " + Mathf.CeilToInt(cooldownUntil - Time.time) + "초",
                    "Vehicle call recharging · " + Mathf.CeilToInt(cooldownUntil - Time.time) + "s"));
                return;
            }
            if (body.isKinematic) return;
            if (Flat(vehicle.transform.position - player.transform.position).magnitude < AlreadyNearDistance)
            {
                Say(GameLanguage.T("하운드가 이미 근처에 있습니다", "The Hound is already nearby"));
                return;
            }

            clearance = GroundClearance();
            if (!BuildRoute())
            {
                Say(GameLanguage.T("차량을 부를 수 있는 길이 없습니다", "No way for the Hound to reach you"));
                return;
            }

            // Move the car to the start of the route, wheels on the ground, facing along it.
            Vector3 start = path[0];
            Vector3 ahead = Flat(PointAt(10f) - start);
            Quaternion facing = Quaternion.LookRotation(ahead.sqrMagnitude > .01f ? ahead.normalized : Vector3.forward);
            Place(start, facing);

            pathCursor = 0;
            finalApproach = false;
            arrivedHold = false;
            slowSince = -1f;
            startTime = Time.time;
            timeLimit = pathLength / 5f + 25f;
            recalling = true;
            vehicle.InputEnabled = false;
            vehicle.SetAutopilot(true);
            body.WakeUp();
            Say(GameLanguage.T("하운드 호출 · 플레이어 위치로 이동 중", "Hound called · driving to you"));
        }

        // userTookOver: the player got in (or the garage took it) mid-way, so control goes back at once.
        private void StopRecall(bool releaseAutopilot)
        {
            recalling = false;
            arrivedHold = false;
            if (releaseAutopilot && vehicle != null)
            {
                vehicle.DriveAutopilot(0f, 0f, false);
                vehicle.SetAutopilot(false);
                if (seat != null && seat.IsDriving && !seat.InGarage) vehicle.InputEnabled = true;
            }
            cooldownUntil = Time.time + Cooldown;
        }

        private void FinishRecall()
        {
            vehicle.DriveAutopilot(0f, 0f, true);
            vehicle.SetAutopilot(false);
            recalling = false;
            arrivedHold = false;
            cooldownUntil = Time.time + Cooldown;
            Say(GameLanguage.T("하운드 도착 · F로 탑승", "Hound arrived · press F to get in"));
        }

        private void Say(string text)
        {
            message = text;
            messageUntil = Time.time + 2.8f;
        }

        // ------------------------------------------------------------------ route

        private bool BuildRoute()
        {
            path.Clear();
            Vector3 target = player.transform.position;

            // Road sample nearest the player.
            List<Vector3> bestSamples = null;
            int bestIndex = -1;
            float bestDistance = float.PositiveInfinity;
            foreach (SplineRoadNetwork network in FindObjectsByType<SplineRoadNetwork>())
            {
                SplineContainer container = network.GetComponent<SplineContainer>();
                if (container == null) continue;
                foreach (Spline spline in container.Splines)
                {
                    if (spline == null || spline.Count < 2) continue;
                    List<Vector3> samples = SampleSpline(spline, container.transform);
                    for (int i = 0; i < samples.Count; i++)
                    {
                        float sq = Flat(samples[i] - target).sqrMagnitude;
                        if (sq < bestDistance) { bestDistance = sq; bestIndex = i; bestSamples = samples; }
                    }
                }
            }

            if (bestSamples != null && Mathf.Sqrt(bestDistance) <= MaxRoadGap)
            {
                // Walk out along the road on the side with more room, then reverse so the car drives in.
                float forwardRoom = LengthBetween(bestSamples, bestIndex, bestSamples.Count - 1);
                float backRoom = LengthBetween(bestSamples, 0, bestIndex);
                int step = forwardRoom >= backRoom ? 1 : -1;
                var outward = new List<Vector3> { bestSamples[bestIndex] };
                float walked = 0f;
                for (int i = bestIndex + step; i >= 0 && i < bestSamples.Count && walked < SummonDistance; i += step)
                {
                    walked += Vector3.Distance(bestSamples[i], bestSamples[i - step]);
                    outward.Add(bestSamples[i]);
                }
                outward.Reverse();
                path.AddRange(outward);
            }

            if (path.Count < 2 || Flat(path[0] - target).magnitude < 45f)
            {
                // No usable road: come in on a straight line from the side the car was parked on.
                path.Clear();
                Vector3 dir = Flat(vehicle.transform.position - target);
                if (dir.sqrMagnitude < 1f) dir = -Flat(player.transform.forward);
                dir = dir.sqrMagnitude > .01f ? dir.normalized : Vector3.back;
                for (float d = OffRoadDistance; d >= StopDistance + 2f; d -= 5f) path.Add(target + dir * d);
            }

            for (int i = 0; i < path.Count; i++)
                path[i] = new Vector3(path[i].x, GroundY(path[i], path[i].y), path[i].z);

            distances.Clear();
            distances.Add(0f);
            pathLength = 0f;
            for (int i = 1; i < path.Count; i++)
            {
                pathLength += Vector3.Distance(path[i - 1], path[i]);
                distances.Add(pathLength);
            }
            return path.Count >= 2 && pathLength > 5f;
        }

        private static List<Vector3> SampleSpline(Spline spline, Transform owner)
        {
            float rough = 0f;
            Vector3 previous = owner.TransformPoint((Vector3)spline.EvaluatePosition(0f));
            for (int i = 1; i <= 64; i++)
            {
                Vector3 p = owner.TransformPoint((Vector3)spline.EvaluatePosition(i / 64f));
                rough += Vector3.Distance(previous, p);
                previous = p;
            }
            int count = Mathf.Clamp(Mathf.CeilToInt(rough / 2f), 8, 4000);
            var samples = new List<Vector3>(count + 1);
            for (int i = 0; i <= count; i++)
                samples.Add(owner.TransformPoint((Vector3)spline.EvaluatePosition(i / (float)count)));
            return samples;
        }

        private static float LengthBetween(List<Vector3> samples, int from, int to)
        {
            float length = 0f;
            for (int i = from + 1; i <= to; i++) length += Vector3.Distance(samples[i - 1], samples[i]);
            return length;
        }

        private Vector3 PointAt(float distance)
        {
            distance = Mathf.Clamp(distance, 0f, distances[distances.Count - 1]);
            for (int i = 1; i < path.Count; i++)
            {
                if (distances[i] < distance) continue;
                float span = distances[i] - distances[i - 1];
                float t = span > .001f ? (distance - distances[i - 1]) / span : 0f;
                return Vector3.Lerp(path[i - 1], path[i], t);
            }
            return path[path.Count - 1];
        }

        private float Progress(Vector3 position)
        {
            float best = float.PositiveInfinity;
            float result = distances[Mathf.Min(pathCursor, distances.Count - 1)];
            int end = Mathf.Min(path.Count - 1, pathCursor + 30);
            for (int i = Mathf.Max(1, pathCursor); i <= end; i++)
            {
                Vector3 a = path[i - 1];
                Vector3 ab = Flat(path[i] - a);
                Vector3 ap = Flat(position - a);
                float t = ab.sqrMagnitude > .0001f ? Mathf.Clamp01(Vector3.Dot(ap, ab) / ab.sqrMagnitude) : 0f;
                float sq = (ap - ab * t).sqrMagnitude;
                if (sq < best)
                {
                    best = sq;
                    result = distances[i - 1] + (distances[i] - distances[i - 1]) * t;
                    pathCursor = i - 1;
                }
            }
            return result;
        }

        // ------------------------------------------------------------------ driving

        private void FixedUpdate()
        {
            if (!recalling || arrivedHold || vehicle == null || player == null) return;
            if (GameMenu.IsBlockingGameplay) return;

            Vector3 toPlayer = Flat(player.transform.position - body.position);
            float playerDistance = toPlayer.magnitude;
            float speed = Vector3.Dot(body.linearVelocity, vehicle.transform.forward);
            float s = Progress(body.position);
            if (!finalApproach && (playerDistance < FinalApproachDistance || s >= pathLength - 2f))
                finalApproach = true;

            float target, steer;
            if (finalApproach)
            {
                // Head straight for wherever the player is now and ease to a stop short of them.
                target = Mathf.Min(FinalSpeed, Mathf.Sqrt(2f * StopDecel * Mathf.Max(0f, playerDistance - StopDistance)));
                steer = PursuitSteer(player.transform.position, Mathf.Max(4f, playerDistance), speed);
                Vector3 local = vehicle.transform.InverseTransformPoint(player.transform.position);
                bool behind = local.z < 0f && playerDistance < 15f;
                if (playerDistance <= StopDistance || behind || (playerDistance < StopDistance + 3f && Mathf.Abs(speed) < .4f))
                {
                    Arrive();
                    return;
                }
            }
            else
            {
                target = CruiseSpeed;
                Vector3 d0 = Flat(PointAt(s + 4f) - PointAt(s));
                Vector3 d1 = Flat(PointAt(s + 26f) - PointAt(s + 22f));
                float bend = d0.sqrMagnitude > .01f && d1.sqrMagnitude > .01f ? Vector3.Angle(d0, d1) : 0f;
                target = Mathf.Min(target, Mathf.Lerp(CruiseSpeed, 6f, Mathf.InverseLerp(15f, 60f, bend)));
                float lookAhead = Mathf.Clamp(6f + Mathf.Abs(speed) * .6f, 7f, 16f);
                steer = PursuitSteer(PointAt(s + lookAhead), lookAhead, speed);
            }
            if (Time.time - startTime < 1f) target = Mathf.Min(target, 4f); // roll away gently

            bool brake = speed > target + 2f;
            float throttle = brake ? 0f : Mathf.Clamp01((target - speed) * .45f + (target > .5f ? .15f : 0f));
            vehicle.DriveAutopilot(throttle, steer, brake);

            // Give up and place the car beside the player if something goes wrong.
            float elapsed = Time.time - startTime;
            if (Mathf.Abs(speed) < .8f && elapsed > 3f) { if (slowSince < 0f) slowSince = Time.time; }
            else slowSince = -1f;
            bool stuck = slowSince > 0f && Time.time - slowSince > 3f;
            bool flipped = vehicle.transform.up.y < .3f;
            bool lost = !finalApproach && Flat(body.position - PointAt(s)).magnitude > 14f;
            if (stuck || flipped || lost || elapsed > timeLimit)
            {
                Debug.Log("Hound recall: " + (stuck ? "stuck" : flipped ? "flipped" : lost ? "off route" : "timeout")
                    + ", placing the car next to the player.");
                PlaceNearPlayer();
                Arrive();
            }
        }

        private float PursuitSteer(Vector3 aimPoint, float lookAhead, float speed)
        {
            Vector3 aim = vehicle.transform.InverseTransformPoint(aimPoint);
            float alpha = Mathf.Atan2(aim.x, Mathf.Max(.1f, aim.z));
            if (aim.z < 0f) alpha = Mathf.Sign(aim.x) * Mathf.PI * .5f; // full lock to turn around
            float steerDegrees = Mathf.Atan2(2f * 2.8f * Mathf.Sin(alpha), lookAhead) * Mathf.Rad2Deg;
            return Mathf.Clamp(steerDegrees / 22f, -1f, 1f);
        }

        private void Arrive()
        {
            vehicle.DriveAutopilot(0f, 0f, true);
            arrivedHold = true;
            holdUntil = Time.time + 1f; // hold the brakes a moment so it settles, then hand back
        }

        // ------------------------------------------------------------------ placement

        private void Place(Vector3 groundPoint, Quaternion facing)
        {
            Vector3 position = groundPoint + Vector3.up * (clearance + .35f);
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.position = position;
            body.rotation = facing;
            vehicle.transform.SetPositionAndRotation(position, facing);
            Physics.SyncTransforms();
        }

        // Tries spots around the player (sides first, then behind/in front) and takes the first clear one.
        private void PlaceNearPlayer()
        {
            Transform p = player.transform;
            Vector3 right = Flat(p.right).normalized, forward = Flat(p.forward).normalized;
            Vector3[] offsets = { right * 6f, -right * 6f, -forward * 7f, forward * 8f, right * 9f, -right * 9f };
            Quaternion facing = Quaternion.LookRotation(forward.sqrMagnitude > .01f ? forward : Vector3.forward);
            Vector3 chosen = p.position + offsets[0];
            foreach (Vector3 offset in offsets)
            {
                Vector3 candidate = p.position + offset;
                candidate.y = GroundY(candidate, p.position.y);
                Vector3 centre = candidate + Vector3.up * 1.4f;
                if (!Physics.CheckBox(centre, new Vector3(1.4f, .9f, 2.6f), facing, ~(1 << 2), QueryTriggerInteraction.Ignore)
                    || OnlyHitsSelf(centre, facing))
                {
                    chosen = candidate;
                    break;
                }
            }
            chosen.y = GroundY(chosen, p.position.y);
            Place(chosen, facing);
        }

        private bool OnlyHitsSelf(Vector3 centre, Quaternion facing)
        {
            foreach (Collider hit in Physics.OverlapBox(centre, new Vector3(1.4f, .9f, 2.6f), facing, ~(1 << 2),
                QueryTriggerInteraction.Ignore))
                if (!hit.transform.IsChildOf(vehicle.transform)) return false;
            return true;
        }

        private float GroundClearance()
        {
            Vector3 origin = vehicle.transform.position;
            float nearest = float.PositiveInfinity;
            float result = .5f;
            foreach (RaycastHit hit in Physics.RaycastAll(origin + Vector3.up * 3f, Vector3.down, 30f,
                ~(1 << 2), QueryTriggerInteraction.Ignore))
            {
                if (hit.collider.transform.IsChildOf(vehicle.transform) || hit.distance >= nearest) continue;
                nearest = hit.distance;
                result = Mathf.Clamp(origin.y - hit.point.y, 0f, 3f);
            }
            return result;
        }

        // Terrain or road mesh height under a point (props, roofs and trees ignored).
        private static float GroundY(Vector3 point, float fallback)
        {
            float best = float.NegativeInfinity;
            foreach (RaycastHit hit in Physics.RaycastAll(point + Vector3.up * 600f, Vector3.down, 1400f,
                ~(1 << 2), QueryTriggerInteraction.Ignore))
            {
                bool ground = hit.collider is TerrainCollider
                    || hit.collider.GetComponentInParent<SplineRoadNetwork>() != null;
                if (ground && hit.point.y > best) best = hit.point.y;
            }
            return float.IsNegativeInfinity(best) ? fallback : best;
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        // ------------------------------------------------------------------ HUD

        private void OnGUI()
        {
            if (GameMenu.IsBlockingGameplay || SettlementArrivalIntro.IsPlaying) return;
            if (!FindParts() || seat.IsDriving || seat.InGarage) return;
            EnsureStyles();
            float scale = Mathf.Min(Screen.width / 1920f, Screen.height / 1080f) * GameMenu.HudScale;
            float width = 520f * scale;
            float x = (Screen.width - width) * .5f;
            float y = Screen.height - 150f * scale;

            float carDistance = Flat(vehicle.transform.position - player.transform.position).magnitude;
            string status = null;
            if (Time.time < messageUntil) status = message;
            else if (recalling) status = GameLanguage.T("하운드 접근 중 · ", "Hound approaching · ") + carDistance.ToString("0") + "m";
            if (status != null)
                GUI.Label(new Rect(x, y, width, 30f * scale), status, statusStyle);
            else if (!recalling && carDistance > HintDistance && !player.BuildingMode)
            {
                string hint = Time.time < cooldownUntil
                    ? GameLanguage.T("[T] 차량 호출 · ", "[T] Call vehicle · ") + Mathf.CeilToInt(cooldownUntil - Time.time)
                        + GameLanguage.T("초", "s")
                    : GameLanguage.T("[T] 차량 호출", "[T] Call vehicle");
                GUI.Label(new Rect(x, y + 4f * scale, width, 24f * scale), hint, hintStyle);
            }

            // Marker over the car while it is on its way.
            if (recalling)
            {
                Camera cam = Camera.main;
                if (cam == null) return;
                Vector3 screen = cam.WorldToScreenPoint(vehicle.transform.position + Vector3.up * 2.6f);
                if (screen.z <= 0f) return;
                float mx = screen.x, my = Screen.height - screen.y;
                GUI.Label(new Rect(mx - 80f * scale, my - 30f * scale, 160f * scale, 28f * scale),
                    "HOUND " + carDistance.ToString("0") + "m", markerStyle);
            }
        }

        private void EnsureStyles()
        {
            if (statusStyle != null && Mathf.Approximately(styleScale, GameMenu.HudScale)) return;
            styleScale = GameMenu.HudScale;
            float scale = Mathf.Min(Screen.width / 1920f, Screen.height / 1080f) * GameMenu.HudScale;
            Color amber = new Color(1f, .72f, .28f, 1f);
            statusStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.LowerCenter, fontStyle = FontStyle.Bold,
                fontSize = Mathf.Max(12, Mathf.RoundToInt(22f * scale)), clipping = TextClipping.Overflow
            };
            statusStyle.normal.textColor = amber;
            hintStyle = new GUIStyle(statusStyle) { fontStyle = FontStyle.Normal, fontSize = Mathf.Max(10, Mathf.RoundToInt(17f * scale)) };
            hintStyle.normal.textColor = new Color(.85f, .85f, .8f, .65f);
            markerStyle = new GUIStyle(statusStyle) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.Max(10, Mathf.RoundToInt(16f * scale)) };
        }
    }
}
