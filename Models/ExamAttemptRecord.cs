namespace BassMi_Exam.Models;

public sealed class ExamAttemptRecord
{
    public string Title { get; set; } = string.Empty;
    public int Score { get; set; }
    public int TotalQuestions { get; set; }
    public int AnsweredQuestions { get; set; }
    public DateTimeOffset SubmittedAt { get; set; }
}
