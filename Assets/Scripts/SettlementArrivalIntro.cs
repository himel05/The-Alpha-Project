using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Splines;

namespace AlphaProject
{
    // New Game opening: the player drives the Hound up the road into the main settlement while a
    // cinematic camera follows the car. On arrival the player steps out and the quest tracker
    // (top right) points at the settlement keeper. Started by GameMenu on New Game only, so
    // loading a save never replays it. Space / Enter skips. No scene edits needed: the route is
    // read from the road splines at runtime.
    [DefaultExecutionOrder(500)] // camera runs after the vehicle follow camera
    public sealed class SettlementArrivalIntro : MonoBehaviour
    {
        // ---- Tunables (chosen for this first version; change freely) ----
        private const string SettlementName = "main settlement";
        private const float ApproachDistance = 260f;   // metres of road driven before arriving
        private const float StopShort = 6f;             // stop this far before the road point nearest the settlement
        private const float CruiseSpeed = 13f;          // m/s (~47 km/h)
        private const float StopDecel = 2.6f;           // m/s^2 used to ease into the stop
        private const float ArrivalHold = 3.2f;         // seconds the arrival title stays before control returns
        private const float CinematicFov = 52f;
        private const float MaxRoadGap = 220f;          // farther than this from any road -> straight-line fallback

        public static bool IsPlaying { get; private set; }
        public static SettlementArrivalIntro Instance { get; private set; }
        // Seconds since the player got control back (for the tracker's "new quest" flash).
        public static float ArrivedAt { get; private set; } = -100f;

        private enum Phase { Driving, Arrived, Done }

        private HoundV2Controller vehicle;
        private HoundV2DriverSeat seat;
        private FirstPersonController player;
        private Camera cam;
        private HoundV2FollowCamera followCamera;
        private Rigidbody body;

        private readonly List<Vector3> path = new List<Vector3>();
        private readonly List<float> distances = new List<float>();
        private float pathLength;
        private Vector3 settlementPoint;
        private int pathCursor;
        private float clearance = .5f;

        private Phase phase;
        private float startTime;
        private float phaseTime;
        private float slowSince = -1f;
        private float timeLimit;
        private float originalFov;
        private Vector3 camVelocity;
        private Vector3 shotOneAnchor;
        private float fade = 1f;          // 1 = black
        private float bars;               // letterbox 0..1
        private bool skipping;
        private float skipFadeStart;
        private GUIStyle titleStyle, subStyle, hintStyle;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            IsPlaying = false;
            Instance = null;
            ArrivedAt = -100f;
        }

        // Called by GameMenu right after a New Game starts. Returns false (and does nothing)
        // if the car, the road or the settlement marker cannot be found.
        public static bool Begin(FirstPersonController player, HoundV2Controller vehicle, HoundV2DriverSeat seat)
        {
            if (Instance != null || player == null || vehicle == null || seat == null) return false;
            GameObject host = new GameObject("Settlement Arrival Intro");
            SettlementArrivalIntro intro = host.AddComponent<SettlementArrivalIntro>();
            if (intro.Setup(player, vehicle, seat)) return true;
            Destroy(host);
            return false;
        }

        private bool Setup(FirstPersonController driver, HoundV2Controller car, HoundV2DriverSeat driverSeat)
        {
            player = driver;
            vehicle = car;
            seat = driverSeat;
            body = vehicle.GetComponent<Rigidbody>();
            GameObject settlement = GameObject.Find(SettlementName);
            if (settlement == null || body == null)
            {
                Debug.LogWarning("Settlement intro skipped: '" + SettlementName + "' or the vehicle Rigidbody is missing.");
                return false;
            }
            settlementPoint = settlement.transform.position;
            if (!BuildRoute()) return false;

            // Park the car at the start of the route, wheels on the road, pointing along it.
            clearance = GroundClearance();
            Vector3 start = path[0];
            Vector3 ahead = PointAt(12f) - start;
            ahead.y = 0f;
            Quaternion facing = Quaternion.LookRotation(ahead.sqrMagnitude > .01f ? ahead.normalized : Vector3.forward);
            Vector3 position = start + Vector3.up * (clearance + .35f);
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.position = position;
            body.rotation = facing;
            vehicle.transform.SetPositionAndRotation(position, facing);
            Physics.SyncTransforms();

            seat.RestoreDriving(true);
            vehicle.InputEnabled = false;
            vehicle.SetAutopilot(true);

            cam = Camera.main;
            if (cam == null) cam = player.GetComponentInChildren<Camera>(true);
            followCamera = cam != null ? cam.GetComponent<HoundV2FollowCamera>() : null;
            if (followCamera != null) followCamera.enabled = false;
            if (cam != null)
            {
                originalFov = cam.fieldOfView;
                cam.fieldOfView = CinematicFov;
            }

            // Opening shot: low on the roadside a little way up the road, watching the car come in.
            Vector3 anchorBase = PointAt(55f);
            Vector3 roadDir = (PointAt(60f) - PointAt(50f)).normalized;
            Vector3 side = Vector3.Cross(Vector3.up, roadDir).normalized;
            shotOneAnchor = anchorBase + side * 9f + Vector3.up * 2.2f;
            shotOneAnchor.y = Mathf.Max(shotOneAnchor.y, GroundY(shotOneAnchor, anchorBase.y) + 1.6f);
            if (cam != null)
            {
                cam.transform.position = shotOneAnchor;
                cam.transform.rotation = Quaternion.LookRotation(vehicle.transform.position - shotOneAnchor);
            }

            timeLimit = pathLength / 6f + 14f;
            startTime = Time.time;
            phase = Phase.Driving;
            IsPlaying = true;
            Instance = this;
            return true;
        }

        // ------------------------------------------------------------------ route

        // Finds the road sample closest to the settlement and walks back along that road.
        private bool BuildRoute()
        {
            var bestSamples = new List<Vector3>();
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
                        Vector3 d = samples[i] - settlementPoint;
                        d.y = 0f;
                        float sq = d.sqrMagnitude;
                        if (sq < bestDistance) { bestDistance = sq; bestIndex = i; bestSamples = samples; }
                    }
                }
            }

            path.Clear();
            if (bestIndex >= 0 && Mathf.Sqrt(bestDistance) <= MaxRoadGap)
            {
                // Walk the longer way out from the nearest point, then reverse so the car drives in.
                float forwardRoom = LengthBetween(bestSamples, bestIndex, bestSamples.Count - 1);
                float backRoom = LengthBetween(bestSamples, 0, bestIndex);
                int step = forwardRoom >= backRoom ? 1 : -1;
                var outward = new List<Vector3> { bestSamples[bestIndex] };
                float walked = 0f;
                for (int i = bestIndex + step; i >= 0 && i < bestSamples.Count && walked < ApproachDistance; i += step)
                {
                    walked += Vector3.Distance(bestSamples[i], bestSamples[i - step]);
                    outward.Add(bestSamples[i]);
                }
                outward.Reverse();
                path.AddRange(outward);
            }
            if (path.Count < 2 || Vector3.Distance(path[0], path[path.Count - 1]) < 40f)
            {
                // No usable road: come in on a straight line from the south-west.
                Vector3 dir = new Vector3(-.7f, 0f, -.7f).normalized;
                path.Clear();
                for (float d = ApproachDistance; d >= 25f; d -= 5f) path.Add(settlementPoint + dir * d);
                Debug.LogWarning("Settlement intro: no road near the settlement, using a straight approach.");
            }

            // Drop every point onto the road / terrain surface.
            for (int i = 0; i < path.Count; i++)
                path[i] = new Vector3(path[i].x, GroundY(path[i], path[i].y), path[i].z);

            // Stop a few metres short of the end.
            distances.Clear();
            pathLength = 0f;
            distances.Add(0f);
            for (int i = 1; i < path.Count; i++)
            {
                pathLength += Vector3.Distance(path[i - 1], path[i]);
                distances.Add(pathLength);
            }
            pathLength = Mathf.Max(10f, pathLength - StopShort);
            return path.Count >= 2;
        }

        private static List<Vector3> SampleSpline(Spline spline, Transform owner)
        {
            // Rough length first, then about one sample every 2 m.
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

        // Distance along the path of the point closest to the car (searches forward only).
        private float Progress(Vector3 position)
        {
            float best = float.PositiveInfinity;
            float result = distances[Mathf.Min(pathCursor, distances.Count - 1)];
            int end = Mathf.Min(path.Count - 1, pathCursor + 30);
            for (int i = Mathf.Max(1, pathCursor); i <= end; i++)
            {
                Vector3 a = path[i - 1], b = path[i];
                Vector3 ab = b - a; ab.y = 0f;
                Vector3 ap = position - a; ap.y = 0f;
                float t = ab.sqrMagnitude > .0001f ? Mathf.Clamp01(Vector3.Dot(ap, ab) / ab.sqrMagnitude) : 0f;
                Vector3 closest = a + ab * t;
                Vector3 offset = position - closest; offset.y = 0f;
                float sq = offset.sqrMagnitude;
                if (sq < best)
                {
                    best = sq;
                    result = distances[i - 1] + (distances[i] - distances[i - 1]) * t;
                    pathCursor = i - 1;
                }
            }
            return result;
        }

        private float GroundClearance()
        {
            // How high the car's pivot sits above the ground where it was parked.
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

        // Height of the road surface or terrain under a point. Only terrain and the generated road
        // mesh count, so tree trunks, roofs and props are ignored. (Road splines can sit below the
        // mesh, which is draped over the terrain, so the spline height itself is not trusted.)
        private float GroundY(Vector3 point, float fallback)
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

        // ------------------------------------------------------------------ driving

        private void Update()
        {
            if (GameMenu.IsBlockingGameplay || Time.timeScale <= 0f) return;
            if (phase == Phase.Done)
            {
                fade = Mathf.MoveTowards(fade, 0f, Time.deltaTime * 2f);
                bars = Mathf.MoveTowards(bars, 0f, Time.deltaTime * 1.5f);
                return;
            }
            float elapsed = Time.time - startTime;
            fade = skipping ? Mathf.Clamp01((Time.time - skipFadeStart) / .45f)
                : Mathf.Clamp01(1f - (elapsed - .2f) / 1.4f);
            bars = Mathf.MoveTowards(bars, 1f, Time.deltaTime * 1.5f);

            Keyboard keyboard = Keyboard.current;
            if (!skipping && elapsed > .6f && keyboard != null
                && (keyboard.spaceKey.wasPressedThisFrame || keyboard.enterKey.wasPressedThisFrame
                    || keyboard.numpadEnterKey.wasPressedThisFrame))
            {
                skipping = true;
                skipFadeStart = Time.time;
            }
            if (skipping && Time.time - skipFadeStart >= .45f)
            {
                skipping = false;
                SnapToArrival();
                Finish();
                fade = 1f;
                bars = 0f;
                return;
            }

            if (phase == Phase.Arrived && Time.time - phaseTime >= ArrivalHold) Finish();
        }

        private void FixedUpdate()
        {
            if (!IsPlaying || phase != Phase.Driving || GameMenu.IsBlockingGameplay) return;
            float s = Progress(body.position);
            float remaining = pathLength - s;
            float speed = Vector3.Dot(body.linearVelocity, vehicle.transform.forward);

            // Target speed: cruise, ease into the stop, slow for bends.
            float target = Mathf.Min(CruiseSpeed, Mathf.Sqrt(2f * StopDecel * Mathf.Max(0f, remaining - 1f)));
            Vector3 d0 = PointAt(s + 4f) - PointAt(s);
            Vector3 d1 = PointAt(s + 26f) - PointAt(s + 22f);
            d0.y = d1.y = 0f;
            float bend = d0.sqrMagnitude > .01f && d1.sqrMagnitude > .01f ? Vector3.Angle(d0, d1) : 0f;
            target = Mathf.Min(target, Mathf.Lerp(CruiseSpeed, 6f, Mathf.InverseLerp(15f, 60f, bend)));
            if (Time.time - startTime < 1.2f) target = Mathf.Min(target, 4f); // roll away gently

            // Pure pursuit steering toward a point further down the road.
            float lookAhead = Mathf.Clamp(6f + Mathf.Abs(speed) * .6f, 7f, 16f);
            Vector3 aim = vehicle.transform.InverseTransformPoint(PointAt(s + lookAhead));
            float alpha = Mathf.Atan2(aim.x, Mathf.Max(.1f, aim.z));
            float steerDegrees = Mathf.Atan2(2f * 2.8f * Mathf.Sin(alpha), lookAhead) * Mathf.Rad2Deg;
            float steer = Mathf.Clamp(steerDegrees / 22f, -1f, 1f);

            bool brake = speed > target + 2f || remaining <= .5f;
            float throttle = brake ? 0f : Mathf.Clamp01((target - speed) * .45f + .15f * (target > .5f ? 1f : 0f));
            vehicle.DriveAutopilot(throttle, steer, brake);

            float elapsed = Time.time - startTime;
            if (Mathf.Abs(speed) < .8f && elapsed > 3f && remaining > 3f)
            {
                if (slowSince < 0f) slowSince = Time.time;
            }
            else slowSince = -1f;
            bool stuck = slowSince > 0f && Time.time - slowSince > 3f;
            bool flipped = vehicle.transform.up.y < .3f;
            Vector3 lateral = body.position - PointAt(s); lateral.y = 0f;
            bool lost = lateral.magnitude > 14f;
            if (stuck || flipped || lost || elapsed > timeLimit)
            {
                Debug.LogWarning("Settlement intro: autopilot gave up (" + (stuck ? "stuck" : flipped ? "flipped"
                    : lost ? "off route" : "timeout") + "), placing the car at the settlement.");
                SnapToArrival();
                return;
            }

            if (remaining <= .8f || (remaining < 4f && Mathf.Abs(speed) < .4f))
            {
                vehicle.DriveAutopilot(0f, 0f, true);
                phase = Phase.Arrived;
                phaseTime = Time.time;
            }
        }

        private void SnapToArrival()
        {
            Vector3 end = PointAt(pathLength);
            Vector3 dir = end - PointAt(pathLength - 6f);
            dir.y = 0f;
            Quaternion facing = Quaternion.LookRotation(dir.sqrMagnitude > .01f ? dir.normalized : vehicle.transform.forward);
            Vector3 position = end + Vector3.up * (clearance + .25f);
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.position = position;
            body.rotation = facing;
            vehicle.transform.SetPositionAndRotation(position, facing);
            Physics.SyncTransforms();
            vehicle.DriveAutopilot(0f, 0f, true);
            pathCursor = Mathf.Max(0, path.Count - 2);
            camVelocity = Vector3.zero;
            if (cam != null) cam.transform.position = ArrivalCameraPosition();
            if (phase == Phase.Driving) { phase = Phase.Arrived; phaseTime = Time.time; }
        }

        // Hands the car back and puts the player on foot beside it, facing the settlement.
        private void Finish()
        {
            if (phase == Phase.Done) return;
            phase = Phase.Done;
            vehicle.DriveAutopilot(0f, 0f, true);
            vehicle.SetAutopilot(false);
            if (cam != null) cam.fieldOfView = originalFov;
            if (cam != null)
            {
                // Exit uses the current camera angle as the player's view, so look at the settlement.
                Vector3 look = settlementPoint - vehicle.transform.position;
                look.y = 0f;
                if (look.sqrMagnitude > .01f) cam.transform.rotation = Quaternion.LookRotation(look.normalized);
            }
            seat.RestoreDriving(false);
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            IsPlaying = false;
            ArrivedAt = Time.time;
            QuestTrackerHud.AnnounceNewQuest();
            if (GameMenu.Instance != null) GameMenu.Instance.SaveGame();
            Destroy(gameObject, 1.2f); // keeps drawing the fade-out for a moment
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (IsPlaying)
            {
                IsPlaying = false;
                if (vehicle != null) vehicle.SetAutopilot(false);
                if (cam != null && originalFov > 1f) cam.fieldOfView = originalFov;
            }
        }

        // ------------------------------------------------------------------ camera

        private void LateUpdate()
        {
            if (!IsPlaying || cam == null || GameMenu.IsBlockingGameplay || Time.timeScale <= 0f) return;
            Transform car = vehicle.transform;
            Vector3 carPos = car.position;
            Vector3 fwd = car.forward; fwd.y = 0f;
            fwd = fwd.sqrMagnitude > .01f ? fwd.normalized : Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            float elapsed = Time.time - startTime;
            float remaining = pathLength - Progress(body.position);

            Vector3 chasePos = carPos - fwd * 9.5f + Vector3.up * 3.4f + right * 1.6f;
            Vector3 chaseLook = carPos + fwd * 9f + Vector3.up * 1.2f;

            Vector3 desiredPos;
            Vector3 desiredLook;
            float smooth;
            if (phase == Phase.Driving && elapsed < 6.5f)
            {
                // Shot 1: roadside camera panning with the car, then drifting into the chase.
                float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(4.5f, 6.5f, elapsed));
                desiredPos = Vector3.Lerp(shotOneAnchor, chasePos, blend);
                desiredLook = Vector3.Lerp(carPos + Vector3.up * 1.1f, chaseLook, blend);
                smooth = Mathf.Lerp(.05f, .45f, blend);
            }
            else if (phase == Phase.Driving && remaining > 75f)
            {
                // Shot 2: chase camera with a gentle sway.
                float sway = Mathf.Sin(elapsed * .35f) * 1.4f;
                desiredPos = chasePos + right * sway;
                desiredLook = chaseLook;
                smooth = .4f;
            }
            else
            {
                // Shot 3: crane up behind the car so the settlement opens up ahead.
                float rise = phase == Phase.Driving ? Mathf.InverseLerp(75f, 10f, remaining) : 1f;
                rise = Mathf.SmoothStep(0f, 1f, rise);
                desiredPos = Vector3.Lerp(chasePos, ArrivalCameraPosition(), rise);
                Vector3 settlementLook = Vector3.Lerp(carPos, settlementPoint, .55f) + Vector3.up * 2f;
                desiredLook = Vector3.Lerp(chaseLook, settlementLook, rise);
                smooth = .7f;
            }

            // Keep the camera above the ground and out of walls between it and the car.
            desiredPos.y = Mathf.Max(desiredPos.y, GroundY(desiredPos, desiredPos.y - 50f) + 1.2f);
            Vector3 pivot = carPos + Vector3.up * 1.5f;
            Vector3 toCam = desiredPos - pivot;
            if (Physics.SphereCast(pivot, .3f, toCam.normalized, out RaycastHit hit, toCam.magnitude,
                ~(1 << 2), QueryTriggerInteraction.Ignore) && !hit.collider.transform.IsChildOf(car))
                desiredPos = pivot + toCam.normalized * Mathf.Max(1.5f, hit.distance - .3f);

            cam.transform.position = smooth <= .06f ? desiredPos
                : Vector3.SmoothDamp(cam.transform.position, desiredPos, ref camVelocity, smooth);
            Quaternion look = Quaternion.LookRotation(desiredLook - cam.transform.position);
            cam.transform.rotation = Quaternion.Slerp(cam.transform.rotation, look, 1f - Mathf.Exp(-6f * Time.deltaTime));
        }

        private Vector3 ArrivalCameraPosition()
        {
            Transform car = vehicle.transform;
            Vector3 fwd = car.forward; fwd.y = 0f;
            fwd = fwd.sqrMagnitude > .01f ? fwd.normalized : Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            return car.position - fwd * 11f + right * 4.5f + Vector3.up * 7.5f;
        }

        // ------------------------------------------------------------------ overlay

        private void OnGUI()
        {
            if (Instance != this || GameMenu.IsBlockingGameplay) return;
            GUI.depth = -500;
            EnsureStyles();
            Color previous = GUI.color;
            float h = Screen.height, w = Screen.width;

            // Letterbox bars.
            float barHeight = h * .1f * Mathf.SmoothStep(0f, 1f, bars);
            if (barHeight > .5f)
            {
                GUI.color = Color.black;
                GUI.DrawTexture(new Rect(0, 0, w, barHeight), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(0, h - barHeight, w, barHeight), Texture2D.whiteTexture);
            }

            if (phase != Phase.Done)
            {
                float elapsed = Time.time - startTime;
                // Opening caption, lower left inside the frame.
                float a = Mathf.Clamp01((elapsed - 1.2f) / .8f) * Mathf.Clamp01((7.5f - elapsed) / 1f);
                if (a > 0f && phase == Phase.Driving)
                {
                    float x = w * .07f, y = h - barHeight - h * .2f;
                    Shadowed(new Rect(x, y, w * .6f, h * .03f), GameLanguage.T("2100년대  ·  충돌 이후 50년",
                        "THE 2100s  ·  50 YEARS AFTER THE IMPACTS"), subStyle, new Color(1f, .7f, .18f, a));
                    Shadowed(new Rect(x, y + h * .035f, w * .7f, h * .07f), GameLanguage.T("메인 정착지로 가는 길",
                        "The Road to the Main Settlement"), titleStyle, new Color(.92f, .95f, .95f, a));
                }

                // Arrival title, centred.
                if (phase == Phase.Arrived)
                {
                    float t = Time.time - phaseTime;
                    float b = Mathf.Clamp01(t / .6f) * Mathf.Clamp01((ArrivalHold - t) / .5f);
                    float lineW = w * .22f * Mathf.Clamp01(t / .8f);
                    GUI.color = new Color(.28f, .93f, 1f, .9f * b);
                    GUI.DrawTexture(new Rect((w - lineW) * .5f, h * .44f, lineW, 2f), Texture2D.whiteTexture);
                    Shadowed(new Rect(0, h * .36f, w, h * .075f), GameLanguage.T("메인 정착지", "MAIN SETTLEMENT"),
                        new GUIStyle(titleStyle) { alignment = TextAnchor.MiddleCenter }, new Color(.95f, .97f, .97f, b));
                    Shadowed(new Rect(0, h * .45f, w, h * .035f), GameLanguage.T("안전 구역  ·  재건 중", "SAFE ZONE  ·  REBUILDING"),
                        new GUIStyle(subStyle) { alignment = TextAnchor.MiddleCenter }, new Color(.36f, 1f, .48f, b));
                }

                if (!skipping && elapsed > .6f)
                    Shadowed(new Rect(w * .5f, h - barHeight * .5f - h * .015f, w * .45f, h * .03f),
                        GameLanguage.T("[Space] 건너뛰기", "[Space] Skip"), hintStyle, new Color(.75f, .8f, .8f, .8f));
            }

            if (fade > .001f)
            {
                GUI.color = new Color(0f, 0f, 0f, fade);
                GUI.DrawTexture(new Rect(0, 0, w, h), Texture2D.whiteTexture);
            }
            GUI.color = previous;
        }

        private static void Shadowed(Rect rect, string content, GUIStyle style, Color color)
        {
            GUI.color = new Color(0f, 0f, 0f, color.a * .7f);
            GUI.Label(new Rect(rect.x + 2f, rect.y + 2f, rect.width, rect.height), content, style);
            GUI.color = color;
            GUI.Label(rect, content, style);
        }

        private void EnsureStyles()
        {
            if (titleStyle != null) return;
            // Default skin font keeps Hangul working (same choice as CyberHud's text style).
            titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 20f), 18, 72),
                fontStyle = FontStyle.Bold, clipping = TextClipping.Overflow, wordWrap = false,
                alignment = TextAnchor.UpperLeft
            };
            titleStyle.normal.textColor = Color.white;
            subStyle = new GUIStyle(titleStyle) { fontSize = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 46f), 11, 32) };
            hintStyle = new GUIStyle(subStyle)
            {
                fontSize = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 60f), 10, 24),
                fontStyle = FontStyle.Normal, alignment = TextAnchor.MiddleRight
            };
            hintStyle.padding = new RectOffset(0, Mathf.RoundToInt(Screen.width * .04f), 0, 0);
        }
    }
}
