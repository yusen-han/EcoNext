using System.Globalization;

namespace EcoNext.Viewer;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        var voxelSize = 16.0;
        for (var i = 0; i + 1 < args.Length; i++)
            if (args[i].Equals("--voxelSize", StringComparison.OrdinalIgnoreCase))
                voxelSize = double.Parse(args[++i], CultureInfo.InvariantCulture);
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(voxelSize));
    }
}
