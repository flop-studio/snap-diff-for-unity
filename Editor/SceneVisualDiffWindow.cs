using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SceneVisualDiff
{
    /// <summary>
    /// EditorWindow for capturing scene snapshots, comparing Before/After images across 5 camera views
    /// (including exact Scene View) with a real-time Clip Rect split slider, and rolling back safely.
    /// </summary>
    public class SceneVisualDiffWindow : EditorWindow
    {
        private static readonly CameraAngle[] TabAngles =
        {
            CameraAngle.SceneView,
            CameraAngle.Front,
            CameraAngle.Back,
            CameraAngle.Top,
            CameraAngle.Perspective
        };

        private static readonly string[] AngleTabLabels =
        {
            "Scene View",
            "Front",
            "Back",
            "Top",
            "Perspective"
        };

        private static readonly string[] FramingLabels =
        {
            "Scene View Pivot",
            "Smart Bounds"
        };

        private readonly List<SceneVisualDiffSnapshot> _snapshots = new List<SceneVisualDiffSnapshot>();
        private readonly Dictionary<string, Texture2D> _textureCache = new Dictionary<string, Texture2D>();

        private GUIContent[] _snapshotPopupItems = Array.Empty<GUIContent>();
        private int _beforeIndex;
        private int _afterIndex;
        private int _selectedTabIndex; // Defaults to Scene View (index 0)
        private CaptureFramingMode _framingMode = CaptureFramingMode.SceneViewPivot;
        private float _splitRatio = 0.5f;
        private bool _showAllScenes;
        private bool _isDraggingSplit;
        private string _snapshotNote = string.Empty;

        private GUIStyle _badgeTextStyle;
        private GUIStyle _handleTextStyle;
        private GUIStyle _centeredHintStyle;
        private GUIStyle _percentReadoutStyle;
        private GUIStyle _rollbackHintStyle;

        [MenuItem("Tools/Scene Visual Diff")]
        public static void ShowWindow()
        {
            var window = GetWindow<SceneVisualDiffWindow>("Scene Visual Diff");
            window.minSize = new Vector2(720f, 520f);
            window.Show();
        }

        private void OnEnable()
        {
            RefreshSnapshots(preserveSelection: false);
        }

        private void OnDisable()
        {
            ClearTextureCache();
        }

        private void OnFocus()
        {
            RefreshSnapshots(preserveSelection: true);
        }

        private void OnGUI()
        {
            EnsureStyles();

            DrawTopToolbar();
            DrawCaptureBar();
            DrawCompareControls();
            DrawAngleTabs();
            DrawComparisonViewport();
            DrawSliderFooter();
        }

        private void EnsureStyles()
        {
            if (_badgeTextStyle == null)
            {
                _badgeTextStyle = new GUIStyle(EditorStyles.miniBoldLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 10,
                    normal = { textColor = new Color(0.94f, 0.95f, 0.97f, 0.95f) }
                };
            }

            if (_handleTextStyle == null)
            {
                _handleTextStyle = new GUIStyle(EditorStyles.miniBoldLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 10,
                    normal = { textColor = new Color(0.95f, 0.95f, 0.95f, 0.95f) }
                };
            }

            if (_centeredHintStyle == null)
            {
                _centeredHintStyle = new GUIStyle(EditorStyles.centeredGreyMiniLabel)
                {
                    wordWrap = true,
                    fontSize = 12
                };
            }

            if (_percentReadoutStyle == null)
            {
                _percentReadoutStyle = new GUIStyle(EditorStyles.miniBoldLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 11,
                    normal = { textColor = EditorStyles.label.normal.textColor }
                };
            }

            if (_rollbackHintStyle == null)
            {
                _rollbackHintStyle = new GUIStyle(EditorStyles.miniLabel)
                {
                    alignment = TextAnchor.MiddleRight,
                    normal = { textColor = new Color(0.75f, 0.72f, 0.72f, 0.95f) }
                };
            }
        }

        private void DrawTopToolbar()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            string sceneLabel = activeScene.IsValid() && !string.IsNullOrEmpty(activeScene.path)
                ? activeScene.path
                : "(Unsaved Scene)";

            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label(
                    new GUIContent($"Scene: {sceneLabel}", sceneLabel),
                    EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();

                bool newShowAll = GUILayout.Toggle(
                    _showAllScenes,
                    new GUIContent("All Scenes", "Show snapshots from all scenes instead of only the active scene"),
                    EditorStyles.toolbarButton,
                    GUILayout.Width(76f));
                if (newShowAll != _showAllScenes)
                {
                    _showAllScenes = newShowAll;
                    RefreshSnapshots(preserveSelection: false);
                }

                if (GUILayout.Button("Refresh", EditorStyles.toolbarButton, GUILayout.Width(64f)))
                {
                    RefreshSnapshots(preserveSelection: true);
                }
            }
        }

        private void DrawCaptureBar()
        {
            EditorGUILayout.Space(6f);

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(4f);
                EditorGUILayout.LabelField("Note", GUILayout.Width(34f));
                _snapshotNote = EditorGUILayout.TextField(_snapshotNote);

                GUILayout.Space(8f);
                EditorGUILayout.LabelField(
                    new GUIContent("Framing", "Framing anchor for Front / Back / Top / Perspective captures. Scene View tab always matches your exact Scene View camera."),
                    GUILayout.Width(50f));
                _framingMode = (CaptureFramingMode)EditorGUILayout.Popup(
                    (int)_framingMode,
                    FramingLabels,
                    GUILayout.Width(130f));

                GUILayout.Space(8f);
                Color prevBg = GUI.backgroundColor;
                GUI.backgroundColor = new Color(0.30f, 0.72f, 0.45f);
                if (GUILayout.Button(
                    new GUIContent("Take Snapshot", "Backup active scene and capture Scene View + 4 orbit angles"),
                    GUILayout.Width(124f),
                    GUILayout.Height(22f)))
                {
                    HandleTakeSnapshot();
                }

                GUI.backgroundColor = prevBg;
                GUILayout.Space(4f);
            }
        }

        private void DrawCompareControls()
        {
            EditorGUILayout.Space(6f);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (_snapshots.Count == 0)
                {
                    EditorGUILayout.LabelField(
                        "No snapshots found yet. Click 'Take Snapshot' to capture the current scene.",
                        EditorStyles.miniLabel);
                    return;
                }

                SceneVisualDiffSnapshot beforeSnap = GetSelectedSnapshot(_beforeIndex);
                SceneVisualDiffSnapshot afterSnap = GetSelectedSnapshot(_afterIndex);

                using (new EditorGUILayout.HorizontalScope())
                {
                    string beforeTooltip = beforeSnap?.GetTooltip() ?? string.Empty;
                    string afterTooltip = afterSnap?.GetTooltip() ?? string.Empty;

                    GUILayout.Label(new GUIContent("Before", beforeTooltip), GUILayout.Width(44f));
                    _beforeIndex = EditorGUILayout.Popup(
                        _beforeIndex,
                        _snapshotPopupItems,
                        GUILayout.MinWidth(160f));

                    GUILayout.Space(12f);

                    GUILayout.Label(new GUIContent("After", afterTooltip), GUILayout.Width(36f));
                    _afterIndex = EditorGUILayout.Popup(
                        _afterIndex,
                        _snapshotPopupItems,
                        GUILayout.MinWidth(160f));

                    GUILayout.Space(24f);

                    bool canRollback = SceneVisualDiffStorage.HasValidBackup(beforeSnap);
                    using (new EditorGUI.DisabledScope(!canRollback))
                    {
                        Color prevBg = GUI.backgroundColor;
                        GUI.backgroundColor = new Color(0.68f, 0.34f, 0.34f);

                        string rollbackTooltip = beforeSnap != null
                            ? $"Restore scene from:\n{beforeSnap.GetDisplayLabel()}\nScene: {beforeSnap.scenePath}"
                            : "Select a valid Before snapshot to roll back.";

                        if (GUILayout.Button(
                            new GUIContent("Rollback to Before", rollbackTooltip),
                            GUILayout.Width(134f),
                            GUILayout.Height(21f)))
                        {
                            HandleRollback(beforeSnap);
                        }

                        GUI.backgroundColor = prevBg;
                    }
                }

                EditorGUILayout.Space(2f);

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (_showAllScenes && (beforeSnap != null || afterSnap != null))
                    {
                        string sceneNames = $"Before scene: {beforeSnap?.sceneName ?? "-"}   |   After scene: {afterSnap?.sceneName ?? "-"}";
                        EditorGUILayout.LabelField(sceneNames, EditorStyles.miniLabel);
                    }
                    else if (beforeSnap != null && !string.IsNullOrEmpty(beforeSnap.sceneName))
                    {
                        EditorGUILayout.LabelField($"Scene: {beforeSnap.sceneName}", EditorStyles.miniLabel);
                    }

                    GUILayout.FlexibleSpace();

                    if (beforeSnap != null)
                    {
                        string targetText = $"Rollback target: {beforeSnap.GetDisplayLabel()}";
                        GUILayout.Label(
                            new GUIContent(targetText, beforeSnap.GetTooltip()),
                            _rollbackHintStyle);
                    }
                }
            }
        }

        private void DrawAngleTabs()
        {
            EditorGUILayout.Space(4f);
            _selectedTabIndex = GUILayout.Toolbar(_selectedTabIndex, AngleTabLabels, GUILayout.Height(24f));
            EditorGUILayout.Space(4f);
        }

        private void DrawComparisonViewport()
        {
            Rect areaRect = GUILayoutUtility.GetRect(
                GUIContent.none,
                GUIStyle.none,
                GUILayout.ExpandWidth(true),
                GUILayout.ExpandHeight(true));

            EditorGUI.DrawRect(areaRect, new Color(0.10f, 0.11f, 0.12f, 1f));

            if (_snapshots.Count == 0)
            {
                GUI.Label(areaRect, "Take a snapshot before editing your scene, then take another after to compare.", _centeredHintStyle);
                return;
            }

            SceneVisualDiffSnapshot beforeSnap = GetSelectedSnapshot(_beforeIndex);
            SceneVisualDiffSnapshot afterSnap = GetSelectedSnapshot(_afterIndex);
            CameraAngle selectedAngle = TabAngles[Mathf.Clamp(_selectedTabIndex, 0, TabAngles.Length - 1)];

            Texture2D beforeTex = LoadAngleTexture(beforeSnap, selectedAngle);
            Texture2D afterTex = LoadAngleTexture(afterSnap, selectedAngle);

            if (beforeTex == null && afterTex == null)
            {
                string missingMsg = selectedAngle == CameraAngle.SceneView
                    ? "Selected snapshots do not contain a 'Scene View' capture.\nSwitch to another tab or take a new snapshot."
                    : "Capture PNGs could not be loaded for the selected snapshot angle.";
                GUI.Label(areaRect, missingMsg, _centeredHintStyle);
                return;
            }

            float targetAspect = (float)SceneVisualDiffCapture.CaptureWidth / SceneVisualDiffCapture.CaptureHeight;
            Rect imageRect = FitAspectRect(areaRect, targetAspect, 10f);

            HandleViewportMouseInput(imageRect);

            // 1. Draw After image across full imageRect
            if (afterTex != null)
            {
                GUI.DrawTexture(imageRect, afterTex, ScaleMode.StretchToFill);
            }
            else
            {
                EditorGUI.DrawRect(imageRect, new Color(0.15f, 0.16f, 0.18f, 1f));
            }

            // 2. Draw Before image clipped to [0 .. _splitRatio] using GUI.BeginClip
            float splitWidth = Mathf.Clamp(imageRect.width * _splitRatio, 0f, imageRect.width);
            if (beforeTex != null && splitWidth > 0.5f)
            {
                Rect clipRect = new Rect(imageRect.x, imageRect.y, splitWidth, imageRect.height);
                GUI.BeginClip(clipRect);
                GUI.DrawTexture(new Rect(0f, 0f, imageRect.width, imageRect.height), beforeTex, ScaleMode.StretchToFill);
                GUI.EndClip();
            }

            // 3. Subtle hairline divider & sleek handle
            float dividerX = imageRect.x + splitWidth;
            EditorGUI.DrawRect(new Rect(dividerX - 0.5f, imageRect.y, 1f, imageRect.height), new Color(1f, 1f, 1f, 0.82f));

            Rect handleBorder = new Rect(dividerX - 13f, imageRect.center.y - 14f, 26f, 28f);
            EditorGUI.DrawRect(handleBorder, new Color(1f, 1f, 1f, 0.25f));
            Rect handleRect = new Rect(dividerX - 12f, imageRect.center.y - 13f, 24f, 26f);
            EditorGUI.DrawRect(handleRect, new Color(0.09f, 0.10f, 0.12f, 0.82f));
            GUI.Label(handleRect, "‹›", _handleTextStyle);

            // 4. Translucent dark BEFORE / AFTER overlay badges
            string beforeBadgeText = "BEFORE";
            string afterBadgeText = "AFTER";
            DrawOverlayBadge(
                new Rect(imageRect.x + 12f, imageRect.y + 12f, 68f, 22f),
                beforeBadgeText,
                new Color(0.36f, 0.62f, 0.92f, 0.95f));
            DrawOverlayBadge(
                new Rect(imageRect.xMax - 80f, imageRect.y + 12f, 68f, 22f),
                afterBadgeText,
                new Color(0.38f, 0.78f, 0.54f, 0.95f));

            EditorGUIUtility.AddCursorRect(imageRect, MouseCursor.SlideArrow);
        }

        private void DrawSliderFooter()
        {
            EditorGUILayout.Space(8f);

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(8f);

                if (GUILayout.Button(new GUIContent("Before", "Show 100% Before snapshot"), GUILayout.Width(64f), GUILayout.Height(20f)))
                {
                    _splitRatio = 1f;
                }

                GUILayout.Space(10f);

                _splitRatio = GUILayout.HorizontalSlider(_splitRatio, 0f, 1f, GUILayout.ExpandWidth(true));

                GUILayout.Space(10f);

                int beforePercent = Mathf.RoundToInt(_splitRatio * 100f);
                if (GUILayout.Button(
                    new GUIContent($"{beforePercent}%", "Before coverage — click to reset to 50%"),
                    _percentReadoutStyle,
                    GUILayout.Width(44f),
                    GUILayout.Height(20f)))
                {
                    _splitRatio = 0.5f;
                }

                GUILayout.Space(10f);

                if (GUILayout.Button(new GUIContent("After", "Show 100% After snapshot"), GUILayout.Width(64f), GUILayout.Height(20f)))
                {
                    _splitRatio = 0f;
                }

                GUILayout.Space(8f);
            }

            SceneVisualDiffSnapshot beforeSnap = GetSelectedSnapshot(_beforeIndex);
            SceneVisualDiffSnapshot afterSnap = GetSelectedSnapshot(_afterIndex);
            if (beforeSnap != null && afterSnap != null)
            {
                EditorGUILayout.Space(4f);
                string fallbackInfo = (beforeSnap.usedSceneViewFallback || afterSnap.usedSceneViewFallback)
                    ? "  ·  Scene View fallback used"
                    : string.Empty;

                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(8f);
                    EditorGUILayout.LabelField(
                        $"Before: {beforeSnap.id}   vs   After: {afterSnap.id}{fallbackInfo}",
                        EditorStyles.centeredGreyMiniLabel);
                    GUILayout.Space(8f);
                }
            }

            EditorGUILayout.Space(6f);
        }

        private void HandleViewportMouseInput(Rect imageRect)
        {
            Event evt = Event.current;
            if (evt == null)
            {
                return;
            }

            switch (evt.type)
            {
                case EventType.MouseDown:
                    if (evt.button == 0 && imageRect.Contains(evt.mousePosition))
                    {
                        _isDraggingSplit = true;
                        UpdateSplitFromMouse(imageRect, evt.mousePosition.x);
                        evt.Use();
                    }

                    break;

                case EventType.MouseDrag:
                    if (_isDraggingSplit)
                    {
                        UpdateSplitFromMouse(imageRect, evt.mousePosition.x);
                        evt.Use();
                    }

                    break;

                case EventType.MouseUp:
                    if (_isDraggingSplit)
                    {
                        _isDraggingSplit = false;
                        evt.Use();
                    }

                    break;
            }
        }

        private void UpdateSplitFromMouse(Rect imageRect, float mouseX)
        {
            if (imageRect.width <= 0.01f)
            {
                return;
            }

            _splitRatio = Mathf.Clamp01((mouseX - imageRect.x) / imageRect.width);
            Repaint();
        }

        private void HandleTakeSnapshot()
        {
            string previousAfterId = GetSelectedSnapshot(_afterIndex)?.id;

            SceneVisualDiffSnapshot created = SceneVisualDiffCapture.TakeSnapshot(
                _snapshotNote,
                promptSaveIfDirty: true,
                framingMode: _framingMode);
            if (created == null)
            {
                return;
            }

            _snapshotNote = string.Empty;
            RefreshSnapshots(preserveSelection: false);

            _afterIndex = 0;
            if (!string.IsNullOrEmpty(previousAfterId))
            {
                int prevIdx = _snapshots.FindIndex(s => s.id == previousAfterId);
                _beforeIndex = prevIdx >= 0 ? prevIdx : Mathf.Min(1, _snapshots.Count - 1);
            }
            else
            {
                _beforeIndex = Mathf.Min(1, _snapshots.Count - 1);
            }

            Repaint();
        }

        private void HandleRollback(SceneVisualDiffSnapshot beforeSnap)
        {
            if (beforeSnap == null)
            {
                return;
            }

            string noteText = string.IsNullOrEmpty(beforeSnap.note) ? "(no note)" : beforeSnap.note;
            bool confirmed = EditorUtility.DisplayDialog(
                "Rollback Scene to Before Snapshot?",
                $"Target snapshot:\n  {beforeSnap.GetDisplayLabel()}\n  Note: {noteText}\n  ID: {beforeSnap.id}\n\nThis will overwrite:\n  {beforeSnap.scenePath}\n\nAny unsaved changes in the current scene will be lost.",
                "Rollback",
                "Cancel");

            if (!confirmed)
            {
                return;
            }

            if (SceneVisualDiffCapture.RollbackToSnapshot(beforeSnap))
            {
                RefreshSnapshots(preserveSelection: true);
                Repaint();
            }
        }

        private void RefreshSnapshots(bool preserveSelection)
        {
            string prevBeforeId = preserveSelection ? GetSelectedSnapshot(_beforeIndex)?.id : null;
            string prevAfterId = preserveSelection ? GetSelectedSnapshot(_afterIndex)?.id : null;

            ClearTextureCache();
            _snapshots.Clear();

            string filterPath = null;
            if (!_showAllScenes)
            {
                Scene activeScene = SceneManager.GetActiveScene();
                if (activeScene.IsValid() && !string.IsNullOrEmpty(activeScene.path))
                {
                    filterPath = SceneVisualDiffStorage.NormalizeRelativePath(activeScene.path);
                }
            }

            _snapshots.AddRange(SceneVisualDiffStorage.LoadAllSnapshots(filterPath));
            _snapshotPopupItems = new GUIContent[_snapshots.Count];
            for (int i = 0; i < _snapshots.Count; i++)
            {
                _snapshotPopupItems[i] = new GUIContent(
                    _snapshots[i].GetDisplayLabel(),
                    _snapshots[i].GetTooltip());
            }

            if (_snapshots.Count == 0)
            {
                _beforeIndex = 0;
                _afterIndex = 0;
                return;
            }

            if (preserveSelection && !string.IsNullOrEmpty(prevBeforeId))
            {
                int foundBefore = _snapshots.FindIndex(s => s.id == prevBeforeId);
                _beforeIndex = foundBefore >= 0 ? foundBefore : Mathf.Min(1, _snapshots.Count - 1);
            }
            else
            {
                _beforeIndex = Mathf.Min(1, _snapshots.Count - 1);
            }

            if (preserveSelection && !string.IsNullOrEmpty(prevAfterId))
            {
                int foundAfter = _snapshots.FindIndex(s => s.id == prevAfterId);
                _afterIndex = foundAfter >= 0 ? foundAfter : 0;
            }
            else
            {
                _afterIndex = 0;
            }
        }

        private SceneVisualDiffSnapshot GetSelectedSnapshot(int index)
        {
            if (index < 0 || index >= _snapshots.Count)
            {
                return null;
            }

            return _snapshots[index];
        }

        private Texture2D LoadAngleTexture(SceneVisualDiffSnapshot snapshot, CameraAngle angle)
        {
            if (snapshot == null)
            {
                return null;
            }

            string relPath = snapshot.GetCapturePath(angle);
            if (string.IsNullOrEmpty(relPath))
            {
                return null;
            }

            if (_textureCache.TryGetValue(relPath, out Texture2D cached) && cached != null)
            {
                return cached;
            }

            string absPath = SceneVisualDiffStorage.ToAbsolutePath(relPath);
            if (!File.Exists(absPath))
            {
                return null;
            }

            try
            {
                byte[] bytes = File.ReadAllBytes(absPath);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                tex.hideFlags = HideFlags.HideAndDontSave;
                if (tex.LoadImage(bytes, markNonReadable: true))
                {
                    _textureCache[relPath] = tex;
                    return tex;
                }

                DestroyImmediate(tex);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[SceneVisualDiff] Failed to load capture texture '{absPath}': {ex.Message}");
            }

            return null;
        }

        private void ClearTextureCache()
        {
            foreach (Texture2D tex in _textureCache.Values)
            {
                if (tex != null)
                {
                    DestroyImmediate(tex);
                }
            }

            _textureCache.Clear();
        }

        private static Rect FitAspectRect(Rect container, float aspect, float padding)
        {
            float availW = Mathf.Max(1f, container.width - padding * 2f);
            float availH = Mathf.Max(1f, container.height - padding * 2f);

            float drawW = availW;
            float drawH = drawW / aspect;

            if (drawH > availH)
            {
                drawH = availH;
                drawW = drawH * aspect;
            }

            float x = container.x + (container.width - drawW) * 0.5f;
            float y = container.y + (container.height - drawH) * 0.5f;
            return new Rect(x, y, drawW, drawH);
        }

        private void DrawOverlayBadge(Rect rect, string text, Color accentColor)
        {
            // Subtle outer border
            EditorGUI.DrawRect(rect, new Color(1f, 1f, 1f, 0.16f));
            // Translucent dark interior
            Rect inner = new Rect(rect.x + 1f, rect.y + 1f, rect.width - 2f, rect.height - 2f);
            EditorGUI.DrawRect(inner, new Color(0.08f, 0.09f, 0.11f, 0.76f));
            // Crisp left accent stripe
            EditorGUI.DrawRect(new Rect(inner.x, inner.y, 2f, inner.height), accentColor);
            // Label centered in remaining space
            Rect textRect = new Rect(inner.x + 2f, inner.y, inner.width - 2f, inner.height);
            GUI.Label(textRect, text, _badgeTextStyle);
        }
    }
}
