using CommunityToolkit.Mvvm.ComponentModel;

namespace BassMi_Exam.Models;

public partial class SubjectSectionTab : ObservableObject
{
    public string Subject { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public Color FillColor => IsSelected ? Color.FromArgb("#0B6E4F") : Colors.White;
    public Color TextColor => IsSelected ? Colors.White : Color.FromArgb("#1A1A1A");
    public Color OutlineColor => IsSelected ? Color.FromArgb("#0B6E4F") : Color.FromArgb("#E5E7EB");

    partial void OnIsSelectedChanged(bool value)
    {
        OnPropertyChanged(nameof(FillColor));
        OnPropertyChanged(nameof(TextColor));
        OnPropertyChanged(nameof(OutlineColor));
    }
}
