// Types whose references the reader tests read back out of this assembly (ReaderTests): one of
// each kind of reference, and the compiler-generated types that must fold into their owners.
#pragma warning disable CS0649, CS0169, CA1822, IDE0051

namespace Lattice.Tests.Fixture
{
    public interface IShape
    {
        double Area { get; }
    }

    public abstract class Shape : IShape
    {
        public abstract double Area { get; }
    }

    public sealed class Circle(double radius) : Shape
    {
        public override double Area => Math.PI * radius * radius;
    }

    public sealed class Canvas
    {
        private readonly List<Shape> _shapes = new();

        public void Add(Shape shape) => _shapes.Add(shape);

        public Shape MakeCircle() => new Circle(1);

        // A lambda: its closure class is nested in Canvas.
        public double Total() => _shapes.Sum(s => s.Area);

        // An async state machine, nested in Canvas, is where the call to Counter is.
        public async Task<int> CountLaterAsync()
        {
            await Task.Yield();
            return Counter.Next();
        }

        // An iterator: the `is Circle` (isinst) is in its state machine.
        public IEnumerable<object> Circles()
        {
            foreach (var s in _shapes)
                if (s is Circle c) yield return c;
        }

        public int Switch(int i) => i switch { 0 => 10, 1 => 11, 2 => 12, 3 => 13, _ => Counter.Next() };
    }

    public static class Counter
    {
        private static int _n;

        public static int Next() => ++_n;
    }

    [AttributeUsage(AttributeTargets.All)]
    public sealed class MarkerAttribute : Attribute;

    [Marker]
    public sealed record Point(int X, int Y);

    public struct Size
    {
        public int Width;
    }

    public enum Color { Red, Green }

    public delegate void Painted(Canvas canvas);

    public class Holder<T> where T : IShape
    {
        public T? Value;
    }

    public sealed class UsesHolder
    {
        public Holder<Circle> Held = new();
    }

    /// <summary>A field typed from another assembly: inside the graph when Lattice.Core is read
    /// too, external when it is not.</summary>
    public sealed class Graphed
    {
        public Lattice.Core.TypeGraph? Graph;
    }

    internal sealed class Hidden
    {
        public void Local()
        {
            Size size = default;
            size.Width++;
        }
    }
}

namespace Lattice.Tests.Fixture.Inner
{
    public sealed class Deep
    {
        public Fixture.Canvas? Canvas;
    }
}
