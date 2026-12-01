using CommunityToolkit.Mvvm.ComponentModel;
using WoollyDesk.Application.Matching;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Folders;

namespace WoollyDesk.App.ViewModels;

public sealed partial class AiSuggestionRow : ObservableObject
{
    public AiSuggestionRow(MatchingSuggestion suggestion)
    {
        FolderId = suggestion.FolderId;
        FolderName = suggestion.FolderName;
        Reason = suggestion.Reason ?? (suggestion.Category is null ? "规则与 AI 均未能可靠判断" : string.Empty);
        SourceText = suggestion.Source switch
        {
            SuggestionSource.Ai => "AI",
            SuggestionSource.UserHistory => "历史确认",
            _ => "本地规则",
        };
        ConfidenceText = suggestion.Category is null ? "—" : $"{suggestion.Confidence:P0}";
        _selectedCategory = CategoryOption.For(suggestion.Category);
        StatusText = suggestion.Category is null ? "需要人工选择" : "待确认";
    }

    public string FolderId { get; }

    public string FolderName { get; }

    public string Reason { get; }

    public string SourceText { get; }

    public string ConfidenceText { get; }

    [ObservableProperty]
    private CategoryOption? _selectedCategory;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPending))]
    private bool _isAccepted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPending))]
    private bool _isRejected;

    [ObservableProperty]
    private string _statusText;

    public bool IsPending => !IsAccepted && !IsRejected;

    public bool CanAccept => SelectedCategory?.Id is not null && !IsRejected && !IsAccepted;

    public void MarkAccepted()
    {
        IsAccepted = true;
        IsRejected = false;
        StatusText = "已接受";
    }

    public void MarkRejected()
    {
        IsRejected = true;
        IsAccepted = false;
        StatusText = "已忽略";
    }

    partial void OnSelectedCategoryChanged(CategoryOption? value)
    {
        if (!IsAccepted && !IsRejected)
        {
            StatusText = value?.Id is null ? "需要人工选择" : "待确认";
            OnPropertyChanged(nameof(CanAccept));
        }
    }

    partial void OnIsAcceptedChanged(bool value) => OnPropertyChanged(nameof(CanAccept));

    partial void OnIsRejectedChanged(bool value) => OnPropertyChanged(nameof(CanAccept));
}