using System;
using System.Collections.Generic;
using System.IO;
using MonoGame.Motils.Gltf.Core;
using MonoGame.Motils.Gltf.ModelLab.Generators;

namespace MonoGame.Motils.Gltf.ModelLab
{
    // Command line entry point. Generates model files into the project's Models folder
    // and loads each result back through Core to prove the file is valid.
    internal static class Program
    {
        private static readonly (string Name, Func<GlbModelBuilder> Build)[] Generators =
        {
            ("ReferenceDemo", ReferenceDemoGenerator.Build),
            ("GlassPaneTest", GlassPaneTestGenerator.Build),
            ("CrystalCurtainTest", CrystalCurtainTestGenerator.Build),
            ("ShowcaseDemo", ShowcaseDemoGenerator.Build),
            ("ShowcaseDemo02", ShowcaseDemo02Generator.Build),
            ("ShowcaseDemo03", ShowcaseDemo03Generator.Build),
            ("RigSkinTest", RigSkinTestGenerator.Build)
        };

        private static int Main(string[] args)
        {
            string outFolder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Models"));
            var names = new List<string>();

            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--out" && i + 1 < args.Length)
                {
                    outFolder = Path.GetFullPath(args[++i]);
                }
                else
                {
                    names.Add(args[i]);
                }
            }

            if (names.Count == 0 || names.Count == 1 && string.Equals(names[0], "all", StringComparison.OrdinalIgnoreCase))
            {
                names.Clear();
                foreach (var generator in Generators) names.Add(generator.Name);
            }
            else if (names.Count == 1 && string.Equals(names[0], "list", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var generator in Generators) Console.WriteLine(generator.Name);
                return 0;
            }

            int failures = 0;
            foreach (string name in names)
            {
                Func<GlbModelBuilder> build = null;
                foreach (var generator in Generators)
                {
                    if (string.Equals(generator.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        build = generator.Build;
                        break;
                    }
                }

                if (build == null)
                {
                    Console.WriteLine($"Unknown model '{name}'. Use 'list' to see all names.");
                    failures++;
                    continue;
                }

                try
                {
                    string path = Path.Combine(outFolder, name + ".glb");
                    build().Save(path);

                    GltfModel model = new GltfLoader().Load(path);
                    var info = new FileInfo(path);
                    int morphTargets = 0;
                    foreach (GltfMesh mesh in model.Meshes) morphTargets += mesh.MorphTargets?.Count ?? 0;
                    var animationNames = new List<string>();
                    foreach (GltfAnimation animation in model.Animations)
                        animationNames.Add(animation.Name ?? "(unnamed)");
                    Console.WriteLine($"{name}.glb: {info.Length} bytes, {model.Meshes.Count} meshes, " +
                                      $"{morphTargets} morph targets, {model.Materials.Count} materials, " +
                                      $"{model.Animations.Count} animations [{string.Join(", ", animationNames)}]");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"{name}: FAILED - {ex.Message}");
                    failures++;
                }
            }

            return failures == 0 ? 0 : 1;
        }
    }
}
