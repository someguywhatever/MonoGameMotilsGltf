# Release notes: 1.2.0

Packages: `Motils.MonoGame.Gltf.Core` 1.2.0 and `Motils.MonoGame.Gltf.Runtime` 1.2.0.
Requires .NET 9 and MonoGame 3.8.5.1. This release is additive: existing calls keep
their 1.1.1 behavior. Runtime 1.2.0 depends on Core 1.2.0.

## Core 1.2.0

### Document hierarchy queries

`GltfDocument` has new read helpers for node trees:

- `GetChildren(nodeId)` returns the direct children of a node.
- `GetAncestors(nodeId)` returns the parent chain up to the scene root.
- `GetDescendants(nodeId)` returns every node below it.
- `GetSubtree(nodeId)` returns the node and every node below it, in pre-order.
- `GetSiblings(nodeId)` returns the other children of the same parent.

An unknown node id throws `ArgumentException`.

## Runtime 1.2.0

### Selection state and targets

`GltfSelection` stores an ordered target list and a separate active target. `Select`,
`Add`, `AddRange`, `Remove`, `Toggle`, `Invert`, `SetActive`, `Clear`, `Contains` and
`IsSelected(hit)` manage the selection. Removing the active target moves the active
target to the last remaining target or to null. Selection state and input handling stay
in your app.

`GltfSelectionTarget` names a whole actor or model, a node, a mesh copy, or one
vertex, edge or triangle of a mesh copy. `IsValid` checks the references and element
indices. `Prune` removes invalid targets and moves the active target when needed.
`Remap(oldActor, newActor)` moves targets and locks onto a reloaded actor through the
persistent `EditId` values and drops targets that cannot be resolved. Hand-built models
without EditIds use a mesh index and name fallback.

### Locks

`Lock`, `Unlock`, `IsLocked`, `ClearLocks`, `LockedTargets` and `LockedCount` manage
locks. Locking adds an unselected target first. A locked target stays selected through
`Remove`, `Clear`, `Toggle`, `Invert` and `Shrink`. `Select` clears the selection and
all locks. `ClearLocks` removes all locks and keeps the targets selected.

### Grow and shrink

`GltfSelection.Grow()` widens element targets by one connected step per mesh copy. A
vertex adds the vertices that share a triangle edge, an edge adds the edges that share
an endpoint, and a triangle adds the triangles that share an edge. `Shrink()` removes
one boundary step per mesh copy and keeps locked targets. Whole-mesh, node, actor and
model targets do not change. Both return the number of added or removed targets. There
is no loop and no ring count.

### Hierarchy targets

`GltfSelection.AddSubtree(actor, node)` adds a node target for the node and every node
below it. `AddChildren(actor, node)` adds the direct children. Both return the number
added and skip targets already in the selection.

### Box and property picks

- `GltfPicker.PickBox` selects mesh copies whose world bounds overlap a world box, or
  vertices inside the box in `Vertex` mode. An empty box picks nothing.
- `GltfPicker.PickWhere` selects targets that pass a filter on target properties, such
  as mesh name, material or technique.
- Both have actor-list and single-actor overloads, and both use `GltfRegionOptions`
  (`IncludeHidden`, `ActorFilter`, `TargetFilter`).

### Pick details and pick cycling

- `GltfPickHit` now reports mesh, node, material and technique names and indices,
  skin and bone data, actor name, barycentric weights, UV, the three triangle vertex
  indices and the document `EditId` values of the node, mesh and primitive.
- `GltfPickOptions.HitFilter` filters hits. `GltfPicker.PickAll` returns every hit under
  a ray or screen pixel, nearest first.
- `GltfPickCycle` moves through overlapping hits under one cursor position. `Next` and
  `Previous` wrap around.

### Region, lasso, brush, bounds, groups and highlights

- `GltfPicker.PickRegion`, `PickLasso` and `PickBrush` select mesh copies or vertices
  from a screen rectangle, a polygon or a circle. They use the runtime default camera
  or your view, projection and viewport.
- `GltfInspection.TryGetSelectionBounds` returns world-space bounds for one target or a
  whole selection.
- `GltfSelection.GetGroups()` groups selected mesh and element targets by mesh copy.
- `GltfInspection.BuildSelection(target)` and `BuildSelection(selection)` build
  highlight lines. `GltfDebugOverlay.Add(target)` and `Add(selection)` queue them.

### Selection proof demo

`MonoGame.Motils.Gltf.Demo.SelectionProof` draws selection highlights and overlay text
with a runtime bitmap font. It saves PNG snapshots and `selection.log`, and exits with
code 1 when a check fails. `--interactive` starts a live window with simple mouse
controls:

- left click picks a mesh; Shift+left click toggles it
- right-button drag brushes vertices; the wheel changes the brush radius
- L locks or unlocks the active target, U unlocks all targets, C clears

`--interactive-check` runs the same input handler with fake mouse and keyboard states
and checks state and GPU pixels without real input.

The same sources build for all three backends:

- `MonoGame.Motils.Gltf.Demo.SelectionProof` (DesktopGL)
- `MonoGame.Motils.Gltf.Demo.SelectionProof.Vulkan` (DesktopVK)
- `MonoGame.Motils.Gltf.Demo.SelectionProof.DX12` (WindowsDX12)

### Checks in this release

- CPU tests: 172 passed, 0 failed, 0 known gaps, including 19 new selection tests.
- Package check (CPU): a fresh temp .NET 9 app restored both 1.2.0 packages from a
  local folder, built with DesktopGL, loaded `ShowcaseDemo03.glb` and passed all 172
  CPU tests against the packaged DLLs.
- Package check (GPU): fresh temp .NET 9 apps restored both 1.2.0 packages from a local
  folder, loaded the packaged `ShowcaseDemo03.glb` with `GLTFLoader.Load` and drew it on
  DesktopGL, Vulkan and DX12 on an AMD Radeon Vega 8. Snapshots:
  `artifacts/package-gpu-check/`.
- Selection proof: the scripted proof and `--interactive-check` pass on DesktopGL,
  Vulkan and DX12 on the same GPU.

## Known limits

- Advanced selection queries are not in this release.
- Undo and redo helpers stay in the app.
- Paint selection is a brush helper plus `AddRange`; the brush radius and stroke state
  are not stored.
- Mesh region hit tests use projected vertex bounds, not exact projected triangle edges.
- Selection bounds are axis-aligned only.
- Vertex, edge and triangle targets use mesh element indices. `IsValid` and `Prune`
  catch missing indices, but an app check is needed when a reorder keeps an index but
  points it at other geometry.
- In the Vulkan package check app, `GetBackBufferData` returned a partial frame and
  crashed on exit. The check read the rendered frame target and presented it to the
  window instead.
