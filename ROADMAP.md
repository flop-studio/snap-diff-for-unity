# Roadmap — Snap Diff for Unity

## `v0.1` — MVP (Current: `v0.1.0-beta.2`)
Ultra-lightweight visual safety net for AI-assisted Unity scene editing.
- [x] One-click scene backup into `Library/SceneVisualDiff/<snapshot_id>/backup.unity`
- [x] Automatic 5-angle capture (`Scene View`, `Front`, `Back`, `Top`, `Perspective`) at `1024x576` PNG with `Scene View Pivot` and `Smart Bounds` framing modes
- [x] Scene View camera fallback for empty / renderer-less scenes
- [x] EditorWindow (`Tools/Scene Visual Diff`) with 5-angle tab switcher and real-time Before/After split slider
- [x] One-click Rollback with confirmation dialog and automatic scene reload
- [x] Unity 6 URP & Built-in Render Pipeline compatibility

---

## `v0.2` — Visual Diff Analytics & Custom Cameras
Faster inspection and shareable visual proof of changes.
- [ ] **Pixel Diff Highlight**: Heatmap / overlay mode highlighting changed pixels and calculating % pixel delta per angle
- [ ] **Scene Change Summary**: Concise diff of added, removed, and moved GameObjects/components between snapshots
- [ ] **Custom Camera Bookmarks**: Capture from user-defined scene cameras or saved Scene View bookmarks in addition to auto-framed angles
- [ ] **GIF / Side-by-Side Export**: Export Before/After wipe GIFs or PNG comparison sheets for PRs and bug reports

---

## `v0.3` — MCP & AI Agent Automation
Zero-friction safety guardrails built directly into AI workflows.
- [ ] **MCP / CLI Hooks**: Allow AI agents (Antigravity, Codex, Claude Code, etc.) to trigger `TakeSnapshot`, `Compare`, and `Rollback` automatically before and after scene edits
- [ ] **Visual Regression Warnings**: Configurable pixel-change threshold alerts when an edit unexpectedly alters framing, lighting, or geometry

---

## `v0.4` / Future — Advanced Recovery
Exploratory enhancements considered after the core MCP/AI workflow is stable.
- [ ] **Partial Rollback**: Restore selected GameObjects or sub-hierarchies from a snapshot instead of reverting the entire scene

---

## `v1.0` — Production & Ecosystem
Ready for studios, teams, and automated pipelines.
- [ ] **OpenUPM Release**: Official registry publishing with semantic versioning
- [ ] **CI / Batchmode Integration**: Headless snapshot capture and visual regression artifacts in GitHub Actions / Unity CI
- [ ] **Prefab Support**: Visual before/after diffing and rollback for Prefab assets and Prefab Stage editing
