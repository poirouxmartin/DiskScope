namespace DiskScope.Widget;

/// <summary>
/// Fixed-size ring of the last <see cref="Capacity"/> samples of one percentage, for the graphs layout. An unknown
/// sample is stored as NaN and drawn as a gap, never as 0. Not thread-safe: written and read on the UI thread.
/// </summary>
public sealed class MetricHistory
{
    private readonly double[] _values;
    private int _next;

    public MetricHistory(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 2);
        _values = new double[capacity];
        Array.Fill(_values, double.NaN);
    }

    public int Capacity => _values.Length;

    public void Push(double? value)
    {
        _values[_next] = value is { } v ? Math.Clamp(v, 0, 100) : double.NaN;
        _next = (_next + 1) % _values.Length;
    }

    /// <summary>Sample <paramref name="index"/>, 0 = oldest, Capacity - 1 = newest; NaN when unknown or not yet sampled.</summary>
    public double this[int index] => _values[(_next + index) % _values.Length];
}
