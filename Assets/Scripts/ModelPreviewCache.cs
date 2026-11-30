using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace AlphaProject
{
    // Copies geometry only: previewing a prefab must never run its gameplay scripts.
    public sealed class ModelPreviewCache : IDisposable
    {
        private const int PreviewLayer = 31;
        private readonly Dictionary<int, RenderTexture> textures = new Dictionary<int, RenderTexture>();
        private readonly Dictionary<int, (GameObject source, Material material)> pending =
            new Dictionary<int, (GameObject, Material)>();
        private GameObject studio;
        private Camera camera;

        public Texture Get(int key, GameObject source, Material material = null)
        {
            if (textures.TryGetValue(key, out RenderTexture cached)) return cached;
            pending[key] = (source, material);
            return null;
        }

        // URP must be invoked before frame rendering, never recursively inside OnGUI.
        public void RenderPending()
        {
            for (int i = 0; i < 2 && pending.Count > 0; i++)
            {
                int key;
                (GameObject source, Material material) request;
                using (var iterator = pending.GetEnumerator())
                {
                    iterator.MoveNext();
                    key = iterator.Current.Key;
                    request = iterator.Current.Value;
                }
                pending.Remove(key);
                Render(key, request.source, request.material);
            }
        }

        private void Render(int key, GameObject source, Material material)
        {
            EnsureStudio();
            GameObject model = new GameObject("Preview Geometry");
            model.transform.SetParent(studio.transform, false);
            var bakedMeshes = new List<Mesh>();
            RenderTexture target = null;
            try
            {
                if (source != null)
                {
                    var hiddenLods = new HashSet<Renderer>();
                    foreach (LODGroup group in source.GetComponentsInChildren<LODGroup>(true))
                    {
                        LOD[] lods = group.GetLODs();
                        for (int i = 1; i < lods.Length; i++)
                            foreach (Renderer renderer in lods[i].renderers) hiddenLods.Add(renderer);
                    }
                    CopyGeometry(source.transform, model.transform, material, hiddenLods, bakedMeshes, true);
                }
                if (model.GetComponentInChildren<Renderer>(true) == null)
                {
                    // Matches the crate used by inventory drops without a dedicated prefab.
                    GameObject crate = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    crate.transform.SetParent(model.transform, false);
                    crate.layer = PreviewLayer;
                    crate.GetComponent<Collider>().enabled = false;
                }
                studio.SetActive(true);
                Renderer[] renderers = model.GetComponentsInChildren<Renderer>();
                Bounds bounds = renderers[0].bounds;
                foreach (Renderer renderer in renderers) bounds.Encapsulate(renderer.bounds);
                float diameter = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
                model.transform.localScale = Vector3.one * (2f / Mathf.Max(diameter, 0.001f));
                bounds = renderers[0].bounds;
                foreach (Renderer renderer in renderers) bounds.Encapsulate(renderer.bounds);
                model.transform.position += studio.transform.position - bounds.center;
                camera.transform.localPosition = new Vector3(3f, 2.2f, 3f);
                camera.transform.LookAt(studio.transform.position);
                camera.orthographicSize = 1.65f;
                target = new RenderTexture(256, 256, 24, RenderTextureFormat.ARGB32)
                {
                    name = "Model Preview " + key,
                    hideFlags = HideFlags.HideAndDontSave,
                    antiAliasing = 1
                };
                target.Create();
                if (GraphicsSettings.currentRenderPipeline == null)
                {
                    camera.targetTexture = target;
                    camera.Render();
                }
                else
                {
                    RenderPipeline.SubmitRenderRequest(camera,
                        new UniversalRenderPipeline.SingleCameraRequest { destination = target });
                }
                textures.Add(key, target);
            }
            catch
            {
                if (target != null) { target.Release(); Release(target); }
                throw;
            }
            finally
            {
                camera.targetTexture = null;
                studio.SetActive(false);
                model.SetActive(false);
                Release(model);
                foreach (Mesh mesh in bakedMeshes) Release(mesh);
            }
        }

        private void EnsureStudio()
        {
            if (studio != null) return;
            studio = new GameObject("Model Preview Studio") { hideFlags = HideFlags.HideAndDontSave };
            studio.SetActive(false);
            studio.transform.position = new Vector3(0f, -10000f, 0f);
            var cameraObject = new GameObject("Preview Camera");
            cameraObject.transform.SetParent(studio.transform, false);
            camera = cameraObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.orthographic = true;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 20f;
            camera.cullingMask = 1 << PreviewLayer;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.075f, 0.09f, 0.12f, 1f);
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.useOcclusionCulling = false;
            var data = cameraObject.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = false;
            data.renderShadows = false;
            data.volumeLayerMask = 0;
            AddLight("Key", new Vector3(40f, -35f, 0f), 1.3f);
            AddLight("Fill", new Vector3(340f, 145f, 0f), 0.7f);
        }

        private void AddLight(string name, Vector3 rotation, float intensity)
        {
            var lightObject = new GameObject(name);
            lightObject.transform.SetParent(studio.transform, false);
            lightObject.transform.localEulerAngles = rotation;
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = intensity;
            light.cullingMask = 1 << PreviewLayer;
            light.shadows = LightShadows.None;
        }

        private static void CopyGeometry(Transform source, Transform parent, Material material,
            HashSet<Renderer> hiddenLods, List<Mesh> bakedMeshes, bool root = false)
        {
            var copy = new GameObject(source.name) { layer = PreviewLayer };
            copy.transform.SetParent(parent, false);
            copy.transform.localPosition = root ? Vector3.zero : source.localPosition;
            copy.transform.localRotation = root ? Quaternion.identity : source.localRotation;
            copy.transform.localScale = source.localScale;
            Renderer renderer = source.GetComponent<Renderer>();
            MeshFilter filter = source.GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (renderer is SkinnedMeshRenderer skin && skin.sharedMesh != null)
            {
                mesh = new Mesh();
                skin.BakeMesh(mesh);
                bakedMeshes.Add(mesh);
            }
            if (mesh != null && renderer != null && renderer.enabled && !hiddenLods.Contains(renderer))
            {
                copy.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer output = copy.AddComponent<MeshRenderer>();
                Material[] materials = renderer.sharedMaterials;
                if (material != null)
                    for (int i = 0; i < materials.Length; i++) materials[i] = material;
                output.sharedMaterials = materials;
                output.shadowCastingMode = ShadowCastingMode.Off;
                output.receiveShadows = false;
                output.lightProbeUsage = LightProbeUsage.Off;
                output.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }
            foreach (Transform child in source)
                if (child.gameObject.activeSelf)
                    CopyGeometry(child, copy.transform, material, hiddenLods, bakedMeshes);
        }

        public void Dispose()
        {
            foreach (RenderTexture texture in textures.Values)
            {
                texture.Release();
                Release(texture);
            }
            textures.Clear();
            pending.Clear();
            if (studio != null) { studio.SetActive(false); Release(studio); }
            studio = null;
            camera = null;
        }

        private static void Release(UnityEngine.Object value)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(value);
            else UnityEngine.Object.DestroyImmediate(value);
        }
    }
}
