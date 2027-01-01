using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SceneVisualDiff
{
    /// <summary>
    /// Standard camera angles captured for each scene snapshot.
    /// SceneView is appended at the end to preserve enum compatibility with earlier snapshots.
    /// </summary>
    public enum CameraAngle
    {
        Front = 0,
        Back = 1,
        Top = 2,
        Perspective = 3,
        SceneView = 4
    }

    /// <summary>
    /// Determines how the 4 auto-orbit cameras (Front, Back, Top, Perspective) are framed.
    /// </summary>
    public enum CaptureFramingMode
    {
        SceneViewPivot = 0,
        SmartBounds = 1
    }

    /// <summary>
    /// Serializable metadata for a single scene visual diff snapshot.
    /// Stored as metadata.json inside Library/SceneVisualDiff/&lt;id&gt;/.
    /// </summary>
    [Serializable]
    public class SceneVisualDiffSnapshot
    {
        public string id;
        public string timestamp;
        public string scenePath;
        public string sceneName;
        public string backupScenePath;
        public List<string> captureAngles = new List<string>();
        public List<string> capturePaths = new List<string>();
        public bool usedSceneViewFallback;
        public string framingMode;
        public string note;

        /// <summary>
        /// Returns the project-relative PNG path for the requested camera angle, or null if missing.
        /// </summary>
        public string GetCapturePath(CameraAngle angle)
        {
            string angleName = angle.ToString();
            for (int i = 0; i < captureAngles.Count && i < capturePaths.Count; i++)
            {
                if (string.Equals(captureAngles[i], angleName, StringComparison.OrdinalIgnoreCase))
                {
                    return capturePaths[i];
                }
            }

            // Legacy positional fallback only for the original 4 angles when angle names are absent
            if (captureAngles.Count == 0 && angle != CameraAngle.SceneView)
            {
                int index = (int)angle;
                if (index >= 0 && index < capturePaths.Count)
                {
                    return capturePaths[index];
                }
            }

            return null;
        }

        /// <summary>
        /// Returns a concise time string (HH:mm:ss) extracted from timestamp.
        /// </summary>
        public string GetShortTime()
        {
            if (string.IsNullOrEmpty(timestamp))
            {
                return id ?? string.Empty;
            }

            if (DateTime.TryParse(timestamp, out DateTime parsed))
            {
                return parsed.ToString("HH:mm:ss");
            }

            int spaceIndex = timestamp.LastIndexOf(' ');
            if (spaceIndex >= 0 && spaceIndex < timestamp.Length - 1)
            {
                return timestamp.Substring(spaceIndex + 1);
            }

            return timestamp;
        }

        /// <summary>
        /// Compact dropdown label in "[HH:mm:ss] Note" format so notes never get truncated.
        /// </summary>
        public string GetDisplayLabel()
        {
            string shortTime = GetShortTime();
            if (!string.IsNullOrEmpty(note))
            {
                return $"[{shortTime}] {note}";
            }

            return $"[{shortTime}] (no note)";
        }

        /// <summary>
        /// Full metadata tooltip text for dropdowns and rollback confirmation labels.
        /// </summary>
        public string GetTooltip()
        {
            string noteLine = string.IsNullOrEmpty(note) ? "(no note)" : note;
            string framingLine = string.IsNullOrEmpty(framingMode) ? "Default" : framingMode;
            return $"Note: {noteLine}\nTime: {timestamp}\nScene: {scenePath}\nFraming: {framingLine}\nID: {id}";
        }
    }

    /// <summary>
    /// Project-relative storage utilities for Scene Visual Diff snapshots.
    /// All data lives under Library/SceneVisualDiff/ so Git stays clean.
    /// </summary>
    public static class SceneVisualDiffStorage
    {
        public const string RootRelativeDir = "Library/SceneVisualDiff";
        public const string MetadataFileName = "metadata.json";
        public const string BackupSceneFileName = "backup.unity";

        /// <summary>
        /// Returns the absolute path to the Unity project root directory.
        /// </summary>
        public static string GetProjectRoot()
        {
            return Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        }

        /// <summary>
        /// Converts a project-relative path (e.g. "Library/SceneVisualDiff/...") into an OS absolute path.
        /// </summary>
        public static string ToAbsolutePath(string projectRelativePath)
        {
            if (string.IsNullOrEmpty(projectRelativePath))
            {
                return string.Empty;
            }

            string normalized = projectRelativePath.Replace('/', Path.DirectorySeparatorChar);
            return Path.GetFullPath(Path.Combine(GetProjectRoot(), normalized));
        }

        /// <summary>
        /// Normalizes slashes to forward slashes for cross-platform metadata persistence.
        /// </summary>
        public static string NormalizeRelativePath(string path)
        {
            return string.IsNullOrEmpty(path) ? string.Empty : path.Replace('\\', '/');
        }

        /// <summary>
        /// Saves snapshot metadata JSON inside its snapshot folder.
        /// </summary>
        public static void SaveMetadata(SceneVisualDiffSnapshot snapshot)
        {
            if (snapshot == null || string.IsNullOrEmpty(snapshot.id))
            {
                throw new ArgumentException("Snapshot and snapshot.id must not be empty.");
            }

            string snapshotDirAbs = ToAbsolutePath($"{RootRelativeDir}/{snapshot.id}");
            Directory.CreateDirectory(snapshotDirAbs);

            string metadataAbs = Path.Combine(snapshotDirAbs, MetadataFileName);
            string json = JsonUtility.ToJson(snapshot, true);
            File.WriteAllText(metadataAbs, json);
        }

        /// <summary>
        /// Loads all valid snapshots from Library/SceneVisualDiff/, sorted newest first.
        /// </summary>
        public static List<SceneVisualDiffSnapshot> LoadAllSnapshots(string filterScenePath = null)
        {
            var results = new List<SceneVisualDiffSnapshot>();
            string rootAbs = ToAbsolutePath(RootRelativeDir);
            if (!Directory.Exists(rootAbs))
            {
                return results;
            }

            string[] subDirs = Directory.GetDirectories(rootAbs);
            foreach (string dir in subDirs)
            {
                string metadataAbs = Path.Combine(dir, MetadataFileName);
                if (!File.Exists(metadataAbs))
                {
                    continue;
                }

                try
                {
                    string json = File.ReadAllText(metadataAbs);
                    var snapshot = JsonUtility.FromJson<SceneVisualDiffSnapshot>(json);
                    if (snapshot == null || string.IsNullOrEmpty(snapshot.id))
                    {
                        continue;
                    }

                    if (!string.IsNullOrEmpty(filterScenePath) &&
                        !string.Equals(snapshot.scenePath, filterScenePath, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    results.Add(snapshot);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[SceneVisualDiff] Failed to read metadata at '{metadataAbs}': {ex.Message}");
                }
            }

            // Sort newest first by ID (timestamp-prefixed yyyyMMdd_HHmmss_xxxx)
            results.Sort((a, b) => string.CompareOrdinal(b.id, a.id));
            return results;
        }

        /// <summary>
        /// Checks whether a snapshot's backup.unity file exists on disk.
        /// </summary>
        public static bool HasValidBackup(SceneVisualDiffSnapshot snapshot)
        {
            if (snapshot == null || string.IsNullOrEmpty(snapshot.backupScenePath))
            {
                return false;
            }

            return File.Exists(ToAbsolutePath(snapshot.backupScenePath));
        }
    }
}
