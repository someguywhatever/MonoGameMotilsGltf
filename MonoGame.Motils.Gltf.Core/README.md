# Motils.MonoGame.Gltf.Core

The NuGet package ID is `Motils.MonoGame.Gltf.Core`. The assembly and namespace keep the
name `MonoGame.Motils.Gltf.Core`.

Core glTF 2.0 reader for `MonoGame.Motils.Gltf`. It reads `.glb` and `.gltf` files into
CPU scene data: meshes and vertices, materials, textures, images, samplers, nodes, skins,
animations and `KHR_lights_punctual` lights. It uses no MonoGame framework types and needs
no graphics device, so it also works in tools and tests.

Requires .NET 9. This project is not affiliated with the MonoGame Foundation.

## Install

Package page: [`Motils.MonoGame.Gltf.Core` 1.1.0 on nuget.org](https://www.nuget.org/packages/Motils.MonoGame.Gltf.Core).

```sh
dotnet add package Motils.MonoGame.Gltf.Core --version 1.1.0
```

Or add this item to your project file:

```xml
<PackageReference Include="Motils.MonoGame.Gltf.Core" Version="1.1.0" />
```

## Use

```csharp
using MonoGame.Motils.Gltf.Core;

var loader = new GltfLoader();
GltfModel model = loader.Load("SampleModels/ShowcaseDemo03.glb");
Console.WriteLine($"{model.Meshes.Count} meshes, {model.Materials.Count} materials, " +
                  $"{model.Animations.Count} animations");
```

`Load(string filePath)` reads a `.glb` or `.gltf` file by path.
`LoadGlb(byte[] fileData, string name = null, string basePath = null)` reads a GLB from
memory. After you change node transforms, call `model.UpdateWorldTransforms()` to update
the node world matrices.

## Data

`GltfModel` holds `Nodes`, `Meshes`, `Materials`, `Textures`, `Samplers`, `Images`,
`Skins`, `Animations`, `Lights`, `VariantNames`, `ExtensionsUsed`, `ExtensionsRequired`
and `RootNodeIndices`. It keeps the raw file buffers, so `GlbWriter.Save`,
`GlbWriter.Write` and `GlbWriter.ToBytes` can write the model back to a GLB.

The reader covers glTF 2.0 PBR metallic-roughness materials and the KHR material and
geometry extensions used by the sample models: clearcoat, sheen, iridescence,
transmission, volume, dispersion, diffuse transmission, emissive strength, specular and
specular-glossiness, texture transform, lights punctual, GPU instancing and material
variants.

`Log.Sink` receives loader log lines. Nothing is logged unless the host sets `Sink`.
`Log.Enabled` turns logging on or off.

## Related package

[`Motils.MonoGame.Gltf.Runtime`](https://www.nuget.org/packages/Motils.MonoGame.Gltf.Runtime)
builds on this library to load models into MonoGame GPU resources, play animations and
draw them with image-based lighting, shadows and bloom.

## License

MIT. See the LICENSE file in the repository.
