namespace IntegratedModManager.Core.Online;

/// <summary>
/// The squad bar at the lower left of Arknights: Endfield, which shows no names: up to four portraits, and around the one
/// the player controls a white ring. Where the ring is says who is controlled; the portrait there says which character
/// that is, compared with the portraits the user gave a name to. One look, made from the pixels of <see cref="Area"/>.
/// </summary>
public sealed class SquadBar
{
    public const int Places = 4;

    /// <summary>The bytes of one portrait kept to be recognised by: its cells, BGR.</summary>
    public const int PortraitBytes = (Columns + 2 * Around) * (Rows + 2 * Around) * 3;

    // Everything is measured on the bar of a 1920 x 1080 picture, whose lower left corner it keeps at every size.
    private const int Width = 520, Height = 108, Bottom = 180;
    private const double Apart = 350 / 3.0;
    private const int RingX = 84, RingY = 69, RingRadius = 61;
    // The crossed circle over a character who has fallen.
    private const int SignY = 54, SignRadius = 14;
    // Portraits are compared in cells of two by two pixels: this many around the face, and what is around them to take the
    // mean from. Beside a consumable the portraits stand twelve pixels further left, so a look searches to both sides.
    private const int CellsAcross = Width / 2, CellsDown = Height / 2, Columns = 14, Rows = 19, Around = 2, FaceX = 61, FaceY = 32, Sideways = 8, UpDown = 1;

    private readonly double[] luminance;
    private readonly double[] cells;
    // The cells without the mean around each: hair and eyes, whatever the light on them.
    private readonly double[] detail;

    private SquadBar(double[] luminance, double[] cells)
    {
        this.luminance = luminance;
        this.cells = cells;
        detail = Detail(cells, CellsAcross, CellsDown);
        double[] rings = [.. Enumerable.Range(0, Places).Select(place => Circle(RingX + place * Apart, RingY, RingRadius, inner: 5, contrast: 25, brightest: 150, from: -60, to: 240, step: 4))];
        int best = Array.IndexOf(rings, rings.Max());
        double next = rings.Where((_, place) => place != best).Max();
        Controlled = rings[best] >= .6 && rings[best] - next >= .3 ? best : null;
    }

    /// <summary>The place with the ring, 0 for the leftmost; null while the bar is not shown.</summary>
    public int? Controlled { get; }

    /// <summary>The part of the game's picture that holds the bar.</summary>
    public static CharacterScreenRegion Area(int width, int height)
    {
        double scale = Math.Min(width / 1920.0, height / 1080.0);
        return new(0, 1 - Bottom * scale / height, Width * scale / width, Height * scale / height);
    }

    /// <summary>The part of the game's picture where a character's own page, which has no squad bar, shows the name.</summary>
    public static CharacterScreenRegion NameArea { get; } = new(.015, .21, .2, .12);

    /// <summary>The part of <see cref="Area"/> with the head at this place, to show it.</summary>
    public static CharacterScreenRegion Head(int place) => new((RingX - 36 + place * Apart) / Width, 14.0 / Height, 72.0 / Width, 66.0 / Height);

    /// <summary>A look at the bar.</summary>
    /// <param name="bgra">The pixels of <see cref="Area"/>, at whatever size.</param>
    public static SquadBar Read(byte[] bgra, int width, int height)
    {
        if (width <= 0 || height <= 0 || (long)width * height * 4 != bgra.LongLength) throw new ArgumentException("Invalid image.", nameof(bgra));
        double[] pixels = Resize(bgra, width, height);
        var luminance = new double[Width * Height];
        for (int at = 0; at < luminance.Length; at++) luminance[at] = (pixels[at * 3] + pixels[at * 3 + 1] + pixels[at * 3 + 2]) / 3;
        var cells = new double[CellsAcross * CellsDown * 3];
        for (int y = 0; y < CellsDown * 2; y++)
            for (int x = 0; x < CellsAcross * 2; x++)
                for (int channel = 0; channel < 3; channel++)
                    cells[(y / 2 * CellsAcross + x / 2) * 3 + channel] += pixels[(y * Width + x) * 3 + channel] / 4;
        return new(luminance, cells);
    }

    /// <summary>The character there has fallen: the portrait is dark behind a crossed circle.</summary>
    public bool Fallen(int place) => Circle(RingX + place * Apart, SignY, SignRadius, inner: 4, contrast: 12, brightest: 0, from: 0, to: 352, step: 8) >= .65;

    /// <summary>
    /// Only the scene behind the bar is there. A portrait has far more detail: 12 and more in the pictures it was measured on,
    /// an empty place at most 5, over grass.
    /// </summary>
    public bool Empty(int place)
    {
        double sum = 0;
        for (int y = 0; y < Rows; y++)
            for (int x = 0; x < Columns * 3; x++)
            {
                double value = detail[((FaceY / 2 + y) * CellsAcross + Left(place)) * 3 + x];
                sum += value * value;
            }
        return Math.Sqrt(sum / (Rows * Columns * 3)) < 8;
    }

    /// <summary>The portrait there, to be recognised by later.</summary>
    public byte[] Portrait(int place)
    {
        int left = Left(place) - Around, top = FaceY / 2 - Around, across = Columns + 2 * Around, down = Rows + 2 * Around;
        var portrait = new byte[PortraitBytes];
        for (int y = 0; y < down; y++)
            for (int x = 0; x < across * 3; x++)
                portrait[y * across * 3 + x] = (byte)Math.Round(cells[(top + y) * CellsAcross * 3 + left * 3 + x]);
        return portrait;
    }

    /// <summary>
    /// How much the portrait there is this one, 1 for the same. The same character came to more than .8 in every light it was
    /// tried in, two different ones to less than .6.
    /// </summary>
    public double Likeness(int place, byte[] portrait)
    {
        if (portrait.Length != PortraitBytes) return 0;
        double[] face = Face(portrait), here = new double[face.Length];
        double best = 0;
        for (int down = -UpDown; down <= UpDown; down++)
            for (int side = -Sideways; side <= Sideways; side++)
            {
                for (int y = 0; y < Rows; y++)
                    Array.Copy(detail, ((FaceY / 2 + down + y) * CellsAcross + Left(place) + side) * 3, here, y * Columns * 3, Columns * 3);
                if (Normalize(here)) best = Math.Max(best, Product(face, here));
            }
        return best;
    }

    /// <summary>How much one kept portrait is another.</summary>
    public static double Likeness(byte[] portrait, byte[] other)
    {
        if (portrait.Length != PortraitBytes || other.Length != PortraitBytes) return 0;
        return Math.Max(0, Product(Face(portrait), Face(other)));
    }

    // The first column of the face at this place, in cells.
    private static int Left(int place) => (int)Math.Round((FaceX + place * Apart) / 2);

    private static double[] Face(byte[] portrait)
    {
        const int Across = Columns + 2 * Around;
        double[] detail = Detail([.. portrait.Select(value => (double)value)], Across, Rows + 2 * Around);
        var face = new double[Columns * Rows * 3];
        for (int y = 0; y < Rows; y++) Array.Copy(detail, ((y + Around) * Across + Around) * 3, face, y * Columns * 3, Columns * 3);
        Normalize(face);
        return face;
    }

    // Around zero and of length one, so that a product of two is their correlation; false for a plain area.
    private static bool Normalize(double[] values)
    {
        double mean = values.Average(), length = 0;
        for (int at = 0; at < values.Length; at++)
        {
            values[at] -= mean;
            length += values[at] * values[at];
        }
        length = Math.Sqrt(length);
        bool plain = length < 1;
        for (int at = 0; at < values.Length; at++) values[at] = plain ? 0 : values[at] / length;
        return !plain;
    }

    private static double Product(double[] left, double[] right)
    {
        double sum = 0;
        for (int at = 0; at < left.Length; at++) sum += left[at] * right[at];
        return sum;
    }

    // Every value less the mean of the five by five cells around it; at the sides, of those that are there.
    private static double[] Detail(double[] cells, int across, int down)
    {
        var result = new double[cells.Length];
        for (int y = 0; y < down; y++)
            for (int x = 0; x < across; x++)
            {
                int top = Math.Max(0, y - Around), bottom = Math.Min(down - 1, y + Around), left = Math.Max(0, x - Around), right = Math.Min(across - 1, x + Around);
                double count = (bottom - top + 1) * (right - left + 1);
                for (int channel = 0; channel < 3; channel++)
                {
                    double sum = 0;
                    for (int row = top; row <= bottom; row++)
                        for (int column = left; column <= right; column++) sum += cells[(row * across + column) * 3 + channel];
                    int at = (y * across + x) * 3 + channel;
                    result[at] = cells[at] - sum / count;
                }
            }
        return result;
    }

    // Which part of a circle is drawn there: a thin line brighter than what is inside and outside of it.
    private double Circle(double centerX, double centerY, double radius, double inner, double contrast, double brightest, int from, int to, int step)
    {
        int looked = 0, drawn = 0;
        for (int angle = from; angle <= to; angle += step)
        {
            double cos = Math.Cos(angle * Math.PI / 180), sin = Math.Sin(angle * Math.PI / 180);
            double? At(double distance)
            {
                int x = (int)Math.Round(centerX + distance * cos), y = (int)Math.Round(centerY - distance * sin);
                return x < 0 || y < 0 || x >= Width || y >= Height ? null : luminance[y * Width + x];
            }
            // The ring reaches over the lower side of the area, and at a small window the lowest row is lost.
            if (At(radius + inner) is not { } outside || At(radius - inner) is not { } inside) continue;
            double line = Math.Max(At(radius) ?? 0, Math.Max(At(radius - 1) ?? 0, At(radius + 1) ?? 0));
            looked++;
            if (line > brightest && line - inside > contrast && line - outside > contrast) drawn++;
        }
        return looked == 0 ? 0 : (double)drawn / looked;
    }

    // To the size of a 1920 x 1080 picture: each pixel is the mean of what it covers, or lies between two where there are fewer.
    private static double[] Resize(byte[] bgra, int width, int height)
    {
        (int First, double[] Shares)[] columns = Shares(width, Width), rows = Shares(height, Height);
        var narrow = new double[Width * height * 3];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < Width; x++)
            {
                (int first, double[] shares) = columns[x];
                for (int source = 0; source < shares.Length; source++)
                    for (int channel = 0; channel < 3; channel++) narrow[(y * Width + x) * 3 + channel] += shares[source] * bgra[(y * width + first + source) * 4 + channel];
            }
        var result = new double[Width * Height * 3];
        for (int y = 0; y < Height; y++)
        {
            (int first, double[] shares) = rows[y];
            for (int source = 0; source < shares.Length; source++)
                for (int x = 0; x < Width * 3; x++) result[y * Width * 3 + x] += shares[source] * narrow[(first + source) * Width * 3 + x];
        }
        return result;
    }

    private static (int First, double[] Shares)[] Shares(int from, int to)
    {
        double ratio = (double)from / to, half = Math.Max(ratio, 1) / 2;
        return [.. Enumerable.Range(0, to).Select(at =>
        {
            double center = (at + .5) * ratio, begin = Math.Max(0, center - half), end = Math.Min(from, center + half);
            int first = (int)Math.Floor(begin), last = Math.Min(from - 1, (int)Math.Ceiling(end) - 1);
            double[] shares = [.. Enumerable.Range(first, Math.Max(1, last - first + 1)).Select(pixel => Math.Max(0, Math.Min(end, pixel + 1) - Math.Max(begin, pixel)))];
            double sum = shares.Sum();
            return (first, sum <= 0 ? [1.0] : shares.Select(share => share / sum).ToArray());
        })];
    }
}
