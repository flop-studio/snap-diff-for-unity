using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SceneVisualDiff
{
    /// <summary>
    /// Handles backing up the active Unity scene, framing &amp; rendering camera angles to PNG,
    /// and rolling back a scene from a saved snapshot backup.
    /// Compatible with Unity 2022.3 LTS and Unity 6 (URP &amp; Built-in Render Pipeline).
    /// </summary>
    public static class SceneVisualDiffCapture
    {
        public const int CaptureWidth = 1024;
        public const int CaptureHeight = 576;

        private const float DefaultFieldOfView = 50f;
        private const float FramingPadding = 1.25f;
        private const int UiLayerIndex = 5;
        private const float MaxSingleRendererSize = 5000f;

        private static readonly string[] IgnoredObjectKeywords =
        {
            "skybox",
            "skydome",
            "sky_dome",
            "skyplane",
            "backdrop",
            "backgroundplane",
            "horizon"
        };

        /// <summary>
        /// Backs up the active scene into Library/SceneVisualDiff/&lt;id&gt;/backup.unity
        /// and captures SceneView, Front, Back, Top, and Perspective 1024x576 PNG views.
        /// </summary>
        public static SceneVisualDiffSnapshot TakeSnapshot(
            string note = "",
            bool promptSaveIfDirty = true,
            CaptureFramingMode framingMode = CaptureFramingMode.SceneViewPivot)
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

            // 2. Determine framing target
            SceneView activeSceneView = SceneView.lastActiveSceneView;
            bool hasSmartBounds = TryCalculateSmartSceneBounds(activeScene, out Bounds sceneBounds);
            bool usedFallback = false;

            if (framingMode == CaptureFramingMode.SceneViewPivot)
            {
                if (activeSceneView == null || activeSceneView.camera == null)
                {
                    usedFallback = !hasSmartBounds;
                }
            }
            else
            {
                usedFallback = !hasSmartBounds;
            }

            var snapshot = new SceneVisualDiffSnapshot
            {
                id = snapshotId,
                timestamp = now.ToString("yyyy-MM-dd HH:mm:ss"),
                scenePath = SceneVisualDiffStorage.NormalizeRelativePath(activeScene.path),
                sceneName = activeScene.name,
                backupScenePath = backupRelPath,
                usedSceneViewFallback = usedFallback,
                framingMode = framingMode.ToString(),
                note = note != null ? note.Trim() : string.Empty
            };

            // 3. Render all camera angles using a temporary hidden Camera configured from Main/SceneView
            CaptureAllAngles(snapshot, snapshotRelDir, framingMode, activeSceneView, hasSmartBounds, sceneBounds);

            // 4. Persist metadata.json
            SceneVisualDiffStorage.SaveMetadata(snapshot);

            Debug.Log($"[SceneVisualDiff] Snapshot '{snapshot.id}' saved ({snapshot.scenePath}, framing: {framingMode}).");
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

        /// <summary>
        /// Computes scene bounds while filtering out UI, inactive/utility objects,
        /// sky/background planes, oversized single renderers, and distant spatial outliers.
        /// </summary>
        private static bool TryCalculateSmartSceneBounds(Scene activeScene, out Bounds totalBounds)
        {
            totalBounds = default;

#if UNITY_2023_1_OR_NEWER
            Renderer[] renderers = UnityEngine.Object.FindObjectsByType<Renderer>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
#else
            Renderer[] renderers = UnityEngine.Object.FindObjectsOfType<Renderer>();
#endif

            var candidates = new List<Bounds>(renderers.Length);
            var diagonals = new List<float>(renderers.Length);
            var horizontalExtents = new List<float>(renderers.Length);

            foreach (Renderer renderer in renderers)
            {
                if (!IsEligibleSceneRenderer(renderer, activeScene))
                {
                    continue;
                }

                Bounds b = renderer.bounds;
                if (!IsValidBounds(b))
                {
                    continue;
                }

                float diagonal = b.size.magnitude;
                if (diagonal > MaxSingleRendererSize)
                {
                    continue;
                }

                candidates.Add(b);
                diagonals.Add(diagonal);
                horizontalExtents.Add(Mathf.Max(b.size.x, b.size.z));
            }

            if (candidates.Count == 0)
            {
                return false;
            }

            List<Bounds> filtered = candidates;

            // Filter oversized single renderers (e.g., giant flat ground planes / background meshes)
            if (candidates.Count >= 4)
            {
                float medianDiag = GetPercentile(diagonals, 0.5f);
                float medianHoriz = GetPercentile(horizontalExtents, 0.5f);
                float maxAllowedDiag = Mathf.Max(medianDiag * 10f, 150f);
                float maxFlatPlaneHoriz = Mathf.Max(medianHoriz * 5f, 80f);

                var sizeFiltered = new List<Bounds>(candidates.Count);
                for (int i = 0; i < candidates.Count; i++)
                {
                    Bounds b = candidates[i];
                    float diag = diagonals[i];
                    float horiz = horizontalExtents[i];
                    bool isHugeFlatGround = b.size.y < 1.5f && horiz > maxFlatPlaneHoriz;

                    if (diag <= maxAllowedDiag && !isHugeFlatGround)
                    {
                        sizeFiltered.Add(b);
                    }
                }

                if (sizeFiltered.Count > 0)
                {
                    filtered = sizeFiltered;
                }
            }

            // Filter distant spatial outliers using median center + robust distance threshold
            if (filtered.Count >= 6)
            {
                var xs = new List<float>(filtered.Count);
                var ys = new List<float>(filtered.Count);
                var zs = new List<float>(filtered.Count);
                foreach (Bounds b in filtered)
                {
                    xs.Add(b.center.x);
                    ys.Add(b.center.y);
                    zs.Add(b.center.z);
                }

                Vector3 medianCenter = new Vector3(
                    GetPercentile(xs, 0.5f),
                    GetPercentile(ys, 0.5f),
                    GetPercentile(zs, 0.5f));

                var distances = new List<float>(filtered.Count);
                foreach (Bounds b in filtered)
                {
                    distances.Add(Vector3.Distance(b.center, medianCenter));
                }

                float q50 = GetPercentile(distances, 0.5f);
                float q90 = GetPercentile(distances, 0.9f);
                float maxAllowedDist = Mathf.Max(q90 * 1.35f, q50 * 4f, 40f);

                var spatialFiltered = new List<Bounds>(filtered.Count);
                for (int i = 0; i < filtered.Count; i++)
                {
                    if (distances[i] <= maxAllowedDist)
                    {
                        spatialFiltered.Add(filtered[i]);
                    }
                }

                if (spatialFiltered.Count > 0)
                {
                    filtered = spatialFiltered;
                }
            }

            totalBounds = filtered[0];
            for (int i = 1; i < filtered.Count; i++)
            {
                totalBounds.Encapsulate(filtered[i]);
            }

            return true;
        }

        private static bool IsEligibleSceneRenderer(Renderer renderer, Scene activeScene)
        {
            if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy)
            {
                return false;
            }

            GameObject go = renderer.gameObject;
            if (go.scene != activeScene)
            {
                return false;
            }

            if (go.layer == UiLayerIndex)
            {
                return false;
            }

            if ((go.hideFlags & (HideFlags.HideInHierarchy | HideFlags.DontSave)) != 0)
            {
                return false;
            }

            if (renderer is ParticleSystemRenderer || renderer is TrailRenderer || renderer is LineRenderer)
            {
                return false;
            }

            if (go.GetComponent<CanvasRenderer>() != null || go.GetComponentInParent<Canvas>() != null)
            {
                return false;
            }

            string lowerName = go.name.ToLowerInvariant();
            foreach (string keyword in IgnoredObjectKeywords)
            {
                if (lowerName.Contains(keyword))
                {
                    return false;
                }
            }

            return true;
        }

        private static float GetPercentile(List<float> values, float percentile)
        {
            if (values == null || values.Count == 0)
            {
                return 0f;
            }

            var sorted = new List<float>(values);
            sorted.Sort();

            float clamped = Mathf.Clamp01(percentile);
            float index = clamped * (sorted.Count - 1);
            int lower = Mathf.FloorToInt(index);
            int upper = Mathf.CeilToInt(index);
            if (lower == upper)
            {
                return sorted[lower];
            }

            return Mathf.Lerp(sorted[lower], sorted[upper], index - lower);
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

            return s.sqrMagnitude > 0.0001f;
        }

        private static void CaptureAllAngles(
            SceneVisualDiffSnapshot snapshot,
            string snapshotRelDir,
            CaptureFramingMode framingMode,
            SceneView activeSceneView,
            bool hasSmartBounds,
            Bounds sceneBounds)
        {
            GameObject camObj = null;
            RenderTexture rt = null;
            Texture2D readTex = null;
            RenderTexture previousActive = RenderTexture.active;

            try
            {
                Camera mainCam = Camera.main;
                Camera sceneViewCam = activeSceneView != null ? activeSceneView.camera : null;
                Camera styleSourceCam = mainCam != null ? mainCam : sceneViewCam;

                camObj = new GameObject("__SceneVisualDiff_TempCamera")
                {
                    hideFlags = HideFlags.HideAndDontSave
                };

                Camera cam = camObj.AddComponent<Camera>();
                cam.enabled = false;
                cam.cameraType = CameraType.Game;

                CopyCameraRenderSettings(cam, styleSourceCam, activeSceneView);
                TryCopyUrpAdditionalCameraData(camObj, styleSourceCam);

                rt = new RenderTexture(
                    CaptureWidth,
                    CaptureHeight,
                    24,
                    RenderTextureFormat.ARGB32,
                    RenderTextureReadWrite.sRGB);
                rt.Create();

                readTex = new Texture2D(CaptureWidth, CaptureHeight, TextureFormat.RGB24, false, false);
                cam.targetTexture = rt;

                float orbitFov = styleSourceCam != null && !styleSourceCam.orthographic
                    ? Mathf.Clamp(styleSourceCam.fieldOfView, 30f, 75f)
                    : DefaultFieldOfView;

                Vector3 center;
                float radius;
                float distance;
                ComputeOrbitFraming(
                    framingMode,
                    activeSceneView,
                    hasSmartBounds,
                    sceneBounds,
                    orbitFov,
                    out center,
                    out radius,
                    out distance);

                float sourceFarClip = styleSourceCam != null ? styleSourceCam.farClipPlane : 1000f;
                int baseCullingMask = cam.cullingMask;
                CameraClearFlags baseClearFlags = cam.clearFlags;
                float orbitNearClip = Mathf.Clamp(distance * 0.002f, 0.05f, 2f);
                float orbitFarClip = Mathf.Max(sourceFarClip, distance * 6f, 2000f);

                CameraAngle[] angles =
                {
                    CameraAngle.SceneView,
                    CameraAngle.Front,
                    CameraAngle.Back,
                    CameraAngle.Top,
                    CameraAngle.Perspective
                };

                foreach (CameraAngle angle in angles)
                {
                    if (angle == CameraAngle.SceneView && sceneViewCam != null)
                    {
                        ConfigureForSceneViewCapture(cam, sceneViewCam, activeSceneView, styleSourceCam);
                    }
                    else
                    {
                        cam.cullingMask = baseCullingMask;
                        cam.clearFlags = baseClearFlags;
                        cam.orthographic = false;
                        cam.fieldOfView = orbitFov;
                        cam.nearClipPlane = orbitNearClip;
                        cam.farClipPlane = orbitFarClip;
                        PositionCameraForOrbitAngle(cam.transform, angle, center, radius, distance);
                    }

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

        private static void CopyCameraRenderSettings(Camera target, Camera source, SceneView activeSceneView)
        {
            if (source != null)
            {
                target.clearFlags = source.clearFlags;
                target.backgroundColor = source.backgroundColor;
                target.cullingMask = source.cullingMask;
                target.nearClipPlane = source.nearClipPlane;
                target.farClipPlane = Mathf.Max(source.farClipPlane, 2000f);
                target.fieldOfView = source.fieldOfView;
                target.renderingPath = source.renderingPath;
            }
            else
            {
                target.clearFlags = CameraClearFlags.Skybox;
                target.backgroundColor = new Color(0.22f, 0.27f, 0.34f, 1f);
                target.cullingMask = ~0;
                target.nearClipPlane = 0.1f;
                target.farClipPlane = 2000f;
                target.fieldOfView = DefaultFieldOfView;
            }

            // Exclude UI layer from 3D scene comparison shots so ScreenSpace overlay artifacts don't interfere
            target.cullingMask &= ~(1 << UiLayerIndex);

            // Prevent accidental solid-brown/grey background when skybox is enabled in Scene View or RenderSettings
            bool sceneViewShowsSkybox = activeSceneView != null && activeSceneView.sceneViewState.showSkybox;
            if (RenderSettings.skybox != null && (sceneViewShowsSkybox || source == null || source.clearFlags == CameraClearFlags.Skybox))
            {
                target.clearFlags = CameraClearFlags.Skybox;
            }

            target.allowHDR = false;
            target.allowMSAA = false;
        }

        /// <summary>
        /// Copies URP UniversalAdditionalCameraData settings via reflection when URP is installed,
        /// keeping full compatibility with Built-in Render Pipeline without hard asmdef references.
        /// </summary>
        private static void TryCopyUrpAdditionalCameraData(GameObject targetCamObj, Camera sourceCam)
        {
            Type urpDataType = Type.GetType(
                "UnityEngine.Rendering.Universal.UniversalAdditionalCameraData, Unity.RenderPipelines.Universal.Runtime");
            if (urpDataType == null)
            {
                return;
            }

            try
            {
                Component targetData = targetCamObj.GetComponent(urpDataType) ?? targetCamObj.AddComponent(urpDataType);
                Component sourceData = sourceCam != null ? sourceCam.GetComponent(urpDataType) : null;

                CopyPropertyIfExists(urpDataType, sourceData, targetData, "renderPostProcessing", fallbackValue: true);
                CopyPropertyIfExists(urpDataType, sourceData, targetData, "renderShadows", fallbackValue: true);
                CopyPropertyIfExists(urpDataType, sourceData, targetData, "requiresColorOption", fallbackValue: null);
                CopyPropertyIfExists(urpDataType, sourceData, targetData, "requiresDepthOption", fallbackValue: null);
                CopyPropertyIfExists(urpDataType, sourceData, targetData, "volumeLayerMask", fallbackValue: null);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[SceneVisualDiff] Could not mirror URP camera settings: {ex.Message}");
            }
        }

        private static void CopyPropertyIfExists(
            Type type,
            Component source,
            Component target,
            string propertyName,
            object fallbackValue)
        {
            PropertyInfo prop = type.GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public);
            if (prop == null || !prop.CanWrite)
            {
                return;
            }

            if (source != null && prop.CanRead)
            {
                object value = prop.GetValue(source, null);
                prop.SetValue(target, value, null);
            }
            else if (fallbackValue != null)
            {
                prop.SetValue(target, fallbackValue, null);
            }
        }

        private static void ConfigureForSceneViewCapture(
            Camera target,
            Camera sceneViewCam,
            SceneView sceneView,
            Camera styleSourceCam)
        {
            target.transform.position = sceneViewCam.transform.position;
            target.transform.rotation = sceneViewCam.transform.rotation;
            target.cullingMask = sceneViewCam.cullingMask & ~(1 << UiLayerIndex);
            target.orthographic = sceneViewCam.orthographic;
            target.orthographicSize = sceneViewCam.orthographicSize;
            target.fieldOfView = sceneViewCam.fieldOfView;
            target.nearClipPlane = Mathf.Clamp(sceneViewCam.nearClipPlane, 0.05f, 10f);
            target.farClipPlane = Mathf.Max(
                sceneViewCam.farClipPlane,
                styleSourceCam != null ? styleSourceCam.farClipPlane : 2000f,
                2000f);

            if (sceneView != null && sceneView.sceneViewState.showSkybox && RenderSettings.skybox != null)
            {
                target.clearFlags = CameraClearFlags.Skybox;
            }
        }

        private static void ComputeOrbitFraming(
            CaptureFramingMode framingMode,
            SceneView activeSceneView,
            bool hasSmartBounds,
            Bounds sceneBounds,
            float fovDeg,
            out Vector3 center,
            out float radius,
            out float distance)
        {
            bool hasSceneView = activeSceneView != null && activeSceneView.camera != null;

            if (framingMode == CaptureFramingMode.SceneViewPivot && hasSceneView)
            {
                center = activeSceneView.pivot;
                distance = Mathf.Clamp(activeSceneView.cameraDistance, 2f, 2000f);
                radius = Mathf.Max(distance * 0.25f, 0.5f);
                return;
            }

            if (hasSmartBounds)
            {
                center = sceneBounds.center;
                radius = Mathf.Max(sceneBounds.extents.magnitude, 0.5f);
                float halfFovRad = fovDeg * 0.5f * Mathf.Deg2Rad;
                distance = (radius / Mathf.Sin(halfFovRad)) * FramingPadding;
                return;
            }

            if (hasSceneView)
            {
                center = activeSceneView.pivot;
                distance = Mathf.Clamp(activeSceneView.cameraDistance, 2f, 2000f);
                radius = Mathf.Max(distance * 0.25f, 0.5f);
                return;
            }

            center = Vector3.zero;
            distance = 12f;
            radius = 3f;
        }

        private static void PositionCameraForOrbitAngle(
            Transform camTransform,
            CameraAngle angle,
            Vector3 center,
            float radius,
            float distance)
        {
            switch (angle)
            {
                case CameraAngle.Front:
                    camTransform.position = center + new Vector3(0f, radius * 0.22f, -distance);
                    camTransform.LookAt(center, Vector3.up);
                    break;

                case CameraAngle.Back:
                    camTransform.position = center + new Vector3(0f, radius * 0.22f, distance);
                    camTransform.LookAt(center, Vector3.up);
                    break;

                case CameraAngle.Top:
                    camTransform.position = center + new Vector3(0f, distance * 1.1f, -0.001f);
                    camTransform.LookAt(center, Vector3.forward);
                    break;

                case CameraAngle.Perspective:
                default:
                    camTransform.position = center + new Vector3(distance * 0.72f, distance * 0.55f, -distance * 0.72f);
                    camTransform.LookAt(center, Vector3.up);
                    break;
            }
        }
    }
}
