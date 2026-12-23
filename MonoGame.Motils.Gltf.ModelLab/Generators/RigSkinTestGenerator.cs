using System;
using System.Numerics;
using MonoGame.Motils.Gltf.Core;

namespace MonoGame.Motils.Gltf.ModelLab.Generators
{
    // RigSkinTest.glb: a small skinned model for CPU skinning tests. It has a two-joint
    // chain (JointRoot and TipJoint), one vertical panel with weights to both joints and
    // one clip, Bend, that rotates the tip joint around Z.
    public static class RigSkinTestGenerator
    {
        public const string ClipName = "Bend";

        public static GlbModelBuilder Build()
        {
            var b = new GlbModelBuilder("RigSkinTest", "MonoGame.Motils.Gltf.ModelLab RigSkinTestGenerator");

            int material = b.AddMaterial("Rig_Skin", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.35f, 0.70f, 0.85f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0.05f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.55f;
                m.DoubleSided = true;
            });

            // Panel in the XY plane at z = 0, x in [-0.5, 0.5], y in [0, 2] with three rows.
            var mesh = new MeshData();
            Vector3 normal = Vector3.UnitZ;
            uint v0 = mesh.AddVertex(new Vector3(-0.5f, 0f, 0f), normal, new Vector2(0f, 0f));
            uint v1 = mesh.AddVertex(new Vector3(0.5f, 0f, 0f), normal, new Vector2(1f, 0f));
            uint v2 = mesh.AddVertex(new Vector3(-0.5f, 1f, 0f), normal, new Vector2(0f, 0.5f));
            uint v3 = mesh.AddVertex(new Vector3(0.5f, 1f, 0f), normal, new Vector2(1f, 0.5f));
            uint v4 = mesh.AddVertex(new Vector3(-0.5f, 2f, 0f), normal, new Vector2(0f, 1f));
            uint v5 = mesh.AddVertex(new Vector3(0.5f, 2f, 0f), normal, new Vector2(1f, 1f));
            mesh.AddTriangleIndices(v0, v1, v3);
            mesh.AddTriangleIndices(v0, v3, v2);
            mesh.AddTriangleIndices(v2, v3, v5);
            mesh.AddTriangleIndices(v2, v5, v4);

            // Lower row to JointRoot, middle row split half and half, top row to TipJoint.
            Vector4[] joints =
            {
                new Vector4(0f, 0f, 0f, 0f), new Vector4(0f, 0f, 0f, 0f),
                new Vector4(0f, 1f, 0f, 0f), new Vector4(0f, 1f, 0f, 0f),
                new Vector4(1f, 0f, 0f, 0f), new Vector4(1f, 0f, 0f, 0f)
            };
            Vector4[] weights =
            {
                new Vector4(1f, 0f, 0f, 0f), new Vector4(1f, 0f, 0f, 0f),
                new Vector4(0.5f, 0.5f, 0f, 0f), new Vector4(0.5f, 0.5f, 0f, 0f),
                new Vector4(1f, 0f, 0f, 0f), new Vector4(1f, 0f, 0f, 0f)
            };
            int panelMesh = b.AddMesh("RigPanel", material, mesh, jointIndices: joints, weights: weights);

            // RigRoot (scene root) holds the joint chain and the skinned mesh node. The mesh
            // node has a nonzero translation so tests can prove skinning ignores it.
            int rigRoot = b.AddTransformNode("RigRoot", Vector3.Zero);
            int jointRoot = b.AddTransformNode("JointRoot", Vector3.Zero, parent: rigRoot);
            int tipJoint = b.AddTransformNode("TipJoint", new Vector3(0f, 1f, 0f), parent: jointRoot);
            int skin = b.AddSkin("RigSkin",
                new[] { jointRoot, tipJoint },
                new[] { Matrix4x4.Identity, Matrix4x4.CreateTranslation(0f, -1f, 0f) },
                skeleton: jointRoot);
            b.AddSkinnedNode("RigMesh", panelMesh, skin, new Vector3(2f, 0f, 0f), parent: rigRoot);

            // Bend returns to rest at t = 0 and t = 1 and turns the tip joint 60 degrees at t = 0.5.
            Quaternion rest = Quaternion.Identity;
            Quaternion bend = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 3f);
            b.AddAnimation(ClipName, new AnimationChannel
            {
                Node = tipJoint,
                Path = "rotation",
                Times = new[] { 0f, 0.5f, 1f },
                Values = new[]
                {
                    rest.X, rest.Y, rest.Z, rest.W,
                    bend.X, bend.Y, bend.Z, bend.W,
                    rest.X, rest.Y, rest.Z, rest.W
                },
                Components = 4,
                ValueType = JsonGLTFAccessorType.VEC4
            });

            return b;
        }
    }
}
