using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.Controls;

namespace BassMi_Exam.PageModels;

public partial class ExamInstructionsPageModel : ObservableObject, IQueryAttributable
{
    private readonly OfflineDemoExamService _examService;
    private string? _subject;
    private bool _isResume;

    [ObservableProperty]
    public partial string SessionTitle { get; set; } = "Combined sample mock";

    [ObservableProperty]
    public partial string QuestionCountText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DurationText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string InstructionsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StartButtonText { get; set; } = "Begin assessment";

    public ExamInstructionsPageModel(OfflineDemoExamService examService)
    {
        _examService = examService;
        UpdateInstructions();
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        _subject = query.TryGetValue("subject", out var subjectValue) ? subjectValue?.ToString() : null;
        _isResume = query.TryGetValue("resume", out var resumeValue) && bool.TryParse(resumeValue?.ToString(), out bool resume) && resume;
        if (_isResume)
        {
            _subject = _examService.SessionSubject;
        }
        UpdateInstructions();
    }

    private void UpdateInstructions()
    {
        bool isPractice = _subject is not null;
        int questionCount = _examService.GetQuestionCount(_subject);
        TimeSpan duration = _examService.GetSessionDuration(_subject);
        SessionTitle = isPractice ? $"{_subject} practice" : "Combined sample mock";
        QuestionCountText = isPractice
            ? $"{questionCount} sample questions in this subject"
            : $"{questionCount} sample questions across separate subject sections";
        DurationText = FormatDuration(duration);
        InstructionsText = isPractice
            ? "This timed session contains questions from this subject only. The timer uses the full-section allowance: 40 minutes for English and 26 minutes 40 seconds for each other 40-question subject. This preview contains only a few sample questions, so it is shorter than a full section. Use Previous, Next, or this subject's question palette to navigate. Your answers are saved on this device. Submitting ends the session."
            : "This is one timed mock with separate subject sections and one two-hour timer. Switch subjects with the tabs; the question palette shows only the selected subject's questions. Your answers are saved on this device. Submitting ends the session and cannot be undone.";
        StartButtonText = _isResume ? "Resume assessment" : isPractice ? "Start subject practice" : "Begin combined mock";
    }

    [RelayCommand]
    private async Task Start()
    {
        if (!_isResume)
        {
            _examService.StartNewAttempt(_subject);
        }

        await Shell.Current.GoToAsync("mock");
    }

    [RelayCommand]
    private Task Cancel() =>
        Shell.Current.GoToAsync("//student");

    private static string FormatDuration(TimeSpan duration) =>
        duration.TotalHours >= 1
            ? $"{(int)duration.TotalHours} hr {duration.Minutes} min"
            : duration.Minutes > 0
                ? $"{duration.Minutes} min {duration.Seconds} sec"
                : $"{duration.Seconds} sec";
}
