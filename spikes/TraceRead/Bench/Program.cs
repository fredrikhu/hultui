using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using TraceRead.Bench;

// dotnet spikes/TraceRead/Bench/bin/Release/net11.0/Bench.dll --filter * --artifacts <folder>
//   --in-process  run the benchmarks in this process (InProcessEmitToolchain), no generated project
//   --no-trace    leave EventPipeProfiler out
// The job and the profiler are set here rather than as attributes so these two switches reach them.
bool inProcess = args.Contains("--in-process");
bool noTrace = args.Contains("--no-trace");

#if BDN015
var inProcessToolchain = InProcessEmitToolchain.Instance;   // 0.16 renamed it Default
#else
var inProcessToolchain = InProcessEmitToolchain.Default;
#endif
var job = inProcess ? Job.ShortRun.WithToolchain(inProcessToolchain) : Job.ShortRun;
var config = ManualConfig.Create(DefaultConfig.Instance).AddJob(job);
if (!noTrace)
    config.AddDiagnoser(new EventPipeProfiler(EventPipeProfile.CpuSampling));

BenchmarkSwitcher.FromAssembly(typeof(HotBench).Assembly)
    .Run(args.Where(a => a is not ("--in-process" or "--no-trace")).ToArray(), config);
