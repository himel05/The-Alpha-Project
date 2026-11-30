using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace AlphaProject
{
    // Fixed menu diorama. Only the vehicle's equipment is read from gameplay.
    public sealed class HoundMenuPreview : System.IDisposable
    {
        private const int MenuLayer = 30;
        private GameObject studio;
        private readonly List<Camera> cameras = new();
        private readonly List<AudioListener> listeners = new();
        private readonly List<Material> materials = new();
        private bool oldFog;
        private AmbientMode oldAmbientMode;
        private Color oldAmbient;
        public bool IsVisible => studio != null;

        public void Show(HoundV3Customization source, HoundV3Customization.EquipmentState equipment)
        {
            Dispose();
            foreach (Camera camera in Object.FindObjectsByType<Camera>())
                if (camera.enabled) { cameras.Add(camera); camera.enabled = false; }
            foreach (AudioListener listener in Object.FindObjectsByType<AudioListener>())
                if (listener.enabled) { listeners.Add(listener); listener.enabled = false; }
            oldFog = RenderSettings.fog;
            oldAmbientMode = RenderSettings.ambientMode;
            oldAmbient = RenderSettings.ambientLight;
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.42f, .44f, .46f);
            studio = new GameObject("Hound Menu Diorama");
            studio.transform.position = new Vector3(0f, -10000f, 0f);
            BuildLandscape();
            BuildVehicle(source, equipment);
            BuildCamera();
            AddLight("Late sun", new Vector3(35f, -45f, 0f), new Color(1f, .78f, .56f), 1.7f);
            AddLight("Sky fill", new Vector3(65f, 145f, 0f), new Color(.54f, .68f, .82f), .65f);
        }

        private Material MakeMaterial(string name, Color color, float smoothness = 0f)
        {
            var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            material.name = name;
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", smoothness);
            materials.Add(material);
            return material;
        }

        private GameObject Box(string name, Vector3 position, Vector3 size, Material material)
        {
            GameObject obj = GameObject.CreatePrimitive(PrimitiveType.Cube);
            obj.name = name;
            obj.layer = MenuLayer;
            obj.transform.SetParent(studio.transform, false);
            obj.transform.localPosition = position;
            obj.transform.localScale = size;
            obj.GetComponent<Collider>().enabled = false;
            obj.GetComponent<Renderer>().sharedMaterial = material;
            return obj;
        }

        private void BuildLandscape()
        {
            var dirt = MakeMaterial("Weathered earth", new Color(.35f, .31f, .25f));
            var darkDirt = MakeMaterial("Dry soil", new Color(.23f, .23f, .20f));
            var road = MakeMaterial("Broken asphalt", new Color(.15f, .17f, .17f));
            var crack = MakeMaterial("Road cracks", new Color(.095f, .10f, .10f));
            var concrete = MakeMaterial("Ruined concrete", new Color(.33f, .34f, .32f));
            var concreteDark = MakeMaterial("Ruin shadow", new Color(.17f, .18f, .18f));
            var rust = MakeMaterial("Rust", new Color(.44f, .23f, .13f));
            var wood = MakeMaterial("Dead timber", new Color(.20f, .15f, .12f));
            Box("Dusty ground", new Vector3(0, -.24f, 0), new Vector3(180, .36f, 180), dirt);
            Box("Road shoulder", new Vector3(0, -.049f, -1), new Vector3(180, .025f, 13), darkDirt);
            Box("Worn road", new Vector3(0, -.023f, -3.5f), new Vector3(180, .025f, 7), road);
            for (int i = -4; i <= 4; i++)
            {
                Box("Road seam", new Vector3(i * 12, -.006f, -3.5f), new Vector3(.035f, .005f, 7), crack);
                Box("Broken curb", new Vector3(i * 12, .055f, -7.3f), new Vector3(11.7f, .18f, .28f), concrete);
            }
            var random = new System.Random(8819);
            for (int i = 0; i < 42; i++)
            {
                float x = (float)(random.NextDouble() * 110 - 55);
                float z = (float)(random.NextDouble() * 45 - 13);
                if (z > -10 && z < 7 && x > -8 && x < 11) continue;
                float size = .25f + (float)random.NextDouble() * 1.1f;
                GameObject stone = Box("Scattered rubble", new Vector3(x, .02f, z),
                    new Vector3(size, size * .35f, size * .7f), i % 3 == 0 ? concrete : darkDirt);
                stone.transform.localEulerAngles = new Vector3(0, random.Next(0, 180), 0);
            }
            BuildRuin(new Vector3(-13, 0, -17), concrete, concreteDark, rust);
            BuildRuin(new Vector3(18, 0, -22), concrete, concreteDark, rust);
            BuildRuin(new Vector3(-29, 0, -30), concrete, concreteDark, rust);
            for (int i = 0; i < 13; i++)
            {
                float x = i * 7f - 44f;
                float z = -28f - (i % 3) * 5f;
                MakeDeadTree(new Vector3(x, 0, z), 2.4f + (i % 4) * .8f, wood);
            }
        }

        private void BuildRuin(Vector3 at, Material wall, Material shadow, Material rust)
        {
            Box("Abandoned wall", at + new Vector3(0, 2.2f, 0), new Vector3(9, 4.4f, .45f), wall);
            Box("Broken upper ledge", at + new Vector3(-1.6f, 4.6f, -.05f), new Vector3(5.8f, .28f, .65f), wall);
            Box("Dark doorway", at + new Vector3(2.1f, 1.2f, -.26f), new Vector3(1.6f, 2.4f, .05f), shadow);
            Box("Empty window", at + new Vector3(-1.8f, 2.75f, -.26f), new Vector3(1.6f, 1.4f, .05f), shadow);
            Box("Rusty beam", at + new Vector3(3.8f, 4.2f, -.25f), new Vector3(.16f, .85f, .2f), rust);
        }

        private void MakeDeadTree(Vector3 position, float height, Material wood)
        {
            Box("Dead tree trunk", position + Vector3.up * height * .5f,
                new Vector3(.22f, height, .22f), wood);
            for (int i = 0; i < 3; i++)
            {
                GameObject branch = Box("Bare branch", position + Vector3.up * (height * (.55f + i * .12f)),
                    new Vector3(.12f, height * .48f, .12f), wood);
                branch.transform.localEulerAngles = new Vector3(i % 2 == 0 ? 34 : -38, i * 63, 48 + i * 18);
            }
        }

        private void BuildVehicle(HoundV3Customization source, HoundV3Customization.EquipmentState equipment)
        {
            var model = new GameObject("Hound Preview Geometry") { layer = MenuLayer };
            model.transform.SetParent(studio.transform, false);
            var original = source.CaptureState();
            try { source.RestoreState(equipment); Copy(source.transform, model.transform, true); }
            finally { source.RestoreState(original); }
            Renderer[] meshes = model.GetComponentsInChildren<Renderer>();
            Bounds bounds = meshes[0].bounds;
            foreach (Renderer mesh in meshes) bounds.Encapsulate(mesh.bounds);
            model.transform.localPosition = new Vector3(3f - bounds.center.x, .02f - (bounds.min.y - studio.transform.position.y),
                1.3f - bounds.center.z);
            model.transform.localRotation = Quaternion.Euler(0, -18f, 0);
        }

        private static void Copy(Transform source, Transform parent, bool root = false)
        {
            var obj = new GameObject(source.name) { layer = MenuLayer };
            obj.transform.SetParent(parent, false);
            obj.transform.localPosition = root ? Vector3.zero : source.localPosition;
            obj.transform.localRotation = root ? Quaternion.identity : source.localRotation;
            obj.transform.localScale = source.localScale;
            var filter = source.GetComponent<MeshFilter>();
            var renderer = source.GetComponent<MeshRenderer>();
            if (filter != null && renderer != null && renderer.enabled)
            {
                obj.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                obj.AddComponent<MeshRenderer>().sharedMaterials = renderer.sharedMaterials;
            }
            foreach (Transform child in source)
                if (child.gameObject.activeSelf) Copy(child, obj.transform);
        }

        private void BuildCamera()
        {
            var obj = new GameObject("Menu Camera");
            obj.transform.SetParent(studio.transform, false);
            Camera camera = obj.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.36f, .49f, .57f);
            camera.cullingMask = 1 << MenuLayer;
            camera.fieldOfView = 43f;
            camera.nearClipPlane = .1f;
            camera.farClipPlane = 130f;
            camera.transform.localPosition = new Vector3(10f, 1.35f, 12f);
            camera.transform.LookAt(studio.transform.TransformPoint(new Vector3(6f, 1.55f, -4f)));
            var data = obj.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = false;
            data.volumeLayerMask = 0;
            obj.AddComponent<AudioListener>();
        }

        private void AddLight(string name, Vector3 angles, Color color, float intensity)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(studio.transform, false);
            obj.transform.localEulerAngles = angles;
            Light light = obj.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = color;
            light.intensity = intensity;
            light.cullingMask = 1 << MenuLayer;
            light.shadows = LightShadows.Soft;
        }

        public void Dispose()
        {
            if (studio == null) return;
            studio.SetActive(false);
            Object.Destroy(studio);
            foreach (Material material in materials) if (material != null) Object.Destroy(material);
            materials.Clear();
            foreach (Camera camera in cameras) if (camera != null) camera.enabled = true;
            foreach (AudioListener listener in listeners) if (listener != null) listener.enabled = true;
            cameras.Clear();
            listeners.Clear();
            RenderSettings.fog = oldFog;
            RenderSettings.ambientMode = oldAmbientMode;
            RenderSettings.ambientLight = oldAmbient;
            studio = null;
        }
    }
}
