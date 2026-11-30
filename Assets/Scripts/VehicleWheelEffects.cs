using UnityEngine;

namespace AlphaProject
{
    // Wheel particles for the Hound:
    //  - On roads / hard ground: white tyre smoke while a wheel is sliding (drift, handbrake, wheelspin, lock-up).
    //  - Off road (terrain, dirt, grass): dust kicked up while driving, thicker when sliding.
    // Added automatically by HoundV2Controller. Particles and texture are generated in code.
    [RequireComponent(typeof(Rigidbody))]
    public sealed class VehicleWheelEffects : MonoBehaviour
    {
        [Header("Slip thresholds (guessed, tune in Play mode)")]
        // Smoke only when the tyres lose grip sideways (drift / slide) or the handbrake locks the wheels.
        // Normal braking with S no longer makes smoke.
        [SerializeField, Min(0f)] private float sidewaysSlipStart = .3f;
        [SerializeField, Min(0f)] private float forwardSlipStart = .4f;
        [SerializeField, Min(0f)] private float fullSlip = 1f;

        [Header("Amounts (particles per second per wheel)")]
        [SerializeField, Min(0f)] private float smokeRate = 45f;
        [SerializeField, Min(0f)] private float dustRate = 22f;
        [SerializeField, Min(0f)] private float dustSlipRate = 30f;
        [SerializeField, Min(0f)] private float dustMinimumSpeed = 2.5f;
        [SerializeField, Min(1f)] private float dustFullSpeed = 22f;

        [Header("Colours")]
        [SerializeField] private Color smokeColor = new Color(.93f, .93f, .93f, .55f);
        [SerializeField] private Color dustColor = new Color(.56f, .46f, .33f, .5f);

        private static Texture2D puffTexture;
        private static Material puffMaterial;

        private Rigidbody body;
        private HoundV2Controller vehicle;
        private WheelCollider[] wheels;
        private float[] smokeCarry, dustCarry;
        private ParticleSystem smoke, dust;

        private void Start()
        {
            body = GetComponent<Rigidbody>();
            vehicle = GetComponent<HoundV2Controller>();
            wheels = GetComponentsInChildren<WheelCollider>(true);
            smokeCarry = new float[wheels.Length];
            dustCarry = new float[wheels.Length];
            smoke = CreateSystem("Tyre Smoke", 1.6f, 2.4f, .7f, 1.3f, 3.2f, -.04f);
            dust = CreateSystem("Wheel Dust", 1.1f, 1.8f, .6f, 1.1f, 2.6f, .05f);
        }

        private void Update()
        {
            if (body == null || wheels == null || smoke == null || dust == null) return;
            if (GameMenu.IsBlockingGameplay || Time.timeScale <= 0f || body.isKinematic) return;
            float dt = Time.deltaTime;
            Vector3 velocity = body.linearVelocity;
            float speed = velocity.magnitude;

            for (int i = 0; i < wheels.Length; i++)
            {
                WheelCollider wheel = wheels[i];
                if (wheel == null || !wheel.enabled || !wheel.GetGroundHit(out WheelHit hit) || hit.collider == null)
                {
                    smokeCarry[i] = dustCarry[i] = 0f;
                    continue;
                }
                float side = Mathf.InverseLerp(sidewaysSlipStart, fullSlip, Mathf.Abs(hit.sidewaysSlip));
                // Lengthwise slip (wheel lock-up) only counts while the handbrake is held.
                bool handbrake = vehicle != null && vehicle.IsHandbraking;
                float forward = handbrake
                    ? Mathf.InverseLerp(forwardSlipStart, fullSlip, Mathf.Abs(hit.forwardSlip)) : 0f;
                float slip = Mathf.Clamp01(Mathf.Max(side, forward));
                // No smoke while (almost) parked.
                if (speed < 2f) slip = 0f;

                Vector3 point = hit.point + hit.normal * .08f;
                if (IsOffRoad(hit.collider))
                {
                    smokeCarry[i] = 0f;
                    float move = Mathf.InverseLerp(dustMinimumSpeed, dustFullSpeed, speed);
                    float rate = dustRate * move + dustSlipRate * slip;
                    Emit(dust, ref dustCarry[i], rate * dt, point, velocity, .9f, dustColor);
                }
                else
                {
                    dustCarry[i] = 0f;
                    Emit(smoke, ref smokeCarry[i], smokeRate * slip * dt, point, velocity, .6f, smokeColor);
                }
            }
        }

        // Terrain and anything named like dirt/grass/sand counts as off road.
        // Generated spline roads, buildings and other hard colliders count as road.
        private static bool IsOffRoad(Collider collider)
        {
            if (collider.GetComponentInParent<SplineRoadNetwork>() != null) return false;
            if (collider is TerrainCollider) return true;
            string label = collider.name.ToLowerInvariant();
            if (label.Contains("road") || label.Contains("asphalt")) return false;
            return label.Contains("dirt") || label.Contains("grass") || label.Contains("sand")
                || label.Contains("mud") || label.Contains("ground") || label.Contains("field");
        }

        private static void Emit(ParticleSystem system, ref float carry, float amount, Vector3 point,
            Vector3 carVelocity, float rise, Color color)
        {
            carry += amount;
            int count = Mathf.FloorToInt(carry);
            if (count <= 0) return;
            carry -= count;
            var p = new ParticleSystem.EmitParams { applyShapeToPosition = false };
            for (int n = 0; n < count; n++)
            {
                p.position = point + Random.insideUnitSphere * .15f;
                // Puffs trail behind the car a little and drift upward.
                p.velocity = carVelocity * .12f + Vector3.up * (rise + Random.value * .5f)
                    + Random.insideUnitSphere * .35f;
                Color c = color;
                c.a *= Random.Range(.75f, 1f);
                p.startColor = c;
                system.Emit(p, 1);
            }
        }

        private ParticleSystem CreateSystem(string name, float lifeMin, float lifeMax, float sizeMin,
            float sizeMax, float growTo, float gravity)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var system = go.AddComponent<ParticleSystem>();
            system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = system.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
            main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
            main.startSpeed = 0f;
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = gravity;
            main.maxParticles = 700;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;

            var emission = system.emission;
            emission.enabled = false;
            var shape = system.shape;
            shape.enabled = false;

            var size = system.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, growTo));

            var fade = system.colorOverLifetime;
            fade.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, .12f),
                    new GradientAlphaKey(.55f, .5f), new GradientAlphaKey(0f, 1f) });
            fade.color = gradient;

            var spin = system.rotationOverLifetime;
            spin.enabled = true;
            spin.z = new ParticleSystem.MinMaxCurve(-.6f, .6f);

            var drag = system.limitVelocityOverLifetime;
            drag.enabled = true;
            drag.drag = 1.5f;

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sharedMaterial = PuffMaterial();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.sortingFudge = 5f;

            system.Play();
            return system;
        }

        private static Material PuffMaterial()
        {
            if (puffMaterial != null) return puffMaterial;
            if (puffTexture == null) puffTexture = BuildPuffTexture();
            // Sprites/Default: alpha-blended, uses particle vertex colours, renders in URP as an unlit pass.
            Shader shader = Shader.Find("Sprites/Default");
            if (shader != null)
            {
                puffMaterial = new Material(shader) { mainTexture = puffTexture };
                return puffMaterial;
            }
            shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            puffMaterial = new Material(shader);
            puffMaterial.SetTexture("_BaseMap", puffTexture);
            puffMaterial.SetFloat("_Surface", 1f);
            puffMaterial.SetFloat("_Blend", 0f);
            puffMaterial.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            puffMaterial.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            puffMaterial.SetFloat("_ZWrite", 0f);
            puffMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            puffMaterial.SetOverrideTag("RenderType", "Transparent");
            puffMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return puffMaterial;
        }

        // Soft round puff with a little noise so it reads as smoke rather than a disc.
        private static Texture2D BuildPuffTexture()
        {
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                name = "WheelPuff"
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (x + .5f) / size * 2f - 1f, v = (y + .5f) / size * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                float noise = Mathf.PerlinNoise(x * .11f, y * .11f) * .5f + Mathf.PerlinNoise(x * .27f + 9f, y * .27f) * .5f;
                float a = Mathf.Clamp01(1f - r);
                a = a * a * (3f - 2f * a) * Mathf.Lerp(.65f, 1f, noise);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }
    }
}
