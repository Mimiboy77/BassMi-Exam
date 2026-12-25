using CommunityToolkit.Mvvm.ComponentModel;

namespace BassMi_Exam.Models;

public partial class SubjectCombinationOption : ObservableObject
{
    public string Subject { get; init; } = string.Empty;
    public bool IsSuggested { get; init; }
    public bool CanSelect { get; init; } = true;
    public string AvailabilityText { get; init; } = string.Empty;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public string RecommendationLabel => IsSuggested ? "Suggested" : string.Empty;
    public Color FillColor => IsSelected ? Color.FromArgb("#E6F4ED") : Colors.White;
    public Color OutlineColor => IsSelected ? Color.FromArgb("#0B6E4F") : Color.FromArgb("#E5E7EB");

    partial void OnIsSelectedChanged(bool value)
    {
        OnPropertyChanged(nameof(FillColor));
        OnPropertyChanged(nameof(OutlineColor));
    }
}
