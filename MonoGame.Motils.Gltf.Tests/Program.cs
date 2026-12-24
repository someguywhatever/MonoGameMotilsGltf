using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MonoGame.Motils.Gltf.Core;

namespace MonoGame.Motils.Gltf.Tests
{
    // Phase 0 baseline. Records how Core loads and saves today, before the redesign.
    // No library changes belong in this step. Known gaps are recorded, not fixed.
    internal static class Program
    {
        private const string BaselineFile = "baseline-counts.txt";
        private const string Showcase03 = "MonoGame.Motils.Gltf.ModelLab/Models/ShowcaseDemo03.glb";

        private static readonly string[] ModelDirs =
        {
            "MonoGame.Motils.Gltf.ModelLab/Models",
            "MonoGame.Motils.Gltf.Demo.Vulkan/SampleModels"
        };

        private static string _root;
        private static string _tempDir;
        private static string[] _models;
        private static readonly Dictionary<string, GltfModel> Cache = new Dictionary<string, GltfModel>();

        private static int Main(string[] args)
        {
            bool record = args.Contains("--record");
            _root = FindRepoRoot();
            _tempDir = Path.Combine(Path.GetTempPath(), "MonoGame.Motils.Gltf.Tests");
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true);
            Directory.CreateDirectory(_tempDir);
            _models = FindModels();

            Console.WriteLine($"Core baseline tests. Models found: {_models.Length}");
            if (record) Console.WriteLine("Record mode: rewriting " + BaselineFile);
            Console.WriteLine();

            Harness.Run("Load_AllModels_CountsMatchBaseline", () => LoadCountsMatchBaseline(record));
            Harness.Run("Load_SameModelTwice_StableCounts", LoadTwiceIsStable);
            Harness.Run("Animation_Sample_NoThrowAndStable", AnimationsSample);
            Harness.Run("Save_Unedited_ReloadsWithSameCounts", SaveUneditedReloads);
            Harness.Run("Save_Twice_IdenticalBytes", SaveTwiceIdentical);
            Harness.Run("Save_NodeTranslation_RoundTrips", NodeTranslationRoundTrip);
            Harness.Run("Save_MaterialBaseColor_RoundTrips", MaterialBaseColorRoundTrip);

            DocumentTests.RunAll(_root, _models, _tempDir);
            RuntimeUpdateTests.RunAll();
            ResourcePoolTests.RunAll();
            CameraPickingTests.RunAll();
            SelectionTests.RunAll(_root);
            InspectionTests.RunAll();
            AnimationGeometryTests.RunAll(_root, _models, _tempDir);
            SkinningTests.RunAll(_root);
            WorkflowTests.RunAll(_root, _tempDir);
            EditingFoundationTests.RunAll(_root, _tempDir);
            GeometryFoundationTests.RunAll(_root, _tempDir);
            RuntimeRefinementTests.RunAll(_root);

            return Harness.Summary();
        }

        // ---- helpers -----------------------------------------------------------------------

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "MonoGame.Motils.Gltf.slnx"))) return dir.FullName;
                dir = dir.Parent;
            }
            throw new InvalidOperationException("Could not find the repository root from " + AppContext.BaseDirectory);
        }

        private static string[] FindModels()
        {
            var list = new List<string>();
            foreach (string dir in ModelDirs)
            {
                string full = Path.Combine(_root, dir);
                if (!Directory.Exists(full)) continue;
                foreach (string file in Directory.GetFiles(full, "*.glb")) list.Add(Path.GetRelativePath(_root, file).Replace('\\', '/'));
            }
            list.Sort(StringComparer.Ordinal);
            return list.ToArray();
        }

        private static GltfModel Load(string rel)
        {
            if (!Cache.TryGetValue(rel, out GltfModel model))
            {
                model = new GltfLoader().Load(Path.Combine(_root, rel));
                Cache[rel] = model;
            }
            return model;
        }

        private static string TempPath(string rel) =>
            Path.Combine(_tempDir, rel.Replace('/', '_'));

        private static string CountLine(string rel, GltfModel model) =>
            model.DescribeCounts(Path.GetFileName(rel));

        // ---- load tests --------------------------------------------------------------------

        private static void LoadCountsMatchBaseline(bool record)
        {
            string path = Path.Combine(_root, "MonoGame.Motils.Gltf.Tests", BaselineFile);
            var current = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (string rel in _models) current[rel] = CountLine(rel, Load(rel));

            if (record || !File.Exists(path))
            {
                var lines = new List<string> { "# Generated by: dotnet run --project MonoGame.Motils.Gltf.Tests -c Release -- --record" };
                foreach (var pair in current) lines.Add(pair.Key + "|" + pair.Value);
                File.WriteAllLines(path, lines);
                Console.WriteLine($"      recorded {current.Count} model summaries to {path}");
                return;
            }

            var baseline = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (string line in File.ReadAllLines(path))
            {
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#")) continue;
                int split = line.IndexOf('|');
                if (split <= 0) continue;
                baseline[line.Substring(0, split)] = line.Substring(split + 1);
            }

            var diffs = new List<string>();
            foreach (var pair in current)
            {
                if (!baseline.TryGetValue(pair.Key, out string expected)) diffs.Add($"new model not in baseline: {pair.Key}");
                else if (expected != pair.Value) diffs.Add($"{pair.Key}\n      expected: {expected}\n      actual:   {pair.Value}");
            }
            foreach (string rel in baseline.Keys)
                if (!current.ContainsKey(rel)) diffs.Add($"baseline model missing: {rel}");

            Assert.True(diffs.Count == 0, "baseline mismatch:\n      " + string.Join("\n      ", diffs));
        }

        private static void LoadTwiceIsStable()
        {
            foreach (string rel in _models)
            {
                GltfModel first = new GltfLoader().Load(Path.Combine(_root, rel));
                GltfModel second = new GltfLoader().Load(Path.Combine(_root, rel));
                Assert.Equal(CountLine(rel, first), CountLine(rel, second), $"{rel}: two loads differ");
            }
        }

        private static void AnimationsSample()
        {
            int sampled = 0;
            foreach (string rel in _models)
            {
                GltfModel model = Load(rel);
                foreach (GltfAnimation anim in model.Animations)
                {
                    Assert.True(float.IsFinite(anim.Duration) && anim.Duration >= 0f,
                        $"{rel}: animation '{anim.Name}' has bad duration {anim.Duration}");

                    float[] times = { 0f, anim.Duration * 0.25f, anim.Duration * 0.5f, anim.Duration };
                    foreach (float t in times)
                    {
                        GltfPose pose = anim.Sample(t, true);
                        Assert.NotNull(pose, $"{rel}: '{anim.Name}' Sample({t}) returned null");
                        GltfPose again = anim.Sample(t, true);
                        Assert.Equal(pose.Entries.Count, again.Entries.Count,
                            $"{rel}: '{anim.Name}' sample at {t} is not stable");
                        sampled++;
                    }
                }
            }
            Console.WriteLine($"      sampled {sampled} poses");
        }

        // ---- save tests (current GlbWriter behaviour must not get worse) -------------------

        private static void SaveUneditedReloads()
        {
            foreach (string rel in _models)
            {
                GltfModel original = Load(rel);
                string path = TempPath(rel);
                original.SaveGlb(path);

                GltfModel reloaded = new GltfLoader().Load(path);
                Assert.Equal(CountLine(rel, original), CountLine(rel, reloaded),
                    $"{rel}: counts changed after save and reload");
            }
        }

        private static void SaveTwiceIdentical()
        {
            foreach (string rel in _models)
            {
                GltfModel model = Load(rel);
                byte[] a = model.ToGlbBytes();
                byte[] b = model.ToGlbBytes();
                Assert.True(a.SequenceEqual(b), $"{rel}: two saves of the same model differ");
            }
        }

        private static void NodeTranslationRoundTrip()
        {
            GltfModel model = new GltfLoader().Load(Path.Combine(_root, Showcase03));
            GltfNode node = model.Nodes.FirstOrDefault(n => !n.HasAuthoredMatrix);
            Assert.NotNull(node, "no TRS node to test");

            Vector3 moved = node.Translation + new Vector3(1.5f, -2f, 3.25f);
            node.Translation = moved;

            string path = Path.Combine(_tempDir, "node-translation.glb");
            model.SaveGlb(path);

            GltfModel reloaded = new GltfLoader().Load(path);
            GltfNode back = reloaded.Nodes[node.Index];
            Assert.Close(moved.X, back.Translation.X, 1e-4f, "translation X");
            Assert.Close(moved.Y, back.Translation.Y, 1e-4f, "translation Y");
            Assert.Close(moved.Z, back.Translation.Z, 1e-4f, "translation Z");
        }

        private static void MaterialBaseColorRoundTrip()
        {
            GltfModel model = new GltfLoader().Load(Path.Combine(_root, Showcase03));
            Assert.True(model.Materials.Count > 0, "model has no materials to test");

            GltfMaterial material = model.Materials[0];
            int index = material.MaterialIndex;
            material.BaseColorFactor = new Vector4(0.25f, 0.5f, 0.75f, 1f);

            string path = Path.Combine(_tempDir, "material-color.glb");
            model.SaveGlb(path);

            GltfModel reloaded = new GltfLoader().Load(path);
            GltfMaterial back = reloaded.Materials.FirstOrDefault(m => m.MaterialIndex == index);
            Assert.NotNull(back, $"material {index} missing after save");
            Assert.Close(0.25f, back.BaseColorFactor.X, 1e-4f, "baseColorFactor R");
            Assert.Close(0.5f, back.BaseColorFactor.Y, 1e-4f, "baseColorFactor G");
            Assert.Close(0.75f, back.BaseColorFactor.Z, 1e-4f, "baseColorFactor B");
            Assert.Close(1f, back.BaseColorFactor.W, 1e-4f, "baseColorFactor A");
        }

    }
}
