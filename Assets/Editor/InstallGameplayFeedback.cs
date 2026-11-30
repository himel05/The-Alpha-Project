using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering;

namespace AlphaProject.Editor
{
    public static class InstallGameplayFeedback
    {
        private const string Folder = "Assets/GameplayFeedback";
        private const string LibraryPath = "Assets/Resources/GameplayFeedback.asset";

        [MenuItem("Alpha Project/Install Gameplay FX Audio and Animation")]
        public static void Install()
        {
            Directory.CreateDirectory(Folder);
            AssetDatabase.Refresh();
            var library = AssetDatabase.LoadAssetAtPath<GameplayFeedbackLibrary>(LibraryPath);
            if (library == null)
            {
                library = ScriptableObject.CreateInstance<GameplayFeedbackLibrary>();
                AssetDatabase.CreateAsset(library, LibraryPath);
            }
            var sounds = new List<GameplayFeedbackLibrary.Sound>();
            Add(sounds, "Pistol", "Assets/FreeWeaponSFX_v1.1/Handgun/Gunshots", "gunshot", .65f, 90f);
            Add(sounds, "Rifle", "Assets/FreeWeaponSFX_v1.1/AssaultRifle/Gunshots", "gunshot", .6f, 120f);
            foreach (string kind in new[] { "Pistol", "Rifle" })
            {
                string path = "Assets/FreeWeaponSFX_v1.1/" + (kind == "Pistol" ? "Handgun" : "AssaultRifle");
                Add(sounds, "Reload" + kind, path + "/Reload", "magOut", .45f);
                Add(sounds, "Ready" + kind, path + "/Reload", "charge", .4f);
                Add(sounds, "Equip" + kind, path + "/Foley", "equip", .35f);
            }
            foreach (string surface in new[] { "Grass", "Rock", "Wood", "Metal" })
            {
                string path = "Assets/Footsteps - Essentials/Footsteps_" + surface;
                Add(sounds, "Walk" + surface, path, "_Walk_", .2f);
                Add(sounds, "Run" + surface, path, "_Run_", .28f);
                Add(sounds, "Land" + surface, path, "_Land_", .36f);
            }
            const string car = "Assets/Vehicle_Essentials/Vehicle_Car/";
            const string van = "Assets/Vehicle_Essentials/Vehicle_Van/Vehicle_Van_Doors";
            Add(sounds, "EngineIdle", "Assets/Car Engine Sound - i6 German Free/Assets/Audio/i6_german_free", "idle.wav", .25f, 65f, false);
            Add(sounds, "EngineDrive", "Assets/Car Engine Sound - i6 German Free/Assets/Audio/i6_german_free", "med_on.wav", .4f, 65f, false);
            Add(sounds, "EngineStart", car + "Vehicle_Car_Engine", "Start_Engine", .45f, 50f);
            Add(sounds, "EngineStop", car + "Vehicle_Car_Engine", "Stop_Engine", .4f, 40f);
            Add(sounds, "VehicleEnter", car + "Vehicle_Car_Doors", "Closing_Exterior", .35f);
            Add(sounds, "VehicleExit", car + "Vehicle_Car_Doors", "Opening_Exterior", .35f);
            Add(sounds, "DoorOpen", van, "Sliding_Door_Opening", .3f);
            Add(sounds, "DoorClose", van, "Sliding_Door_Closing", .3f);
            Add(sounds, "Pickup", "Assets/FreeWeaponSFX_v1.1/Handgun/Foley", "equip", .25f);
            Add(sounds, "DryFire", car + "Vehicle_Car_Buttons", "", .2f);
            Add(sounds, "Impact", "Assets/Nature Sound FX/__Gift__/Weapons SFX/Sword", "hitting the brick", .28f);
            Add(sounds, "FleshHit", "Assets/Nature Sound FX/__Gift__/Weapons SFX/Sword", "hitting the body", .28f);
            Add(sounds, "Build", "Assets/Footsteps - Essentials/Footsteps_Wood", "_Land_", .45f);
            library.sounds = sounds.ToArray();
            library.muzzleFlash = PrepareEffect("Assets/JMO Assets/WarFX/_Effects (Mobile)/MuzzleFlashes/Sprites/WFXMR_MF Spr RIFLE1.prefab", "MuzzleFlash", true);
            library.impact = PrepareEffect("Assets/Polygonal Particles/Assets/Prefabs/Hit Particles/HitRock01_Mobile.prefab", "Impact", false);
            library.blood = PrepareEffect("Assets/Polygonal Particles/Assets/Prefabs/Hit Particles/HitBlood_Mobile.prefab", "Hit", false);
            library.hostileController = BuildHostileController();
            library.hostileCharacters = BuildHostileCharacters(library.hostileController);
            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssets();
            Debug.Log("Gameplay feedback installed: " + sounds.Count + " sound cues, 3 URP effects and hostile animations.");
        }

        private static void Add(List<GameplayFeedbackLibrary.Sound> sounds, string id, string folder,
            string match, float volume, float distance = 25f, bool recursive = true)
        {
            var clips = Directory.GetFiles(folder, "*.wav", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                .Where(p => Path.GetFileName(p).Contains(match)).OrderBy(p => p).Take(5)
                .Select(p => AssetDatabase.LoadAssetAtPath<AudioClip>(p.Replace('\\', '/'))).Where(c => c != null).ToArray();
            if (clips.Length == 0) throw new System.InvalidOperationException("Missing sound: " + id);
            sounds.Add(new GameplayFeedbackLibrary.Sound { id = id, clips = clips, volume = volume, distance = distance });
        }

        private static GameObject PrepareEffect(string source, string name, bool flash)
        {
            GameObject original = AssetDatabase.LoadAssetAtPath<GameObject>(source);
            if (original == null) throw new System.InvalidOperationException(source);
            GameObject root = Object.Instantiate(original);
            root.name = name;
            try
            {
                // The vendor demos use self-destruction/looping; the game owns lifetime through its pool.
                foreach (MonoBehaviour script in root.GetComponentsInChildren<MonoBehaviour>(true)) Object.DestroyImmediate(script);
                foreach (Light light in root.GetComponentsInChildren<Light>(true)) Object.DestroyImmediate(light);
                foreach (ParticleSystem ps in root.GetComponentsInChildren<ParticleSystem>(true))
                {
                    ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    var main = ps.main;
                    main.loop = false;
                    main.playOnAwake = false;
                    main.stopAction = ParticleSystemStopAction.None;
                    main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                    main.maxParticles = Mathf.Min(main.maxParticles, 64);
                    if (flash)
                    {
                        main.duration = .08f;
                        main.startLifetime = .06f;
                        main.startDelay = 0f;
                        var emission = ps.emission;
                        emission.enabled = true;
                        emission.rateOverTime = 0f;
                        emission.rateOverDistance = 0f;
                        emission.SetBursts(new[] { new ParticleSystem.Burst(0f,
                            (short)(ps.name.Contains("Sparks") ? 6 : 1)) });
                    }
                }
                foreach (ParticleSystemRenderer renderer in root.GetComponentsInChildren<ParticleSystemRenderer>(true))
                {
                    Material[] materials = renderer.sharedMaterials;
                    for (int i = 0; i < materials.Length; i++)
                    {
                        Material sourceMaterial = materials[i];
                        if (sourceMaterial == null) continue;
                        string path = Folder + "/" + name + "_" + sourceMaterial.name.Replace('/', '_') + ".mat";
                        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
                        if (material == null)
                        {
                            material = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
                            AssetDatabase.CreateAsset(material, path);
                        }
                        material.shader = Shader.Find(flash ? "AlphaProject/Particles/Muzzle Alpha Mask"
                            : "Universal Render Pipeline/Particles/Unlit");
                        material.SetTexture("_BaseMap", sourceMaterial.mainTexture);
                        Color color = sourceMaterial.HasProperty("_TintColor") ? sourceMaterial.GetColor("_TintColor")
                            : sourceMaterial.HasProperty("_Color") ? sourceMaterial.GetColor("_Color") : Color.white;
                        material.SetColor("_BaseColor", color);
                        material.SetFloat("_Surface", 1f);
                        material.SetFloat("_Blend", flash ? 2f : 0f);
                        material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                        material.SetFloat("_DstBlend", (float)(flash ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
                        material.SetFloat("_ZWrite", 0f);
                        material.SetFloat("_Cull", 0f);
                        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                        material.renderQueue = (int)RenderQueue.Transparent;
                        EditorUtility.SetDirty(material);
                        materials[i] = material;
                    }
                    renderer.sharedMaterials = materials;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                }
                return PrefabUtility.SaveAsPrefabAsset(root, Folder + "/" + name + ".prefab");
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static RuntimeAnimatorController BuildHostileController()
        {
            string path = Folder + "/Hostile.controller";
            AnimatorController existing = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if (existing != null)
            {
                foreach (var state in existing.layers[0].stateMachine.states)
                {
                    if (state.state.name == "Death") state.state.motion = NonLoopingClip("Adult_Death_Backward");
                    if (state.state.name == "Hit") state.state.motion = NonLoopingClip("Adult_Hit_Reaction_Light");
                }
                EditorUtility.SetDirty(existing);
                return existing;
            }
            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(path);
            var layers = controller.layers;
            layers[0].iKPass = true;
            controller.layers = layers;
            controller.AddParameter("MoveSpeed", AnimatorControllerParameterType.Float);
            controller.AddParameter("Hit", AnimatorControllerParameterType.Trigger);
            controller.AddParameter("Dead", AnimatorControllerParameterType.Bool);
            const string motions = "Assets/ithappy/Apocalypse_Free/Animations/Adult_Animations/";
            AnimationClip Clip(string name) => AssetDatabase.LoadAssetAtPath<AnimationClip>(motions + name + ".anim");
            BlendTree tree = new BlendTree { name = "Hostile movement", blendParameter = "MoveSpeed", useAutomaticThresholds = false };
            AssetDatabase.AddObjectToAsset(tree, controller);
            tree.AddChild(Clip("AC_Adult_Idle_Relaxed"), 0f);
            tree.AddChild(Clip("AC_Adult_Walk_Forward"), 1.6f);
            tree.AddChild(Clip("AC_Adult_Run_Forward"), 2.8f);
            var machine = controller.layers[0].stateMachine;
            var move = machine.AddState("Locomotion"); move.motion = tree; machine.defaultState = move;
            var hit = machine.AddState("Hit"); hit.motion = NonLoopingClip("Adult_Hit_Reaction_Light");
            var death = machine.AddState("Death"); death.motion = NonLoopingClip("Adult_Death_Backward");
            var toDeath = machine.AddAnyStateTransition(death);
            toDeath.hasExitTime = false; toDeath.duration = .12f; toDeath.canTransitionToSelf = false;
            toDeath.AddCondition(AnimatorConditionMode.If, 0f, "Dead");
            var toHit = move.AddTransition(hit); toHit.hasExitTime = false; toHit.duration = .06f;
            toHit.AddCondition(AnimatorConditionMode.If, 0f, "Hit");
            toHit.AddCondition(AnimatorConditionMode.IfNot, 0f, "Dead");
            var recover = hit.AddTransition(move); recover.hasExitTime = true; recover.exitTime = .8f; recover.duration = .15f;
            return controller;
        }

        private static AnimationClip NonLoopingClip(string name)
        {
            string path = Folder + "/" + name + ".anim";
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (clip == null)
            {
                clip = Object.Instantiate(AssetDatabase.LoadAssetAtPath<AnimationClip>(
                    "Assets/ithappy/Apocalypse_Free/Animations/Adult_Animations/" + name + ".anim"));
                clip.name = name;
                AssetDatabase.CreateAsset(clip, path);
            }
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = false;
            settings.loopBlend = false;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            EditorUtility.SetDirty(clip);
            return clip;
        }

        private static GameObject[] BuildHostileCharacters(RuntimeAnimatorController controller)
        {
            var result = new List<GameObject>();
            var spawner = new SerializedObject(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Resources/ExplorationEnemySpawner.prefab").GetComponent<ExplorationEnemySpawner>());
            var characters = spawner.FindProperty("heistCharacters");
            var map = new Dictionary<string, string>
            {
                { "Hips", "Hips" }, { "Spine", "Spine_01" }, { "Chest", "Spine_02" },
                { "UpperChest", "Spine_03" }, { "Neck", "Neck" }, { "Head", "Head" },
                { "LeftShoulder", "Clavicle_L" }, { "LeftUpperArm", "Shoulder_L" },
                { "LeftLowerArm", "Elbow_L" }, { "LeftHand", "Hand_L" },
                { "RightShoulder", "Clavicle_R" }, { "RightUpperArm", "Shoulder_R" },
                { "RightLowerArm", "Elbow_R" }, { "RightHand", "Hand_R" },
                { "LeftUpperLeg", "thigh_stretch.l" }, { "LeftLowerLeg", "leg_stretch.l" },
                { "LeftFoot", "foot.l" }, { "LeftToes", "toes_01.l" },
                { "RightUpperLeg", "thigh_stretch.r" }, { "RightLowerLeg", "leg_stretch.r" },
                { "RightFoot", "foot.r" }, { "RightToes", "toes_01.r" }
            };
            for (int i = 0; i < characters.arraySize; i++)
            {
                var source = (GameObject)characters.GetArrayElementAtIndex(i).objectReferenceValue;
                GameObject root = Object.Instantiate(source);
                root.name = source.name;
                try
                {
                    string avatarPath = Folder + "/" + source.name + "Avatar.asset";
                    Avatar avatar = AssetDatabase.LoadAssetAtPath<Avatar>(avatarPath);
                    if (avatar == null)
                    {
                        var transforms = root.GetComponentsInChildren<Transform>(true);
                        var description = new HumanDescription
                        {
                            human = map.Select(pair => new HumanBone { humanName = pair.Key, boneName = pair.Value,
                                limit = new HumanLimit { useDefaultValues = true } }).ToArray(),
                            skeleton = transforms.Select(t => new SkeletonBone { name = t.name, position = t.localPosition,
                                rotation = t.localRotation, scale = t.localScale }).ToArray(),
                            upperArmTwist = .5f, lowerArmTwist = .5f, upperLegTwist = .5f, lowerLegTwist = .5f,
                            armStretch = .05f, legStretch = .05f
                        };
                        avatar = AvatarBuilder.BuildHumanAvatar(root, description);
                        avatar.name = source.name + " Humanoid";
                        if (!avatar.isValid || !avatar.isHuman) throw new System.InvalidOperationException("Invalid avatar: " + source.name);
                        AssetDatabase.CreateAsset(avatar, avatarPath);
                    }
                    Animator animator = root.GetComponent<Animator>();
                    if (animator == null) animator = root.AddComponent<Animator>();
                    animator.avatar = avatar;
                    animator.runtimeAnimatorController = controller;
                    animator.applyRootMotion = false;
                    foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
                    {
                        var materials = renderer.sharedMaterials;
                        for (int m = 0; m < materials.Length; m++)
                        {
                            Material original = materials[m];
                            if (original == null || original.shader.name.StartsWith("Universal Render Pipeline/")) continue;
                            string materialPath = Folder + "/Character_" + AssetDatabase.AssetPathToGUID(
                                AssetDatabase.GetAssetPath(original)) + ".mat";
                            Material converted = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
                            if (converted == null)
                            {
                                converted = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                                AssetDatabase.CreateAsset(converted, materialPath);
                            }
                            converted.SetTexture("_BaseMap", original.mainTexture);
                            converted.SetColor("_BaseColor", original.color);
                            converted.SetFloat("_Smoothness", original.HasProperty("_Glossiness") ? original.GetFloat("_Glossiness") : .25f);
                            converted.SetFloat("_Metallic", original.HasProperty("_Metallic") ? original.GetFloat("_Metallic") : 0f);
                            if (original.HasProperty("_Mode") && original.GetFloat("_Mode") >= 2f)
                            {
                                converted.SetFloat("_Surface", 1f);
                                converted.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                                converted.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                                converted.SetFloat("_ZWrite", 0f);
                                converted.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                                converted.renderQueue = (int)RenderQueue.Transparent;
                            }
                            EditorUtility.SetDirty(converted);
                            materials[m] = converted;
                        }
                        renderer.sharedMaterials = materials;
                    }
                    result.Add(PrefabUtility.SaveAsPrefabAsset(root, Folder + "/" + source.name + " Animated.prefab"));
                }
                finally { Object.DestroyImmediate(root); }
            }
            return result.ToArray();
        }
    }
}
