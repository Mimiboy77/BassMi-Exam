using CommunityToolkit.Mvvm.ComponentModel;

namespace BassMi_Exam.Models;

public partial class QuestionPaletteItem : ObservableObject
{
    public int QuestionNumber { get; init; }
    public int QuestionIndex { get; init; }

    [ObservableProperty]
    public partial bool IsCurrent { get; set; }

    [ObservableProperty]
    public partial bool IsAnswered { get; set; }

    [ObservableProperty]
    public partial bool IsFlagged { get; set; }

    public string Status => IsCurrent ? "Current" : IsFlagged ? "Flagged" : IsAnswered ? "Answered" : "Unanswered";
    public string Marker => IsFlagged ? "⚑" : IsAnswered ? "✓" : string.Empty;
    public string AccessibilityLabel => $"Question {QuestionNumber}, {Status}";
    public Color FillColor => IsCurrent ? Color.FromArgb("#0B6E4F") : IsFlagged ? Color.FromArgb("#FFF2D8") : IsAnswered ? Color.FromArgb("#E6F4ED") : Colors.White;
    public Color TextColor => IsCurrent ? Colors.White : IsFlagged ? Color.FromArgb("#8A5B00") : IsAnswered ? Color.FromArgb("#0B6E4F") : Color.FromArgb("#1A1A1A");
    public Color OutlineColor => IsCurrent ? Color.FromArgb("#0B6E4F") : IsFlagged ? Color.FromArgb("#D89B16") : IsAnswered ? Color.FromArgb("#A8D8C0") : Color.FromArgb("#E5E7EB");

    partial void OnIsCurrentChanged(bool value) => NotifyVisualStateChanged();
    partial void OnIsAnsweredChanged(bool value) => NotifyVisualStateChanged();
    partial void OnIsFlaggedChanged(bool value) => NotifyVisualStateChanged();

    private void NotifyVisualStateChanged()
    {
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(Marker));
        OnPropertyChanged(nameof(AccessibilityLabel));
        OnPropertyChanged(nameof(FillColor));
        OnPropertyChanged(nameof(TextColor));
        OnPropertyChanged(nameof(OutlineColor));
    }
}
