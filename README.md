# Unity Scene Visual Diff

**Visual before/after scene diff & one-click rollback tool for Unity AI workflows.**

When AI coding agents (Antigravity, Codex, Claude Code, Cursor, etc.) modify your Unity scenes, text-based YAML diffs rarely tell you whether lighting broke, objects drifted, or the layout collapsed. **Unity Scene Visual Diff** is an ultra-lightweight, Editor-only safety net that automatically captures 4 camera angles before and after changes, lets you scrub between them with a live split-slider inside the Unity Editor, and rolls back the scene in one click if something breaks.

> **Current Version:** `v0.1.0-beta.1` (MVP)  
> **Compatibility:** Unity 2022.3 LTS / Unity 6 (URP & Built-in Render Pipeline)

---

## Demo

<!-- Replace with actual demo GIF once recorded -->
![Unity Scene Visual Diff Demo](docs/demo-placeholder.gif)
*Demo GIF coming soon — Take Snapshot -> AI modifies scene -> Compare 4 angles with Before/After slider -> One-click Rollback.*

---

## Features (`v0.1.0-beta.1`)

- **One-Click Snapshot (`Take Snapshot`)**
  - Copies the active `.unity` scene into `Library/SceneVisualDiff/<snapshot_id>/backup.unity` so your Git working tree stays completely clean.
  - Automatically calculates the scene's combined `Renderer` bounds and captures **4 camera angles** (`Front`, `Back`, `Top`, `Perspective`) at `1024x576` PNG.
  - Graceful fallback to the active **Scene View** camera when a scene contains no renderers.
- **Interactive Before / After Comparison (`Compare`)**
  - Pick any saved **Before** and **After** snapshot directly inside `Tools -> Scene Visual Diff`.
  - Switch between `Front`, `Back`, `Top`, and `Perspective` tabs.
  - Scrub a real-time split slider (drag directly on the viewport or use the slider control) powered by Editor IMGUI Clip Rects.
- **One-Click Safety Rollback (`Rollback to Before`)**
  - Restores the selected Before snapshot's `backup.unity` over the current scene file (with a confirmation dialog) and reloads the scene immediately in the Editor.
- **Zero Runtime Footprint**
  - 100% Editor-only (`SceneVisualDiff` namespace). Never modifies your scene hierarchy, runtime scripts, or project settings.

---

## Installation

### Option 1: Unity Package Manager (Git URL)

1. Open Unity and go to **Window -> Package Manager**.
2. Click the **`+`** button in the top-left corner and select **Add package from git URL...**.
3. Paste the repository URL:
   ```text
   https://github.com/<your-username>/UnitySceneVisualDiff.git
   ```
4. Click **Add**.

### Option 2: Manual Drop-in

Copy the `Editor/` folder into your Unity project under `Assets/UnitySceneVisualDiff/Editor/`.

---

## Quick Start

1. Open any saved Unity scene.
2. Open the tool from the top menu: **`Tools -> Scene Visual Diff`**.
3. Click **`Take Snapshot`** before letting an AI agent (or yourself) modify the scene.
4. After edits, click **`Take Snapshot`** again, select **Before** and **After**, drag the slider across all 4 angles, and click **`Rollback to Before`** if anything looks wrong.

---

## Storage & Git Safety

All backups and PNG captures are stored inside your project's `Library/SceneVisualDiff/` directory, which Unity projects already ignore in Git. No temporary cameras or GameObjects are ever saved into your scene.

---

## Roadmap

See [ROADMAP.md](ROADMAP.md) for planned features (`v0.2` pixel diff highlight, change summaries, custom cameras, GIF export -> `v0.3` MCP/AI automation, regression warnings, partial rollback -> `v1.0` OpenUPM, CI integration, Prefab support).

---

## License

MIT License. See [LICENSE](LICENSE) for details.
