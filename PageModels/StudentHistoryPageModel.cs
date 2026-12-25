using System.Collections.ObjectModel;
using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BassMi_Exam.PageModels;

public partial class StudentHistoryPageModel : ObservableObject
{
    private readonly SupabaseAuthService _authService;
    private readonly OfflineDemoExamService _offlineExamService;

    public ObservableCollection<StudentHistoryItem> Attempts { get; } = [];

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    public StudentHistoryPageModel(SupabaseAuthService authService, OfflineDemoExamService offlineExamService)
    {
        _authService = authService;
        _offlineExamService = offlineExamService;
    }

    public async Task LoadAsync()
    {
        if (IsBusy)
            return;

        IsBusy = true;
        StatusMessage = string.Empty;
        Attempts.Clear();
        foreach (var attempt in _offlineExamService.AttemptHistory)
        {
            bool isMock = attempt.Title.Contains("mock", StringComparison.OrdinalIgnoreCase);
            Attempts.Add(new StudentHistoryItem(
                attempt.Title,
                "Offline preview",
                isMock ? "Not submitted" : "Practice completed",
                isMock ? "Hidden" : $"{attempt.Score}/{attempt.TotalQuestions}",
                attempt.SubmittedAt.ToLocalTime().ToString("dd MMM yyyy, h:mm tt")));
        }

        try
        {
            var attempts = await _authService.GetStudentHistoryAsync();
            foreach (var attempt in attempts)
            {
                string result = attempt.Score is not null && (attempt.TotalMarks ?? attempt.TotalQuestions) is int maximum
                    ? $"{attempt.Score}/{maximum} marks"
                    : attempt.Status == "in_progress" ? "In progress" : "Pending release";
                string state = attempt.ResultReleasedAt is not null
                    ? "Result released"
                    : attempt.Status == "in_progress" ? "In progress" : "Awaiting release";
                DateTimeOffset date = attempt.SubmittedAt ?? attempt.ResultReleasedAt ?? DateTimeOffset.UtcNow;
                Attempts.Add(new StudentHistoryItem(
                    attempt.Mode switch { "mock" => "Full mock exam", "exam" => "Online exam", _ => "Subject practice" },
                    "Online assessment",
                    state,
                    result,
                    date.ToLocalTime().ToString("dd MMM yyyy, h:mm tt")));
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or SupabaseRequestException or InvalidOperationException)
        {
            if (Attempts.Count == 0)
                StatusMessage = exception.Message;
            else
                StatusMessage = "Showing saved offline preview history. Sign in with internet access to load online attempts.";
        }
        finally
        {
            IsBusy = false;
        }
    }
}

public sealed record StudentHistoryItem(string Title, string Type, string Status, string Result, string DateText);
