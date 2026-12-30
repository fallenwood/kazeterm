namespace Kaze.Terminal.Benchmarks;

using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.Emit;

public static class Program
{
    public static void Main(string[] args)
    {
        if (args is ["--memory"])
        {
            ScrollbackMemory.Run();
            return;
        }
        if (args is ["--performance"])
        {
            TerminalPerformance.Run();
            return;
        }

        var config = ManualConfig.Create(DefaultConfig.Instance)
            .AddJob(Job.ShortRun.WithToolchain(InProcessEmitToolchain.Instance).WithWarmupCount(3).WithIterationCount(5));
        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args, config);
    }
}
