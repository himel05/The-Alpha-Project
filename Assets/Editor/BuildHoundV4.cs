using System;
using AlphaProject;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class BuildHoundV4
{
    private const string Folder = "Assets/Vehicles/HoundV4";
    private const string ModelPath = Folder + "/hound v.4.fbx";
    private const string PrefabPath = Folder + "/HoundV4Drivable.prefab";
    private const string ExplorationScenePath = "Assets/Scenes/ExplorationBlockout.unity";
    private const float ModelScale = 0.424176f;
    private static readonly Vector3 PreviousHoundPosition =
        new Vector3(1342.5945f, 10.502138f, 1406.2985f);
    private static readonly Quaternion PreviousHoundRotation =
        new Quaternion(0f, 0.8906988f, 0f, -0.45459408f);

    [MenuItem("Alpha Project/Vehicles/Build Hound V4")]
    public static void Build()
    {
        AssetDatabase.Refresh();
        GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (source == null)
            throw new InvalidOperationException("Hound V4 FBX was not found: " + ModelPath);

        string materialFolder = Folder + "/Materials";
        if (!AssetDatabase.IsValidFolder(materialFolder))
            AssetDatabase.CreateFolder(Folder, "Materials");

        Material primary = Lit(materialFolder + "/PrimaryPaint.mat",
            new Color(0.28f, 0.31f, 0.4f), 0.65f);
        Material secondary = Lit(materialFolder + "/SecondaryPaint.mat",
            new Color(0.18f, 0.2f, 0.24f), 0.6f);
        Material underbody = Lit(materialFolder + "/UnderbodyBlack.mat",
            new Color(0.025f, 0.028f, 0.032f), 0.25f);
        Material tire = Lit(materialFolder + "/Tire.mat",
            new Color(0.018f, 0.019f, 0.021f), 0.18f);
        Material wheel = Lit(materialFolder + "/WheelMetal.mat",
            new Color(0.22f, 0.23f, 0.25f), 0.55f, 0.7f);
        Material metal = Lit(materialFolder + "/Metal.mat",
            new Color(0.48f, 0.5f, 0.52f), 0.75f, 0.9f);
        Material rear = Lit(materialFolder + "/BackLight.mat",
            new Color(0.45f, 0.012f, 0.015f), 0.75f, 0f, true);
        Material front = Lit(materialFolder + "/FrontBulb.mat",
            new Color(0.62f, 0.65f, 0.68f), 0.8f, 0f, true);
        Material lens = Lit(materialFolder + "/FrontLens.mat",
            new Color(0.4f, 0.43f, 0.48f), 0.75f, 0f, true);
        Material interior = Lit(materialFolder + "/Interior.mat",
            new Color(0.08f, 0.085f, 0.095f), 0.25f);
        Material seat = Lit(materialFolder + "/Seat.mat",
            new Color(0.11f, 0.12f, 0.14f), 0.35f);
        Material interiorAccent = Lit(materialFolder + "/InteriorAccent.mat",
            new Color(0.25f, 0.27f, 0.3f), 0.45f);
        Material armor = Lit(materialFolder + "/Armor.mat",
            new Color(0.12f, 0.13f, 0.15f), 0.3f, 0.35f);

        GameObject vehicle = new GameObject("Hound V4 Drivable");
        try
        {
            GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(source);
            PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely,
                InteractionMode.AutomatedAction);
            model.name = "Model";
            model.transform.SetParent(vehicle.transform, false);
            model.transform.localScale = Vector3.one * ModelScale;

            foreach (MeshRenderer renderer in model.GetComponentsInChildren<MeshRenderer>(true))
                ApplyImportedMaterials(renderer, primary, secondary, underbody,
                    tire, wheel, metal, rear, front, lens,
                    interior, seat, interiorAccent, armor);

            MeshRenderer frontLeftMesh = FindMesh(model, "front_left");
            MeshRenderer frontRightMesh = FindMesh(model, "front_right");
            MeshRenderer backLeftMesh = FindMesh(model, "back_left");
            MeshRenderer backRightMesh = FindMesh(model, "back_right");

            Vector3 importedFront = (frontLeftMesh.bounds.center + frontRightMesh.bounds.center) * 0.5f;
            Vector3 importedBack = (backLeftMesh.bounds.center + backRightMesh.bounds.center) * 0.5f;
            Vector3 importedForward = importedFront - importedBack;
            importedForward.y = 0f;
            if (importedForward.sqrMagnitude < 0.01f)
                throw new InvalidOperationException("Hound V4 wheel layout is invalid.");
            model.transform.rotation = Quaternion.FromToRotation(importedForward.normalized,
                Vector3.forward) * model.transform.rotation;

            MeshRenderer bodyMesh = FindMesh(model, "car body");
            Vector3 bodyCenter = bodyMesh.bounds.center;
            model.transform.position -= new Vector3(bodyCenter.x, 0f, bodyCenter.z);

            float wheelRadius = frontLeftMesh.bounds.size.y * 0.5f;
            model.transform.position += Vector3.up * (wheelRadius + 0.13f - frontLeftMesh.bounds.center.y);

            MeshRenderer rearLeft = FindMesh(model, "back left  light");
            MeshRenderer rearCenter = FindMesh(model, "back long light");
            MeshRenderer rearRight = FindMesh(model, "back right  light");
            MeshRenderer headLeft = FindMesh(model, "front left light burb");
            MeshRenderer lensLeft = FindMesh(model, "front left light.");
            MeshRenderer headRight = TryFindMesh(model, "front right light");
            MeshRenderer lensRight = TryFindMesh(model, "front right light.001");
            MeshRenderer basicGrill = FindMesh(model, "basic grill");
            MeshRenderer coolerLine = FindMesh(model, "cooler line");
            MeshRenderer basicBackBumper = FindMesh(model, "basic back bumper");
            MeshRenderer looptopLight = FindMesh(model, "looptop light");
            MeshRenderer looptopLightBurb = FindMesh(model, "looptop light burb");
            MeshRenderer[] windowArmor =
            {
                FindMesh(model, "front window armor"),
                FindMesh(model, "side window armor"),
                FindMesh(model, "back window armor")
            };
            MeshRenderer frontGrillArmor = FindMesh(model, "front grill aromor");
            MeshRenderer frontArmorLight = FindMesh(model, "front aromor  light");
            MeshRenderer frontArmorAccessory = FindMesh(model, "front armor acceserry");
            MeshRenderer basicFrontBumper = FindMesh(model, "basic front bumper");
            MeshRenderer basicFrontBumperProtector = FindMesh(model,
                "basic front bumper protector");
            MeshRenderer bullBar = FindMesh(model, "front null bar");

            HoundV2Controller.Wheel frontLeft = CreateWheel(vehicle, frontLeftMesh, "Front Left");
            HoundV2Controller.Wheel frontRight = CreateWheel(vehicle, frontRightMesh, "Front Right");
            HoundV2Controller.Wheel backLeft = CreateWheel(vehicle, backLeftMesh, "Back Left");
            HoundV2Controller.Wheel backRight = CreateWheel(vehicle, backRightMesh, "Back Right");

            Light leftBeam = CreateBeam(vehicle, headLeft, "Left Headlight Beam");
            Light rightBeam = headRight != null
                ? CreateBeam(vehicle, headRight, "Right Headlight Beam") : null;

            BoxCollider bodyCollider = vehicle.AddComponent<BoxCollider>();
            bodyCollider.center = vehicle.transform.InverseTransformPoint(bodyMesh.bounds.center);
            bodyCollider.size = Vector3.Scale(bodyMesh.bounds.size,
                new Vector3(0.9f, 0.85f, 0.92f));

            Rigidbody body = vehicle.AddComponent<Rigidbody>();
            body.mass = 1500f;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.angularDamping = 0.3f;
            body.centerOfMass = new Vector3(0f, 0.3f, 0f);

            HoundV2Controller controller = vehicle.AddComponent<HoundV2Controller>();
            controller.Configure(frontLeft, frontRight, backLeft, backRight,
                rearLeft, rearCenter, rearRight, headLeft, headRight, lensLeft, lensRight,
                leftBeam, rightBeam);
            controller.UseStandardSteering(true);
            controller.ConfigureStability(25f, 0.18f);
            vehicle.AddComponent<HoundV2DriverSeat>().Configure(controller, null, null, null);
            HoundV3Customization customization = vehicle.AddComponent<HoundV3Customization>();
            customization.Configure(
                basicGrill.gameObject, coolerLine.gameObject,
                basicBackBumper.gameObject, looptopLight.gameObject,
                looptopLightBurb.gameObject);
            customization.ConfigureV4Options(
                Array.ConvertAll(windowArmor, mesh => mesh.gameObject),
                frontGrillArmor.gameObject, frontArmorLight.gameObject,
                frontArmorAccessory.gameObject, basicFrontBumper.gameObject,
                basicFrontBumperProtector.gameObject, bullBar.gameObject);

            if (PrefabUtility.SaveAsPrefabAsset(vehicle, PrefabPath) == null)
                throw new InvalidOperationException("Could not save the Hound V4 prefab.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(vehicle);
        }

        AssetDatabase.SaveAssets();
        Selection.activeObject = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        Debug.Log("Hound V4 prefab ready: " + PrefabPath);
    }

    [MenuItem("Alpha Project/Vehicles/Install Hound V4 In Exploration")]
    public static void InstallInExploration()
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) == null)
            Build();

        Scene scene = EditorSceneManager.OpenScene(ExplorationScenePath, OpenSceneMode.Single);
        GameObject oldVehicle = null;
        GameObject existingV4 = null;
        GameObject oldCamera = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == "hound v.3 drivable") oldVehicle = root;
            if (oldVehicle == null && root.name == "hound v.2 drivable") oldVehicle = root;
            if (root.name == "hound v.4 drivable") existingV4 = root;
            if (root.name == "Hound V2 Driver Camera") oldCamera = root;
        }

        GameObject installedVehicle = existingV4;
        if (installedVehicle == null)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            installedVehicle = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            installedVehicle.name = "hound v.4 drivable";
        }
        if (oldVehicle != null)
        {
            installedVehicle.transform.SetPositionAndRotation(
                oldVehicle.transform.position, oldVehicle.transform.rotation);
            installedVehicle.transform.SetSiblingIndex(oldVehicle.transform.GetSiblingIndex());
        }
        else if (installedVehicle.transform.position == Vector3.zero)
            installedVehicle.transform.SetPositionAndRotation(
                PreviousHoundPosition, PreviousHoundRotation);

        Selection.activeGameObject = installedVehicle;
        if (oldVehicle != null) UnityEngine.Object.DestroyImmediate(oldVehicle);
        if (oldCamera != null) oldCamera.SetActive(false);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        BuildHoundGarage.InstallInExploration();
        Debug.Log("Hound V4 installed in ExplorationBlockout. F enters, A turns left, D turns right.");
    }

    private static Material Lit(string path, Color color, float smoothness,
        float metallic = 0f, bool emission = false)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                throw new InvalidOperationException("URP/Lit shader was not found.");
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
        }
        material.SetFloat("_Surface", 0f);
        material.SetFloat("_Metallic", metallic);
        material.SetFloat("_Smoothness", smoothness);
        material.SetColor("_BaseColor", color);
        material.SetColor("_EmissionColor", Color.black);
        if (emission) material.EnableKeyword("_EMISSION");
        else material.DisableKeyword("_EMISSION");
        EditorUtility.SetDirty(material);
        return material;
    }

    private static void ApplyImportedMaterials(MeshRenderer renderer,
        Material primary, Material secondary, Material underbody,
        Material tire, Material wheel, Material metal,
        Material rear, Material front, Material lens,
        Material interior, Material seat, Material interiorAccent, Material armor)
    {
        if (Normalize(renderer.name) == "basicmuffler")
        {
            renderer.sharedMaterial = metal;
            return;
        }
        if (Normalize(renderer.name) == "cube.001")
        {
            renderer.sharedMaterial = secondary;
            return;
        }
        if (Normalize(renderer.name) == "cluster")
        {
            renderer.sharedMaterial = interiorAccent;
            return;
        }

        Material[] materials = renderer.sharedMaterials;
        for (int i = 0; i < materials.Length; i++)
        {
            if (materials[i] == null) continue;
            switch (Normalize(materials[i].name))
            {
                case "primarypaint": materials[i] = primary; break;
                case "secondarypaint": materials[i] = secondary; break;
                case "underbodyblack": materials[i] = underbody; break;
                case "tire": materials[i] = tire; break;
                case "wheels": materials[i] = wheel; break;
                case "metalic": materials[i] = metal; break;
                case "backlight": materials[i] = rear; break;
                case "lightburb": materials[i] = front; break;
                case "light": materials[i] = lens; break;
                case "interiorcolor": materials[i] = interior; break;
                case "seatcolor": materials[i] = seat; break;
                case "secondinteriorcolor": materials[i] = interiorAccent; break;
                case "armor": materials[i] = armor; break;
            }
        }
        renderer.sharedMaterials = materials;
    }

    private static MeshRenderer FindMesh(GameObject root, string name)
    {
        MeshRenderer mesh = TryFindMesh(root, name);
        if (mesh == null)
            throw new InvalidOperationException("Hound V4 is missing mesh: " + name);
        return mesh;
    }

    private static MeshRenderer TryFindMesh(GameObject root, string name)
    {
        string wanted = Normalize(name);
        foreach (MeshRenderer mesh in root.GetComponentsInChildren<MeshRenderer>(true))
            if (Normalize(mesh.name) == wanted) return mesh;
        return null;
    }

    private static string Normalize(string name) => name.Replace(" ", "").ToLowerInvariant();

    private static HoundV2Controller.Wheel CreateWheel(GameObject vehicle,
        MeshRenderer mesh, string name)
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
        return new HoundV2Controller.Wheel { collider = collider,
            visualPivot = pivot.transform };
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
}
