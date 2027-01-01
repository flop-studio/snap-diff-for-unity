using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SceneVisualDiff
{
    /// <summary>
    /// Handles backing up the active Unity scene, framing &amp; rendering 4 camera angles to PNG,
    /// and rolling back a scene from a saved snapshot backup.
    /// Compatible with Unity 2022.3 LTS and Unity 6 (URP &amp; Built-in Render Pipeline).
    /// </summary>
    public static class SceneVisualDiffCapture
    {
        public const int CaptureWidth = 1024;
        public const int CaptureHeight = 576;

        private const float DefaultFieldOfView = 50f;
        private const float FramingPadding = 1.2f;

        /// <summary>
        /// Backs up the active scene into Library/SceneVisualDiff/&lt;id&gt;/backup.unity
        /// and captures Front, Back, Top, and Perspective 1024x576 PNG views.
        /// </summary>
        public static SceneVisualDiffSnapshot TakeSnapshot(string note = "", bool promptSaveIfDirty = true)
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid() || string.IsNullOrEmpty(activeScene.path))
            {
                EditorUtility.DisplayDialog(
                    "Scene Visual Diff",
                    "The active scene has not been saved yet. Please save the scene first before taking a snapshot.",
                    "OK");
                return null;
            }

            if (activeScene.isDirty)
            {
                if (promptSaveIfDirty)
                {
                    bool shouldSave = EditorUtility.DisplayDialog(
                        "Save Active Scene?",
                        $"Scene '{activeScene.name}' has unsaved changes.\n\nSave the scene now so the backup reflects your current edits?",
                        "Save & Take Snapshot",
                        "Cancel");

                    if (!shouldSave)
                    {
                        return null;
                    }
                }

                if (!EditorSceneManager.SaveScene(activeScene))
                {
                    Debug.LogWarning("[SceneVisualDiff] Snapshot aborted because the active scene could not be saved.");
                    return null;
                }
            }

            string absScenePath = SceneVisualDiffStorage.ToAbsolutePath(activeScene.path);
            if (!File.Exists(absScenePath))
            {
                Debug.LogError($"[SceneVisualDiff] Active scene file not found on disk: {absScenePath}");
                return null;
            }

            DateTime now = DateTime.Now;
            string shortGuid = Guid.NewGuid().ToString("N").Substring(0, 6);
            string snapshotId = $"{now:yyyyMMdd_HHmmss}_{shortGuid}";
            string snapshotRelDir = $"{SceneVisualDiffStorage.RootRelativeDir}/{snapshotId}";
            string snapshotAbsDir = SceneVisualDiffStorage.ToAbsolutePath(snapshotRelDir);
            Directory.CreateDirectory(snapshotAbsDir);

            // 1. Copy active .unity scene file into Library/SceneVisualDiff/<id>/backup.unity
            string backupRelPath = SceneVisualDiffStorage.NormalizeRelativePath(
                $"{snapshotRelDir}/{SceneVisualDiffStorage.BackupSceneFileName}");
            string backupAbsPath = SceneVisualDiffStorage.ToAbsolutePath(backupRelPath);
            File.Copy(absScenePath, backupAbsPath, overwrite: true);

            // 2. Compute scene bounds from active Renderers (or fall back to Scene View camera)
            bool hasRendererBounds = TryCalculateSceneBounds(activeScene, out Bounds sceneBounds);

            var snapshot = new SceneVisualDiffSnapshot
            {
                id = snapshotId,
                timestamp = now.ToString("yyyy-MM-dd HH:mm:ss"),
                scenePath = SceneVisualDiffStorage.NormalizeRelativePath(activeScene.path),
                sceneName = activeScene.name,
                backupScenePath = backupRelPath,
                usedSceneViewFallback = !hasRendererBounds,
                note = note != null ? note.Trim() : string.Empty
            };

            // 3. Render 4 camera angles using a temporary hidden Camera
            CaptureAllAngles(snapshot, snapshotRelDir, hasRendererBounds, sceneBounds);

            // 4. Persist metadata.json
            SceneVisualDiffStorage.SaveMetadata(snapshot);

            Debug.Log($"[SceneVisualDiff] Snapshot '{snapshot.id}' saved ({snapshot.scenePath}).");
            return snapshot;
        }

        /// <summary>
        /// Restores the snapshot's backup.unity over the scene file and reloads it in the Editor.
        /// </summary>
        public static bool RollbackToSnapshot(SceneVisualDiffSnapshot snapshot)
        {
            if (snapshot == null)
            {
                Debug.LogError("[SceneVisualDiff] Cannot rollback: snapshot is null.");
                return false;
            }

            if (string.IsNullOrEmpty(snapshot.scenePath) || string.IsNullOrEmpty(snapshot.backupScenePath))
            {
                Debug.LogError("[SceneVisualDiff] Cannot rollback: snapshot paths are incomplete.");
                return false;
            }

            string absBackupPath = SceneVisualDiffStorage.ToAbsolutePath(snapshot.backupScenePath);
            string absTargetScenePath = SceneVisualDiffStorage.ToAbsolutePath(snapshot.scenePath);

            if (!File.Exists(absBackupPath))
            {
                EditorUtility.DisplayDialog(
                    "Rollback Failed",
                    $"Backup file was not found:\n{snapshot.backupScenePath}",
                    "OK");
                return false;
            }

            try
            {
                string targetDir = Path.GetDirectoryName(absTargetScenePath);
                if (!string.IsNullOrEmpty(targetDir))
                {
                    Directory.CreateDirectory(targetDir);
                }

                File.Copy(absBackupPath, absTargetScenePath, overwrite: true);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                EditorSceneManager.OpenScene(snapshot.scenePath, OpenSceneMode.Single);

                Debug.Log($"[SceneVisualDiff] Rolled back '{snapshot.scenePath}' to snapshot '{snapshot.id}' ({snapshot.timestamp}).");
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[SceneVisualDiff] Rollback failed: {ex.Message}");
                EditorUtility.DisplayDialog("Rollback Failed", ex.Message, "OK");
                return false;
            }
        }

        private static bool TryCalculateSceneBounds(Scene activeScene, out Bounds totalBounds)
        {
            totalBounds = default;
            bool initialized = false;

#if UNITY_2023_1_OR_NEWER
            Renderer[] renderers = UnityEngine.Object.FindObjectsByType<Renderer>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
#else
            Renderer[] renderers = UnityEngine.Object.FindObjectsOfType<Renderer>();
#endif

            foreach (Renderer renderer in renderers)
            {
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy)
                {
                    continue;
                }

                if (renderer.gameObject.scene != activeScene)
                {
                    continue;
                }

                Bounds b = renderer.bounds;
                if (!IsValidBounds(b))
                {
                    continue;
                }

                if (!initialized)
                {
                    totalBounds = b;
                    initialized = true;
                }
                else
                {
                    totalBounds.Encapsulate(b);
                }
            }

            return initialized;
        }

        private static bool IsValidBounds(Bounds bounds)
        {
            Vector3 c = bounds.center;
            Vector3 s = bounds.size;

            if (float.IsNaN(c.x) || float.IsNaN(c.y) || float.IsNaN(c.z) ||
                float.IsInfinity(c.x) || float.IsInfinity(c.y) || float.IsInfinity(c.z))
            {
                return false;
            }

            if (float.IsNaN(s.x) || float.IsNaN(s.y) || float.IsNaN(s.z) ||
                float.IsInfinity(s.x) || float.IsInfinity(s.y) || float.IsInfinity(s.z))
            {
                return false;
            }

            return s.sqrMagnitude > 0.000001f;
        }

        private static void CaptureAllAngles(
            SceneVisualDiffSnapshot snapshot,
            string snapshotRelDir,
            bool hasRendererBounds,
            Bounds sceneBounds)
        {
            GameObject camObj = null;
            RenderTexture rt = null;
            Texture2D readTex = null;
            RenderTexture previousActive = RenderTexture.active;

            try
            {
                camObj = new GameObject("__SceneVisualDiff_TempCamera")
                {
                    hideFlags = HideFlags.HideAndDontSave
                };

                Camera cam = camObj.AddComponent<Camera>();
                cam.enabled = false;
                cam.clearFlags = CameraClearFlags.Skybox;
                cam.backgroundColor = new Color(0.18f, 0.20f, 0.24f, 1f);
                cam.fieldOfView = DefaultFieldOfView;
                cam.allowHDR = false;
                cam.allowMSAA = false;

                rt = new RenderTexture(
                    CaptureWidth,
                    CaptureHeight,
                    24,
                    RenderTextureFormat.ARGB32,
                    RenderTextureReadWrite.sRGB);
                rt.Create();

                readTex = new Texture2D(CaptureWidth, CaptureHeight, TextureFormat.RGB24, false, false);
                cam.targetTexture = rt;

                Vector3 center;
                float radius;
                float distance;
                SceneView fallbackSceneView = null;

                if (hasRendererBounds)
                {
                    center = sceneBounds.center;
                    radius = Mathf.Max(sceneBounds.extents.magnitude, 0.5f);
                    float halfFovRad = cam.fieldOfView * 0.5f * Mathf.Deg2Rad;
                    distance = (radius / Mathf.Sin(halfFovRad)) * FramingPadding;
                }
                else
                {
                    fallbackSceneView = SceneView.lastActiveSceneView;
                    if (fallbackSceneView != null && fallbackSceneView.camera != null)
                    {
                        center = fallbackSceneView.pivot;
                        distance = Mathf.Max(fallbackSceneView.cameraDistance, 8f);
                        radius = distance * 0.25f;
                    }
                    else
                    {
                        center = Vector3.zero;
                        distance = 10f;
                        radius = 2.5f;
                    }
                }

                cam.nearClipPlane = Mathf.Clamp(distance * 0.01f, 0.03f, 1f);
                cam.farClipPlane = Mathf.Max(1000f, distance * 12f);

                CameraAngle[] angles =
                {
                    CameraAngle.Front,
                    CameraAngle.Back,
                    CameraAngle.Top,
                    CameraAngle.Perspective
                };

                foreach (CameraAngle angle in angles)
                {
                    PositionCameraForAngle(cam.transform, angle, center, radius, distance, hasRendererBounds, fallbackSceneView);

                    cam.Render();
                    RenderTexture.active = rt;
                    readTex.ReadPixels(new Rect(0, 0, CaptureWidth, CaptureHeight), 0, 0);
                    readTex.Apply(false, false);

                    string fileName = $"{angle}.png";
                    string relPath = SceneVisualDiffStorage.NormalizeRelativePath($"{snapshotRelDir}/{fileName}");
                    string absPath = SceneVisualDiffStorage.ToAbsolutePath(relPath);

                    byte[] pngBytes = readTex.EncodeToPNG();
                    File.WriteAllBytes(absPath, pngBytes);

                    snapshot.captureAngles.Add(angle.ToString());
                    snapshot.capturePaths.Add(relPath);
                }
            }
            finally
            {
                RenderTexture.active = previousActive;

                if (camObj != null)
                {
                    Camera tempCam = camObj.GetComponent<Camera>();
                    if (tempCam != null)
                    {
                        tempCam.targetTexture = null;
                    }

                    UnityEngine.Object.DestroyImmediate(camObj);
                }

                if (rt != null)
                {
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }

                if (readTex != null)
                {
                    UnityEngine.Object.DestroyImmediate(readTex);
                }
            }
        }

        private static void PositionCameraForAngle(
            Transform camTransform,
            CameraAngle angle,
            Vector3 center,
            float radius,
            float distance,
            bool hasRendererBounds,
            SceneView fallbackSceneView)
        {
            // When falling back to Scene View with no renderers, preserve the exact Scene View camera for Perspective
            if (!hasRendererBounds &&
                angle == CameraAngle.Perspective &&
                fallbackSceneView != null &&
                fallbackSceneView.camera != null)
            {
                camTransform.position = fallbackSceneView.camera.transform.position;
                camTransform.rotation = fallbackSceneView.camera.transform.rotation;
                return;
            }

            switch (angle)
            {
                case CameraAngle.Front:
                    camTransform.position = center + new Vector3(0f, radius * 0.2f, -distance);
                    camTransform.LookAt(center, Vector3.up);
                    break;

                case CameraAngle.Back:
                    camTransform.position = center + new Vector3(0f, radius * 0.2f, distance);
                    camTransform.LookAt(center, Vector3.up);
                    break;

                case CameraAngle.Top:
                    camTransform.position = center + new Vector3(0f, distance * 1.15f, -0.001f);
                    camTransform.LookAt(center, Vector3.forward);
                    break;

                case CameraAngle.Perspective:
                default:
                    camTransform.position = center + new Vector3(distance * 0.72f, distance * 0.58f, -distance * 0.72f);
                    camTransform.LookAt(center, Vector3.up);
                    break;
            }
        }
    }
}
