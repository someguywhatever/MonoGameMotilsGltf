# MonoGame.Motils.Gltf.ModelLab

Workbench for the test and reference models of the MonoGame.Motils.Gltf packages. It
holds the generators that build the `.glb` files from code, and the files they write.
The Core and Runtime projects do not depend on this project, and it does not pack into
a NuGet package.

## Layout

| Path | Content |
| --- | --- |
| `GlbModelBuilder.cs` | Helper that writes a GLB from code: materials, embedded textures and samplers, meshes with morph targets, vertex colors and skin attributes, nodes with rotation, scale, parenting and GPU instancing, skins, animations, and punctual lights through `KHR_lights_punctual` |
| `MeshData.cs` | Vertex data and shape helpers: sphere, box, extruded bar, crystal, rounded bar, UV quad, cylinder and cone, torus, disc, pleated curtain, scalloped valance, merge |
| `BlockText.cs` | Shared block-letter mesh for the GLTF FOR MONOGAME marquee |
| `PngWriter.cs` | Small PNG writer and generated textures: proof-tile maps (checker, alpha mask, alpha blend, normal, metal/rough, occlusion, emissive), the stage starfield and the art-deco floor |
| `Generators/` | One file per model, plus `ProofWall.cs` for the proof tiles of `ShowcaseDemo.glb`. Each model file returns a built `GlbModelBuilder` |
| `Models/` | Output folder. Each file here comes from a generator in this project |

All files in `Models/` come from the generators in this project. Do not put third-party
models here, and do not put models here that you cannot ship with the packages. Only
`ShowcaseDemo03.glb` is packed into the `Motils.MonoGame.Gltf.Runtime` NuGet package.

## Use

```sh
# Build and write every model into Models/
dotnet run --project MonoGame.Motils.Gltf.ModelLab -c Release

# List generator names
dotnet run --project MonoGame.Motils.Gltf.ModelLab -c Release -- list

# Build one model
dotnet run --project MonoGame.Motils.Gltf.ModelLab -c Release -- ReferenceDemo

# Write to another folder
dotnet run --project MonoGame.Motils.Gltf.ModelLab -c Release -- ReferenceDemo --out C:/temp/models
```

After each write, the tool loads the file with `GltfLoader` and prints the mesh,
material and animation counts. A load failure gives exit code 1.

## Add a generator

1. Add `Generators/<Name>Generator.cs` with a `public static GlbModelBuilder Build()`.
2. Use `b.AddMaterial(...)`, `b.AddSphere(...)` and `b.AddBox(...)`. For a shape of
   your own, build `MeshData` with `MeshShapes` (`Sphere`, `Box`, `Bar`, `Crystal`,
   `RoundedBar`, `Quad`, `Merge`) and call `b.AddMesh(...)`. Add morph targets with the
   `morphDeltas` argument, starting weights with `defaultWeights`, and per-vertex colors
   with `vertexColors`. Add animation with `b.AddAnimation(...)`. Use `b.AddNode(...)`
   with `rotation` or `scale` for transformed nodes, and `b.AddInstancedNode(...)` for
   `EXT_mesh_gpu_instancing` copies.
3. For textures, make a PNG with `PngWriter`, embed it with `b.AddImage(...)`, declare a
   sampler with `b.AddSampler(...)`, wrap them with `b.AddTexture(...)`, and point the
   material texture slot at the texture index. For a glTF extension, call
   `b.UseExtension(...)` and put the result in the material or root extension slot. This
   also adds the name to `extensionsUsed`.
4. Add `("<Name>", <Name>Generator.Build)` to the `Generators` table in `Program.cs`.
5. Run the tool and check the new file in `Models/`.

## Current models

| Model | Shows |
| --- | --- |
| `ReferenceDemo.glb` | Metal, clear and frosted glass, matte ceramic, clearcoat, sheen, iridescence, skin, emissive and unlit materials, each on a plinth over a floor |
| `GlassPaneTest.glb` | Glass pane in a dark metal frame, with a bright emissive lamp and a point light behind the glass. Test model for the bloom bug (`MonoGame.Motils.Gltf.Demo.VulkanDebugging` draws it in a grid) |
| `CrystalCurtainTest.glb` | Pleated glass curtain, two spinning glass crystal prisms and a crystal cluster, with glowing lamps and six lights (one directional key and five colored point lights). Second bloom bug test model, for lights that are added or removed |
| `ShowcaseDemo.glb` | Stage with a tan semi-transparent metal backboard rimmed with iridescence, 74 small proof tiles around two side windows (left clear, right frosted panes), spinning crystals in front of the windows, clear and frosted glass spheres, a morph target blob with animated weights, PBR spheres and a large orange glass marquee: GLTF FOR MONOGAME |
| `ShowcaseDemo03.glb` | Crystal palace on the ShowcaseDemo02 theatre: a faceted sapphire back wall between four arched hall-of-mirrors panels with iridescent platinum frames, the starry porthole with a sunburst of ice shards, frosted crystal-silk curtains and valance, and ice-crystal columns with platinum caps. The center performer is a clear glass morphing star with a spinning aqua crystal heart inside and a platinum ring; the chorus is now gem spheres (diamond, amethyst, sapphire, emerald, citrine, rose quartz) in black top hats. A platinum microphone, spinning rose-quartz and aqua prisms, crystal clusters on the stage front, glass bubbles, icy sparkles and warm footlights fill the stage. Above the valance, crystal towers flank a clearer glass sign GLTF FOR MONOGAME and a crystal finial crowns the top. The mirror floor and wall use new generated textures (`PngWriter.CreateCrystalFloor` and `CreateCrystalWall`), and the arches, crystal clusters and crystal towers use the `MeshShapes.ArchPanel` and `CrystalCluster` builders. `ShowcaseLoop` animates the morph weights, glass star spin, heart spin, crystal spins and bobbing bubbles. Seven punctual lights wash the stage. |
| `RigSkinTest.glb` | Two-joint rig (`JointRoot`, `TipJoint`) with one skinned panel, vertex weights split across both joints, base color and normal textures, one morph target and two clips: `Bend` rotates the tip joint and `Lift` moves it up. Test fixture for skinning, materials, texture replacement, independent instances and skinned picking |
| `ShowcaseDemo02.glb` | Jewel-box theatre: crimson velvet curtains and a beaded scalloped valance, gold columns with lamps, a glowing starry porthole with a crescent moon and ringed planet, marquee bulbs and the orange glass sign GLTF FOR MONOGAME. On the art-deco lacquer floor: an amber morphing star with a gold Saturn ring, a vintage gold microphone, a chorus line of glossy spheres in top hats, spinning rose and aqua crystals, floating glass bubbles, instanced sparkles and glowing footlights. One `ShowcaseLoop` clip animates the morph weights, star spin, crystal spins and bobbing bubbles. Six punctual lights (a sun key and five colored point lights) wash the stage. |

ShowcaseDemo02 is generated by `Generators/ShowcaseDemo02Generator.cs`. Its shapes come from
the `MeshShapes` curtain and valance builders, and its textures are made by `PngWriter.CreateStarfield`
and `CreateStageFloor`. The instanced sets (porthole bulbs, marquee bulbs, valance beads, sparkles
and footlights) use `EXT_mesh_gpu_instancing`, so OpenGL draws each copy separately while Vulkan
and DX12 batch them.

The ShowcaseDemo proof wall has 74 dark tiles with a green tick on each. It repeats 24 tests in a
shuffled order, and each test changes or disappears in a viewer that lacks the feature: negative
scale, morph target (default weight 1), vertex colors, double-sided quad facing away, alpha mask,
alpha blend, GPU instancing, animated node rotation, base color texture, `KHR_texture_transform`,
repeat and clamp samplers, normal map, metal/rough map, occlusion map, emissive map, unlit,
clearcoat, sheen, iridescence, transmission, volume, dispersion, emissive strength and specular
tint. All textures are generated by `PngWriter` and embedded in the GLB. The backboard uses
alpha blend with a metallic amber material, the side windows use transmission with volume, and
the marquee uses orange transmission, volume, iridescence and emissive strength.
