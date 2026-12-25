using CommunityToolkit.Mvvm.ComponentModel;

namespace BassMi_Exam.Models;

public sealed record DemoQuestion(
    int Id,
    string Subject,
    string Prompt,
    IReadOnlyList<string> Options,
    int CorrectOptionIndex,
    string Explanation);

public partial class DemoAnswerOption : ObservableObject
{
    public int Index { get; init; }
    public string Letter => ((char)('A' + Index)).ToString();
    public string Text { get; init; } = string.Empty;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}
