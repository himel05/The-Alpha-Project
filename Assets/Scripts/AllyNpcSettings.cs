using UnityEngine;

namespace AlphaProject
{
    // Loaded from Resources/AllyNpcSettings. Swap models, lines and numbers here without touching code.
    [CreateAssetMenu(menuName = "Alpha Project/Ally NPC Settings")]
    public sealed class AllyNpcSettings : ScriptableObject
    {
        [Header("Quest giver (main settlement)")]
        [Tooltip("Animated low poly character. Empty = first HEIST character from the Gameplay Feedback library.")]
        public GameObject questGiverCharacter;
        public string questGiverNameKorean = "정착지 관리인";
        public string questGiverNameEnglish = "Settlement Keeper";
        [Tooltip("Scene object the quest giver stands near. An empty object named 'Quest Giver Spawn' overrides it.")]
        public string questGiverAnchor = "main house";
        [Tooltip("Child of the anchor the NPC stands in front of (outside the building).")]
        public string questGiverDoor = "Wall With Door";
        [Min(0f)] public float questGiverDoorDistance = 2.5f;
        public Vector3 questGiverOffset = Vector3.zero;
        [TextArea(2, 4)] public string[] questIntroLinesKorean =
        {
            "어서와, 보스한테 들었어. 이곳의 책임자로 임명되었다고?",
            "일단 자재가 부족해서 자재부터 가져와야 해. 이곳으로 가면 자재가 있을거야.",
            "다만, 강도들이 좀 있을 수 있어. 이걸 가져가."
        };
        [TextArea(2, 4)] public string[] questIntroLinesEnglish =
        {
            "Welcome. The boss told me about you. So you're the one put in charge of this place?",
            "First things first, we're short on materials, so we need to bring some in. Head over there and you'll find what we need.",
            "Fair warning though, there might be some bandits around. Here, take this."
        };
        public string rewardWeapon = "Pistol";
        [Min(0)] public int rewardPistolAmmo = 60;
        [Tooltip("Path under the scene root that marks where the materials are.")]
        public string materialsArea = "Exploration Map/03 Ruins";
        public string materialsAreaKorean = "폐허 지역";
        public string materialsAreaEnglish = "the Ruins";
        [Min(1)] public int requiredScrap = 10;

        [Header("SWAT companion (out side house)")]
        public GameObject companionCharacter;
        [Tooltip("Humanoid avatar for the companion model (the SWAT prefab has no Animator of its own).")]
        public Avatar companionAvatar;
        public GameObject companionWeapon;
        public string companionNameKorean = "SWAT 대원";
        public string companionNameEnglish = "SWAT Officer";
        [Tooltip("Scene object the companion waits near. An empty object named 'SWAT Companion Spawn' overrides it.")]
        public string companionAnchor = "out side house";
        public Vector3 companionOffset = Vector3.zero;
        [Min(1f)] public float companionRange = 38f;
        [Min(1f)] public float companionDamage = 18f;
        [Min(0.05f)] public float companionFireInterval = 0.22f;

        // Text in the language picked in Options.
        public string QuestGiverName => GameLanguage.T(questGiverNameKorean, questGiverNameEnglish);
        public string[] QuestIntroLines => GameLanguage.T(questIntroLinesKorean, questIntroLinesEnglish);
        public string MaterialsAreaLabel => GameLanguage.T(materialsAreaKorean, materialsAreaEnglish);
        public string CompanionName => GameLanguage.T(companionNameKorean, companionNameEnglish);
    }
}
