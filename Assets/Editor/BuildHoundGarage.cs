using System;
using AlphaProject;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class BuildHoundGarage
{
    private const string Folder = "Assets/Vehicles/Garage";
    private const string ModelPath = Folder + "/vehicle lift.fbx";
    private const string PrefabPath = Folder + "/HoundGarage.prefab";
    private const string ScenePath = "Assets/Scenes/ExplorationBlockout.unity";

    [MenuItem("Alpha Project/Vehicles/Build Hound Garage")]
    public static void Build()
    {
        AssetDatabase.Refresh();
        GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (source == null)
            throw new InvalidOperationException("Garage FBX was not found: " + ModelPath);

        Material lift = Lit(Folder + "/LiftMetal.mat", new Color(0.09f, 0.07f, 0.32f), 0.35f);
        Material dark = Lit(Folder + "/LiftBlack.mat", new Color(0.035f, 0.04f, 0.045f), 0.25f);

        GameObject garage = new GameObject("Hound Garage");
        try
        {
            GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(source);
            PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely,
                InteractionMode.AutomatedAction);
            model.name = "Lift Model";
            model.transform.SetParent(garage.transform, false);
            model.transform.localScale = Vector3.one * 25f;

            Transform bottomPlate = model.transform.Find("bottom_plate");
            if (bottomPlate == null)
                throw new InvalidOperationException("Garage FBX is missing bottom_plate.");
            // The supplied FBX lost this transform scale from the Maya scene.
            bottomPlate.localScale = new Vector3(4.9333333f, 0.5111111f, 17.8666668f);

            foreach (MeshRenderer renderer in model.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (renderer.name == "Cube")
                {
                    renderer.gameObject.SetActive(false);
                    continue;
                }
                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                    materials[i] = materials[i] != null
                        && materials[i].name.ToLowerInvariant().Contains("black") ? dark : lift;
                renderer.sharedMaterials = materials;
            }

            GameObject platform = GameObject.CreatePrimitive(PrimitiveType.Cube);
            platform.name = "Vehicle Support Collider";
            platform.transform.SetParent(garage.transform, false);
            platform.transform.localPosition = new Vector3(0f, -0.15f, 0f);
            platform.transform.localScale = new Vector3(8f, 0.3f, 10f);
            platform.GetComponent<MeshRenderer>().enabled = false;

            GameObject parking = new GameObject("Vehicle Parking Spot");
            parking.transform.SetParent(garage.transform, false);
            parking.transform.localPosition = Vector3.zero;
            garage.AddComponent<HoundGarageStation>().Configure(parking.transform, null, null);

            if (PrefabUtility.SaveAsPrefabAsset(garage, PrefabPath) == null)
                throw new InvalidOperationException("Could not save the garage prefab.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(garage);
        }

        AssetDatabase.SaveAssets();
        Debug.Log("Hound garage prefab ready: " + PrefabPath);
    }

    [MenuItem("Alpha Project/Vehicles/Install Hound Garage In Exploration")]
    public static void InstallInExploration()
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) == null) Build();
        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        HoundV2DriverSeat seat = null;
        HoundGarageStation station = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            HoundV2DriverSeat candidate = root.GetComponent<HoundV2DriverSeat>();
            if (candidate != null && root.activeSelf)
                seat = candidate;
            HoundGarageStation existingStation = root.GetComponent<HoundGarageStation>();
            if (existingStation != null)
                station = existingStation;
        }
        if (seat == null)
            throw new InvalidOperationException("Install a drivable Hound before installing the garage.");

        if (station == null)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            station = instance.GetComponent<HoundGarageStation>();
            instance.transform.SetPositionAndRotation(
                seat.transform.position + seat.transform.right * 18f,
                seat.transform.rotation);
        }

        Transform parkingSpot = station.transform.Find("Vehicle Parking Spot");
        HoundV3Customization customization = seat.GetComponent<HoundV3Customization>();
        if (parkingSpot == null || customization == null)
            throw new InvalidOperationException("Garage parking spot or Hound customization is missing.");
        station.Configure(parkingSpot, seat, customization);
        PrefabUtility.RecordPrefabInstancePropertyModifications(station);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("Hound garage installed. F enters the vehicle; E opens the garage while driving.");
    }

    [MenuItem("Alpha Project/Vehicles/Set Up Hound V3 And Garage")]
    public static void SetUp()
    {
        BuildHoundV3.Build();
        Build();
        BuildHoundV3.InstallInExploration();
        InstallInExploration();
    }

    [MenuItem("Alpha Project/Vehicles/Set Up Hound V4 And Garage")]
    public static void SetUpV4()
    {
        BuildHoundV4.Build();
        Build();
        BuildHoundV4.InstallInExploration();
    }

    private static Material Lit(string path, Color color, float smoothness)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) throw new InvalidOperationException("URP/Lit shader was not found.");
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
        }
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", smoothness);
        EditorUtility.SetDirty(material);
        return material;
    }
}
