# INITIAL RULES

Temporary working notes for `ReDesignBranch`. These rules stay in force through the
redesign. Update this file when a rule changes; do not delete it.

## Rules

1. Published 1.1.1 stays published. New work is additive until a break is on purpose.
   The first real break goes to 2.0.0 and is listed in the release notes.
2. The document layer sits beside `GltfModel`. `GltfModel.Meshes` (primitive per node)
   stays the Runtime-facing view.
3. The document has one source of truth: the parsed JSON root plus the original BIN
   bytes. Typed lists are built from it. They do not own the data.
4. Lossless rule. Untouched items keep the original JSON and the original bytes.
   Edited or added items are rebuilt. Generated data (normals, tangents, UV1 mirror,
   weights, alpha) is written only for edited primitives.
5. Lossless means the same JSON values and the same binary values, not the same file
   hash. Padding and layout of rebuilt parts may change.
6. Core never uses MonoGame and has no package dependencies. Images enter Core as
   encoded bytes (PNG or JPEG) with a mime type. The caller encodes.
7. Sharing. Mesh geometry, morph deltas and skin binding edits are shared by every
   node that uses the mesh. Transform, visibility, morph weights and material choice
   are per node. `Make unique` copies on request. No silent copy-on-edit.
8. GPU objects are created and disposed on the thread that owns the device. Runtime
   updates are queued and applied at the start of `Update` or `Draw`.
9. CPU logic is tested with no GPU in `MonoGame.Motils.Gltf.Tests`. Rendering proofs
   run in a demo app with a fixed camera, a log and PNG snapshots. No image hashes in
   git as a gate.
10. Known gaps are recorded with `Harness.KnownGap`. They do not fail the run. Move a
    gap into `Run` in the phase that fixes it.
11. Only `ShowcaseDemo03.glb` ships. Experimental branches and debug shaders stay
    deferred.
12. The old editor project is reference only. Do not edit it.

## Phases

- Phase 0 (now): baseline tests and fixtures. No library changes.
- Phase 1: Core document layer beside `GltfModel`.
- Phase 2: lossless save. Untouched stays bytes, edited is rebuilt. PNG arrives as
  caller-supplied bytes.
- Phase 3: Runtime updates. Apply material, texture, geometry, transform updates.
- Phase 4: multiple Runtime instances and a shared resource pool.
- Phase 5: camera and picking.
- Phase 6: debug overlay.
- Phase 7: animation and geometry edit helpers.

## Phase 7 result

Geometry helpers (`GltfGeometryEdit.cs`):

- `GltfBounds` (Min, Max, Size, Center, IsEmpty) in Core types.
- `GltfGeometryEdit`: `Bounds`, `ApplyTransform` (positions, normals via inverse
  transpose, tangents, bitangents and morph targets; singular matrix throws),
  `RecalculateNormals` (area-weighted per vertex; split vertices stay hard edged;
  unused vertices get zero), `RecalculateTangents` (from the first UV set, made
  perpendicular to the normal, fallback frame when UVs or normals are missing) and
  `RemoveUnusedVertices` (compacts vertices, indices and morph target arrays).
- `GltfDocument` wrappers: `ComputePrimitiveBounds`, `TransformPrimitive`,
  `RecalculatePrimitiveNormals`, `RecalculatePrimitiveTangents`,
  `RemoveUnusedPrimitiveVertices`. Each edits the shared primitive, marks it edited
  and rebuilds `Model.Meshes` so all nodes that use the mesh see the change.

Animation helpers (`GltfAnimationEdit.cs`, `GltfDocument.Animation.cs`):

- `GltfAnimationEdit`: `AddChannel` (node, translation/rotation/scale/weights,
  interpolation), `RemoveChannel`, `SetInterpolation`, `InsertKey` (Vector3,
  Quaternion, float[] weights, float scalar, Vector4 color), `RemoveKey`,
  `SetKeyTime` (keeps keys sorted by time), `SetKeyValue`, `RecalculateTiming`.
  Key edits update `StartTime` and `Duration` with the loader's rule.
  Interpolation constants: `Step`, `Linear`, `CubicSpline`.
- `GltfDocument.AddAnimation(name)`, `RemoveAnimation(clip)`, `Animations`.
  A clip carries `SourceAnimationIndex`, `IsEdited`, `IsAdded`; `MarkEdited`.
- Save: untouched clips keep their original JSON clone (after node remap). Edited
  or added clips are rebuilt with new accessors and one sampler per channel. Node
  channels write translation/scale (VEC3), rotation (VEC4) and weights (SCALAR).
  Pointer channels (`KHR_animation_pointer`) write visibility (SCALAR), texture
  transform (SCALAR or VEC2) and colour (VEC3 or VEC4 from `ColorComponents`, set by
  the loader). CUBICSPLINE writes in-tangent, value, out-tangent per key. Edited,
  added and removed clips mix with untouched clips in one array.
- `RuntimeModel.UpdateAnimations(document)` rebuilds the runtime clip list after
  edits. It keeps the current clip when it still exists; otherwise it selects clip
  0 and stops playback. Call it after editing clips.

Known limits of Phase 7:

- Edited primitive save still drops `TANGENT` (Phase 2 limit), so Core tangents from
  `RecalculateTangents` are regenerated by the loader after reload.
- `RecalculateNormals` does not change morph target normal deltas.
- Edited or added clips use one sampler per channel (no sampler sharing).
- Cubicspline tangents for scalar pointer channels are written as zeros because
  Core does not store them; weights cubic keeps the existing loader slot order.
- Removing a material or adding a target for an unknown node path is not part of
  Phase 7; save reports a clear error for channels with missing targets or keys.

Covered by CPU-only tests (14 new): bounds, transform with normals/morphs and
singular matrix, normals, tangents, unused vertex removal with morphs, document
wrappers and model view refresh, channel/keys/sample/timing, interpolation and
pointer key types, key edits and sorting, document clips, new clip save/reload,
pointer clip save/reload, edited clip mixed with untouched clip save/reload and
byte stability, and Runtime clip list rebuild.

## Phase 6 result

Debug lines (CPU, no GPU):

- `GltfInspection.cs`: `GltfDebugLine` (world A, B, color), `GltfInspectionOptions`
  (one switch per layer, size and color per layer; every layer is off by default) and
  `GltfInspection`. Layers: `Bounds` (per-mesh box per copy), `ObjectBounds` (whole-model
  box), `Origins` (cross at each mesh node origin), `Axes` (X/Y/Z at the model origin),
  `Wireframe` (unique triangle edges per copy), `Vertices` (cross per vertex), `Normals`
  and `Tangents` (line per vertex), `Skeleton` (joint to nearest joint ancestor),
  `Joints` (cross per joint) and `Morphs` (base to current position for moved vertices).
- `GltfInspection.Build(model, world, options)` and `Build(actor, options)` return the
  combined list. `BuildSelection(hit, options)` highlights the hit mesh copy (bounds +
  wireframe in the selection color); `BuildSelection(actor, options)` highlights an
  actor with its object bounds.
- `GltfDebugOverlay` draws lines with its own `BasicEffect` and `VertexPositionColor`
  line list, after the scene draw with the same view and projection. It has `Options`,
  `Visible`, `DepthTest`, `Clear`, `AddLines`, `Add(model, world)`, `Add(actor)`,
  `Add(hit)` and `Draw(view, projection)`. It does not change the model shaders or the
  normal draw path. `GltfRuntime.CreateDebugOverlay()` makes one on the runtime device.

Reports (CPU, no GPU):

- `GltfInspectionReport.Hierarchy(model)`: node tree, two spaces per depth, with mesh,
  skin, joint and hidden flags.
- `Meshes(model)`: per mesh: vertex and triangle counts, instances, technique, skin
  bone count, morph count and weights.
- `Materials(model)`: per mesh: material index and name, alpha mode, double-sided and
  unlit flags, main texture slot names.
- `Textures(model)`: one line per model texture entry with size or missing/disposed.
- `Animation(model)`: current clip, time and play state, clip list, mesh bone and morph
  state, and skin joint counts. Numbers use invariant culture.

Covered by CPU-only tests (12 new): bounds edges, axes with world transform, wireframe
unique edges per copy and single copy, vertex crosses, normals and tangents (zero
skipped), skeleton joint chain with non-joint gap and actor placement, morph lines for
moved vertices, option switches, selection hit copy and actor bounds, hierarchy text,
mesh/material/texture/animation reports.

Not yet covered: the GPU overlay draw (`BasicEffect` lines), a text font pass, and a
visual proof in a demo app. Selected subsets of geometry still use the existing
`GltfRenderer.DrawPrepared`; the overlay adds highlights but no new render mode.

## Phase 5 result

Camera:

- `GltfDefaultCamera.ProjectionMode` adds orthographic view beside perspective. The
  orbit camera keeps the same framing height at the target for both modes.
- `GltfFreeCamera` adds a free-flying camera: position, yaw, pitch, perspective and
  orthographic modes, `Move(right, up, forward)`, `Look(dx, dy)`, `Zoom(wheel)`,
  `Frame(bounds, aspect)` and `Update` (W/S/A/D, Space, LeftControl, mouse look, wheel).
- `GltfCameraMath` (`GltfProjectionMode` enum in the same file) gives the shared
  conversions: `TryWorldToScreen` (false behind the camera), `ScreenToWorld(screen,
  depth)` and `ScreenPointToRay`. Depth is [0, 1] from the near plane to the far plane.
  Both projections work.

Picking:

- `GltfPicker` picks a ray against a model, an actor, an actor list or a `GltfRuntime`.
  `GltfRuntime.Pick(screenPosition, options)` uses the default camera and viewport.
- `GltfPickHit` names the actor, model, mesh, mesh index, instance copy, triangle
  index, hit point and distance. Document ids come from the mesh when present. A
  bounds-only hit has `TriangleIndex = -1` and `IsBoundsHit = true`.
- `GltfPickOptions`: `IncludeHidden` also tests nodes hidden by KHR_node_visibility;
  `TestTriangles = false` tests bounds only; `ActorFilter` skips actors by rule.
- Transforms match the renderer: skinned meshes use bone matrices and the actor root,
  other meshes use node world times actor world, and each instanced copy gets its own
  world matrix. Vertex positions use the current runtime arrays, so morph weights
  apply. Ray/triangle test is two-sided Moller-Trumbore.

Covered by CPU-only tests (21 new): default camera perspective and orthographic
projection, world/screen round trips in both modes, behind-camera rejection, screen
ray equals camera forward, free camera move/look/clamp/frame/zoom, quad triangle hit,
miss, bounds vs triangle, transformed (moved, rotated, scaled) actor, instanced copies,
nearest of two actors with one shared model, hidden skip and include, actor filter,
bounds-only, skinned path, and a screen pixel pick through the default camera.

Not yet covered: a GPU proof demo with visual selection, and input handling on a real
window. Picking has no acceleration structure; every triangle of every tested copy is
checked. Back faces are always hit.

## Phase 4 result

`RuntimeResourcePool.cs` adds `GltfResourcePool`, one per `GLTFLoader`. Models built by
the loader borrow from it through `GltfResourcePool`:

- Textures are keyed by content (`TextureKey`: bytes + mime, FNV-1a hash). Two models
  with the same image bytes share one `Texture2D`. Decode failure is caught and logged.
- Geometry buffers are keyed by the vertex and index array identity (`GeometryKey`).
  Two models from the same Core model share conversion arrays (one `_vertexCache` per
  loader) and one `VertexBuffer`/`IndexBuffer` pair.
- `SharedResourceTable<TKey,TValue>` counts uses: `Acquire`, `Release(key)`,
  `ReleaseValue(value)`, `DisposeAll`. The last release disposes the value.
- `RuntimeModel.ReleaseGpuResources()` releases one use per texture entry and per
  geometry pair. Pooled resources stay alive while another model holds a use. Folded
  and composed maps in `RuntimeMesh.OwnedTextures` stay model-owned and are disposed
  once, then the list is cleared. Hand-built models with no pool still own their
  buffers directly.
- `GLTFLoader` implements `IDisposable`; `GltfRuntime.Dispose` disposes the loader after
  the actors. `GLTFLoader.LoadCompleteModel` caches parsed Core models by full path,
  stamp and length, so a second load of the same file shares arrays and buffers.
- `GLTFLoader.Pool` exposes the pool. `RuntimeModel.ResourcePool` is internal.
- `RuntimeMesh.CloneInstance` now gives the clone an empty `OwnedTextures` list, so the
  clone borrows textures and never disposes the source's maps.

Covered by CPU-only tests: table sharing, last-use dispose, `DisposeAll`, release by
value, content key and geometry key equality, pool constructor check, clone ownership,
release without a pool. Not yet covered by a GPU proof: real texture and buffer sharing
on a device. That proof belongs with the GPU proof demo.

## Phase 3 result

Runtime update APIs in `RuntimeModel.Updates.cs`:

- `QueueUpdate(action)` and `ApplyPendingUpdates()`: first-in first-out, nested updates
  run in the same pass. `GltfRuntime.Update` and `GltfRuntime.Draw` call
  `FlushUpdates()` at the start. `GltfActor.Update` and `GltfActor.Draw` flush too.
  GPU work therefore happens on the thread that owns the device.
- `UpdateNode(index, GltfNode)`: copies transform, visibility, skin and mesh link;
  recomputes world transforms.
- `UpdateDocumentNode(document, nodeId)`: same, plus that node's morph weights.
- `SetNodeMorphWeights(runtimeMeshIndex, weights)`.
- `UpdateMaterial(materialIndex)` and `UpdateAllMaterials()`: re-resolve materials from
  Core through the loader hook.
- `UpdateImage(imageIndex, GltfImage)`: decodes new bytes on the device, swaps the
  texture, re-applies every material that names the image, disposes the old texture.
- `UpdateGeometry(mesh, vertices, indices, morphTargets, weights)` and
  `UpdatePrimitive(document, meshId, primitiveId, nodeId)`: converts Core data, makes a
  new GPU buffer pair on the device, applies morph weights, releases the old pair when
  no other mesh uses it.
- `PruneGeometryBuffers()`: releases unused GPU geometry buffers.
- `MeshesForDocument(meshId, primitiveId, nodeId)`: finds runtime mesh instances by
  document id. `RuntimeMesh` now carries `DocumentNodeId`, `DocumentMeshId` and
  `DocumentPrimitiveId`.

The loader sets `Device`, `ConvertVertices` and `ReloadImage` hooks on every model it
builds. A hand-built `RuntimeModel` throws a clear error when a hook is missing.

Covered by CPU-only tests (no GraphicsDevice): queue order and drain, node copy,
material and image hook dispatch, geometry and morph array replacement, actor flush.
Not yet covered by a GPU proof: real buffer upload, texture decode and old-resource
release on a device. That proof belongs with the GPU proof demo.

## Phase 2 result

`GltfDocument.Save.cs` adds the lossless GLB save: `SaveGlb(path)`, `Save(stream)`,
`ToGlbBytes()` and `CreateNew(name)`. `SetImageData` and `AddImage` take encoded PNG
or JPEG bytes from the caller; Core checks the magic bytes and mime only.

What the save does:

- No changes: returns the original file bytes exactly (all 15 models tested).
- Node transform, visibility, name, skin, children, morph weights: only the changed
  node object is rewritten. Untouched nodes keep their original JSON text. The BIN
  chunk is untouched.
- Material edit: only the changed material object is rewritten.
- Edited primitive (`MarkEdited`): new accessors and bufferViews are appended to the
  BIN chunk. Original BIN bytes stay as the prefix. Other primitives keep their JSON.
- `MakeUniqueMesh`, `AddMesh`, `AddPrimitive`, `AddNode`: new JSON objects are added;
  references and indices are remapped.
- Node removal: `nodes`, `children`, `scenes`, `skins` and animation channels are
  remapped. A skin joint or skeleton root cannot be removed (clear error).
- Images: new bufferViews appended; image JSON gets `mimeType` and `bufferView`.
- Unknown root extensions and other unknown JSON survive because `RootJson` is used
  directly, not the typed DTOs.
- Save, reload, save again gives identical bytes (tested for every edit kind).

Known limits of Phase 2:

- Lossless save is for GLB input files. A `.gltf` document load works, but its save
  throws `NotSupportedException`.
- A geometry edit appends new accessors. The old accessors and their binary bytes
  stay in the file (valid, but the file grows on each geometry edit). Compaction is
  a later task.
- An edited primitive drops `TANGENT` and any attributes the document does not
  model. Runtime computes tangents, so shading stays the same.
- When any edit changes the JSON, the JSON chunk is reserialised from `RootJson`.
  Untouched values keep their original number text and structure, but whole-file
  byte equality is only promised when nothing changed.
- `.gltf` external buffers and URIs are not converted.

All three Phase 0 known gaps are now fixed and moved into normal tests.

## Phase 1 result

`GltfDocument.cs` in Core is the document layer beside `GltfModel`. It holds glTF-level
meshes with primitives, nodes with parent links and scene roots, and stable ids. Every
change rebuilds `Model.Meshes` (one entry per primitive per node) and world transforms.
The source JSON tree is kept as `RootJson` for Phase 2. Added and copied objects are
marked `IsSourceBacked = false`; copied primitives are marked `IsEdited`.

Document operations: `AddNode`, `SetParent`, `RemoveNode`, `AttachMesh`, `DetachMesh`,
`MakeUniqueMesh`, `AddMesh`, `AddPrimitive`, `RemovePrimitive`, `RemoveMesh`, `Refresh`,
`Validate`. Each `GltfMesh` entry now carries `DocumentNodeId`, `DocumentMeshId` and
`DocumentPrimitiveId`.

Rules applied in Phase 1: mesh edits are shared by all users; morph weights, transform
and visibility stay per node; `MakeUniqueMesh` copies on request; node removal reparents
children, renumbers nodes and remaps or disables animation channels.

## GPU proof result

`MonoGame.Motils.Gltf.Demo.Proof` is the DesktopGL demo,
`MonoGame.Motils.Gltf.Demo.Proof.Vulkan` builds the same proof source for DesktopVK
and `MonoGame.Motils.Gltf.Demo.Proof.DX12` builds it for WindowsDX12 (embedded effects,
no content pipeline). Run them with:

```
dotnet run --project MonoGame.Motils.Gltf.Demo.Proof -c Release -- --out <folder>
dotnet run --project MonoGame.Motils.Gltf.Demo.Proof.Vulkan -c Release -- --out <folder>
dotnet run --project MonoGame.Motils.Gltf.Demo.Proof.DX12 -c Release -- --out <folder>
```

The DX12 project uses `net9.0-windows`, `WindowsDX12` and the `MonoGame.Runtime.Windows.DX12`
package. All three use a fixed camera and two actors of `ShowcaseDemo03.glb` from one
document model. They write `proof.log` and run the same checks on the real device:

- Shared instances: one vertex/index array and 3 decoded `Texture2D` objects shared;
  pool holds 3 textures and 62 geometry buffer pairs; shared mesh use count is 2.
- Picking: rays from the fixed camera hit actor A and actor B at the correct triangle.
- Debug overlay: selection bounds and full layers (bounds, axes, wireframe, normals,
  morphs, skeleton/joints) draw on the GPU target; 6762 and 419460 lines; pixel
  difference 28435 (OpenGL), 28435 (Vulkan) and 28614 (DX12) for selection, and 70058
  (OpenGL), 70058 (Vulkan) and 70615 (DX12) for the full overlay.
- Geometry edit: `TransformPrimitive` moves `PortholeFrame` on both actors through
  `UpdatePrimitive`; pixel difference 5038 (OpenGL), 20891 (Vulkan) and 20935 (DX12).
- Animation edit: new `ProofLift` clip moves actor A only at t=0.5; actor B stays at
  rest; pixel difference 9199 (OpenGL), 10025 (Vulkan) and 10025 (DX12).
- Resource release: disposing actor A leaves shared resources alive for actor B;
  disposing actor B frees all 3 textures and 62 geometry pairs.
- Skinned fixture: the proof loads `RigSkinTest.glb` (1 skin, 2 bones, skinned
  `RigPanel`), renders the rest frame, edits `TipJoint` to local y=2 through
  `UpdateDocumentNode`, checks the tip bone matrix (`M42=1`), the posed skinned top
  vertex (`model y=3`), and that the posed mesh still hits the same ray as before
  (rest misses, posed hits triangle 2 at world `(0.2, 1.2, 0)`). It captures
  `06_skinned_pose.png`; the joint move changes 75615 (OpenGL), 75614 (Vulkan) and
  75613 (DX12) pixels on the skinned GPU mesh. Disposing the rig returns its pool to 0.

Run on an AMD Radeon Vega 8: DesktopGL, Vulkan (1.3.250) and DX12 all finish with 0
failures and exit code 0. The proof renders one stage per game frame and reads back only
the renderer frame target. `GltfRenderer` now creates its frame target with
`PreserveContents`, so the overlay can draw on the finished frame and the target can be
read or saved directly.

Geometry edits in Core (`ApplyTransform`, `RecalculateNormals`, `RecalculateTangents`)
now replace the vertex array instead of mutating it in place, so the loader vertex
conversion cache returns fresh arrays to `RuntimeModel.UpdatePrimitive`.

## Rig and skin fixture result

`MonoGame.Motils.Gltf.ModelLab/Generators/RigSkinTestGenerator.cs` writes
`Models/RigSkinTest.glb`: a `RigRoot` with a two-joint chain (`JointRoot`, `TipJoint`),
one skinned panel (`JOINTS_0` and `WEIGHTS_0`, lower row on joint 0, middle row split
half and half, top row on joint 1), inverse bind matrices, and one `Bend` rotation
clip. `GlbModelBuilder` now supports skin attributes, skins, transform nodes, skinned
nodes and node parenting.

`GLTFLoader.LoadCpu` builds a Runtime model from Core data with no GraphicsDevice, so
`SkinningTests.cs` covers CPU skinning against the real fixture:

- Core and Runtime load: one skin, two joints, two bones, skinned technique, rest
  bone matrices cancel the bind pose, mesh node offset is ignored.
- Joint translation and rotation update `WorldTransforms`, bone matrices, blended
  skin vertices and `ModelBounds`.
- Document joint edit reaches runtime through `UpdateDocumentNode`.
- `Bend` clip drives the joint and skinning at t=0.5 and returns to rest at t=1.
- Skinned picking uses skinned positions and actor world, and a posed joint moves the
  hit area.

Tests: 101 passed, 0 failed, 0 known gaps. `baseline-counts.txt` includes `RigSkinTest.glb`.

## Phase 0 result

`MonoGame.Motils.Gltf.Tests` is a plain console runner with no packages. Run it with:

```
dotnet run --project MonoGame.Motils.Gltf.Tests -c Release
```

`baseline-counts.txt` holds the load summary of every shipped model. Regenerate it
only when a model file changes on purpose:
`dotnet run --project MonoGame.Motils.Gltf.Tests -c Release -- --record`.

Known gaps found at baseline (all fixed in Phase 2; tests moved into normal runs):

- An unedited save does not keep the original JSON text or binary chunk. `GlbWriter`
  serialises the typed DTOs, so untouched values can change text and layout.
- An unknown root extension is lost on save. `JsonGLTFRootExtensions` has fields for
  only the known extensions and no `[JsonExtensionData]`.
- A new `GltfModel` with no `Root` cannot be saved. `GlbWriter` throws
  `InvalidOperationException`.
