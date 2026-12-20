using MonoGame.Motils.Gltf.Demo.DX12;

internal static class Program
{
    [System.STAThread]
    private static void Main(string[] args)
    {
        using var game = new Game1(args);
        game.Run();
    }
}
