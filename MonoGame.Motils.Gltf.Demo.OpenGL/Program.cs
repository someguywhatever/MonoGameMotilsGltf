using MonoGame.Motils.Gltf.Demo.OpenGL;

//using var game = new MonoGame.Motils.Gltf.Demo.OpenGL.Game1() game.Run();

internal static class Program
{
    [System.STAThread]
    private static void Main(string[] args)
    {
        using var game = new MonoGame.Motils.Gltf.Demo.OpenGL.Game1(args);
        game.Run();
    }
}

