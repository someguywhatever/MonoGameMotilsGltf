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
13. Any mouse or keyboard input the AI sends must use a fake (virtual) mouse and
    keyboard. It must not use the user's real mouse or keyboard, so it does not
    interfere with the user.
14. Runtime camera classes do not bind keyboard keys. Each app owns its key map and
    calls camera actions (`Move`, `Look`, `Orbit`, `Zoom`, `ToggleProjection`). An app
    that does not call the optional mouse input method gets no input handling.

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

## Editing foundation result (Phase 1 of the workshop plan)

Validation and save safety:

- `GltfDocument.Validate()` now checks the references that matter: material texture
  links, texture image and sampler links, image and texture indices, skin joints,
  inverse bind matrix count, skeleton root, animation channel and pointer targets and
  material variant mappings. Errors block save; warnings do not.
- `ToGlbBytes()` and `Save(stream)` validate first. `EnsureValidForSave()` throws
  `GltfValidationException` with the issue list.
- `SaveGlb(path)` validates, builds the full GLB, writes a temporary file next to the
  destination and replaces the destination with it. A failed save leaves the old file
  untouched and leaves no temp file.
- `SaveGltf(path)` does the same for a `.gltf` document: it writes the JSON file and the
  sidecar buffer file. Buffer 0 keeps its source form: a relative URI writes the buffer
  file relative to the `.gltf` folder, and a data URI stays embedded. An unedited save
  returns the original `.gltf` bytes exactly. `ToGlbBytes()` and `Save(stream)` convert
  a `.gltf` document to GLB with buffer 0 embedded.

Persistent identity:

- `EditId` on nodes, meshes, primitives, materials, textures, images, animations, skins
  and lights survives save and reload. It is stored in root extras under
  `MonoGame.Motils.Gltf` -> `editIds` with the next free number.
- EditIds are document-scoped and are not glTF array indices. Duplicates get new
  identities, reorder keeps them, removal drops them and they are never reused.
- An unedited document still saves to its original bytes. A document loaded from a
  file without identity metadata gets identities in memory; the map is written on the
  first save that changes content.

Duplication and deletion policies:

- `DuplicateNode(nodeId, independentMesh, name)` copies the whole child hierarchy and
  inserts the copy directly after the source. The copy shares meshes, materials,
  textures and skins by default; morph weights, instance transforms, transform and
  visibility are independent. `independentMesh = true` gives each copied node with a
  mesh its own mesh copy. Animation channels are not copied; copy them explicitly.
- `DuplicateMesh` copies geometry and morph arrays and shares materials.
- `DuplicateMaterial` copies every material value and texture reference.
- `DuplicateAnimation` copies every channel and key and adds a new clip.
- Existing deletion rules stay strict: `RemoveMaterial` and `RemoveTexture` reject a
  used item and report the user count. `RemoveNode` rejects skin joints and skeleton
  roots and disables channels that target the removed node. `RemoveMesh` and
  `RemovePrimitive` reject used items.

Reordering:

- `ReorderNodes`, `ReorderPrimitives`, `ReorderMaterials`, `ReorderTextures` and
  `ReorderAnimations` validate the order as a full permutation.
- Node reorder remaps parent/child links, scene roots, skin joints and skeleton root,
  animation channel targets and node pointers. Material reorder remaps primitive
  assignments, variant mappings and material animation pointers. Texture reorder
  remaps material texture references.
- Save reloads reordered nodes, primitives, materials, textures and clips with
  identical bytes. Node child order is now read from the source JSON children array,
  and scene root indices are rewritten when a node index changes.

Runtime update/reload contract:

- `GLTFLoader.Load(GltfDocument)` and `LoadCpu(GltfDocument)` bind a `RuntimeModel` to
  the document. `RuntimeModel.CheckDocumentSync(document)` returns a result with
  `NeedsReload`, `CanUpdateInPlace` and `ReloadReasons`.
- In place: node transform, visibility, name and morph weights; primitive geometry;
  material values and texture references; image bytes; animation clip list edits.
  Use `UpdateDocumentNode`, `UpdatePrimitive`, `UpdateMaterial` / `UpdateAllMaterials`,
  `UpdateImage`, `UpdateAnimations`.
- Reload required: node add/remove/reorder/reparent, node mesh or skin link change,
  scene root change, mesh or primitive add/remove/reorder, primitive material
  assignment change, material/texture/image/skin/light list change, skin definition
  change.

Checked by 8 new CPU tests (validation, save safety, identity, node/content
duplication, node reorder, list reorders, Runtime sync contract).
Tests: 122 passed, 0 failed, 0 known gaps.

## Geometry foundation result (Phase 2 of the workshop plan)

Geometry edit and save-back:

- `GltfDocument.SetPrimitiveGeometry(primitiveId, vertices, indices, morphTargets)`
  checks the relationships first (triangle list, index range, morph target lengths)
  and adopts the arrays, so the Runtime vertex cache sees fresh data. Null morph
  targets clear the morph list. Attribute flags on the primitive are kept as set.
- Edited primitive save now writes `TANGENT` (VEC4: xyz plus handedness ±1 from
  normal x tangent against bitangent) when `HasDeclaredTangents` is set.
- Attributes that the document does not model (for example `_CUSTOM`) stay on the
  edited primitive and its morph targets. They keep pointing at their original
  accessor. The original accessor and buffer bytes stay in the file unless
  compaction removes them, and compaction keeps every accessor still referenced.

Primitive creation:

- `MergePrimitives(primitiveIds, materialIndex = -1, name = null)` builds one new
  primitive in a new, unattached mesh and returns the mesh id. Vertices, indices and
  morph targets are combined; the flags are the union of the source flags. Source
  primitives stay intact. Morph target counts must match. Materials are shared only
  when every source uses the same material or `materialIndex` is given; mixed
  materials without an override throw. The merged primitive gets new identities and
  starts with an empty variant mapping list.
- `SplitPrimitive(primitiveId, triangleIndices, materialIndex = null)` moves the
  selected triangles to a new primitive in the same mesh. Both sides get compacted
  vertices and morph targets and the source flags. The new primitive keeps the source
  material unless `materialIndex` is given (`-1` clears it). Empty, full, duplicate
  and out-of-range triangle selections are rejected. The mesh edit is shared by
  every node that uses the mesh.
- `GltfGeometryEdit.ExtractTriangles` is the shared helper for triangle selection
  and vertex/morph compaction.

BIN compaction:

- Compaction is explicit: `SaveGlb(path, compact: true)`, `Save(stream, compact: true)`
  and `ToGlbBytes(compact: true)`. Default saves stay lossless and append-only, and
  the original-byte promise for unedited documents stays on default saves only.
- A compact save keeps only used accessors and bufferViews (from meshes, skins,
  animations, `EXT_mesh_gpu_instancing` and images), repacks the BIN chunk, remaps
  every accessor and bufferView index, and removes unused arrays. An unedited
  document with `compact: true` still returns its original bytes.
- Compaction refuses sparse accessors, more than one buffer, bufferView extensions
  (`EXT_meshopt_compression`), primitive extensions
  (`KHR_draco_mesh_compression`) and those extension names in
  `extensionsUsed`/`extensionsRequired`, with a `NotSupportedException` that names
  the feature. Non-compact save still works for those documents.

Checked by 7 new CPU tests: geometry edit with all attributes plus save/reload and
rejected edits; TANGENT and custom attribute preservation; custom attribute through
compaction; merge rules with mixed material and override; split rules with morph and
attribute compaction; five repeated edit/save compact/reload rounds (size stays
bounded, non-compact keeps growing, skin and animations survive); sparse accessor
refusal with a clear error.
Tests: 129 passed, 0 failed, 0 known gaps. Full solution build: 0 warnings,
0 errors.

Known limits of the geometry foundation:

- The loader still does not read `TANGENT` values. It sets `HasDeclaredTangents` and
  computes tangents from normals and UVs. Saved tangent bytes are valid for other
  tools.
- Merge and split work on triangle lists only. They do not build variant mappings for
  the new/merged primitive.
- Split and merge do not edit node instances, morph weights or skin data; they change
  the shared mesh.
- Compaction supports one buffer without sparse accessors, Draco or meshopt.

## Runtime refinement result (Phase 3 of the workshop plan)

Playback controls and loop behavior:

- `RuntimeModel.LoopAnimation` (default true) controls the clip end. Looping wraps the
  runtime time into the clip and keeps playing, also after large frame steps.
  Non-looping stops playback at the clip end, clamps time to the duration and keeps
  the last pose.
- `SeekAnimation` follows the same rule: loop wraps the time, non-loop clamps it to
  [0, duration]. `ResumeAnimation` restarts a finished non-loop clip from 0 and keeps
  the time when paused mid-clip. `StopAnimation` still pauses and keeps the time.
- `Update` only advances when a clip is playing and at least one clip exists. Clips
  with zero duration stay at 0. `SelectAnimation`, `PlayAnimation`, `RewindAnimation`
  and the `GltfActor` playback path keep their existing behavior.

Resource ownership through updates and reloads:

- `RuntimeModel.ReleaseGpuResources` now drops queued updates first, so a release
  cannot be followed by a queued action that creates GPU buffers or textures.
- The loader's vertex conversion cache is now a weak table
  (`ConditionalWeakTable`). Models from one Core model still share converted arrays,
  and arrays replaced by geometry edits or document reloads can be collected when no
  runtime mesh uses them.
- `GLTFLoader.Load(GltfModel)` and `BuildModel` transfer the pooled image uses to the
  model first and call `ReleaseGpuResources` when a build or buffer upload fails, so
  a failed load does not leave texture or geometry uses in the pool.
- `RuntimeMesh.UploadBonePalette` replaces a disposed or resized palette texture and
  removes the old texture from `OwnedTextures`, so a release never counts it twice.
- `ApplyPendingUpdates` logs the released geometry buffer count, not the applied
  update count.
- Reload rule stays the same: structural edits need a reload. Release the old model
  or actor, then load the document again. In-place edits keep sibling models and
  their arrays intact.

Inspection improvements:

- `GltfInspection.BuildSelection(mesh, world, oneCopy, options)` highlights one
  runtime mesh copy chosen directly (for example from the hierarchy). The pick-hit
  overload uses it.
- `GltfInspectionReport.Bounds(model)` returns one line with min, max, size and
  center in model space, or `Bounds (empty)`.
- `GltfInspectionReport.Meshes` adds `docMesh` and `docPrimitive` ids when the mesh
  comes from a document.
- `GltfInspectionReport.Animation` adds the `loop` state to the current clip line.

Checked by 7 new CPU tests: loop wrap, non-loop stop and resume, playback controls and
actor path, release drops queued updates, geometry update keeps sibling arrays and
reload sharing, structural edit reload, inspection selection and reports.
Tests: 136 passed, 0 failed, 0 known gaps. Full solution build: 0 warnings,
0 errors.

Rendering regression proof: `ProofGame` has a new final stage (step 28) that loads
`RigSkinTest.glb`, checks loop wrap, non-loop stop, restart after the end, the pooled
resource count going back to 0 after release, and a structural reload snapshot
(`34_regression_rest.png` to `38_regression_reload.png`). Run on an AMD Radeon
Vega 8: DesktopGL, Vulkan and DX12 all finish with 0 failures and exit code 0. Loop
midpoint changed 107527 (OpenGL), 106111 (Vulkan) and 106169 (DX12) pixels; the
loop start, non-loop end (the `Lift` clip returns to rest at t = 1) and reloaded rest
frames match the rest frame with 0 pixels difference. The pool returns to 0 after
the release and after the reloaded release on all three backends.

Known limits of the runtime refinement:

- Loop mode is one setting for the whole model, not per clip. Blending between clips
  and animation events are not part of this phase.
- A reload still needs the caller to release the old model or actor and load again.
  There is no one-call `Reload` helper.
- Pending-update cleanup on release is CPU-tested only. GPU buffer and texture
  release during live updates and reloads is covered by the GPU proof run.
- Inspection still uses line layers and text reports; there is no text font pass.

Confirmed: `GltfDocument` light editing and save are covered under "Document completeness:
lights" below. `.gltf` save is supported through `SaveGltf`; see ".gltf save result".
`Core` geometry helpers still replace vertex arrays on edit so the Runtime vertex
conversion cache returns fresh arrays; in-place mutation of a shared vertex array can
return a stale converted array until the array is replaced.

## Document completeness: skins

- `GltfDocument.AddSkin(name, jointNodeIds, inverseBindMatrices, skeletonNodeId)`
  creates a skin from document node ids and returns its index. Without explicit
  matrices each joint gets an identity inverse bind matrix. Joint ids must exist and
  must not repeat; the skeleton node must exist.
- `SetSkinJoints(skinIndex, jointNodeIds)` replaces the joints. Bind matrices follow
  the same joint node when it is kept; new joints get an identity matrix.
  `SetSkinInverseBindMatrices(skinIndex, matrices)` replaces the matrices and requires
  one matrix per joint with finite values. `SetSkinSkeleton(skinIndex, skeletonNodeId)`
  sets or clears the skeleton root.
- `AssignSkin(nodeId, skinIndex)` binds a skin to a node, or clears it with -1.
  `RemoveSkin(skinIndex)` rejects a skin used by a node or an animation pointer and
  moves later skin links down one.
- Joint flags (`GltfNode.IsJoint`) are recomputed from the skin lists after every skin
  change, and every skin edit syncs the document view. Node reorder and non-joint
  node removal keep skin joint and skeleton indices current.
- `RuntimeModel.CheckDocumentSync` reports a reload when joints, inverse bind matrix
  values or the skeleton root change.
- `GltfSkin.SourceSkinIndex` records the source JSON position, or -1 for an added
  skin. Save rebuilds the `skins` array when skins are added, removed or edited.
  Untouched skins keep their source JSON and inverse bind accessor. Edited or added
  skins write their joints, skeleton, name and, when joints or matrices changed, one
  new MAT4 inverse bind accessor in the BIN chunk. Node index remapping of untouched
  skin JSON is also done by the skin save.
- Skins have persistent `EditId` entries like other document lists. The supported
  editing path for bind matrices is `SetSkinInverseBindMatrices`; a direct change to
  the `InverseBindMatrices` list is not marked dirty. `DuplicateSkin` copies a skin
  without assigning it to a node. `ReorderSkins` remaps node skin assignments and
  `KHR_animation_pointer` skin pointers.

Checked by 1 new CPU test on `RigSkinTest.glb`: adding a joint to the existing skin,
replacing bind matrices, changing the skeleton root, creating a second skin with a
new joint node, assigning it to a new node that shares the mesh, duplicate joint and
used-skin rejection, unused skin removal, and save/reload validation of every value,
joint flag, node skin link, runtime mesh view, clips, and byte-stable resave.
Tests: 138 passed, 0 failed, 0 known gaps.

A later focused test, `Document_SkinSave_UntouchedBindAccessors`, checks that an
untouched skin keeps its bind accessor, writes no new accessor or bufferView, leaves
the BIN chunk unchanged and resaves byte-identical after a node reorder, after a
non-joint node removal that shifts joint and skeleton indices, and after a source skin
removal where the remaining source skin moves down one slot. `Document_SkinAndLightIdentity_SurvivesSaveReloadAndRemoval`
checks that skin and light `EditId` values survive save and reload, that added objects
get new `EditId` values and that removed identities are absent and never reused. An
untouched document with an older identity map without skins or lights keeps its bytes.
`Document_SkinAndLightDuplicateReorder_SavesReloads` checks `DuplicateSkin`,
`ReorderSkins`, `DuplicateLight` and light `ReorderNodes`, including node remap,
duplicate checks, validation errors, identity and save/reload with byte-stable resave.
Tests: 142 passed, 0 failed, 0 known gaps.

## Document completeness: lights

- `GltfDocument.AddLight(name, type, nodeId, color, intensity, range, innerConeAngle,
  outerConeAngle)` creates a `KHR_lights_punctual` light on a document node and returns
  its index in `Model.Lights`. Invalid node ids, a node that already carries a light,
  non-finite values, negative intensity or range, a directional light with a non-zero
  range and spot cones outside `0 <= inner <= outer <= PI/2` are rejected. A null or
  empty name gets `Light_{index}`.
- `SetLightNode(lightIndex, nodeId)` moves a light to a node that has no light.
  `RemoveLight(lightIndex)` drops the light, moves later lights down one index and
  rejects an animation pointer that names the removed or a later light. Adding and
  removing a light recompute `Model.LightExposure`.
- Light values (`Name`, `Type`, `Color`, `Intensity`, `Range`, `InnerConeAngle`,
  `OuterConeAngle`) are edited directly on the `GltfLight`, like materials. Save
  compares them with the source JSON and rewrites only changed lights.
- Save writes the light table under root `extensions.KHR_lights_punctual.lights` and the
  node link under the node's `extensions.KHR_lights_punctual.light`. Untouched lights
  keep their source JSON and table slot; source table entries that no node used stay in
  place, and two nodes that share one source light share its slot until one is edited.
  Edited or added lights write a new table entry; removed lights drop their entry and
  later node links shift with the table. `KHR_lights_punctual` is added to
  `extensionsUsed` when the save writes a light link or table entry.
- Node reorder and non-light node removal keep `GltfLight.NodeIndex` current. Removing a
  node that carries a light is rejected (`RemoveNode`); remove its light first.
- `GltfDocument.Validate` reports a light with a bad node index, two lights on one node,
  non-finite values, a negative intensity or range and an invalid spot cone. A spot
  cone outside the domain and a broken node link block a save.
- `RuntimeModel.CheckDocumentSync` reports a reload when the light list, a light value
  or a light's node link changes.
- Lights have persistent `EditId` entries like other document lists. `DuplicateLight`
  copies a light onto a free target node. Light list order follows node order after
  reload, so there is no `ReorderLights`; `ReorderNodes` remaps light node links and
  the light identity map is stored in node order, so each light keeps its `EditId`.

Checked by 1 new CPU test on `ShowcaseDemo03.glb`: direct edits of loaded lights,
changing a point light to spot, creating a new spot light on a new node, duplicate-node
and invalid-cone rejection, removing a middle light, node reorder keeping light links,
broken node link validation blocking save, and save/reload validation of every light
value, node link, removed light, and byte-stable resave. The Runtime sync contract test
covers light value and light node link changes.
Tests: 139 passed, 0 failed, 0 known gaps.

## Document completeness: image removal

- `GltfDocument.RemoveImage(imageIndex)` removes an unused image. It rejects an
  image used by a texture and reports the user count. Later image indices move down
  one, texture source references to later images shift down, and image identities
  stay on their images.
- Save rebuilds the `images` array from the document list when an image is removed,
  added or edited. Untouched images keep their source JSON and bytes. A default save
  keeps the old bytes in the BIN; a compact save drops unreferenced image bytes.
- `GltfImage.SourceImageIndex` records the source JSON position, like materials and
  textures. Added images keep -1.

Checked by 1 new CPU test: used and unknown image rejection, index and texture source
shifts, save/reload with edited and added images, untouched bytes, byte-stable
resave, and compact save dropping old image bytes.
Tests: 137 passed, 0 failed, 0 known gaps.

## .gltf save result

- `GltfDocument.SaveGltf(path, compact)` saves a `.gltf` document losslessly. The JSON
  keeps the source buffer URI: a relative file URI writes the buffer file relative to
  the `.gltf` folder, and a data URI stays embedded. A document with no buffer and
  binary data gets a sidecar `<name>.bin` file.
- An unedited document writes its original `.gltf` bytes exactly and leaves the
  sidecar buffer file untouched when it stays in the same folder. Edited saves keep
  the original buffer bytes and append rebuilt data, like the GLB path. Compact works
  the same way and refuses multi-buffer files.
- Buffer URIs that are absolute or use a scheme other than `data:` are rejected with
  `NotSupportedException`. Other buffers stay in the JSON untouched.
- `ToGlbBytes()`, `SaveGlb(path)` and `Save(stream)` on a `.gltf` document convert it
  to GLB with buffer 0 embedded.
- Checked by 1 new CPU test `DocumentSave_Gltf_LosslessAndEdited_Reload`: a `.gltf`
  file with a relative sidecar buffer made from `ShowcaseDemo03.glb`; an unedited save
  keeps both files byte-identical, an edited geometry and material save appends to the
  buffer, keeps the URI and byte length, reloads every value and identity, and resaves
  byte-stable.
- Checked by 1 new CPU test `DocumentSave_Gltf_GlbRoundTrip_ReloadsGeometryAndMaterials`:
  `ShowcaseDemo03.glb` converts to a `.gltf` with a sidecar buffer, then back to a
  GLB. Reload checks the model and loader counts, and every mesh vertex count,
  index list, position, normal and UV, plus every material value and texture
  reference.
Tests: 144 passed, 0 failed, 0 known gaps.

## Follow-up foundation fixes result

These close the known limits listed in Phase 5, 6 and 7 at the end of the first redesign.

- Loader tangents: `ReadVertices` now reads `TANGENT` (VEC4: xyz plus handedness).
  A valid declared tangent is used as authored and the bitangent is
  `cross(normal, tangent) * sign(w)`. A missing, zero or unreadable tangent still uses
  the old normal/UV fallback. Core tangents from `RecalculateTangents` and edited
  saves now survive a reload as values.
- `GltfGeometryEdit.RecalculateNormals` now rewrites morph target normal deltas when
  the target has both position and normal arrays. For each target it computes
  area-weighted normals on base position + position delta and stores
  `morphedNormal - newBaseNormal`. With weight 1 the morph normal equals the computed
  morphed normal again.
- Cubic tangents for pointer channels are stored, sampled and saved instead of zeros:
  `GltfAnimationChannel.InScalarTangents`, `OutScalarTangents`, `InUvTangents` and
  `OutUvTangents`. The loader fills them from the CUBICSPLINE slots, `Sample` uses
  Hermite interpolation for scalar and UV channels, `GltfAnimationEdit` aligns them on
  insert/remove/sort, and `SetScalarTangents` / `SetUvTangents` set key tangents.
  `BuildPointerOutput` writes the stored tangents.
- Animation runtime extras (not glTF data, not saved):
  - `RuntimeAnimation.LoopMode` (`AnimationLoopMode`: `Loop`, `Once`, `PingPong`)
    overrides the model-wide `RuntimeModel.LoopAnimation` per clip. Null keeps the
    model setting. PingPong reflects at both clip ends.
  - `RuntimeModel.CrossFadeAnimation(index, seconds)` blends from the previous clip's
    frozen pose to the new clip. `IsCrossFading` reports the blend. Matching entries
    interpolate: node translation/scale, rotation (slerp), morph weights, material
    colour, UV transform (scalar step uses weight, vector lerps), and visibility
    switches at half weight. Entries only in the new pose are used as is; entries only
    in the old pose are dropped for the blend.
  - `RuntimeAnimation.AddEvent(name, time, userData)`, `RemoveEvent`, `ClearEvents` and
    `RuntimeModel.AnimationEvent` (fires `Action<RuntimeAnimation, RuntimeAnimationEvent>`)
    raise timed markers as playback moves forward past their time, including loop
    wraps (from previous to clip end, then 0 to new time). Events are not saved.
- Debug overlay text pass: `GltfDebugOverlay` has `Font` (SpriteFont), `AddText(world,
  text[, color])`, `TextCount`, `Clear` clears labels too, and `Draw` draws labels
  through a lazily created `SpriteBatch` centred on the projected world anchor. Labels
  behind the camera are skipped. `TryProjectText` is the CPU projection helper. The
  line pass and state save/restore stay unchanged. Still not visually verified in a
  GPU demo run.
- Picking acceleration: `GltfTriangleTree` is a bounding volume hierarchy over a
  mesh copy's triangles (leaf size 8, median split on the widest centroid axis).
  `RuntimeModel` caches world positions, bounds and tree per mesh copy in
  `RuntimeModel.Picking.cs`. Caches rebuild when the vertex/index arrays, copy world
  matrix, mesh `GeometryVersion` (morph apply) or `_worldVersion` (node world change)
  change. `RuntimeModel.PickTreeBuilds` is the tree build counter; `ClearPickCache`
  runs on mesh update, mesh removal and resource release. All existing picking tests
  pass unchanged; new comparison against brute force on a 128-triangle grid matches
  triangle and distance and verifies cache reuse and rebuild on transform and morph.

Covered by 8 new CPU tests: declared tangent load (with handedness), morph normal
recompute, cubic scalar and UV tangent sampling and save/reload, per-clip loop modes
(including ping-pong), crossfade pose blending, animation event firing across a loop,
overlay text projection and label data, and both BVH picking comparisons. Tests: 152
passed, 0 failed, 0 known gaps.

## Released texture draw guard result

No texture viewer demo exists in this workspace, so the close paths were checked in
the Runtime itself:

- `RuntimeModel.ReleaseGpuResources` now sets `IsGpuReleased = true` (public read-only)
  and `ReleaseTextures` clears every mesh material and bone palette texture reference
  (`RuntimeMesh.ClearReleasedTextureReferences`). A released model keeps no stale
  texture pointers.
- `GltfActor.Dispose` is idempotent, sets `IsDisposed`, releases the model resources,
  and `Update` / all `Draw` overloads return without work after disposal. This covers
  the actor close path and any direct draw after close.
- `GltfRenderer.CanDrawModel(model)` returns false for released models. `Draw`,
  `DrawPrepared`, `DrawMeshes`, `ApplyMaterialGlobals`, `RenderShadowMap` and actor
  list collection skip released models. `GltfRuntime.DrawActor` and `FlushUpdates`
  skip released models too. Actor removal and model switching already remove disposed
  actors from the runtime list; disposing the runtime also disposes the renderer.
- Texture binding is guarded: `GltfRenderer.IsTextureReady` checks `!IsDisposed`.
  `BindGroupMaterial` binds only ready textures, replaces a released base map with
  the default white texture, and turns the matching shader flags off when a map is
  missing or disposed. Environment radiance/diffuse maps, the transmission backdrop,
  shadow maps and diffuse-transmission flags use the same readiness check.
- Checked by 1 new CPU test `Refine_ResourceOwnership_ReleasedModelIsNotDrawn`: a
  loaded model is drawable, actor `Dispose` marks the actor and model released and
  blocks draw, repeated disposal stays released, direct `ReleaseGpuResources` also
  blocks draw, and a null texture is not ready. Tests: 153 passed, 0 failed,
  0 known gaps.

## Selection and pick detail result (first slice)

Advanced geometry/skinning expansion (extra UV sets, more than four bone weights,
morph tangents, non-triangle primitives) is deliberately off the task list. A model
that needs it can bring the topic back for a cost/benefit check.

Pick details:

- `GltfPickHit` now reports `MeshName`, `NodeName`, `NodeIndex`, `MaterialIndex`,
  `MaterialName`, `TechniqueName`, `IsSkinned`, `BoneCount`, `Bones`, `ActorName`,
  `HasTriangle`, `Barycentric`, `Uv`, `VertexIndexA/B/C` and the persistent document
  edit ids `DocumentNodeEditId`, `DocumentMeshEditId`, `DocumentPrimitiveEditId`.
  A bounds-only hit leaves the triangle fields zero/-1 and still reports mesh, node,
  material and bones.
- Exact hits fill barycentric weights (X = vertex A, Y = vertex B, Z = vertex C),
  interpolated UV0 from the first UV set, and the three triangle vertex indices.
- `GltfNode` and `GltfMesh` carry the document node/mesh/primitive EditIds into
  `RuntimeNode` and `RuntimeMesh`, so a selection can find the same objects after a
  reload.

Selection helper (`GltfSelection.cs`):

- `GltfSelectionTarget` names a whole actor/model, a node, a mesh copy or one
  triangle. Factories: `FromActor`, `FromModel`, `FromHitActor`, `FromNode`,
  `FromMesh`, `FromHit(hit[, triangle])`. `MatchesHit(hit)` tests membership.
- `GltfSelection` stores an ordered target list and a separate `Active` target.
  `Select`, `Add`, `Remove`, `Toggle`, `SetActive`, `Clear`, `Contains`,
  `IsSelected(hit)`, `Invert(candidates)` and `Remap(oldActor, newActor)` exist.
  `SetActive` adds an unselected target. Removing the active target moves active to
  the last remaining target or null. `Remap` uses EditIds to map targets onto a
  reloaded actor and drops targets that cannot be resolved. Selection state and
  input behavior stay in the application.
- Element targets: `GltfSelectionTarget.FromVertex`, `FromEdge`, `FromHitVertex`
  and `FromHitEdge` select one vertex, one edge, or one face triangle of a mesh
  copy. `GltfPickHit.NearestVertexIndex` reports the nearest corner of a hit
  triangle. Edge endpoints are stored low to high. `MatchesHit` checks that the
  vertex or both edge endpoints are on the hit triangle. Remap keeps element
  indices.
- Validation: `GltfSelectionTarget.IsValid` checks live model references, mesh
  copy, vertex, edge (it must exist in a triangle) and triangle indices.
  `GltfSelection.Prune()` removes invalid targets and moves the active target when
  needed. Remap drops remapped targets that are not valid.
- Region selection: `GltfPicker.PickRegion` tests a screen rectangle with a view,
  projection and viewport, or with the runtime default camera. `GltfRegionMode.Mesh`
  returns a mesh copy target when its projected vertex bounds overlap the
  rectangle. `GltfRegionMode.Vertex` returns one vertex target for each vertex
  inside the rectangle. `GltfRegionOptions` has `IncludeHidden`, `ActorFilter` and
  `TargetFilter`. Results keep actor, mesh, copy and vertex order. The helper returns
  targets only; it does not change a selection. `GltfSelection.AddRange` adds a
  batch of targets and skips duplicates.
- Lasso selection: `GltfPicker.PickLasso` takes a screen-space polygon with at least
  three points, using the runtime default camera or a view, projection and viewport,
  against an actor list or one actor. It uses the same `GltfRegionOptions` as
  `PickRegion`. `GltfRegionMode.Mesh` selects a mesh copy when the polygon overlaps its
  projected vertex bounds. `GltfRegionMode.Vertex` selects each vertex inside the
  polygon. Points on a polygon edge count as inside. A concave lasso excludes meshes
  in its notch. Fewer than three points returns no targets.
- Brush selection: `GltfPicker.PickBrush` takes a screen center and radius, using the
  runtime default camera or a view, projection and viewport, against an actor list or
  one actor. It uses the same `GltfRegionOptions` as `PickRegion`. `GltfRegionMode.Mesh`
  selects a mesh copy when the circle overlaps its projected vertex bounds.
  `GltfRegionMode.Vertex` selects each vertex inside the circle. Points on the circle
  count as inside. A radius of zero or less returns no targets. Paint selection is an
  app loop: call `PickBrush` as the brush moves and pass the results to
  `GltfSelection.AddRange`.
- Selection locks: `GltfSelection.Lock` stores a lock per target; locking adds an
  unselected target first. `Unlock`, `IsLocked`, `ClearLocks`, `LockedTargets` and
  `LockedCount` read or change locks. A locked target stays selected through `Remove`,
  `Clear`, `Toggle` and `Invert`. `Select` clears the selection and all locks. `Prune`
  removes an invalid locked target and its lock. `Remap` moves a lock to the resolved
  target and drops it when the target cannot be resolved.
- Grouped element query: `GltfSelection.GetGroups()` groups selected mesh and element
  targets by mesh copy in first-seen order. Each `GltfSelectionGroup` names the actor,
  model, mesh and copy, sets `WholeMesh` when a mesh, hit, node or actor target covers
  the copy, and lists sorted unique `Vertices`, `Edges` and `Triangles` (plus
  `ElementCount`). `GltfSelectionEdge` stores its endpoints low to high. Invalid
  targets and targets with no mesh are skipped.
- Selection bounds: `GltfInspection.TryGetSelectionBounds` takes one target or a
  whole selection and returns world-space axis-aligned bounds. Element targets use
  their vertex, edge or triangle points. Mesh targets use one copy or every copy.
  Node targets use their meshes, or the node origin when they have no mesh. Actor
  and model targets use all model meshes. Invalid targets return false or are skipped
  in a selection union.
- Highlight helpers: `GltfInspection.BuildSelection(GltfSelectionTarget)` draws
  actor/model bounds, node meshes, mesh bounds plus wireframe, a vertex cross, an
  edge line, or a three-edge triangle outline. `BuildSelection(GltfSelection)`
  combines every target. `GltfDebugOverlay.Add(selection)` and `Add(target)` queue
  those lines. `GltfInspectionOptions.SelectionPointSize` sets the vertex cross
  size.
- Core hierarchy queries: `GltfDocument.GetChildren`, `GetAncestors`,
  `GetDescendants`, `GetSubtree` and `GetSiblings`. Unknown ids throw
  `ArgumentException`.
- Grow and shrink: `GltfSelection.Grow` widens element targets by one connected step
  per mesh copy (a vertex adds the vertices that share a triangle edge, an edge adds
  the edges that share an endpoint, a triangle adds the triangles that share an edge).
  `GltfSelection.Shrink` removes one boundary step per mesh copy. Whole-mesh, node,
  actor and model targets do not change. Shrink keeps locked targets. Both return the
  number of added or removed targets.
- Hierarchy targets: `GltfSelection.AddSubtree(actor, node)` adds a node target for the
  node and every node below it in pre-order. `GltfSelection.AddChildren(actor, node)`
  adds the direct children. Both return the number added and skip targets already
  selected.
- Spatial and property selection: `GltfPicker.PickBox` selects mesh copies whose world
  bounds overlap a world box, or vertices inside the box in `GltfRegionMode.Vertex`.
  `GltfPicker.PickWhere` selects targets that pass a filter on target properties (for
  example mesh name, material or technique). Both use `GltfRegionOptions`
  (`IncludeHidden`, `ActorFilter`, `TargetFilter`) and have list and single-actor
  overloads.

Pick helpers:

- `GltfPickCycle` moves through overlapping hits under one cursor position. The app
  passes the `PickAll` list to the constructor or `Reset`. `Next` starts at the first
  hit and wraps around; `Previous` starts at the last hit and wraps around.
  `Current` and `Index` report the position, which is null and -1 before the first
  move and after `Reset` or `Clear`. `Reset` copies the hits and skips null entries.
- `GltfPickOptions.HitFilter` is a per-hit filter. `Pick` keeps testing other
  candidates when the nearest hit is rejected. `PickAll` returns every hit under a
  ray or screen pixel, sorted nearest first. PickAll overloads cover runtime, actor
  list, actor, model and placed model. Bounds-only PickAll returns one box hit per
  mesh copy. `GltfTriangleTree` has an internal all-hit traversal for this.

Checked by 19 new CPU tests: pick details on the skinned rig (names, material, bones,
EditIds, barycentric sum, UV interpolation, bounds hit), selection state and active
target rules, pick identity across actor/node/mesh/triangle/copy levels, PickAll
ordering and hit filtering, hit cycling with wrap, reset and clear, vertex/edge/face targets, matching, highlights and
remap, target validation and pruning including remap after a topology change,
region marquee selection for meshes and vertices with filters, lasso selection for
  meshes and vertices including edge points, a concave notch and filters, brush
  selection for meshes and vertices with radius, edge point, paint-add and filter
    checks, selection bounds for targets, copies, elements and unions, selection locks, remap across a reload and dropping
  unresolved targets, multi-target highlights and triangle outline, grouped element
  queries, document hierarchy queries, vertex, edge and triangle grow and shrink with
  locks and whole-mesh targets, hierarchy subtree and children targets, and box and
  property selection.
Tests: 172 passed, 0 failed, 0 known gaps.

Limits of the first slice:

- Paint selection is a brush helper plus `AddRange`; the brush radius and stroke state
  are not stored.
  Region selection uses a rectangle, a lasso polygon or a brush circle only. Mesh region hit tests use
  projected vertex bounds, not exact projected triangle edges; points behind the
  camera are skipped. Selection bounds are axis-aligned only; there is no oriented
  box or stored pivot.
- Vertex, edge and triangle targets use mesh element indices. `IsValid` and
  `Prune` catch targets whose indices no longer exist. Indices that still exist but
  point at different geometry after a reorder need an app-level check.   Grouped element lists come from `GltfSelection.GetGroups()`.
- Highlight lines and overlay text are GPU-checked by
  `MonoGame.Motils.Gltf.Demo.SelectionProof` (DesktopGL, RigSkinTest model): it draws
  mesh, vertex, edge, triangle, brush, lasso and region highlights plus overlay text
  with a runtime bitmap font, and saves snapshots `00_scene_clean.png` to
  `03_region_locks_text.png` and `selection.log`. It exits with code 1 when a check
  fails. The same demo sources build for Vulkan (`MonoGame.Motils.Gltf.Demo.SelectionProof.Vulkan`)
  and DX12 (`MonoGame.Motils.Gltf.Demo.SelectionProof.DX12`). On this machine the
  scripted proof and `--interactive-check` pass on DesktopGL, Vulkan and DX12
  (AMD Radeon Vega 8). The Vulkan log shows an empty adapter description.
- `Remap` maps actor and model targets to a new actor; it does not keep app-side
  history or undo. Hand-built models without EditIds use a mesh index/name fallback.
- `GltfPickCycle` only moves through the hits it is given. Cursor position, click
  history and skipping hits already selected stay in the app.
- The selection proof demo runs the scripted scene by default. `--interactive` starts
a live window with simple mouse controls: left click picks a mesh, Shift+left click
toggles a mesh, right button drag brushes mesh vertices, the mouse wheel changes the
brush radius, L locks or unlocks the active target, U unlocks all locked targets
at once and C clears the selection. Overlay text shows the selected mesh name, node
name, element counts, a (LOCKED) mark on locked mesh copies and a shared `locked N`
line above the selection when targets are locked. The camera does not move in live mode.
  `--interactive-check` runs the same live input handler with fake mouse and
keyboard states and checks pick, toggle, lock, unlock all, wheel, brush and clear
without real input.
- `Grow` and `Shrink` move one connected step per mesh copy. There is no loop, no
  n-ring count and no undo. `PickBox` and `PickWhere` read target properties only;
  they do not read the screen or change a selection.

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

- Edited primitive save now writes `TANGENT` when `HasDeclaredTangents` is set, so
  Core tangents from `RecalculateTangents` are no longer lost. The loader reads
  declared tangent values too (follow-up fix).
- `RecalculateNormals` now updates morph target normal deltas (follow-up fix).
- Edited or added clips use one sampler per channel (no sampler sharing).
- Cubicspline tangents for scalar and UV pointer channels are stored and written
  (follow-up fix); weights cubic keeps the existing loader slot order.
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

The GPU proof demo draws the overlay (`BasicEffect` lines) on OpenGL, Vulkan and DX12;
selection and full overlay snapshots are part of the GPU proof result below. A text
font pass was added in the follow-up fixes (`Font`, `AddText`, `Draw` text path) but
has not been visually checked in a demo run. Selected subsets of geometry still use the existing
`GltfRenderer.DrawPrepared`; the overlay adds highlights but no new render mode.

## Phase 5 result

Camera:

- `GltfDefaultCamera.ProjectionMode` adds orthographic view beside perspective. The
  orbit camera keeps the same framing height at the target for both modes.
  `Move(right, up, forward)` shifts the orbit target along the view axes and
  `ToggleProjection()` switches perspective/orthographic. `GetClipPlanes` exposes the
  near and far planes used by `GetProjection`. Runtime owns no key bindings.
- `GltfFreeCamera` adds a free-flying camera: position, yaw, pitch, perspective and
  orthographic modes, `Move(right, up, forward)`, `Look(dx, dy)`, `Zoom(wheel)`,
  `Frame(bounds, aspect)` and `ToggleProjection()`. Runtime owns no key bindings.
  An app maps its own keys and mouse buttons to these actions.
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

Covered by CPU-only tests (23 new): default camera perspective and orthographic
projection, world/screen round trips in both modes, behind-camera rejection, screen
ray equals camera forward, free camera move/look/clamp/frame/zoom, free camera `P`
projection toggle, default camera `Move` and `ToggleProjection`, quad
triangle hit, miss, bounds vs triangle, transformed (moved, rotated, scaled) actor,
instanced copies, nearest of two actors with one shared model, hidden skip and include,
actor filter, bounds-only, skinned path, and a screen pixel pick through the default
camera.

The GPU proof demo covers visual selection and live window input through a fake mouse
and keyboard (no real desktop input): orbit drag through `GltfRuntime.Update`, free
camera movement keys, perspective/orthographic `P` toggle, and mouse picking. The
ProofGame app owns the fake keyboard map and calls `GltfFreeCamera.Move` and
`ToggleProjection`; Runtime has no key bindings. The OpenGL, Vulkan and DX12 demo apps
use `GltfDefaultCamera` for orbit drag and wheel zoom, and own their key map for free
camera movement and the `P` projection toggle. A click picks the mesh under the cursor
with `GltfPicker`, logs the hit and draws a bounds and wireframe selection overlay.
Enter plays or pauses animations; Space moves the camera up.

Picking now uses a cached per-copy `GltfTriangleTree` (follow-up fix). Back faces are
still always hit.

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
release without a pool. The GPU proof demo checks real texture and buffer sharing and
release on the device on all three backends.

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
- `AddMesh(mesh)` and `RemoveMesh(mesh)`: AddMesh appends a runtime mesh; RemoveMesh
  removes it, renumbers later meshes and prunes GPU geometry buffers that no mesh uses.
- `MeshesForDocument(meshId, primitiveId, nodeId)`: finds runtime mesh instances by
  document id. `RuntimeMesh` now carries `DocumentNodeId`, `DocumentMeshId` and
  `DocumentPrimitiveId`.

The loader sets `Device`, `ConvertVertices` and `ReloadImage` hooks on every model it
builds. A hand-built `RuntimeModel` throws a clear error when a hook is missing.

Covered by CPU-only tests (no GraphicsDevice): queue order and drain, node copy,
material and image hook dispatch, geometry and morph array replacement, actor flush.
The GPU proof demo checks real buffer upload, texture decode and old-resource release on
the device on all three backends.

## Phase 2 result

`GltfDocument.Save.cs` adds the lossless GLB save: `SaveGlb(path)`, `Save(stream)`,
`ToGlbBytes()` and `CreateNew(name)`. `SetImageData` and `AddImage` take encoded PNG
or JPEG bytes from the caller; Core checks the magic bytes and mime only.
`GltfDocument.Materials.cs` adds `AddMaterial(name)`, `RemoveMaterial(index)`,
`AssignMaterial(primitiveId, materialIndex)`, `AddTexture(imageIndex, name, sampler)`
and `RemoveTexture(index)`. Removing a used material or texture is rejected. Later
materials, textures, primitive material indices and material texture references shift
down. Added entries keep `SourceMaterialIndex` / `SourceTextureIndex = -1` so the save
can reuse untouched source JSON by original position.

What the save does:

- No changes: returns the original file bytes exactly (all 15 models tested).
- Node transform, visibility, name, skin, children, morph weights: only the changed
  node object is rewritten. Untouched nodes keep their original JSON text. The BIN
  chunk is untouched.
- Material edit: only the changed material object is rewritten. Material texture
  references (core and extension maps) are compared and written when changed, removed
  when cleared, and keep `texCoord` and `KHR_texture_transform`. Added materials and
  textures are appended to their JSON arrays. Assigning a material to an unchanged
  primitive patches a clone of the source primitive JSON.
- Advanced material factors: edited extension factors are compared semantically and
  written to their extension objects: transmission, volume, volume scatter, clearcoat,
  sheen, iridescence, anisotropy, IOR, dispersion, specular, diffuse transmission and
  specular-glossiness. New extensions add their names to `extensionsUsed`. Unlit
  presence is also kept in sync. Untouched extensions keep their original JSON.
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
and visibility stay per node; `SetParent` keeps the node world position, orientation and
scale by default (`preserveWorldTransform = false` keeps the old local transform);
node removal moves children up and keeps their world transforms. The preserved local
matrix is written as TRS when it can be decomposed, otherwise it keeps the local matrix;
`MakeUniqueMesh` copies on request; node removal reparents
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
  `RigPanel` with a morph target, base color texture and normal map), renders the rest frame, edits `TipJoint` to local y=2 through
  `UpdateDocumentNode`, checks the tip bone matrix (`M42=1`), the posed skinned top
  vertex (`model y=3`), and that the posed mesh still hits the same ray as before
  (rest misses, posed hits triangle 2 at world `(0.2, 1.2, 0)`). It captures
  `06_skinned_pose.png`; the joint move changes 75615 (OpenGL), 75614 (Vulkan) and
  75613 (DX12) pixels on the skinned GPU mesh. Disposing the rig returns its pool to 0.
- Three independent instances: loads `RigSkinTest.glb` three times from one document;
  all three share one geometry buffer pair and one converted vertex array. Instance A
  stays at rest (top y=2), B plays `Bend` at t=0.25 (30 degrees, top `(-0.067, 2.116)`),
  C plays `Lift` at t=0.5 (top y=3), and all three have different transforms. Captures
  `07_three_instances.png`.
- Skinned overlay and removal: skeleton, joint, bounds and origin layers on all three
  instances build 102 lines and capture `08_skinned_overlay.png`; pixel difference 5995
  (OpenGL), 5995 (Vulkan) and 6042 (DX12). Removing middle instance B keeps the shared
  geometry buffer alive and leaves A and C in their rest and lifted poses. Captures
  `09_after_remove_instance.png`; pixel difference 33050 (OpenGL), 33012 (Vulkan) and
  33011 (DX12). Disposing the two remaining instances returns pool geometry to 0.
- Material PBR edit: loads a fresh `RigSkinTest.glb` and checks the material starts on
  `SkinnedColorBaseMetalRoughEmissiveNormalMap` with base color and normal textures.
  `UpdateMaterial` applies base color `(1, 0.35, 0.05)`, metallic 0.25 and roughness 0.35;
  captures `10_material_edit.png`; pixel difference 31674 on all three backends.
- Alpha modes: setting `MASK` with cutoff 0.5 and alpha 0.35 discards the panel and
  captures `11_alpha_mask.png` (pixel difference 31674); setting `BLEND` with alpha 0.40
  draws it translucent and captures `12_alpha_blend.png` (pixel difference 32867 OpenGL,
  32862 Vulkan and 32862 DX12). `UpdateMaterial` copies both modes to the runtime mesh.
- Normal map technique: removing `NormalTexture` selects
  `SkinnedColorBaseNormEmissive` and captures `13_normalmap_removed.png` (pixel difference
  19297 OpenGL, 19988 Vulkan, 20104 DX12); restoring it selects
  `SkinnedColorBaseMetalRoughEmissiveNormalMap` again and captures the fresh baseline
  `13b_normalmap_restored.png`.
- Texture replacement: `SetImageData` and `RuntimeModel.UpdateImage` replace the base
  color image with the fixture's normal map bytes, swap the runtime base color texture
  and capture `14_texture_replace.png`. The comparison uses the fresh restored-normal
  frame `13b_normalmap_restored.png`, not the earlier no-normal frame; pixel difference
  31664 OpenGL, 31652 Vulkan, 31653 DX12. Disposing the material actor returns textures
  and geometry to 0.
- Camera modes: the same rig draws with perspective (`15_camera_perspective.png`),
  orthographic at height 3.4 (`16_camera_orthographic.png`; pixel difference 210735
  OpenGL, 229136 Vulkan, 235605 DX12) and a moved free camera
  `(2.664,1.738,5.966)->(1.568,1.938,6.455)` with yaw 0.780 and pitch 0.320
  (  `17_camera_moved.png`; pixel difference 246571 OpenGL, 250580 Vulkan, 300246 DX12).
  Disposing the camera actor returns pool resources to 0.
- Skinned geometry edit: `TransformPrimitive` scales the `RigPanel` primitive to 1.6 on X;
  first vertex moves `(-0.5,0,0)->(-0.8,0,0)`, bounds width `1.0->1.6`,
  `UpdatePrimitive` replaces the runtime arrays and the mesh keeps two bones and the
  skinned path. Captures `18_skinned_geometry_edit.png`; pixel difference 73668 OpenGL,
  72190 Vulkan, 72223 DX12.
- Morphed geometry edit: a node with morph weight 1 starts with top vertex
  `(0.5, 2.0, 0.4)`; `TransformPrimitive` scales Y by 0.7 and `UpdatePrimitive` keeps
  morph weight 1, the single morph target and top vertex `(0.5, 1.4, 0.4)`; bounds height
  `2.0->1.4`. Captures `19_morphed_geometry_edit.png`; pixel difference 86754 OpenGL,
  85912 Vulkan, 85928 DX12.
- Add and remove mesh: adds a runtime node and a yellow `ProofAddedQuad` mesh with the
  `VertexColorDraw` technique through `RuntimeModel.AddMesh` and `EnsureGeometryBuffers`;
  pool geometry goes `1->2`. Captures `20_added_mesh.png`; pixel difference 70152 OpenGL,
  69971 Vulkan, 69966 DX12. `RemoveMesh` removes it, renumbers meshes, drops pool
  geometry `2->1` and clears its GPU buffers; captures `21_removed_mesh.png`; pixel
  difference returns to 0 against the baseline frame. Disposing the actor returns the
  pool to 0.
- Repeated updates: 8 rounds of geometry scale (1.015 X), material base color and base
  image swap (original and normal map bytes) keep pool geometry at 1 (max 1), pool
  textures at most 2 (max 2), `GeometryBufferCount` at 1 and `PruneGeometryBuffers()=0`.
  Captures `22_repeated_updates.png`; pixel difference 41857 OpenGL, 41850 Vulkan,
  41847 DX12. A timing observation compares 8 partial updates with 4 full document
  reloads; it is logged only and varies by run and backend (OpenGL 11 vs 3 ms, Vulkan
  2 vs 4 ms, DX12 2 vs 6 ms on the recorded runs). Disposing the actor returns the pool
  to 0.
- Added image, texture and material: adds a new image from the fixture base color
  image, a texture pointing at it, and a material `ProofAddedMaterial` with an orange
  base color factor and no normal map. Assigns it to the `RigPanel` primitive, saves
  `23_added_material_roundtrip.glb` and reloads it. Reloaded counts are images `2->3`,
  textures `2->3`, materials `1->2`; the image bytes, texture source, material factor,
  base color texture reference and primitive assignment survive. The runtime mesh uses
  material index 1, base color texture present, normal texture absent. Captures
  `23_added_material.png`; pixel difference 31674 on OpenGL, Vulkan and DX12. Disposing
  the actor returns the pool to 0.
- Advanced material regression: loads a fresh `ShowcaseDemo03` with 10 transmission, 11
  clearcoat, 1 sheen, 12 iridescence, 10 volume and 8 dispersion materials. Renames one
  node, saves `24_advanced_materials_roundtrip.glb`, and reloads it. The edited node,
  validation, feature counts, typed material values and texture references match. It
  captures `24_advanced_materials_before.png` and `25_advanced_materials_after_reload.png`;
  pixel difference is 0 on OpenGL, Vulkan and DX12. Disposing the actor returns the pool
  to 0.
- Live window input with a fake mouse and keyboard: uses `GltfRuntime.Update(GameTime,
  MouseState)` for orbit and a ProofGame-owned key map with supplied `KeyboardState`
  values that calls `GltfFreeCamera.Move` and `ToggleProjection`, so no real desktop
  input is sent and Runtime owns no key bindings. It checks a left-drag orbit (`yaw -0.8`,
  `pitch +0.4`; pixel difference 546910 OpenGL, 604759 Vulkan, 604333 DX12), all six
  free-camera keys W/S/A/D/Space/LeftControl plus a combined back/right/up move (pixel
  difference 395262 OpenGL, 395266 Vulkan, 395261 DX12), a fake `P` press switching to
  orthographic and back while a held `P` does not retoggle (333508 pixels differ OpenGL,
  356167 Vulkan, 372652 DX12; restored frame 0 pixels differ), and a fake mouse click
  picking `RigPanel` triangle 0 with a selection overlay (2737 pixels differ OpenGL and
  Vulkan, 2915 DX12). Removing the input actor returns the pool to 0. Snapshots are
  `26_input_orbit_before.png` through `33_input_mouse_pick.png`.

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
half and half, top row on joint 1), one morph target, base color and normal textures,
inverse bind matrices, and two clips: `Bend` rotates the tip joint 60 degrees around Z,
and `Lift` moves the tip joint up one unit. `GlbModelBuilder` now supports skin attributes, skins, transform nodes, skinned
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
- Three models from one Core model select different clips independently: standing,
  `Bend` at t=0.25 and `Lift` at t=0.5 keep separate joint poses and skinned tops;
  releasing the bent model leaves the other two intact.
- `GltfDocument.Copy` makes an independent document from current GLB bytes. The combined
  workflow test loads `RigSkinTest.glb`, makes two copies, edits geometry, adds a second
  node instance that shares the skinned mesh, moves a joint, changes material base color
  and alpha mode, and sets per-node morph weights in one copy. It saves that copy as a new
  GLB under the test temp folder, reloads and checks every edit, skin attributes, morph
target, both clips and both node instances. The original file, the original document and
  the second copy stay byte-identical and unchanged, and the edited copy saves
  byte-identical on reload.

Tests: 114 passed, 0 failed, 0 known gaps. `baseline-counts.txt` includes `RigSkinTest.glb`.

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
