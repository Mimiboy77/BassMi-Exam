namespace BassMi_Exam.Models;

public sealed class QuestionReviewItem
{
    public int QuestionNumber { get; init; }
    public string Subject { get; init; } = string.Empty;
    public string Heading => $"{Subject} · Question {QuestionNumber}";
    public string Prompt { get; init; } = string.Empty;
    public string StatusText { get; init; } = string.Empty;
    public bool IsAnswered { get; init; }
    public bool IsCorrect { get; init; }
    public string YourAnswerText { get; init; } = string.Empty;
    public string CorrectAnswerText { get; init; } = string.Empty;
    public string Explanation { get; init; } = string.Empty;
}
