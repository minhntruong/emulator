namespace R2C02Viewer;

internal class Program
{
    static void Main()
    {
        using var viewer = new Viewer();
        viewer.Run();
    
        Environment.Exit(0);
    }
}
