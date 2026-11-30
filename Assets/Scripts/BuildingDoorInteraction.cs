using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace AlphaProject
{
    public interface IBuildingDoor
    {
        Transform DoorTransform { get; }
        bool DoorIsOpen { get; }
        void ToggleDoor();
    }

    internal static class BuildingDoorInteraction
    {
        private const float Range = 3.5f;
        private static readonly HashSet<IBuildingDoor> Doors = new HashSet<IBuildingDoor>();
        private static FirstPersonController player;
        private static GUIStyle promptStyle;

        public static void Register(IBuildingDoor door) => Doors.Add(door);
        public static void Unregister(IBuildingDoor door) => Doors.Remove(door);

        public static bool IsNearest(IBuildingDoor door)
        {
            if (!CanInteract()) return false;
            IBuildingDoor closest = null;
            float bestDistance = Range * Range;
            foreach (IBuildingDoor candidate in Doors)
            {
                if (!(candidate is MonoBehaviour component) || component == null
                    || !component.isActiveAndEnabled
                    || candidate.DoorTransform.gameObject.layer == 2) continue;
                Vector3 offset = candidate.DoorTransform.position - player.transform.position;
                offset.y = 0f;
                float distance = offset.sqrMagnitude;
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                closest = candidate;
            }
            return ReferenceEquals(closest, door);
        }

        public static bool WasPressed(IBuildingDoor door)
        {
            return Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame
                && IsNearest(door);
        }

        public static void DrawPrompt(IBuildingDoor door, string name)
        {
            if (HoundGarageStation.AnyOpen || BasicBuildingMode.AnyActive || !IsNearest(door)) return;
            if (promptStyle == null)
            {
                promptStyle = new GUIStyle(GUI.skin.box)
                {
                    fontSize = 20,
                    alignment = TextAnchor.MiddleCenter
                };
            }
            string action = door.DoorIsOpen ? "Close" : "Open";
            GUI.Box(new Rect(Screen.width * 0.5f - 160f,
                Screen.height * 0.63f, 320f, 42f), "E: " + action + " " + name,
                promptStyle);
        }

        private static bool CanInteract()
        {
            if (Time.timeScale <= 0f) return false;
            if (player == null) player = Object.FindAnyObjectByType<FirstPersonController>();
            if (player == null || !player.isActiveAndEnabled || player.BuildingMode
                || player.IsInVehicle) return false;
            CharacterController movement = player.GetComponent<CharacterController>();
            return movement != null && movement.enabled;
        }
    }
}
