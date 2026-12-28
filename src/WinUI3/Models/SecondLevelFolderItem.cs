using IntegratedModManager.Core.Repository;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace ModFolderCopier.WinUI;

public sealed class SecondLevelFolderItem : System.ComponentModel.INotifyPropertyChanged
{
    private string _state = string.Empty;
    private ModStateTone _tone;
    private IReadOnlyList<string> _tags = [];
    private string _keysText = string.Empty;
    private string _sizeText = string.Empty;
    private string _coverPlaceholder = string.Empty;
    private ImageSource? _coverImageSource;
    private GridLength _coverPreviewHeight = new(140);
    private Thickness _coverSelectionThickness = new(0);
    private string _characterText = string.Empty;
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    public SecondLevelFolderItem(string path, List<string> files, string state)
    {
        Path = path;
        Name = System.IO.Path.GetFileName(path);
        Files = files;
        State = state;
    }

    public string Name { get; }

    public string Path { get; }

    /// <summary>The character whose folder it lies in.</summary>
    public string Character => System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(Path)) ?? string.Empty;

    public List<string> Files { get; }

    /// <summary>Takes the files and the state of a newer reading of the same folder; its size is summed again.</summary>
    public void TakeOver(SecondLevelFolderItem found)
    {
        if (!Files.SequenceEqual(found.Files))
        {
            Files.Clear();
            Files.AddRange(found.Files);
        }
        State = found.State;
        SizeBytes = null;
        CoverIsCurrent = false;
    }

    public string State
    {
        get => _state;
        set { if (_state == value) return; _state = value; Changed(nameof(State)); }
    }

    public ImageSource? CoverImageSource
    {
        get => _coverImageSource;
        set { _coverImageSource = value; Changed(nameof(CoverImageSource)); Changed(nameof(CoverPlaceholderVisibility)); }
    }

    public Visibility CoverPlaceholderVisibility => CoverImageSource is null ? Visibility.Visible : Visibility.Collapsed;

    public GridLength CoverPreviewHeight
    {
        get => _coverPreviewHeight;
        set { if (_coverPreviewHeight == value) return; _coverPreviewHeight = value; Changed(nameof(CoverPreviewHeight)); }
    }

    public Thickness CoverSelectionThickness
    {
        get => _coverSelectionThickness;
        set { if (_coverSelectionThickness == value) return; _coverSelectionThickness = value; Changed(nameof(CoverSelectionThickness)); }
    }

    /// <summary>Which file the cover shows, and which version of it (<see cref="ImageService.StampOf"/>).</summary>
    public string? CoverStamp { get; set; }

    /// <summary>False after the folder was read again, until the cover was compared with the picture there now.</summary>
    public bool CoverIsCurrent { get; set; }

    /// <summary>How wide the cover was decoded; a larger card loads it anew.</summary>
    public int CoverDecodeWidth { get; set; }

    /// <summary>The character's name while the Mods of all characters are listed, else empty.</summary>
    public string CharacterText
    {
        get => _characterText;
        set { if (_characterText == value) return; _characterText = value; Changed(nameof(CharacterText)); Changed(nameof(CharacterVisibility)); Changed(nameof(DetailLineVisibility)); }
    }

    public Visibility CharacterVisibility => _characterText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public string CoverPlaceholder
    {
        get => _coverPlaceholder;
        set { if (_coverPlaceholder == value) return; _coverPlaceholder = value; Changed(nameof(CoverPlaceholder)); }
    }

    private void Changed(string name) => PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));


    // Set by the window from the localized state text; the list colours its state pill from it.
    public ModStateTone Tone
    {
        get => _tone;
        set
        {
            if (_tone == value) return;
            _tone = value;
            Changed(nameof(Tone));
            Changed(nameof(DeployedPillVisibility));
            Changed(nameof(IdlePillVisibility));
        }
    }

    public Visibility DeployedPillVisibility => _tone == ModStateTone.Deployed ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Enabled in the game (copied or linked); the dashboard's "First steps" card asks.</summary>
    public bool IsDeployed => _tone == ModStateTone.Deployed;

    public Visibility IdlePillVisibility => _tone == ModStateTone.Deployed ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>The Mod's local tags, shown as chips under its name.</summary>
    public IReadOnlyList<string> Tags
    {
        get => _tags;
        set
        {
            _tags = value;
            Changed(nameof(Tags));
            Changed(nameof(DetailLineVisibility));
        }
    }

    /// <summary>"2 shortcuts", or empty when the Mod has no saved bindings.</summary>
    public string KeysText
    {
        get => _keysText;
        set
        {
            if (_keysText == value) return;
            _keysText = value;
            Changed(nameof(KeysText));
            Changed(nameof(DetailLineVisibility));
        }
    }

    public Visibility DetailLineVisibility => _tags.Count > 0 || _keysText.Length > 0 || _characterText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Size on disk, summed once in the background; null until then.</summary>
    public long? SizeBytes { get; set; }
    /// <summary>The files the size is made of, those in inner folders included; known with <see cref="SizeBytes"/>.</summary>
    public int FilesCount { get; set; }

    public string SizeText
    {
        get => _sizeText;
        set
        {
            if (_sizeText == value) return;
            _sizeText = value;
            Changed(nameof(SizeText));
        }
    }
}
