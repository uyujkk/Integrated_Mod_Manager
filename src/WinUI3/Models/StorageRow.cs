namespace ModFolderCopier.WinUI;

/// <summary>What the app keeps beside the user's Mods and may be cleaned up.</summary>
public enum StorageKind { OldMods, Installs, AppUpdates, Online, Conversion }

/// <summary>A row of the settings' storage section.</summary>
public sealed record StorageRow(StorageKind Kind, string Header, string Description, string Size, string ClearText, bool CanClear)
{
    public string Name => ClearText + " " + Header;
    public string AutomationId => "StorageClear_" + Kind;
}
