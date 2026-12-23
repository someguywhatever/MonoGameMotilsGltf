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

## Phase 0 result

`MonoGame.Motils.Gltf.Tests` is a plain console runner with no packages. Run it with:

```
dotnet run --project MonoGame.Motils.Gltf.Tests -c Release
```

`baseline-counts.txt` holds the load summary of every shipped model. Regenerate it
only when a model file changes on purpose:
`dotnet run --project MonoGame.Motils.Gltf.Tests -c Release -- --record`.

Known gaps found at baseline:

- An unedited save does not keep the original JSON text or binary chunk. `GlbWriter`
  serialises the typed DTOs, so untouched values can change text and layout.
- An unknown root extension is lost on save. `JsonGLTFRootExtensions` has fields for
  only the known extensions and no `[JsonExtensionData]`.
- A new `GltfModel` with no `Root` cannot be saved. `GlbWriter` throws
  `InvalidOperationException`.
