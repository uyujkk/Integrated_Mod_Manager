namespace IntegratedModManager.Core.Online;

/// <summary>A piece of light text cut out of a picture: drawn dark on white, twice side by side. Always opaque BGRA.</summary>
/// <param name="Left">Where the piece lies in the picture it was cut from.</param>
public sealed record HudTextPiece(int Width, int Height, byte[] Bgra, int Left, int Top, int SourceWidth, int SourceHeight);

/// <summary>
/// Cuts light text out of a part of the game's screen, so text recognition sees nothing but one name. Over the moving
/// scene behind a HUD it reads little, and a name of a single Chinese character it does not read at all, even on a clean
/// background; the same character twice on white it does. Pure arithmetic on the pixels: nothing is recognised here.
/// </summary>
public static class HudTextFinder
{
    /// <summary>At most this many pieces, as each one is read by itself.</summary>
    public const int MaxPieces = 8;

    // Lighter than nearly everything else, and light at all: a dark scene without text has no pieces.
    private const double LightestShare = .995, TextShare = .8, InkShare = .68;
    private const int MinLight = 120;
    // The height a piece is drawn at, which text recognition reads best, and the white around it.
    private const int DrawnHeight = 44, Margin = 40;

    private readonly record struct Box(int Left, int Top, int Right, int Bottom)
    {
        public int Width => Right - Left;
        public int Height => Bottom - Top;
        public Box With(Box other) => new(Math.Min(Left, other.Left), Math.Min(Top, other.Top), Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));
    }

    /// <summary>The pieces of the picture that may be text: single characters, the lines they make, and all of them.</summary>
    public static IReadOnlyList<HudTextPiece> Find(byte[] bgra, int width, int height)
    {
        if (width <= 0 || height <= 0 || (long)width * height * 4 != bgra.LongLength) throw new ArgumentException("Invalid image.");
        // The darkest channel: white and grey text stays light, a coloured icon does not.
        var light = new byte[width * height];
        for (int i = 0; i < light.Length; i++) light[i] = Math.Min(bgra[i * 4], Math.Min(bgra[i * 4 + 1], bgra[i * 4 + 2]));
        int lightest = Lightest(light);
        if (lightest < MinLight) return [];
        int threshold = (int)(lightest * TextShare);
        var shapes = Shapes(light, width, height, threshold).Where(box => box.Height >= Math.Max(12, height / 10)).ToList();
        if (shapes.Count == 0) return [];
        var boxes = Lines(shapes);
        boxes.AddRange(shapes);
        boxes.Add(shapes.Aggregate((all, box) => all.With(box)));
        return [.. boxes.Distinct()
            // A frame, a bar or a light wall is no text: too flat, or nearly nothing or nearly everything in it is light.
            .Where(box => box.Width * 4 >= box.Height && Filled(light, width, box, threshold) is > .05 and < .75)
            .Take(MaxPieces).Select(box => Draw(light, width, height, box, lightest))];
    }

    private static int Lightest(byte[] light)
    {
        var counts = new int[256];
        foreach (byte value in light) counts[value]++;
        long left = (long)(light.Length * (1 - LightestShare));
        int level = 255;
        while (level > 0 && (left -= counts[level]) >= 0) level--;
        return level;
    }

    // The light shapes, where strokes a little apart are one: a character is made of several.
    private static List<Box> Shapes(byte[] light, int width, int height, int threshold)
    {
        int reach = Math.Max(1, height / 30);
        bool[] near = Widen(light, width, height, threshold, reach);
        var found = new List<Box>();
        var open = new Stack<int>();
        for (int start = 0; start < near.Length; start++)
        {
            if (!near[start]) continue;
            near[start] = false;
            open.Push(start);
            int left = width, top = height, right = 0, bottom = 0;
            while (open.Count > 0)
            {
                int at = open.Pop(), x = at % width, y = at / width;
                if (light[at] >= threshold)
                {
                    left = Math.Min(left, x); right = Math.Max(right, x + 1);
                    top = Math.Min(top, y); bottom = Math.Max(bottom, y + 1);
                }
                if (x > 0) Visit(at - 1);
                if (x < width - 1) Visit(at + 1);
                if (y > 0) Visit(at - width);
                if (y < height - 1) Visit(at + width);
            }
            if (right > left) found.Add(new(left, top, right, bottom));
        }
        return found;

        void Visit(int at)
        {
            if (!near[at]) return;
            near[at] = false;
            open.Push(at);
        }
    }

    // True within the reach of a light pixel: along the rows, then along the columns.
    private static bool[] Widen(byte[] light, int width, int height, int threshold, int reach)
    {
        var rows = new bool[light.Length];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0, last = -reach - 1; x < width + reach; x++)
            {
                if (x < width && light[y * width + x] >= threshold) last = x;
                if (x - reach >= 0 && x - last <= 2 * reach) rows[y * width + x - reach] = true;
            }
        }
        var both = new bool[light.Length];
        for (int x = 0; x < width; x++)
        {
            for (int y = 0, last = -reach - 1; y < height + reach; y++)
            {
                if (y < height && rows[y * width + x]) last = y;
                if (y - reach >= 0 && y - last <= 2 * reach) both[(y - reach) * width + x] = true;
            }
        }
        return both;
    }

    // Shapes of about the same height beside each other are one line. An icon twice as high beside the name is not in it.
    private static List<Box> Lines(List<Box> shapes)
    {
        var lines = new List<Box>();
        foreach (Box shape in shapes.OrderBy(box => box.Left))
        {
            int index = lines.FindIndex(line => shape.Left - line.Right <= .6 * Math.Max(line.Height, shape.Height)
                && Math.Max(line.Height, shape.Height) <= 1.6 * Math.Min(line.Height, shape.Height)
                && Math.Min(line.Bottom, shape.Bottom) - Math.Max(line.Top, shape.Top) >= .6 * Math.Min(line.Height, shape.Height));
            if (index < 0) lines.Add(shape); else lines[index] = lines[index].With(shape);
        }
        return lines;
    }

    private static double Filled(byte[] light, int width, Box box, int threshold)
    {
        int count = 0;
        for (int y = box.Top; y < box.Bottom; y++)
            for (int x = box.Left; x < box.Right; x++)
                if (light[y * width + x] >= threshold) count++;
        return count / (double)((long)box.Width * box.Height);
    }

    // Dark on white at the height that is read best, twice with a gap between.
    private static HudTextPiece Draw(byte[] light, int width, int height, Box box, int lightest)
    {
        double scale = box.Height / (double)DrawnHeight;
        int drawnWidth = Math.Max(1, (int)Math.Round(box.Width / scale)), gap = DrawnHeight / 3;
        int fullWidth = 2 * Margin + 2 * drawnWidth + gap, fullHeight = 2 * Margin + DrawnHeight;
        var drawn = new byte[fullWidth * fullHeight * 4];
        Array.Fill(drawn, (byte)255);
        double darkest = lightest * InkShare;
        for (int y = 0; y < DrawnHeight; y++)
        {
            for (int x = 0; x < drawnWidth; x++)
            {
                double ink = Math.Clamp((Average(light, width, height, box.Left + x * scale, box.Top + y * scale, scale) - darkest) / (lightest - darkest), 0, 1);
                byte value = (byte)(255 - Math.Round(ink * 255));
                foreach (int left in new[] { Margin + x, Margin + drawnWidth + gap + x })
                {
                    int at = ((Margin + y) * fullWidth + left) * 4;
                    drawn[at] = drawn[at + 1] = drawn[at + 2] = value;
                }
            }
        }
        return new(fullWidth, fullHeight, drawn, box.Left, box.Top, box.Width, box.Height);
    }

    // What one drawn pixel covers: the average of the pixels when made smaller, between the nearest four when made larger.
    private static double Average(byte[] light, int width, int height, double left, double top, double size)
    {
        if (size <= 1)
        {
            double x = Math.Clamp(left + size / 2 - .5, 0, width - 1), y = Math.Clamp(top + size / 2 - .5, 0, height - 1);
            int x0 = (int)x, y0 = (int)y, x1 = Math.Min(x0 + 1, width - 1), y1 = Math.Min(y0 + 1, height - 1);
            double upper = light[y0 * width + x0] * (1 - (x - x0)) + light[y0 * width + x1] * (x - x0);
            double lower = light[y1 * width + x0] * (1 - (x - x0)) + light[y1 * width + x1] * (x - x0);
            return upper * (1 - (y - y0)) + lower * (y - y0);
        }
        int right = Math.Min(width, (int)Math.Ceiling(left + size)), bottom = Math.Min(height, (int)Math.Ceiling(top + size));
        double sum = 0, weights = 0;
        for (int y = (int)top; y < bottom; y++)
        {
            double tall = Math.Min(y + 1, top + size) - Math.Max(y, top);
            for (int x = (int)left; x < right; x++)
            {
                double weight = tall * (Math.Min(x + 1, left + size) - Math.Max(x, left));
                sum += weight * light[y * width + x];
                weights += weight;
            }
        }
        return weights > 0 ? sum / weights : 0;
    }
}
