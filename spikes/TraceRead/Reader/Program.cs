using TraceRead;

// Probes, one per question (README.md says what each answers):
//   q1 <artifacts folder> [sample output folder]   files, JSON report shape, trace-name mapping
//   q2 <file.nettrace> [focus] [repeat]            TraceLog stacks, top frames, timings
//   q3 <file.speedscope.json> [focus]              speedscope structure and top frames
// The NativeAOT publish (question 4) runs q2 and q3 again from the published exe.
return args.FirstOrDefault() switch
{
    "q1" when args.Length >= 2 => Q1.Run(args[1], args.ElementAtOrDefault(2)),
    "q2" when args.Length >= 2 => Q2.Run(args[1], args.ElementAtOrDefault(2), int.Parse(args.ElementAtOrDefault(3) ?? "3")),
    "q3" when args.Length >= 2 => Q3.Run(args[1], args.ElementAtOrDefault(2)),
    _ => Usage(),
};

static int Usage()
{
    Console.Error.WriteLine("usage: Reader q1 <artifacts> [sampleOut] | q2 <nettrace> [focus] [repeat] | q3 <speedscope.json> [focus]");
    return 2;
}
