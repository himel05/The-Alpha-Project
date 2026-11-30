using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace AlphaProject.Editor
{
    public static class BuildSoldierAnimations
    {
        private const string MotionsFolder = "Assets/Kevin Iglesias/Human Animations/Animations/Male/";
        public const string ControllerPath = "Assets/Characters/UnitySoldier/SoldierLocomotion.controller";

        [MenuItem("Alpha Project/Build Soldier Animations")]
        public static void Build()
        {
            AnimationClip idle = Clip(MotionsFolder + "Idles/HumanM@Idle01.fbx", "HumanM@Idle01");
            AnimationClip walk = Clip(MotionsFolder + "Movement/Walk/HumanM@Walk01_Forward.fbx", "HumanM@Walk01_Forward");
            AnimationClip run = Clip(MotionsFolder + "Movement/Run/HumanM@Run01_Forward.fbx", "HumanM@Run01_Forward");
            AnimationClip jump = Clip(MotionsFolder + "Movement/Jump/HumanM@Jump01.fbx", "HumanM@Jump01");
            if (idle == null || walk == null || run == null || jump == null)
            {
                Debug.LogError("Human Basic Motions FREE clips have not imported yet.");
                return;
            }

            AnimatorController previous = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (previous != null)
                AssetDatabase.DeleteAsset(ControllerPath);

            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            AnimatorControllerLayer baseLayer = controller.layers[0];
            baseLayer.iKPass = true;
            controller.layers = new[] { baseLayer };
            controller.AddParameter("MoveSpeed", AnimatorControllerParameterType.Float);
            controller.AddParameter(new AnimatorControllerParameter
            {
                name = "Grounded",
                type = AnimatorControllerParameterType.Bool,
                defaultBool = true
            });

            BlendTree locomotionTree = new BlendTree
            {
                name = "Locomotion",
                blendType = BlendTreeType.Simple1D,
                blendParameter = "MoveSpeed",
                useAutomaticThresholds = false
            };
            AssetDatabase.AddObjectToAsset(locomotionTree, controller);
            locomotionTree.AddChild(idle, 0f);
            locomotionTree.AddChild(walk, 0.5f);
            locomotionTree.AddChild(run, 1f);

            AnimatorStateMachine machine = controller.layers[0].stateMachine;
            AnimatorState locomotion = machine.AddState("Locomotion");
            locomotion.motion = locomotionTree;
            machine.defaultState = locomotion;

            AnimatorState airborne = machine.AddState("Jump");
            airborne.motion = jump;
            airborne.speed = 2f;

            AnimatorStateTransition takeoff = locomotion.AddTransition(airborne);
            takeoff.hasExitTime = false;
            takeoff.duration = 0.1f;
            takeoff.AddCondition(AnimatorConditionMode.IfNot, 0f, "Grounded");

            AnimatorStateTransition landing = airborne.AddTransition(locomotion);
            landing.hasExitTime = false;
            landing.duration = 0.12f;
            landing.AddCondition(AnimatorConditionMode.If, 0f, "Grounded");

            AssetDatabase.SaveAssets();
            CreatePrototypeScene.AddThirdPerson();
            Debug.Log("Human Basic Motions FREE idle, walk, run and jump connected to the Soldier.");
        }

        private static AnimationClip Clip(string path, string name)
        {
            foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (asset is AnimationClip clip && clip.name == name)
                    return clip;
            }
            return null;
        }
    }
}
