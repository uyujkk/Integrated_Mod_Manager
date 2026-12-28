using System.ComponentModel;
using IntegratedModManager.Core.Repository;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace ModFolderCopier.WinUI;

public sealed class FirstLevelFolderItem : INotifyPropertyChanged
{
    private ImageSource? _avatarImageSource;

    public FirstLevelFolderItem(string path)
    {
        Path = path;
        Name = System.IO.Path.GetFileName(path);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; }

    public string Path { get; }

    public List<SecondLevelFolderItem> Children { get; } = [];

    public int ChildrenCount => Children.Count;

    /// <summary>Takes the Mods of a newer reading of the same folder; those still there keep their entries.</summary>
    public void TakeOver(FirstLevelFolderItem found)
    {
        List<SecondLevelFolderItem> mods = RepositoryRefresh.Keep([.. Children], found.Children, mod => mod.Path, (shown, newer) => shown.TakeOver(newer));
        bool counted = mods.Count != Children.Count;
        Children.Clear();
        Children.AddRange(mods);
        if (!counted) return;
        foreach (string name in new[] { nameof(ChildrenCount), nameof(CountText) }) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    private int _activeCount;

    /// <summary>How many of its Mods are enabled.</summary>
    public int ActiveCount
    {
        get => _activeCount;
        set
        {
            if (_activeCount == value) return;
            _activeCount = value;
            foreach (string name in new[] { nameof(ActiveCount), nameof(CountText), nameof(ActiveVisibility) }) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    /// <summary>"1/3" with one of three enabled, else only how many there are.</summary>
    public string CountText => _activeCount > 0 ? $"{_activeCount}/{Children.Count}" : Children.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public Visibility ActiveVisibility => _activeCount > 0 ? Visibility.Visible : Visibility.Collapsed;

    // Shown until the avatar image loads, or when the folder has none.
    public string AvatarInitial => Name.Length == 0 ? "?"
        : char.IsHighSurrogate(Name[0]) && Name.Length > 1 ? Name[..2]
        : Name[..1].ToUpperInvariant();

    /// <summary>Which picture the avatar shows; the same one is not loaded again.</summary>
    public string? AvatarStamp { get; set; }

    public ImageSource? AvatarImageSource
    {
        get => _avatarImageSource;
        set
        {
            if (ReferenceEquals(_avatarImageSource, value)) return;
            _avatarImageSource = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AvatarImageSource)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AvatarPlaceholderVisibility)));
        }
    }

    public Visibility AvatarPlaceholderVisibility => AvatarImageSource is null ? Visibility.Visible : Visibility.Collapsed;
}
