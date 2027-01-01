using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SceneVisualDiff
{
    /// <summary>
    /// EditorWindow for capturing scene snapshots, comparing Before/After images across 4 camera angles
    /// with a real-time Clip Rect split slider, and rolling back the scene in one click.
    /// </summary>
    public class SceneVisualDiffWindow : EditorWindow
    {
        private static readonly string[] AngleTabLabels = { "Front", "Back", "Top", "Perspective" };

        private readonly List<SceneVisualDiffSnapshot> _snapshots = new List<SceneVisualDiffSnapshot>();
        private readonly Dictionary<string, Texture2D> _textureCache = new Dictionary<string, Texture2D>();

        private string[] _snapshotLabels = Array.Empty<string>();
        private int _beforeIndex;
        private int _afterIndex;
        private int _selectedAngleIndex = (int)CameraAngle.Perspective;
        private float _splitRatio = 0.5f;
        private bool _showAllScenes;
        private bool _isDraggingSplit;
        private string _snapshotNote = string.Empty;

        private GUIStyle _badgeStyle;
        private GUIStyle _centeredHintStyle;

        [MenuItem("Tools/Scene Visual Diff")]
        public static void ShowWindow()
        {
            var window = GetWindow<SceneVisualDiffWindow>("Scene Visual Diff");
            window.minSize = new Vector2(680f, 500f);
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
            DrawCompareControls();
            DrawAngleTabs();
            DrawComparisonViewport();
            DrawSliderFooter();
        }

        private void EnsureStyles()
        {
            if (_badgeStyle == null)
            {
                _badgeStyle = new GUIStyle(EditorStyles.miniBoldLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = Color.white }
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
        }

        private void DrawTopToolbar()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            string sceneLabel = activeScene.IsValid() && !string.IsNullOrEmpty(activeScene.path)
                ? activeScene.path
                : "(Unsaved Scene)";

            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label($"Active Scene: {sceneLabel}", EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();

                bool newShowAll = GUILayout.Toggle(_showAllScenes, "All Scenes", EditorStyles.toolbarButton, GUILayout.Width(76f));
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

            EditorGUILayout.Space(4f);

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Note", GUILayout.Width(36f));
                _snapshotNote = EditorGUILayout.TextField(_snapshotNote);

                Color prevBg = GUI.backgroundColor;
                GUI.backgroundColor = new Color(0.32f, 0.78f, 0.45f);
                if (GUILayout.Button("Take Snapshot", GUILayout.Width(130f), GUILayout.Height(22f)))
                {
                    HandleTakeSnapshot();
                }

                GUI.backgroundColor = prevBg;
            }
        }

        private void DrawCompareControls()
        {
            EditorGUILayout.Space(4f);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (_snapshots.Count == 0)
                {
                    EditorGUILayout.LabelField("No snapshots found yet. Click 'Take Snapshot' to capture the current scene.", EditorStyles.miniLabel);
                    return;
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField("Before", GUILayout.Width(48f));
                    _beforeIndex = EditorGUILayout.Popup(_beforeIndex, _snapshotLabels);

                    GUILayout.Space(8f);

                    EditorGUILayout.LabelField("After", GUILayout.Width(40f));
                    _afterIndex = EditorGUILayout.Popup(_afterIndex, _snapshotLabels);

                    GUILayout.Space(8f);

                    SceneVisualDiffSnapshot beforeSnap = GetSelectedSnapshot(_beforeIndex);
                    bool canRollback = SceneVisualDiffStorage.HasValidBackup(beforeSnap);

                    using (new EditorGUI.DisabledScope(!canRollback))
                    {
                        Color prevBg = GUI.backgroundColor;
                        GUI.backgroundColor = new Color(0.92f, 0.36f, 0.34f);
                        if (GUILayout.Button("Rollback to Before", GUILayout.Width(136f), GUILayout.Height(20f)))
                        {
                            HandleRollback(beforeSnap);
                        }

                        GUI.backgroundColor = prevBg;
                    }
                }
            }
        }

        private void DrawAngleTabs()
        {
            EditorGUILayout.Space(2f);
            _selectedAngleIndex = GUILayout.Toolbar(_selectedAngleIndex, AngleTabLabels, GUILayout.Height(24f));
            EditorGUILayout.Space(4f);
        }

        private void DrawComparisonViewport()
        {
            Rect areaRect = GUILayoutUtility.GetRect(
                GUIContent.none,
                GUIStyle.none,
                GUILayout.ExpandWidth(true),
                GUILayout.ExpandHeight(true));

            EditorGUI.DrawRect(areaRect, new Color(0.11f, 0.11f, 0.12f, 1f));

            if (_snapshots.Count == 0)
            {
                GUI.Label(areaRect, "Take a snapshot before editing your scene, then take another after to compare.", _centeredHintStyle);
                return;
            }

            SceneVisualDiffSnapshot beforeSnap = GetSelectedSnapshot(_beforeIndex);
            SceneVisualDiffSnapshot afterSnap = GetSelectedSnapshot(_afterIndex);
            CameraAngle selectedAngle = (CameraAngle)_selectedAngleIndex;

            Texture2D beforeTex = LoadAngleTexture(beforeSnap, selectedAngle);
            Texture2D afterTex = LoadAngleTexture(afterSnap, selectedAngle);

            if (beforeTex == null && afterTex == null)
            {
                GUI.Label(areaRect, "Capture PNGs could not be loaded for the selected snapshot angle.", _centeredHintStyle);
                return;
            }

            // Fit 16:9 viewport inside available areaRect
            float targetAspect = (float)SceneVisualDiffCapture.CaptureWidth / SceneVisualDiffCapture.CaptureHeight;
            Rect imageRect = FitAspectRect(areaRect, targetAspect, 8f);

            HandleViewportMouseInput(imageRect);

            // 1. Draw After image across full imageRect
            if (afterTex != null)
            {
                GUI.DrawTexture(imageRect, afterTex, ScaleMode.StretchToFill);
            }
            else
            {
                EditorGUI.DrawRect(imageRect, new Color(0.16f, 0.16f, 0.18f, 1f));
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

            // 3. Draw vertical split divider & handle
            float dividerX = imageRect.x + splitWidth;
            EditorGUI.DrawRect(new Rect(dividerX - 1f, imageRect.y, 2f, imageRect.height), Color.white);

            Rect handleRect = new Rect(dividerX - 12f, imageRect.center.y - 16f, 24f, 32f);
            EditorGUI.DrawRect(handleRect, new Color(0f, 0f, 0f, 0.75f));
            GUI.Label(handleRect, "<>", _badgeStyle);

            // 4. Draw BEFORE / AFTER corner badges
            DrawBadge(new Rect(imageRect.x + 10f, imageRect.y + 10f, 72f, 22f), "BEFORE", new Color(0.15f, 0.45f, 0.85f, 0.85f));
            DrawBadge(new Rect(imageRect.xMax - 82f, imageRect.y + 10f, 72f, 22f), "AFTER", new Color(0.20f, 0.65f, 0.35f, 0.85f));

            // Show cursor hint over viewport
            EditorGUIUtility.AddCursorRect(imageRect, MouseCursor.SlideArrow);
        }

        private void DrawSliderFooter()
        {
            EditorGUILayout.Space(4f);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Before (100%)", GUILayout.Width(92f)))
                {
                    _splitRatio = 1f;
                }

                _splitRatio = EditorGUILayout.Slider(_splitRatio, 0f, 1f);

                if (GUILayout.Button("50 / 50", GUILayout.Width(60f)))
                {
                    _splitRatio = 0.5f;
                }

                if (GUILayout.Button("After (100%)", GUILayout.Width(86f)))
                {
                    _splitRatio = 0f;
                }
            }

            SceneVisualDiffSnapshot beforeSnap = GetSelectedSnapshot(_beforeIndex);
            SceneVisualDiffSnapshot afterSnap = GetSelectedSnapshot(_afterIndex);
            if (beforeSnap != null && afterSnap != null)
            {
                string fallbackInfo = (beforeSnap.usedSceneViewFallback || afterSnap.usedSceneViewFallback)
                    ? "  |  Scene View fallback used (no active Renderers)"
                    : string.Empty;

                EditorGUILayout.LabelField(
                    $"Before: {beforeSnap.id}   vs   After: {afterSnap.id}{fallbackInfo}",
                    EditorStyles.miniLabel);
            }

            EditorGUILayout.Space(2f);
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

            SceneVisualDiffSnapshot created = SceneVisualDiffCapture.TakeSnapshot(_snapshotNote, promptSaveIfDirty: true);
            if (created == null)
            {
                return;
            }

            _snapshotNote = string.Empty;
            RefreshSnapshots(preserveSelection: false);

            // Auto-select the newly captured snapshot as After, and the previous After (or next newest) as Before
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

            bool confirmed = EditorUtility.DisplayDialog(
                "Rollback Scene to Before Snapshot?",
                $"This will overwrite:\n{beforeSnap.scenePath}\n\nwith backup from:\n{beforeSnap.timestamp} ({beforeSnap.id})\n\nAny unsaved changes in the current scene will be lost.",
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
            _snapshotLabels = new string[_snapshots.Count];
            for (int i = 0; i < _snapshots.Count; i++)
            {
                _snapshotLabels[i] = _snapshots[i].GetDisplayLabel();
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

        private void DrawBadge(Rect rect, string text, Color backgroundColor)
        {
            EditorGUI.DrawRect(rect, backgroundColor);
            GUI.Label(rect, text, _badgeStyle);
        }
    }
}
