using IntegratedModManager.Core.Online;

namespace IntegratedModManager.Core.Tests;

public sealed class HudTextFinderTests
{
    // A grey, uneven scene with light boxes on it, each drawn as an outline with a bar through it like a character.
    private static byte[] Scene(int width, int height, byte light, params (int Left, int Top, int Size)[] characters)
    {
        var bgra = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                byte value = (byte)(60 + (x * 7 + y * 3) % 40);
                foreach ((int left, int top, int size) in characters)
                {
                    int inX = x - left, inY = y - top, stroke = Math.Max(2, size / 10);
                    if (inX >= 0 && inY >= 0 && inX < size && inY < size
                        && (inX < stroke || inY < stroke || inX >= size - stroke || inY >= size - stroke || Math.Abs(inY - size / 2) < stroke)) value = light;
                }
                int at = (y * width + x) * 4;
                bgra[at] = bgra[at + 1] = bgra[at + 2] = value;
                bgra[at + 3] = 255;
            }
        }
        return bgra;
    }

    [Theory]
    [InlineData(255)]
    [InlineData(170)]   // a HUD that is not quite white
    public void ACharacterBesideAnIcon_IsCutOutAlone_DarkOnWhite_Twice(byte light)
    {
        IReadOnlyList<HudTextPiece> pieces = HudTextFinder.Find(Scene(740, 236, light, (40, 60, 158), (226, 54, 84)), 740, 236);
        HudTextPiece piece = Assert.Single(pieces, item => item is { Left: 226, Top: 54, SourceWidth: 84, SourceHeight: 84 });
        byte At(int x, int y) => piece.Bgra[(y * piece.Width + x) * 4];
        Assert.Equal(piece.Width * piece.Height * 4, piece.Bgra.Length);
        // White around it, and its left stroke twice, one character's width and the gap apart.
        Assert.Equal(255, At(5, 5));
        int[] strokes = [.. Enumerable.Range(1, piece.Width - 2).Where(x => At(x, piece.Height / 2 - 12) < 60 && At(x - 1, piece.Height / 2 - 12) > 200)];
        Assert.Equal(4, strokes.Length);
        Assert.Equal(strokes[2] - strokes[0], strokes[3] - strokes[1]);
    }

    [Fact]
    public void CharactersOfOneName_AreAlsoCutOutTogether()
    {
        IReadOnlyList<HudTextPiece> pieces = HudTextFinder.Find(Scene(400, 120, 255, (20, 30, 50), (90, 30, 50), (160, 30, 50)), 400, 120);
        Assert.Contains(pieces, piece => piece is { Left: 20, SourceWidth: 190, SourceHeight: 50 });
        Assert.InRange(pieces.Count, 1, HudTextFinder.MaxPieces);
    }

    [Fact]
    public void ASceneWithoutLightText_HasNoPieces()
    {
        Assert.Empty(HudTextFinder.Find(Scene(300, 100, 255), 300, 100));
        Assert.Empty(HudTextFinder.Find(new byte[300 * 100 * 4], 300, 100));
        var white = new byte[300 * 100 * 4];
        Array.Fill(white, (byte)255);
        Assert.Empty(HudTextFinder.Find(white, 300, 100));
        Assert.Throws<ArgumentException>(() => HudTextFinder.Find(new byte[7], 2, 1));
    }
}
