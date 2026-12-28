using IntegratedModManager.Core.Repository;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace ModFolderCopier.WinUI;

/// <summary>How the page spends its room: one toolbar row while it fits, filters beside the search, and the size of the covers.</summary>
public sealed partial class WorkspacePage
{
    private Grid? _localSearchRow;
    private DropDownButton? _coverSizeButton;
    private bool? _modCardWide;

    private static double WidthOf(UIElement element)
    {
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return element.DesiredSize.Width;
    }

    // Title, picker, views and commands share a row when their labels fit; without the title, which the navigation says as
    // well, if that is what it takes. Else the views get a row of their own.
    private void ArrangeRepositoryToolbar(double width)
    {
        double room = width - RepositoryToolbarCard.Padding.Left - RepositoryToolbarCard.Padding.Right - 2;
        WorkspaceTitleTextBlock.Visibility = Visibility.Visible;
        double views = WidthOf(RepositoryViewButtonsPanel) + WidthOf(RepositoryCommandBar) + 2 * RepositoryHeaderGrid.ColumnSpacing + 8;
        bool oneRow = width >= 720 && WidthOf(RepositoryPickerGrid) + views <= room;
        if (!oneRow && width >= 720)
        {
            WorkspaceTitleTextBlock.Visibility = Visibility.Collapsed;
            oneRow = WidthOf(RepositoryPickerGrid) + views <= room;
            if (!oneRow) WorkspaceTitleTextBlock.Visibility = Visibility.Visible;
        }
        RepositoryHeaderGrid.RowDefinitions.Clear();
        RepositoryHeaderGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (!oneRow) RepositoryHeaderGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RepositoryHeaderGrid.RowSpacing = oneRow ? 0 : 8;
        RepositoryHeaderGrid.ColumnDefinitions[0].Width = oneRow ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        RepositoryHeaderGrid.ColumnDefinitions[1].Width = oneRow ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        Place(RepositoryViewButtonsPanel, oneRow ? 0 : 1, oneRow ? 1 : 0, oneRow ? 1 : 3);
        RepositoryViewButtonsPanel.Margin = new Thickness(oneRow ? 8 : 0, 0, 0, 0);
        Place(RepositoryCommandBar, 0, 2);
    }

    private void InitializeCoverSize(Grid row)
    {
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _coverSizeButton = new DropDownButton { MinHeight = 36, Padding = new Thickness(10, 5, 8, 6), Content = new FontIcon { Glyph = "\uE8B9", FontSize = 16 } };
        AutomationProperties.SetAutomationId(_coverSizeButton, "CoverSizeButton");
        _coverSizeButton.Click += (_, _) =>
        {
            var menu = new MenuFlyout();
            foreach (RepositoryCoverSize size in Enum.GetValues<RepositoryCoverSize>())
            {
                var item = new RadioMenuFlyoutItem { Text = T(size == RepositoryCoverSize.Small ? "RepositoryWorkspace.CoverSmall" : size == RepositoryCoverSize.Large ? "RepositoryWorkspace.CoverLarge" : "RepositoryWorkspace.CoverMedium"), IsChecked = _modList.CoverSize == size };
                item.Click += (_, _) =>
                {
                    _modList.CoverSize = size;
                    QueueRepositoryCoverLayoutV4();
                    _host.SaveShellConfig();
                };
                menu.Items.Add(item);
            }
            menu.ShowAt(_coverSizeButton);
        };
        Grid.SetColumn(_coverSizeButton, row.ColumnDefinitions.Count - 1);
        row.Children.Add(_coverSizeButton);
    }

    private void UpdateCoverSizeButton()
    {
        if (_coverSizeButton is null) return;
        _coverSizeButton.Visibility = _modList.View == RepositoryWorkspaceView.Covers ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(_coverSizeButton, T("RepositoryWorkspace.CoverSize"));
        ToolTipService.SetToolTip(_coverSizeButton, T("RepositoryWorkspace.CoverSize"));
        ArrangeModCard();
    }

    // The state chips lie left of the search while that leaves it room; the switch for several Mods is then in the heading.
    private void ArrangeModCard()
    {
        if (_localSearchRow is null || ModCard.ActualWidth <= 0) return;
        // 150 for typing, and what the buttons beside it take in this language.
        double needed = WidthOf(RepositoryStateChipsPanel) + ModCardGrid.ColumnSpacing + 150 + ModCard.Padding.Left + ModCard.Padding.Right + 2
            + _localSearchRow.Children.OfType<Button>().Where(button => button.Visibility == Visibility.Visible).Sum(button => WidthOf(button) + _localSearchRow.ColumnSpacing);
        bool wide = ModCard.ActualWidth >= needed;
        if (wide == _modCardWide) return;
        _modCardWide = wide;
        Place(RepositoryStateRow, wide ? 1 : 2, 0, wide ? 1 : 2);
        Place(_localSearchRow, 1, wide ? 1 : 0, wide ? 1 : 2);
        ModCardGrid.RowDefinitions[2].Height = wide ? new GridLength(0) : GridLength.Auto;
        if (wide) RepositoryMove(CharacterMultipleModsToggle, CharacterMultipleModsHost);
        else RepositoryMove(CharacterMultipleModsToggle, RepositoryStateRow, 0, 1);
    }

    // --- The Mods of all characters ---

    private void OnAllCharactersClicked(object sender, RoutedEventArgs e) => ShowAllCharacters();

    /// <summary>Lists the Mods of every character at once. What acts on one character asks for one again.</summary>
    internal void ShowAllCharacters()
    {
        _services.Workspace.Characters.ShowsAll = true;
        if (FirstLevelListView.SelectedItem is not null) FirstLevelListView.SelectedItem = null;
        else SelectCharacter(null);
    }

    // The list's selection, or none while all are shown.
    private void SelectCharacter(FirstLevelFolderItem? character)
    {
        CharacterListViewModel characters = _services.Workspace.Characters;
        if (character is not null) characters.ShowsAll = false;
        characters.Selected = character;
        if (character is null && characters.ShowsAll) PopulateSecondLevelList([.. characters.All.SelectMany(item => item.Children)], T("RepositoryWorkspace.AllCharacters"), preserveStatus: false);
        else PopulateSecondLevelList(character);
        UpdateCharacterHeaderActions();
        RefreshAllCharactersButton();
        _repositoryModSearch?.SetValue(TextBox.PlaceholderTextProperty, ModSearchHint());
    }

    private void RefreshAllCharactersButton()
    {
        CharacterListViewModel characters = _services.Workspace.Characters;
        AllCharactersButton.IsChecked = characters.ShowsAll;
        AllCharactersTextBlock.Text = T("RepositoryWorkspace.AllCharacters");
        int count = characters.All.Sum(item => item.Children.Count);
        AllCharactersCountTextBlock.Text = count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        AutomationProperties.SetName(AllCharactersButton, T("RepositoryWorkspace.AllCharacters") + " · " + count);
    }

    private string ModSearchHint() => T(_services.Workspace.Characters.ShowsAll ? "RepositoryWorkspace.SearchMods" : "RepositoryWorkspace.SearchThisCharacterSMods");

    private string ModListTitle() => _services.Workspace.Characters.ShowsAll ? T("RepositoryWorkspace.AllCharacters")
        : _services.Workspace.Characters.Selected is { } role ? role.Name : T("RepositoryWorkspace.ModFiles");
}
