using MonoGame.Motils.Gltf.Demo.MySkinned;

internal static class Program
{
    [System.STAThread]
    private static void Main(string[] args)
    {
        using var game = new StockEffectGame(args);
        game.Run();
    }
}
