using System;
using System.Collections.Generic;
using AlphaProject;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class BuildHoundV2
{
    private const string Folder = "Assets/Vehicles/HoundV2";
    private const string ModelPath = Folder + "/hound v.2.fbx";
    private const string PrefabPath = Folder + "/HoundV2Drivable.prefab";
    private const string DemoScenePath = "Assets/Scenes/HoundV2Test.unity";
    private const float ModelScale = 0.424176f;

    [MenuItem("Alpha Project/Vehicles/Build Hound V2")]
    public static void Build()
    {
        GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (source == null)
            throw new InvalidOperationException("Hound V2 FBX was not found at " + ModelPath);

        string materialFolder = Folder + "/Materials";
        if (!AssetDatabase.IsValidFolder(materialFolder))
            AssetDatabase.CreateFolder(Folder, "Materials");

        Material rearMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/back light v2.mat");
        if (rearMaterial == null)
            rearMaterial = GetOrCreateMaterial(materialFolder + "/BackLight_V2.mat");
        ConfigureLit(rearMaterial, new Color(0.45f, 0.012f, 0.015f), 0.75f, true);

        Material frontMaterial = GetOrCreateMaterial(materialFolder + "/FrontBulb_V2.mat");
        ConfigureLit(frontMaterial, new Color(0.62f, 0.65f, 0.68f), 0.8f, true);
        Material lensMaterial = GetOrCreateMaterial(materialFolder + "/FrontLens_V2.mat");
        ConfigureLit(lensMaterial, new Color(0.4f, 0.43f, 0.48f), 0.75f, true);
        Material groundMaterial = GetOrCreateMaterial(materialFolder + "/DemoGround.mat");
        ConfigureLit(groundMaterial, new Color(0.25f, 0.27f, 0.3f), 0.25f, false);

        GameObject vehicle = new GameObject("Hound V2 Drivable");
        try
        {
            GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(source);
            PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely,
                InteractionMode.AutomatedAction);
            model.name = "Model";
            model.transform.SetParent(vehicle.transform, false);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one * ModelScale;

            MeshRenderer frontLeftMesh = FindMesh(model, "front_left");
            MeshRenderer frontRightMesh = FindMesh(model, "front_right");
            MeshRenderer backLeftMesh = FindMesh(model, "back_left");
            MeshRenderer backRightMesh = FindMesh(model, "back_right");

            // Align the imported front-to-back axis with Unity's +Z vehicle forward.
            Vector3 importedFront = (frontLeftMesh.bounds.center + frontRightMesh.bounds.center) * 0.5f;
            Vector3 importedBack = (backLeftMesh.bounds.center + backRightMesh.bounds.center) * 0.5f;
            Vector3 importedForward = importedFront - importedBack;
            importedForward.y = 0f;
            if (importedForward.sqrMagnitude < 0.01f)
                throw new InvalidOperationException("Hound V2 front and back wheels overlap.");
            model.transform.rotation = Quaternion.FromToRotation(importedForward.normalized,
                Vector3.forward) * model.transform.rotation;

            MeshRenderer bodyMesh = FindMesh(model, "car body");
            Vector3 bodyCenter = bodyMesh.bounds.center;
            model.transform.position -= new Vector3(bodyCenter.x, 0f, bodyCenter.z);

            float wheelRadius = frontLeftMesh.bounds.size.y * 0.5f;
            float desiredWheelHeight = wheelRadius + 0.13f;
            model.transform.position += Vector3.up * (desiredWheelHeight - frontLeftMesh.bounds.center.y);

            HoundV2Controller.Wheel frontLeft = CreateWheel(vehicle, frontLeftMesh, "Front Left");
            HoundV2Controller.Wheel frontRight = CreateWheel(vehicle, frontRightMesh, "Front Right");
            HoundV2Controller.Wheel backLeft = CreateWheel(vehicle, backLeftMesh, "Back Left");
            HoundV2Controller.Wheel backRight = CreateWheel(vehicle, backRightMesh, "Back Right");

            MeshRenderer rearLeft = FindMesh(model, "back left  light");
            MeshRenderer rearCenter = FindMesh(model, "back long light");
            MeshRenderer rearRight = FindMesh(model, "back right  light");
            MeshRenderer headLeft = FindMesh(model, "front left light");
            MeshRenderer headRight = FindMesh(model, "front right light");
            MeshRenderer lensLeft = FindMesh(model, "front left light.001");
            MeshRenderer lensRight = FindMesh(model, "front right light.001");
            rearLeft.sharedMaterial = rearMaterial;
            rearCenter.sharedMaterial = rearMaterial;
            rearRight.sharedMaterial = rearMaterial;
            headLeft.sharedMaterial = frontMaterial;
            headRight.sharedMaterial = frontMaterial;
            lensLeft.sharedMaterial = lensMaterial;
            lensRight.sharedMaterial = lensMaterial;

            Light leftBeam = CreateBeam(vehicle, headLeft, "Left Headlight Beam");
            Light rightBeam = CreateBeam(vehicle, headRight, "Right Headlight Beam");

            BoxCollider bodyCollider = vehicle.AddComponent<BoxCollider>();
            bodyCollider.center = vehicle.transform.InverseTransformPoint(bodyMesh.bounds.center);
            bodyCollider.size = Vector3.Scale(bodyMesh.bounds.size, new Vector3(0.9f, 0.85f, 0.92f));

            Rigidbody rigidbody = vehicle.AddComponent<Rigidbody>();
            rigidbody.mass = 1500f;
            rigidbody.interpolation = RigidbodyInterpolation.Interpolate;
            rigidbody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rigidbody.centerOfMass = new Vector3(0f, 0.9f, 0f);

            HoundV2Controller controller = vehicle.AddComponent<HoundV2Controller>();
            controller.Configure(frontLeft, frontRight, backLeft, backRight,
                rearLeft, rearCenter, rearRight, headLeft, headRight, lensLeft, lensRight,
                leftBeam, rightBeam);

            GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(vehicle, PrefabPath);
            if (savedPrefab == null)
                throw new InvalidOperationException("Could not save the Hound V2 drivable prefab.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(vehicle);
        }

        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(DemoScenePath) == null)
            CreateDemoScene(groundMaterial);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Selection.activeObject = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        EditorGUIUtility.PingObject(Selection.activeObject);
        Debug.Log("Hound V2 drivable prefab is ready: " + PrefabPath +
                  ". Open " + DemoScenePath + " to test W/S/A/D/H.");
    }

    [MenuItem("Alpha Project/Vehicles/Apply To Selected Hound V2")]
    public static void ApplyToSelectedHound()
    {
        GameObject original = Selection.activeGameObject;
        if (original == null || !original.scene.IsValid() || !original.activeSelf
            || !Normalize(original.name).StartsWith("houndv.2"))
            throw new InvalidOperationException("Select the hound v.2 object in the scene first.");

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null)
            throw new InvalidOperationException("Build the Hound V2 drivable prefab first.");

        MeshRenderer originalFront = FindMesh(original, "front_left");
        MeshRenderer originalFrontRight = FindMesh(original, "front_right");
        MeshRenderer originalBack = FindMesh(original, "back_left");
        MeshRenderer originalBackRight = FindMesh(original, "back_right");
        Vector3 forward = (originalFront.bounds.center + originalFrontRight.bounds.center) * 0.5f
            - (originalBack.bounds.center + originalBackRight.bounds.center) * 0.5f;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.01f)
            throw new InvalidOperationException("Cannot determine the Hound V2 front direction.");

        GameObject vehicle = (GameObject)PrefabUtility.InstantiatePrefab(prefab, original.scene);
        vehicle.transform.SetParent(original.transform.parent, true);
        vehicle.transform.SetSiblingIndex(original.transform.GetSiblingIndex());
        Vector3 originalBodyCenter = FindMesh(original, "car body").bounds.center;
        vehicle.transform.position = new Vector3(originalBodyCenter.x,
            originalFront.bounds.min.y, originalBodyCenter.z);
        vehicle.transform.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
        vehicle.name = "hound v.2 drivable";

        var originalMaterials = new Dictionary<string, Material[]>();
        foreach (MeshRenderer renderer in original.GetComponentsInChildren<MeshRenderer>(true))
            originalMaterials[Normalize(renderer.name)] = renderer.sharedMaterials;
        foreach (MeshRenderer renderer in vehicle.GetComponentsInChildren<MeshRenderer>(true))
        {
            string key = Normalize(renderer.name);
            if (key == "backleftlight" || key == "backlonglight" || key == "backrightlight"
                || key == "frontleftlight" || key == "frontrightlight"
                || key == "frontleftlight.001" || key == "frontrightlight.001")
                continue;
            if (originalMaterials.TryGetValue(key, out Material[] materials))
                renderer.sharedMaterials = materials;
        }

        FirstPersonController player = UnityEngine.Object.FindFirstObjectByType<FirstPersonController>();
        if (player != null)
        {
            Camera playerCamera = player.GetComponentInChildren<Camera>(true);
            GameObject cameraObject = new GameObject("Hound V2 Driver Camera");
            if (cameraObject.scene != original.scene)
                SceneManager.MoveGameObjectToScene(cameraObject, original.scene);
            cameraObject.transform.position = vehicle.transform.TransformPoint(new Vector3(0f, 3.5f, -9f));
            cameraObject.transform.rotation = vehicle.transform.rotation;
            cameraObject.tag = "MainCamera";
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = 65f;
            camera.farClipPlane = 1000f;
            camera.enabled = false;
            AudioListener audio = cameraObject.AddComponent<AudioListener>();
            audio.enabled = false;
            cameraObject.AddComponent<HoundV2FollowCamera>().Configure(vehicle.transform);
            vehicle.AddComponent<HoundV2DriverSeat>().Configure(
                vehicle.GetComponent<HoundV2Controller>(), player, playerCamera, camera);
        }

        original.name = "hound v.2 (Original, Disabled)";
        original.SetActive(false);
        Selection.activeGameObject = vehicle;
        EditorSceneManager.MarkSceneDirty(original.scene);
        EditorSceneManager.SaveScene(original.scene);
        Debug.Log("Hound V2 in the current scene is drivable. Press E near it to enter or exit.");
    }

    [MenuItem("Alpha Project/Vehicles/Realign Scene Hound V2")]
    public static void RealignSceneHound()
    {
        Scene scene = SceneManager.GetActiveScene();
        GameObject original = null;
        GameObject vehicle = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == "hound v.2 (Original, Disabled)") original = root;
            if (root.name == "hound v.2 drivable") vehicle = root;
        }
        if (original == null || vehicle == null)
            throw new InvalidOperationException("The original and drivable Hound V2 must both be in the active scene.");

        MeshRenderer originalFront = FindMesh(original, "front_left");
        MeshRenderer originalFrontRight = FindMesh(original, "front_right");
        MeshRenderer originalBack = FindMesh(original, "back_left");
        MeshRenderer originalBackRight = FindMesh(original, "back_right");
        Vector3 forward = (originalFront.bounds.center + originalFrontRight.bounds.center) * 0.5f
            - (originalBack.bounds.center + originalBackRight.bounds.center) * 0.5f;
        forward.y = 0f;
        Vector3 center = FindMesh(original, "car body").bounds.center;
        vehicle.transform.position = new Vector3(center.x, originalFront.bounds.min.y, center.z);
        vehicle.transform.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
        Selection.activeGameObject = vehicle;
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("Hound V2 driving axis and scene placement realigned.");
    }

    private static Material GetOrCreateMaterial(string path)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null) return material;
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) throw new InvalidOperationException("URP/Lit shader was not found.");
        material = new Material(shader);
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    private static void ConfigureLit(Material material, Color baseColor, float smoothness, bool emission)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) throw new InvalidOperationException("URP/Lit shader was not found.");
        material.shader = shader;
        material.SetFloat("_Surface", 0f);
        material.SetFloat("_Metallic", 0f);
        material.SetFloat("_Smoothness", smoothness);
        material.SetColor("_BaseColor", baseColor);
        material.SetColor("_EmissionColor", Color.black);
        if (emission) material.EnableKeyword("_EMISSION");
        else material.DisableKeyword("_EMISSION");
        EditorUtility.SetDirty(material);
    }

    private static MeshRenderer FindMesh(GameObject root, string name)
    {
        string wanted = Normalize(name);
        foreach (MeshRenderer mesh in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (Normalize(mesh.name) == wanted)
                return mesh;
        }
        throw new InvalidOperationException("Hound V2 is missing mesh: " + name);
    }

    private static string Normalize(string name) => name.Replace(" ", "").ToLowerInvariant();

    private static HoundV2Controller.Wheel CreateWheel(GameObject vehicle, MeshRenderer mesh, string name)
    {
        Bounds bounds = mesh.bounds;
        GameObject pivot = new GameObject(name + " Visual Pivot");
        pivot.transform.SetParent(vehicle.transform, false);
        pivot.transform.position = bounds.center;
        mesh.transform.SetParent(pivot.transform, true);

        GameObject physics = new GameObject(name + " Wheel Collider");
        physics.transform.SetParent(vehicle.transform, false);
        physics.transform.position = bounds.center;
        WheelCollider collider = physics.AddComponent<WheelCollider>();
        collider.radius = bounds.size.y * 0.5f;
        collider.mass = 35f;
        collider.suspensionDistance = 0.25f;
        collider.wheelDampingRate = 1.5f;
        collider.suspensionSpring = new JointSpring
        {
            spring = 30000f,
            damper = 4500f,
            targetPosition = 0.5f
        };
        return new HoundV2Controller.Wheel { collider = collider, visualPivot = pivot.transform };
    }

    private static Light CreateBeam(GameObject vehicle, Renderer bulb, string name)
    {
        GameObject beam = new GameObject(name);
        beam.transform.SetParent(vehicle.transform, false);
        beam.transform.position = bulb.bounds.center + vehicle.transform.forward * 0.15f;
        Light light = beam.AddComponent<Light>();
        light.type = LightType.Spot;
        light.color = new Color(1f, 0.96f, 0.85f);
        light.intensity = 12f;
        light.range = 35f;
        light.spotAngle = 70f;
        light.shadows = LightShadows.Soft;
        light.enabled = false;
        return light;
    }

    private static void CreateDemoScene(Material groundMaterial)
    {
        Scene previousActive = SceneManager.GetActiveScene();
        Scene demo = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        SceneManager.SetActiveScene(demo);
        try
        {
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.localScale = new Vector3(20f, 1f, 20f);
            ground.GetComponent<MeshRenderer>().sharedMaterial = groundMaterial;

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            GameObject vehicle = (GameObject)PrefabUtility.InstantiatePrefab(prefab, demo);
            vehicle.transform.position = Vector3.zero;

            GameObject lightObject = new GameObject("Sun");
            Light sun = lightObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.2f;
            lightObject.transform.rotation = Quaternion.Euler(45f, -35f, 0f);

            GameObject cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = 65f;
            camera.farClipPlane = 500f;
            cameraObject.AddComponent<AudioListener>();
            cameraObject.transform.position = new Vector3(0f, 3.5f, -9f);
            cameraObject.AddComponent<HoundV2FollowCamera>().Configure(vehicle.transform);

            EditorSceneManager.SaveScene(demo, DemoScenePath);
        }
        finally
        {
            SceneManager.SetActiveScene(previousActive);
            EditorSceneManager.CloseScene(demo, true);
        }
    }
}
