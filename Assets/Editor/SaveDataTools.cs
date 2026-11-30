using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace AlphaProject.EditorTools
{
    /// <summary>
    /// Save cleanup before shipping a build.
    /// Where the game stores data (checked in code, 2026-11-29):
    ///  - Game save: Application.persistentDataPath/Saves/survival.json (+ .bak, .tmp), see GameSaveStore.
    ///    On Windows this is %USERPROFILE%\AppData\LocalLow\&lt;Company&gt;\&lt;Product&gt;\Saves and is the SAME
    ///    folder for the Editor and a Windows build on this PC.
    ///  - Settings (PlayerPrefs): Settings.MasterVolume / LookSensitivity / HudScale / Language / ViewDistance.
    ///    Editor:  HKCU\Software\Unity\UnityEditor\&lt;Company&gt;\&lt;Product&gt;
    ///    Build:   HKCU\Software\&lt;Company&gt;\&lt;Product&gt;
    /// Nothing here is ever included in a build. Deleting only happens when a menu item is clicked
    /// and the confirmation dialog is accepted. Menu: Alpha Project/Save/*
    /// Remote trigger (read-only): write "report" to Temp/SaveDataTools.job; report goes to Tools/SaveDataTools/report.txt.
    /// </summary>
    [InitializeOnLoad]
    public static class SaveDataTools
    {
        const string JobPath = "Temp/SaveDataTools.job";
        const string ReportDir = "Tools/SaveDataTools";
        const string Menu = "Alpha Project/Save/";

        static readonly string[] PrefKeys =
        {
            "Settings.MasterVolume", "Settings.LookSensitivity", "Settings.HudScale",
            "Settings.Language", "Settings.ViewDistance"
        };

        static double nextPoll;

        static SaveDataTools()
        {
            EditorApplication.update += Poll;
        }

        // ---------- paths ----------

        static string SaveFolder => Path.Combine(Application.persistentDataPath, "Saves");
        static string SaveFile => Path.Combine(SaveFolder, "survival.json");
        static string EditorPrefsRegistry => @"HKCU\Software\Unity\UnityEditor\" + PlayerSettings.companyName + @"\" + PlayerSettings.productName;
        static string BuildPrefsRegistry => @"HKCU\Software\" + PlayerSettings.companyName + @"\" + PlayerSettings.productName;
        static bool IsWindows => Application.platform == RuntimePlatform.WindowsEditor;

        // ---------- menu ----------

        [MenuItem(Menu + "Show Save Status", false, 0)]
        static void ShowStatus()
        {
            string report = BuildReport();
            WriteReport(report);
            Debug.Log("[SaveDataTools]\n" + report);
            EditorUtility.DisplayDialog("Save status", report, "OK");
        }

        [MenuItem(Menu + "Open Save Folder", false, 1)]
        static void OpenSaveFolder()
        {
            string folder = Directory.Exists(SaveFolder) ? SaveFolder : Application.persistentDataPath;
            if (!Directory.Exists(folder))
            {
                EditorUtility.DisplayDialog("Save folder", "No save folder yet:\n" + folder, "OK");
                return;
            }
            EditorUtility.RevealInFinder(folder);
        }

        [MenuItem(Menu + "Delete Game Save (survival.json)", false, 20)]
        static void DeleteGameSaveMenu()
        {
            if (!CanDelete()) return;
            if (!Directory.Exists(SaveFolder))
            {
                EditorUtility.DisplayDialog("Delete game save", "There is no game save on this PC.\n" + SaveFolder, "OK");
                return;
            }
            if (!EditorUtility.DisplayDialog("Delete game save",
                    "This permanently deletes the game save folder (survival.json, .bak, .tmp):\n\n" + SaveFolder +
                    "\n\nThe Editor and the Windows build on this PC share this file, so both will start without a save.\n" +
                    "Settings (volume, language, etc.) are kept.",
                    "Delete", "Cancel"))
                return;

            string result = DeleteGameSave();
            Finish("Delete game save", result);
        }

        [MenuItem(Menu + "Delete All Saves + Settings", false, 21)]
        static void DeleteAllMenu()
        {
            if (!CanDelete()) return;
            string message =
                "This permanently deletes:\n\n" +
                "1) Game save folder:\n" + SaveFolder + "\n\n" +
                "2) Editor settings (PlayerPrefs):\n" + EditorPrefsRegistry + "\n" +
                (IsWindows ? "\n3) Build settings (PlayerPrefs of the built .exe):\n" + BuildPrefsRegistry + "\n" : "") +
                "\nSettings = volume, mouse sensitivity, UI size, language, view distance.\nThis cannot be undone.";
            if (!EditorUtility.DisplayDialog("Delete all saves + settings", message, "Delete all", "Cancel"))
                return;

            var sb = new StringBuilder();
            sb.AppendLine(DeleteGameSave());
            PlayerPrefs.DeleteAll();
            PlayerPrefs.Save();
            sb.AppendLine("Editor PlayerPrefs deleted.");
            if (IsWindows) sb.AppendLine(DeleteRegistryKey(BuildPrefsRegistry));
            Finish("Delete all saves + settings", sb.ToString().TrimEnd());
        }

        [MenuItem(Menu + "Delete Game Save (survival.json)", true)]
        [MenuItem(Menu + "Delete All Saves + Settings", true)]
        static bool ValidateDelete() => !EditorApplication.isPlayingOrWillChangePlaymode;

        // ---------- work ----------

        static bool CanDelete()
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode) return true;
            EditorUtility.DisplayDialog("Save tools", "Stop Play mode first. The game could write the save again.", "OK");
            return false;
        }

        static string DeleteGameSave()
        {
            if (!Directory.Exists(SaveFolder)) return "No game save folder (nothing to delete).";
            try
            {
                int count = Directory.GetFiles(SaveFolder, "*", SearchOption.AllDirectories).Length;
                Directory.Delete(SaveFolder, true);
                return "Game save folder deleted (" + count + " file(s)): " + SaveFolder;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return "FAILED to delete " + SaveFolder + " : " + e.Message + " (close the game .exe and try again)";
            }
        }

        static string DeleteRegistryKey(string key)
        {
            if (!RegistryKeyExists(key)) return "No build PlayerPrefs in registry (nothing to delete): " + key;
            int code = RunReg("delete \"" + key + "\" /f", out string output);
            return code == 0
                ? "Build PlayerPrefs deleted: " + key
                : "FAILED to delete " + key + " : " + output.Trim();
        }

        static bool RegistryKeyExists(string key) => IsWindows && RunReg("query \"" + key + "\"", out _) == 0;

        static int RunReg(string arguments, out string output)
        {
            output = "";
            try
            {
                var info = new ProcessStartInfo("reg.exe", arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var process = Process.Start(info))
                {
                    if (process == null) return -1;
                    output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
                    if (!process.WaitForExit(10000)) return -1;
                    return process.ExitCode;
                }
            }
            catch (Exception e)
            {
                output = e.Message;
                return -1;
            }
        }

        static string BuildReport()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Company / Product: " + PlayerSettings.companyName + " / " + PlayerSettings.productName);
            sb.AppendLine("Save folder: " + SaveFolder);
            if (Directory.Exists(SaveFolder))
            {
                foreach (string file in Directory.GetFiles(SaveFolder, "*", SearchOption.AllDirectories))
                {
                    var fi = new FileInfo(file);
                    sb.AppendLine("  - " + fi.Name + "  " + fi.Length + " bytes  " + fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm"));
                }
            }
            else sb.AppendLine("  (no save)");

            sb.AppendLine("Editor PlayerPrefs (" + EditorPrefsRegistry + "):");
            bool any = false;
            foreach (string key in PrefKeys)
            {
                if (!PlayerPrefs.HasKey(key)) continue;
                any = true;
                sb.AppendLine("  - " + key);
            }
            if (!any) sb.AppendLine("  (none)");

            if (IsWindows)
                sb.AppendLine("Build PlayerPrefs (" + BuildPrefsRegistry + "): " + (RegistryKeyExists(BuildPrefsRegistry) ? "present" : "none"));
            sb.AppendLine("Builds never include these. They live only on this PC.");
            return sb.ToString().TrimEnd();
        }

        static void Finish(string title, string result)
        {
            WriteReport(title + "\n" + result + "\n\nAfter:\n" + BuildReport());
            Debug.Log("[SaveDataTools] " + title + "\n" + result);
            EditorUtility.DisplayDialog(title, result, "OK");
        }

        static void WriteReport(string text)
        {
            try
            {
                Directory.CreateDirectory(ReportDir);
                File.WriteAllText(Path.Combine(ReportDir, "report.txt"), DateTime.Now + "\n" + text + "\n");
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogWarning("[SaveDataTools] report write failed: " + e.Message);
            }
        }

        // Remote trigger is read-only on purpose: it can only write a status report, never delete.
        static void Poll()
        {
            if (EditorApplication.timeSinceStartup < nextPoll) return;
            nextPoll = EditorApplication.timeSinceStartup + 1.0;
            if (EditorApplication.isCompiling || !File.Exists(JobPath)) return;
            string job;
            try { job = File.ReadAllText(JobPath).Trim(); File.Delete(JobPath); }
            catch (IOException) { return; }
            if (job == "report") WriteReport(BuildReport());
        }
    }
}
