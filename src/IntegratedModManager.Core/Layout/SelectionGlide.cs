namespace IntegratedModManager.Core.Layout;

/// <summary>
/// The way of a selection bar to its new place: one movement that starts and ends gently, the bar a little longer while it
/// moves. Everything follows one progress from 0 to 1, so the bar can turn to another place from wherever it is.
/// </summary>
/// <param name="From">Where the bar's middle starts, counted from its place at rest.</param>
/// <param name="StartLength">How long the bar is at the start.</param>
/// <param name="RestLength">How long it is at rest.</param>
public sealed record SelectionGlide(double From, double StartLength, double RestLength)
{
    public const int Milliseconds = 340;

    /// <summary>The control points of the movement's cubic Bézier curve.</summary>
    public static readonly (float X1, float Y1, float X2, float Y2) Curve = (0.3f, 0.1f, 0.1f, 1f);

    // Longer ways stretch the bar more, but it never spans several entries.
    private const double StretchPerPixel = 0.3, MostStretch = 18;

    /// <summary>How much longer than at rest the bar is halfway.</summary>
    public double Stretch => Math.Min(MostStretch, Math.Abs(From) * StretchPerPixel);

    public double PositionAt(double progress) => From * (1 - progress);

    public double LengthAt(double progress) => RestLength + (StartLength - RestLength) * (1 - progress) + 4 * Stretch * progress * (1 - progress);

    /// <summary>The progress after this much of the time, 0 to 1, as the curve has it.</summary>
    public static double ProgressAt(double time)
    {
        if (time <= 0) return 0;
        if (time >= 1) return 1;
        double low = 0, high = 1;
        for (int step = 0; step < 24; step++)
        {
            double middle = (low + high) / 2;
            if (Bezier(middle, Curve.X1, Curve.X2) < time) low = middle;
            else high = middle;
        }
        return Bezier(low, Curve.Y1, Curve.Y2);
    }

    private static double Bezier(double at, double first, double second)
        => 3 * first * at * (1 - at) * (1 - at) + 3 * second * at * at * (1 - at) + at * at * at;
}
