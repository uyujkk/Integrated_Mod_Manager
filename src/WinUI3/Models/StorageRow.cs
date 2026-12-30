namespace ModFolderCopier.WinUI;

/// <summary>What the app keeps beside the user's Mods and may be cleaned up.</summary>
public enum StorageKind { OldMods, Installs, AppUpdates, Online, Conversion }

/// <summary>A row of the settings' storage section.</summary>
/// <param name="Bytes">0 until it is known.</param>
public sealed record StorageRow(StorageKind Kind, string Header, string Description, long Bytes, string Size, string ClearText)
{
    public bool CanClear => Bytes > 0;
    public string Name => ClearText + " " + Header;
    public string AutomationId => "StorageClear_" + Kind;
}
