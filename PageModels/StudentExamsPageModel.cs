using System.Collections.ObjectModel;
using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BassMi_Exam.PageModels;

public partial class StudentExamsPageModel : ObservableObject
{
    private readonly SupabaseAuthService _authService;
    public ObservableCollection<StudentAvailableExamItem> Exams { get; } = [];
    public ObservableCollection<StudentActiveExamItem> ActiveAttempts { get; } = [];

    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string StatusMessage { get; set; } = string.Empty;
    public bool IsNotBusy => !IsBusy;

    public StudentExamsPageModel(SupabaseAuthService authService) => _authService = authService;
    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(IsNotBusy));

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            var exams = await _authService.GetAvailableExamsAsync();
            var active = await _authService.GetMyActiveExamAttemptsAsync();
            Exams.Clear();
            foreach (var exam in exams) Exams.Add(new StudentAvailableExamItem(exam));
            ActiveAttempts.Clear();
            foreach (var attempt in active) ActiveAttempts.Add(new StudentActiveExamItem(attempt));
        }
        catch (Exception exception)
        {
            StatusMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task StartExam(StudentAvailableExamItem exam)
    {
        if (IsBusy) return;
        if (!await Shell.Current.DisplayAlertAsync("Start exam?",
            $"{exam.Title}\n{exam.QuestionCount} questions · {exam.DurationMinutes} minutes · {exam.MaxAttempts} maximum attempt(s). Your answers are saved online. The result stays pending until admin release.",
            "Start exam", "Cancel")) return;

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            Guid attemptId = await _authService.StartPublishedExamAsync(exam.Id);
            await Shell.Current.GoToAsync($"onlineexam?attemptId={attemptId}");
        }
        catch (Exception exception)
        {
            StatusMessage = exception.Message;
            await LoadCoreAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task ResumeExam(StudentActiveExamItem attempt) =>
        Shell.Current.GoToAsync($"onlineexam?attemptId={attempt.AttemptId}");

    private async Task LoadCoreAsync()
    {
        var exams = await _authService.GetAvailableExamsAsync();
        Exams.Clear();
        foreach (var exam in exams) Exams.Add(new StudentAvailableExamItem(exam));
    }
}

public sealed record StudentAvailableExamItem(Guid Id, string Title, string Description, string CourseName,
    int DurationMinutes, int TotalMarks, int PassMark, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt,
    int MaxAttempts, int QuestionCount)
{
    public StudentAvailableExamItem(AvailableExamInfo exam) : this(exam.Id, exam.Title, exam.Description,
        exam.CourseName, exam.DurationMinutes, exam.TotalMarks, exam.PassMark, exam.StartsAt,
        exam.EndsAt, exam.MaxAttempts, exam.QuestionCount) { }
    public string DetailsText => $"{CourseName} · {QuestionCount} questions · {DurationMinutes} min · {TotalMarks} marks";
    public string ScheduleText => $"Closes {EndsAt?.ToLocalTime().ToString("dd MMM yyyy h:mm tt") ?? "when closed by admin"} · {MaxAttempts} attempt(s) allowed";
}

public sealed record StudentActiveExamItem(Guid AttemptId, string ExamTitle, DateTimeOffset StartedAt, int DurationMinutes)
{
    public StudentActiveExamItem(ActiveExamAttemptInfo item) : this(item.AttemptId, item.ExamTitle, item.StartedAt, item.DurationMinutes) { }
    public string ResumeText => $"Started {StartedAt.ToLocalTime():g} · {DurationMinutes} minutes";
}
