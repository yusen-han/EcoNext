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
        // 区域求解与瓦片构建会并发占用线程池线程；提高最小工作线程数避免阻塞等待造成线程池饥饿。
        var workerThreads = Math.Max(32, System.Environment.ProcessorCount * 2);
        ThreadPool.GetMinThreads(out _, out var ioThreads);
        ThreadPool.SetMinThreads(workerThreads, Math.Max(ioThreads, workerThreads));
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(voxelSize));
    }
}
