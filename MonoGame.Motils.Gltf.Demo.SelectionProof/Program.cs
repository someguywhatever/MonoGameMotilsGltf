using System;

namespace MonoGame.Motils.Gltf.Demo.SelectionProof
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            using var game = new SelectionDemoGame(args);
            game.Run();
            Environment.ExitCode = game.Failed ? 1 : 0;
        }
    }
}
