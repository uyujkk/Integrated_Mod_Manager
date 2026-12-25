using IntegratedModManager.Core.Online;

namespace IntegratedModManager.Core.Tests.Online;

// The squad bar as the game draws it, made here: a scene, up to four portraits with an outline like hair and eyes, and the
// white ring around the controlled one. The measures were taken from the real one, of which no picture is kept here.
public sealed class SquadBarTests
{
    private const int Width = 520, Height = 108;
    private const double Apart = 350 / 3.0;

    private static double Noise(int seed, double x, double y)
    {
        // Smooth and different for every seed, about as fine as a drawn face.
        double sum = 0;
        var random = new Random(seed);
        for (int wave = 0; wave < 9; wave++)
            sum += Math.Sin(x * (.12 + random.NextDouble() * .5) + y * (.12 + random.NextDouble() * .5) * (random.Next(2) * 2 - 1) + random.NextDouble() * 7);
        return Math.Clamp(sum / 5, -1, 1);
    }

    /// <param name="who">The portrait at each place by its number, 0 for nobody.</param>
    /// <param name="controlled">The place with the ring, -1 for none.</param>
    /// <param name="aside">How far the portraits stand to the left, as beside a consumable.</param>
    private static byte[] Paint(int[] who, int controlled, int scene = 60, int aside = 0, int[]? fallen = null, double veil = 0)
    {
        var bgra = new byte[Width * Height * 4];
        void Put(int x, int y, double blue, double green, double red)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height) return;
            int at = (y * Width + x) * 4;
            bgra[at] = (byte)Math.Clamp(blue, 0, 255); bgra[at + 1] = (byte)Math.Clamp(green, 0, 255); bgra[at + 2] = (byte)Math.Clamp(red, 0, 255); bgra[at + 3] = 255;
        }
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                double light = scene + 12 * Noise(99, x / 4.0, y / 4.0);
                Put(x, y, light, light + 8, light - 6);
            }
        for (int place = 0; place < who.Length; place++)
        {
            if (who[place] == 0) continue;
            double center = 84 + place * Apart - aside;
            bool down = fallen?.Contains(place) == true;
            for (int y = 18; y < 88; y++)
                for (int x = (int)(center - 30); x <= center + 30; x++)
                {
                    double inside = (x - center) * (x - center) / 900 + (y - 53.0) * (y - 53) / 1225;
                    if (inside > 1) continue;
                    double shade = Noise(who[place], x - center + 200, y);
                    double dim = down ? .25 : 1;
                    Put(x, y, dim * (120 + 90 * shade), dim * (120 + 90 * Noise(who[place] + 50, x - center + 200, y)), dim * (130 + 100 * shade));
                }
            if (down) Circle(84 + place * Apart, 54, 14, 170);
        }
        if (controlled >= 0) Circle(84 + controlled * Apart, 69, 61, 250);
        for (int at = 0; veil > 0 && at < bgra.Length; at++)
            if (at % 4 != 3) bgra[at] = (byte)(bgra[at] * (1 - veil) + (at % 4 == 0 ? 220 : 60) * veil);
        return bgra;

        void Circle(double centerX, double centerY, double radius, double light)
        {
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++)
                    if (Math.Abs(Math.Sqrt((x - centerX) * (x - centerX) + (y - centerY) * (y - centerY)) - radius) < 1.6) Put(x, y, light, light, light);
        }
    }

    private static byte[] Sized(byte[] bgra, int width, int height)
    {
        var result = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                double fromX = Math.Clamp((x + .5) * Width / width - .5, 0, Width - 1.001), fromY = Math.Clamp((y + .5) * Height / height - .5, 0, Height - 1.001);
                (int left, int top) = ((int)fromX, (int)fromY);
                (double right, double bottom) = (fromX - left, fromY - top);
                for (int channel = 0; channel < 4; channel++)
                {
                    double Of(int dx, int dy) => bgra[((top + dy) * Width + left + dx) * 4 + channel];
                    result[(y * width + x) * 4 + channel] = (byte)Math.Round((1 - bottom) * ((1 - right) * Of(0, 0) + right * Of(1, 0)) + bottom * ((1 - right) * Of(0, 1) + right * Of(1, 1)));
                }
            }
        return result;
    }

    private static SquadBar Look(byte[] bgra) => SquadBar.Read(bgra, Width, Height);

    [Theory]
    [InlineData(30)]
    [InlineData(110)]
    [InlineData(170)]
    public void TheRing_SaysWhoIsControlled_InDarkAndLightScenes(int scene)
    {
        for (int place = 0; place < SquadBar.Places; place++) Assert.Equal(place, Look(Paint([1, 2, 3, 4], place, scene)).Controlled);
        Assert.Null(Look(Paint([1, 2, 3, 4], -1, scene)).Controlled);
        Assert.Null(Look(Paint([0, 0, 0, 0], -1, scene)).Controlled);
    }

    [Fact]
    public void ABlankOrWhitePicture_HasNoBar()
    {
        Assert.Null(Look(new byte[Width * Height * 4]).Controlled);
        byte[] white = new byte[Width * Height * 4];
        Array.Fill(white, (byte)255);
        Assert.Null(Look(white).Controlled);
        // Two rings are no answer.
        byte[] two = Paint([1, 2, 3, 4], 0), other = Paint([1, 2, 3, 4], 2);
        for (int at = 0; at < two.Length; at++) two[at] = Math.Max(two[at], other[at]);
        Assert.Null(Look(two).Controlled);
    }

    [Theory]
    [InlineData(1040, 216)]
    [InlineData(693, 144)]
    [InlineData(433, 90)]
    public void AtEverySizeOfTheGame_TheBarReadsTheSame(int width, int height)
    {
        byte[] portrait = Look(Paint([1, 2, 3, 4], 2)).Portrait(2);
        SquadBar bar = SquadBar.Read(Sized(Paint([1, 2, 3, 4], 1), width, height), width, height);
        Assert.Equal(1, bar.Controlled);
        Assert.True(bar.Likeness(2, portrait) > .8, $"{bar.Likeness(2, portrait):F2}");
        Assert.True(bar.Likeness(1, portrait) < .6, $"{bar.Likeness(1, portrait):F2}");
    }

    [Fact]
    public void ThePortrait_IsKnownAtAnotherPlace_BesideAConsumable_AndUnderAFlash()
    {
        byte[] portrait = Look(Paint([7, 2, 3, 4], 0)).Portrait(0);
        Assert.Equal(SquadBar.PortraitBytes, portrait.Length);
        Assert.True(Look(Paint([1, 2, 3, 7], 0, scene: 150)).Likeness(3, portrait) > .8);
        Assert.True(Look(Paint([1, 7, 3, 4], 1, aside: 12)).Likeness(1, portrait) > .8);
        Assert.True(Look(Paint([1, 7, 3, 4], 1, veil: .5)).Likeness(1, portrait) > .75);
        for (int who = 10; who < 40; who++) Assert.True(Look(Paint([who], 0)).Likeness(0, portrait) < SquadBarFollow.Same - .1, $"{who}");
    }

    [Fact]
    public void TheArea_KeepsItsCorner_AtEveryShapeOfWindow()
    {
        foreach ((int width, int height) in new[] { (1920, 1080), (3840, 2160), (1280, 720), (2560, 1600), (3440, 1440) })
        {
            CharacterScreenRegion area = SquadBar.Area(width, height);
            Assert.True(area.IsValid);
            Assert.Equal(0, area.X);
            // As high above the lower edge as wide: the bar's own shape, whatever the window's.
            Assert.Equal(520.0 / 108, area.Width * width / (area.Height * height), 3);
            Assert.True(area.Y + area.Height < 1);
        }
        for (int place = 0; place < SquadBar.Places; place++) Assert.True(SquadBar.Head(place).IsValid);
    }

    [Fact]
    public void AFallenCharacter_IsSeen_AndNeverNamed()
    {
        SquadBar bar = Look(Paint([1, 2, 3, 4], 1, fallen: [1, 3]));
        Assert.Equal([false, true, false, true], Enumerable.Range(0, 4).Select(bar.Fallen));
        var follow = new SquadBarFollow();
        DateTimeOffset now = DateTimeOffset.UnixEpoch;
        for (int look = 0; look < 30; look++, now += TimeSpan.FromMilliseconds(200))
            Assert.Equal(SquadSight.Fallen, follow.Look(now, bar, new Dictionary<string, List<byte[]>>(), []).Sight);
    }

    [Fact]
    public void TwoLooksInARow_MakeACharacterKnown()
    {
        var named = new Dictionary<string, List<byte[]>>();
        SquadBarFollow.Name(named, [], "One", Look(Paint([1, 2], 0)).Portrait(0));
        SquadBarFollow.Name(named, [], "Two", Look(Paint([1, 2], 0)).Portrait(1));
        var follow = new SquadBarFollow();
        DateTimeOffset now = DateTimeOffset.UnixEpoch;
        SquadLook At(int place) => follow.Look(now += TimeSpan.FromMilliseconds(100), Look(Paint([1, 2], place)), named, []);

        Assert.Equal(SquadSight.Unsure, At(0).Sight);
        SquadLook known = At(0);
        Assert.Equal((SquadSight.Known, 1, "One"), (known.Sight, known.Place, known.Role));
        Assert.True(known.Likeness > .95);
        Assert.Equal(SquadSight.Unsure, At(1).Sight);
        Assert.Equal("Two", At(1).Role);
        // Away and back, and the counting begins again.
        Assert.Equal(SquadSight.NoBar, At(-1).Sight);
        Assert.Equal(SquadSight.Unsure, At(1).Sight);
    }

    [Fact]
    public void ANewPortrait_IsAskedAboutOnlyOnceItStoodThere_AndKeepsItsPicture()
    {
        var named = new Dictionary<string, List<byte[]>>();
        SquadBarFollow.Name(named, [], "One", Look(Paint([1, 2], 0)).Portrait(0));
        var follow = new SquadBarFollow();
        DateTimeOffset now = DateTimeOffset.UnixEpoch;
        SquadLook At(int[] who, int place, int milliseconds) => follow.Look(now += TimeSpan.FromMilliseconds(milliseconds), Look(Paint(who, place)), named, []);

        Assert.Equal(SquadSight.Unsure, At([1, 2], 1, 200).Sight);
        Assert.Equal(SquadSight.Unsure, At([1, 2], 1, 1000).Sight);
        SquadLook asked = At([1, 2], 1, 300);
        Assert.Equal((SquadSight.Unknown, 2), (asked.Sight, asked.Place));
        Assert.Same(asked.Portrait, At([1, 2], 1, 200).Portrait);
        // Another one in between starts its own time.
        Assert.Equal(SquadSight.Unsure, At([1, 3], 1, 200).Sight);
        Assert.Equal(SquadSight.Unknown, At([1, 3], 1, 1300).Sight);
        Assert.NotSame(asked.Portrait, At([1, 3], 1, 100).Portrait);
    }

    // The game hides the bar outside of fights.
    [Fact]
    public void WhileTheBarIsHidden_TheKeysSayWhoComesNext_ByTheSquadLastSeen()
    {
        var named = new Dictionary<string, List<byte[]>>();
        foreach (int who in new[] { 1, 2, 3 }) SquadBarFollow.Name(named, [], $"No{who}", Look(Paint([who], 0)).Portrait(0));
        var follow = new SquadBarFollow();
        DateTimeOffset now = DateTimeOffset.UnixEpoch;
        SquadLook At(int[] who, int place, int[]? fallen = null) => follow.Look(now += TimeSpan.FromMilliseconds(100), Look(Paint(who, place, fallen: fallen)), named, []);
        SquadLook Hidden() => At([0, 0, 0, 0], -1);

        // Nothing seen yet: a key says nothing.
        Assert.Equal((SquadSight.NoBar, 0, null), (Hidden().Sight, Hidden().Place, Hidden().Role));
        At([3, 1, 2, 9], 1);
        Assert.Equal("No1", At([3, 1, 2, 9], 1).Role);
        Assert.Equal((SquadSight.NoBar, 2, "No1"), (Hidden().Sight, Hidden().Place, Hidden().Role));

        follow.Press(now, 3);
        SquadLook switched = Hidden();
        Assert.Equal((SquadSight.Switched, 3, "No2"), (switched.Sight, switched.Place, switched.Role));
        // Told once, and kept.
        Assert.Equal((SquadSight.NoBar, "No2"), (Hidden().Sight, Hidden().Role));
        Assert.Equal("No2", follow.Controlled);

        // One without a name: the place is known, the character is not, until the user says who stood there.
        follow.Press(now, 4);
        switched = Hidden();
        Assert.Equal((SquadSight.NoBar, 4, null), (switched.Sight, switched.Place, switched.Role));
        follow.Named(now, 4, "New");
        switched = Hidden();
        Assert.Equal((SquadSight.Switched, 4, "New"), (switched.Sight, switched.Place, switched.Role));

        // The bar shows again: the ring counts, whatever was pressed, and a fallen character keeps its place.
        follow.Press(now, 1);
        now += TimeSpan.FromSeconds(1);
        At([3, 1, 2, 9], 2, fallen: [0]);
        Assert.Equal("No2", At([3, 1, 2, 9], 2, fallen: [0]).Role);
        Assert.Equal((SquadSight.NoBar, "No2"), (Hidden().Sight, Hidden().Role));
        follow.Press(now, 1);
        Assert.Equal("No3", Hidden().Role);

        follow.Forget();
        follow.Press(now, 1);
        Assert.Null(Hidden().Role);
        Assert.Null(follow.Controlled);
    }

    [Fact]
    public void AnEmptyPlace_ShowsOnlyTheScene()
    {
        foreach (int scene in new[] { 30, 110, 170 })
            Assert.Equal([false, false, true, true], Enumerable.Range(0, 4).Select(Look(Paint([1, 2, 0, 0], 0, scene)).Empty));
    }

    // Standing still, an empty place is the same picture from one second to the next as well.
    [Fact]
    public void WithoutMoving_TheKeyForTheNextOne_StillKnowsHowManyThereAre()
    {
        var named = new Dictionary<string, List<byte[]>>();
        SquadBarFollow.Name(named, [], "One", Look(Paint([1], 0)).Portrait(0));
        var follow = new SquadBarFollow();
        DateTimeOffset now = DateTimeOffset.UnixEpoch;
        for (int look = 0; look < 6; look++) follow.Look(now += TimeSpan.FromSeconds(1), Look(Paint([1, 2, 3, 0], 0)), named, []);
        int[] places = new int[3];
        for (int press = 0; press < places.Length; press++)
        {
            follow.PressNext(now);
            places[press] = follow.Look(now += TimeSpan.FromSeconds(1), Look(Paint([0, 0, 0, 0], -1)), named, []).Place;
        }
        Assert.Equal([2, 3, 1], places);
    }

    [Fact]
    public void TheKeyForTheNextOne_GoesRoundTheSquad_AndPassesOverTheFallen()
    {
        var named = new Dictionary<string, List<byte[]>>();
        foreach (int who in new[] { 1, 2 }) SquadBarFollow.Name(named, [], $"No{who}", Look(Paint([who], 0)).Portrait(0));
        var follow = new SquadBarFollow();
        DateTimeOffset now = DateTimeOffset.UnixEpoch;
        SquadLook At(int[] who, int place, int[]? fallen = null) => follow.Look(now += TimeSpan.FromSeconds(1), Look(Paint(who, place, fallen: fallen)), named, []);
        (int Place, string? Role) Next()
        {
            follow.PressNext(now);
            SquadLook look = At([0, 0, 0, 0], -1);
            return (look.Place, look.Role);
        }

        // Nobody seen: there is no next one.
        Assert.Equal(0, Next().Place);
        // Three in the squad, the last without a name; the fourth place shows only the scene, another one each time.
        for (int look = 0; look < 5; look++) follow.Look(now += TimeSpan.FromSeconds(1), Look(Paint([2, 1, 9, 100 + look], 0)), named, []);
        Assert.Equal((2, "No1"), Next());
        Assert.Equal((3, null), Next());
        Assert.Equal((1, "No2"), Next());
        // Twice before the next look.
        follow.PressNext(now);
        Assert.Equal(3, Next().Place);

        // The second one has fallen in the next fight.
        At([2, 1, 9, 0], 0, fallen: [1]);
        At([2, 1, 9, 0], 0, fallen: [1]);
        Assert.Equal(3, Next().Place);
        Assert.Equal(1, Next().Place);
    }

    [Fact]
    public void AKeyPressedAsTheBarFades_StillCounts()
    {
        var named = new Dictionary<string, List<byte[]>>();
        foreach (int who in new[] { 1, 2 }) SquadBarFollow.Name(named, [], $"No{who}", Look(Paint([who], 0)).Portrait(0));
        var follow = new SquadBarFollow();
        DateTimeOffset now = DateTimeOffset.UnixEpoch;
        SquadLook At(int place) => follow.Look(now += TimeSpan.FromMilliseconds(100), Look(Paint([1, 2], place)), named, []);
        At(0);
        At(0);
        // The ring is still around the first one at the look after the key.
        follow.Press(now, 2);
        Assert.Equal("No1", At(0).Role);
        SquadLook gone = At(-1);
        Assert.Equal((SquadSight.Switched, "No2"), (gone.Sight, gone.Role));
        // Seen around the new one, the key has done its work.
        follow.Press(now, 1);
        At(0);
        Assert.Equal(SquadSight.NoBar, At(-1).Sight);
    }

    [Fact]
    public void APortrait_BelongsToOneCharacter_AndCanBeLeftOut()
    {
        var named = new Dictionary<string, List<byte[]>>();
        var ignored = new List<byte[]>();
        byte[] first = Look(Paint([1, 2], 0)).Portrait(0), second = Look(Paint([1, 2], 0)).Portrait(1);
        Assert.Empty(SquadBarFollow.Name(named, ignored, "Wrong", first));
        Assert.Equal(["Wrong"], SquadBarFollow.Name(named, ignored, "Right", first));
        Assert.Equal(["Right"], named.Keys);

        Assert.Empty(SquadBarFollow.Ignore(named, ignored, second));
        var follow = new SquadBarFollow();
        Assert.Equal(SquadSight.Ignored, follow.Look(DateTimeOffset.UnixEpoch, Look(Paint([1, 2], 1)), named, ignored).Sight);
        // Named after all, it is no longer left out.
        SquadBarFollow.Name(named, ignored, "Second", second);
        Assert.Empty(ignored);
        Assert.Equal(["Right"], SquadBarFollow.Ignore(named, ignored, first));
        Assert.Equal(["Second"], named.Keys);
    }

    [Fact]
    public void ACharacterKeepsItsNewestPortraits_AndTheSameOnlyOnce()
    {
        var named = new Dictionary<string, List<byte[]>>();
        for (int look = 0; look < 3; look++) SquadBarFollow.Name(named, [], "One", Look(Paint([1], 0)).Portrait(0));
        Assert.Single(named["One"]);
        for (int skin = 20; skin < 30; skin++) SquadBarFollow.Name(named, [], "One", Look(Paint([skin], 0)).Portrait(0));
        Assert.Equal(CharacterImageMatcher.MaxReferencesPerCharacter, named["One"].Count);
        Assert.True(SquadBar.Likeness(named["One"][^1], Look(Paint([29], 0)).Portrait(0)) > .99);
        Assert.Equal(0, SquadBar.Likeness([1, 2, 3], named["One"][0]));
    }
}
