using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace AlphaProject.EditorTools
{
    /// <summary>
    /// Sets the game logo (Assets/Icons/GameIcon.png) as the player icon.
    /// - Forces the PNG to import as a plain 2D texture (Texture Type Default, Shape 2D,
    ///   no compression, no mipmaps) so the Player Settings icon slot accepts it.
    /// - Assigns it as the Default Icon and to every Windows/Mac/Linux (Standalone) icon size.
    /// Menu: Alpha Project/Game Icon/*
    /// Remote trigger: write "apply" or "report" (one per line) to Temp/GameIcon.job.
    /// Reports go to Tools/GameIcon/.
    /// </summary>
    [InitializeOnLoad]
    public static class GameIconSetup
    {
        const string IconPath = "Assets/Icons/GameIcon.png";
        const string JobPath = "Temp/GameIcon.job";
        const string ReportDir = "Tools/GameIcon";
        const string BackupDir = "Backups/GameIcon_2026-11-29";

        static double nextPoll;

        static GameIconSetup()
        {
            EditorApplication.update += Poll;
        }

        static void Poll()
        {
            if (EditorApplication.timeSinceStartup < nextPoll) return;
            nextPoll = EditorApplication.timeSinceStartup + 1.0;
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return;
            if (!File.Exists(JobPath)) return;

            string[] lines;
            try { lines = File.ReadAllLines(JobPath); File.Delete(JobPath); }
            catch { return; }

            foreach (var raw in lines)
            {
                var cmd = raw.Trim().ToLowerInvariant();
                if (cmd.Length == 0) continue;
                try
                {
                    switch (cmd)
                    {
                        case "apply": Apply(); break;
                        case "report": Report(); break;
                        default: WriteReport("unknown-command", "Unknown command: " + cmd); break;
                    }
                }
                catch (Exception e)
                {
                    WriteReport("error", cmd + " failed: " + e);
                }
            }
        }

        [MenuItem("Alpha Project/Game Icon/Apply Logo As Game Icon")]
        public static void Apply()
        {
            if (!File.Exists(IconPath))
            {
                WriteReport("apply", "Icon file not found: " + IconPath);
                return;
            }

            BackupProjectSettings();

            // 1) Import as a plain 2D texture.
            AssetDatabase.ImportAsset(IconPath, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(IconPath) as TextureImporter;
            if (importer == null)
            {
                WriteReport("apply", "No TextureImporter for " + IconPath);
                return;
            }

            importer.textureType = TextureImporterType.Default;
            importer.textureShape = TextureImporterShape.Texture2D;
            importer.sRGBTexture = true;
            importer.alphaSource = TextureImporterAlphaSource.None;
            importer.alphaIsTransparency = false;
            importer.mipmapEnabled = false;
            importer.isReadable = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.maxTextureSize = 1024;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();

            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(IconPath);
            if (tex == null)
            {
                WriteReport("apply", "Could not load Texture2D at " + IconPath);
                return;
            }

            // 2) Default Icon (the top slot in Player Settings > Icon).
            PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { tex }, IconKind.Any);

            // 3) Every Standalone (Windows/Mac/Linux) size uses the same texture.
            int[] sizes = PlayerSettings.GetIconSizes(NamedBuildTarget.Standalone, IconKind.Any);
            var standalone = new Texture2D[sizes.Length];
            for (int i = 0; i < standalone.Length; i++) standalone[i] = tex;
            PlayerSettings.SetIcons(NamedBuildTarget.Standalone, standalone, IconKind.Any);

            AssetDatabase.SaveAssets();
            Report();
        }

        [MenuItem("Alpha Project/Game Icon/Report")]
        public static void Report()
        {
            var sb = new StringBuilder();
            var importer = AssetImporter.GetAtPath(IconPath) as TextureImporter;
            if (importer != null)
            {
                sb.AppendLine("Importer: type=" + importer.textureType + " shape=" + importer.textureShape +
                              " compression=" + importer.textureCompression + " mipmaps=" + importer.mipmapEnabled);
            }
            else
            {
                sb.AppendLine("Importer: missing for " + IconPath);
            }

            var def = PlayerSettings.GetIcons(NamedBuildTarget.Unknown, IconKind.Any);
            sb.AppendLine("Default icon: " + Describe(def));

            var std = PlayerSettings.GetIcons(NamedBuildTarget.Standalone, IconKind.Any);
            var sizes = PlayerSettings.GetIconSizes(NamedBuildTarget.Standalone, IconKind.Any);
            sb.AppendLine("Standalone sizes: " + string.Join(",", sizes));
            sb.AppendLine("Standalone icons: " + Describe(std));
            WriteReport("report", sb.ToString());
        }

        static string Describe(Texture2D[] icons)
        {
            if (icons == null || icons.Length == 0) return "(none)";
            var parts = new string[icons.Length];
            for (int i = 0; i < icons.Length; i++)
                parts[i] = icons[i] != null ? AssetDatabase.GetAssetPath(icons[i]) : "(empty)";
            return string.Join(" | ", parts);
        }

        static void BackupProjectSettings()
        {
            const string src = "ProjectSettings/ProjectSettings.asset";
            string dst = Path.Combine(BackupDir, "ProjectSettings.asset");
            if (!File.Exists(src) || File.Exists(dst)) return;
            Directory.CreateDirectory(BackupDir);
            File.Copy(src, dst);
        }

        static void WriteReport(string name, string text)
        {
            Directory.CreateDirectory(ReportDir);
            File.WriteAllText(Path.Combine(ReportDir, name + ".txt"), DateTime.Now + "\n" + text + "\n");
            Debug.Log("[GameIcon] " + name + ": " + text);
        }
    }
}
