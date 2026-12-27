using HultUI.Rendering.Skia;
using SkiaSharp;
using WasmHello;

string folder = Path.Combine(AppContext.BaseDirectory, "fonts");
SKTypeface[] fonts = [.. new[] { "DejaVuSans.ttf", "DejaVuSans-Bold.ttf", "DejaVuSansMono.ttf" }.Select(name =>
{
    using var file = File.OpenRead(Path.Combine(folder, name));
    return SkiaFontCollection.Read(file);
})];
Console.WriteLine(Bench.Run(fonts));
