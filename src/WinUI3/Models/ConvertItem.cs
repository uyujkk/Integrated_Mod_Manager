using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace ModFolderCopier.WinUI;

/// <summary>A Mod on the Convert page.</summary>
public sealed class ConvertItem(string path, List<string> files) : INotifyPropertyChanged
{
    private ImageSource? _image;
    private string _state = string.Empty;
    private string _details = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(path)) ?? string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Path { get; } = path;

    public List<string> Files { get; } = files;

    public string Name { get; } = System.IO.Path.GetFileName(path);

    public string Character { get; } = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(path)) ?? string.Empty;

    /// <summary>One of the same name is in the other repository.</summary>
    public bool IsThere { get; set; }

    /// <summary>What is there was made by an older version of the plugin and gains from being made again.</summary>
    public bool IsOutdated { get; set; }

    public bool ImageAsked { get; set; }

    /// <summary>The language and the versions of its files the row was made from; another one makes a new row.</summary>
    public string Stamp { get; set; } = string.Empty;

    public ImageSource? Image
    {
        get => _image;
        set { _image = value; Changed(nameof(Image)); }
    }

    /// <summary>Its character, its size and what it holds; the last ones once they were counted.</summary>
    public string Details
    {
        get => _details;
        set { _details = value; Changed(nameof(Details)); }
    }

    /// <summary>Converted, waiting or being worked on; empty otherwise.</summary>
    public string State
    {
        get => _state;
        set { if (_state == value) return; _state = value; Changed(nameof(State)); Changed(nameof(StateVisibility)); }
    }

    public Visibility StateVisibility => _state.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    private void Changed(string name) => PropertyChanged?.Invoke(this, new(name));
}
