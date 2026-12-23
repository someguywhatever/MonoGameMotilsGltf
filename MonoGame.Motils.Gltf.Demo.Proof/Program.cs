using System;

namespace MonoGame.Motils.Gltf.Demo.Proof
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            using var game = new ProofGame(args);
            game.Run();
            Environment.ExitCode = game.Failed ? 1 : 0;
        }
    }
}
