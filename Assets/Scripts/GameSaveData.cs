using System;
using System.IO;
using UnityEngine;

namespace AlphaProject
{
    [Serializable]
    public sealed class GameSaveData
    {
        public int version = 1;
        public string scene;
        public string savedUtc;
        public Vector3 playerPosition;
        public Quaternion playerRotation;
        public PrototypeInventory.SaveState inventory;
        public PrototypeWeapon.SaveState weapons;
        public Vector3 vehiclePosition;
        public Quaternion vehicleRotation;
        public bool driving;
        public HoundV3Customization.EquipmentState equipment;
        public WorldSaveState world;
    }

    public static class GameSaveStore
    {
#if UNITY_EDITOR
        public static string EditorSavePathOverride;
#endif
        public static string SavePath
        {
            get
            {
#if UNITY_EDITOR
                if (!string.IsNullOrEmpty(EditorSavePathOverride)) return EditorSavePathOverride;
#endif
                return Path.Combine(Application.persistentDataPath, "Saves", "survival.json");
            }
        }

        public static bool TryRead(out GameSaveData data, out string error) => TryReadAt(SavePath, out data, out error);

        public static bool TryReadAt(string path, out GameSaveData data, out string error)
        {
            data = null;
            error = "";
            if (!File.Exists(path)) { error = "No saved game found."; return false; }
            try
            {
                data = JsonUtility.FromJson<GameSaveData>(File.ReadAllText(path));
                if (data == null || data.version != 1 || data.scene != "ExplorationBlockout"
                    || data.inventory == null || data.weapons == null || data.equipment == null || data.world == null
                    || !Finite(data.playerPosition) || !Finite(data.vehiclePosition)
                    || !ValidRotation(data.playerRotation) || !ValidRotation(data.vehicleRotation))
                    throw new InvalidDataException("Invalid save data or unsupported version.");
                return true;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
                || exception is ArgumentException)
            {
                data = null;
                error = "Cannot read the save file. It may be damaged or inaccessible.";
                Debug.LogWarning("Save read failed: " + exception.Message);
                return false;
            }
        }

        private static bool Finite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
        private static bool ValidRotation(Quaternion q) => float.IsFinite(q.x) && float.IsFinite(q.y)
            && float.IsFinite(q.z) && float.IsFinite(q.w) && Quaternion.Dot(q, q) > .01f;

        public static bool TryWrite(GameSaveData data, out string error) => TryWriteAt(SavePath, data, out error);

        public static bool TryWriteAt(string path, GameSaveData data, out string error)
        {
            error = "";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                data.savedUtc = DateTime.UtcNow.ToString("O");
                string temporary = path + ".tmp";
                File.WriteAllText(temporary, JsonUtility.ToJson(data, true));
                // Replace only after the entire new file was written. Keep the previous save as a backup.
                if (File.Exists(path)) File.Replace(temporary, path, path + ".bak");
                else File.Move(temporary, path);
                return true;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                error = "Could not save. Check available storage and folder permissions.";
                Debug.LogWarning("Save write failed: " + exception.Message);
                return false;
            }
        }
    }
}
