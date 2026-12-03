using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using WoollyDesk.Domain.Ai;

namespace WoollyDesk.App.Views;

public partial class AiFolderConsentWindow : Window
{
    private readonly IReadOnlyList<FolderChoice> _choices;

    public AiFolderConsentWindow(string provider, IReadOnlyList<AiFolderInput> folders)
    {
        InitializeComponent();
        Provider.Text = provider;
        _choices = folders.OrderBy(static folder => folder.FolderName, StringComparer.CurrentCultureIgnoreCase)
            .Select(static folder => new FolderChoice(folder))
            .ToList();
        FolderList.ItemsSource = _choices;
    }

    public IReadOnlySet<string> SelectedIds => _choices.Where(static choice => choice.IsSelected)
        .Select(static choice => choice.Id)
        .ToHashSet(StringComparer.Ordinal);

    private void SelectAll(object sender, RoutedEventArgs e) => SetAll(true);
    private void ClearAll(object sender, RoutedEventArgs e) => SetAll(false);

    private void SetAll(bool selected)
    {
        foreach (var choice in _choices)
        {
            choice.IsSelected = selected;
        }
    }

    private void Confirm(object sender, RoutedEventArgs e) => DialogResult = true;

    private sealed class FolderChoice(AiFolderInput folder) : ObservableObject
    {
        private bool _isSelected;
        public string Id => folder.FolderId;
        public string Name => folder.FolderName;
        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }
    }
}
