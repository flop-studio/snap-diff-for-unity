# Snap Diff for Unity

**Visual before/after scene diff & one-click rollback tool for Unity AI workflows.**

When AI coding agents (Antigravity, Codex, Claude Code, Cursor, etc.) modify your Unity scenes, text-based YAML diffs rarely tell you whether lighting broke, objects drifted, or the layout collapsed. **Snap Diff for Unity** is an ultra-lightweight, Editor-only safety net that automatically captures 5 camera views before and after changes, lets you scrub between them with a live split-slider inside the Unity Editor, and rolls back the scene in one click if something breaks.

> **Current Version:** `v0.1.0-beta.2` (Beta)  
> **Compatibility:** Unity 2022.3 LTS / Unity 6 (URP & Built-in Render Pipeline)

---

## Demo
<img width="718" height="606" alt="v01" src="https://github.com/user-attachments/assets/ffc5f2ff-2f98-41b6-9705-e95a58b25400" />

<!-- Uncomment and replace once demo GIF is added:
![Snap Diff for Unity Demo](docs/demo.gif)
-->

---

## Features (`v0.1.0-beta.2`)

- **One-Click Snapshot (`Take Snapshot`)**
  - Copies the active `.unity` scene into `Library/SceneVisualDiff/<snapshot_id>/backup.unity` so your Git working tree stays completely clean.
  - Captures **5 camera views** (`Scene View`, `Front`, `Back`, `Top`, `Perspective`) at `1024x576` PNG.
  - **`Scene View`** matches your exact current Scene View framing (including perspective/orthographic settings), while **`Scene View Pivot`** (default) and **`Smart Bounds`** (filters UI, sky/backdrop planes, oversized ground meshes, and spatial outliers) frame the 4 orbit angles cleanly even in large scenes.
  - Mirrors `Main Camera` / Scene View rendering settings (`clearFlags`, `backgroundColor`, `cullingMask`, `farClipPlane`, skybox, and URP post-processing/shadow options when URP is installed).
- **Interactive Before / After Comparison (`Compare`)**
  - Pick any saved **Before** and **After** snapshot directly inside `Tools → Scene Visual Diff` using compact `[HH:mm:ss] Note` labels (with full scene path and metadata in tooltips).
  - Switch between `Scene View`, `Front`, `Back`, `Top`, and `Perspective` tabs.
  - Scrub a real-time split slider (drag directly on the viewport or use the unified percentage slider footer) powered by Editor IMGUI Clip Rects.
- **One-Click Safety Rollback (`Rollback to Before`)**
  - Clearly displays the exact rollback target snapshot before clicking, opens a confirmation dialog with the target note/scene path, restores `backup.unity`, and reloads the scene immediately in the Editor.
- **Zero Runtime Footprint**
  - 100% Editor-only (`SceneVisualDiff` namespace). Never modifies your scene hierarchy, runtime scripts, or project settings.

---

## Installation

### Option 1: Unity Package Manager (Git URL — Recommended)

1. Open Unity and go to **Window → Package Manager**.
2. Click the **`+`** button in the top-left corner and select **Add package from git URL...**.
3. Paste the pinned release URL (`v0.1.0-beta.2`):
   ```text
   https://github.com/flop-studio/snap-diff-for-unity.git#v0.1.0-beta.2
   ```
   *(Or omit `#v0.1.0-beta.2` to track the latest `main` branch.)*
4. Click **Add**.

### Option 2: Download `.unitypackage` (Releases)

1. Download `SnapDiffForUnity-v0.1.0-beta.2.unitypackage` from the [v0.1.0-beta.2 Release page](https://github.com/flop-studio/snap-diff-for-unity/releases/tag/v0.1.0-beta.2).
2. In Unity, go to **Assets → Import Package → Custom Package...** and select the downloaded `.unitypackage` file.
3. Click **Import**.

### Option 3: Manual Drop-in

Copy the `Editor/` folder into your Unity project under `Assets/SnapDiffForUnity/Editor/`.

---

## Quick Start

1. Open any saved Unity scene and frame your focus area in the **Scene View**.
2. Open the tool from the top menu: **`Tools → Scene Visual Diff`**.
3. Add a short note (e.g. `before`) and click **`Take Snapshot`** before letting an AI agent (or yourself) modify the scene.
4. After edits, take another snapshot (e.g. `after`), compare all **5 views** with the Before/After slider, and click **`Rollback to Before`** if anything looks wrong.

---

## Storage & Git Safety

All backups and PNG captures are stored inside your project's `Library/SceneVisualDiff/` directory, which Unity projects already ignore in Git. No temporary cameras or GameObjects are ever saved into your scene.

---

## Roadmap

See [ROADMAP.md](ROADMAP.md) for planned features (`v0.2` pixel diff highlight, change summaries, custom cameras, GIF export → `v0.3` MCP/AI automation, regression warnings, partial rollback → `v1.0` OpenUPM, CI integration, Prefab support).

---

## License

MIT License. See [LICENSE](LICENSE) for details.

*This project is not affiliated with or endorsed by Unity Technologies.*
