using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace ModFolderCopier.WinUI;

/// <summary>
/// The text in the recognition region, read with the text recognition built into Windows (Windows.Media.Ocr): no
/// package, and nothing leaves the computer. It reads the languages Windows has text recognition for (Chinese comes
/// with a Chinese Windows; others are added under Settings, Time and language). Chinese names are read with a Chinese
/// engine, Latin names with an English or the user's own one.
/// </summary>
internal sealed class CharacterTextReader
{
    private OcrEngine? _chinese, _latin;
    private bool _created;

    private static readonly Lazy<bool> Available = new(() =>
    {
        try { return OcrEngine.AvailableRecognizerLanguages.Count > 0; }
        catch (Exception) { return false; }
    });

    /// <summary>Windows can read at least one language here (asked once).</summary>
    public static bool IsAvailable => Available.Value;

    /// <summary>Windows has a Chinese (or Japanese) text recognition language here, so Chinese names can be read.</summary>
    public bool CanReadChinese
    {
        get
        {
            CreateEngines();
            return _chinese is not null;
        }
    }

    /// <summary>The lines read, one per line, or an empty string when nothing was read.</summary>
    /// <param name="chinese">Some names are Chinese (or Japanese) characters.</param>
    /// <param name="latin">Some names are in Latin letters.</param>
    public async Task<string> ReadAsync(CharacterFrame frame, bool chinese, bool latin)
    {
        CreateEngines();
        var engines = new List<OcrEngine>();
        if (chinese && _chinese is not null) engines.Add(_chinese);
        if (latin && _latin is not null && !ReferenceEquals(_latin, _chinese)) engines.Add(_latin);
        if (engines.Count == 0 && (_chinese ?? _latin) is { } any) engines.Add(any);
        if (engines.Count == 0) return string.Empty;
        using SoftwareBitmap bitmap = SoftwareBitmap.CreateCopyFromBuffer(frame.Bgra.AsBuffer(), BitmapPixelFormat.Bgra8,
            frame.Width, frame.Height, BitmapAlphaMode.Premultiplied);
        var lines = new List<string>();
        foreach (OcrEngine engine in engines)
        {
            OcrResult result = await engine.RecognizeAsync(bitmap);
            lines.AddRange(result.Lines.Select(line => line.Text));
        }
        return string.Join("\n", lines);
    }

    private void CreateEngines()
    {
        if (_created) return;
        _created = true;
        var languages = OcrEngine.AvailableRecognizerLanguages;
        Windows.Globalization.Language? Find(params string[] prefixes) => prefixes
            .Select(prefix => languages.FirstOrDefault(language => language.LanguageTag.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault(language => language is not null);
        if (Find("zh-Hans", "zh-CN", "zh", "ja") is { } chinese) _chinese = OcrEngine.TryCreateFromLanguage(chinese);
        _latin = Find("en") is { } english ? OcrEngine.TryCreateFromLanguage(english) : OcrEngine.TryCreateFromUserProfileLanguages();
    }
}
