using System.Collections.ObjectModel;
using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BassMi_Exam.PageModels;

public partial class AdminQuestionsPageModel : ObservableObject
{
    private readonly SupabaseAuthService _authService;
    private List<AdminQuestionItem> _allQuestions = [];

    public ObservableCollection<AdminQuestionItem> Questions { get; } = [];

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    public int PendingCount => _allQuestions.Count(question => question.IsPendingReview);
    public int AwaitingReleaseCount => _allQuestions.Count(question => question.CanRelease);
    public string EmptyMessage => IsBusy ? "Loading question bank..." : "No questions are waiting for review or release.";

    public AdminQuestionsPageModel(SupabaseAuthService authService) => _authService = authService;

    partial void OnSearchTextChanged(string value) => ApplySearch();
    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(EmptyMessage));

    public async Task LoadAsync()
    {
        if (IsBusy)
            return;

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            var questions = await _authService.GetAdminQuestionQueueAsync();
            _allQuestions = questions.Select(question => new AdminQuestionItem(question)).ToList();
            OnPropertyChanged(nameof(PendingCount));
            OnPropertyChanged(nameof(AwaitingReleaseCount));
            ApplySearch();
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
    private async Task ApproveQuestion(AdminQuestionItem question) => await ReviewQuestionAsync(question, approve: true);

    [RelayCommand]
    private async Task RejectQuestion(AdminQuestionItem question)
    {
        bool confirmed = await Shell.Current.DisplayAlertAsync(
            "Reject question?",
            "The teacher will be notified that this question needs changes.",
            "Reject", "Cancel");
        if (confirmed)
            await ReviewQuestionAsync(question, approve: false);
    }

    private async Task ReviewQuestionAsync(AdminQuestionItem question, bool approve)
    {
        if (IsBusy || !question.IsPendingReview)
            return;

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            int changed = await _authService.ReviewAdminQuestionAsync(question.Id, approve, question.ReviewNote);
            if (changed != 1)
                throw new InvalidOperationException("The question was not updated. Refresh the queue and try again.");
            StatusMessage = approve ? "Question approved. Release it when ready for students." : "Question rejected and the teacher was notified.";
            await LoadQuestionsCoreAsync();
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
    private async Task ReleaseQuestion(AdminQuestionItem question)
    {
        if (IsBusy || !question.CanRelease)
            return;

        bool confirmed = await Shell.Current.DisplayAlertAsync(
            "Release question now?",
            $"This will make the approved question for {question.SubjectName} available to students who sync online.",
            "Release now", "Cancel");
        if (!confirmed)
            return;

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            int changed = await _authService.ReleaseAdminQuestionNowAsync(question.Id);
            if (changed != 1)
                throw new InvalidOperationException("The question was not released. Refresh the queue and try again.");
            StatusMessage = "Question released. Students can download it the next time they sync.";
            await LoadQuestionsCoreAsync();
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

    private async Task LoadQuestionsCoreAsync()
    {
        var questions = await _authService.GetAdminQuestionQueueAsync();
        _allQuestions = questions.Select(question => new AdminQuestionItem(question)).ToList();
        OnPropertyChanged(nameof(PendingCount));
        OnPropertyChanged(nameof(AwaitingReleaseCount));
        ApplySearch();
    }

    private void ApplySearch()
    {
        IEnumerable<AdminQuestionItem> filtered = _allQuestions;
        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            string search = SearchText.Trim();
            filtered = filtered.Where(question => question.Prompt.Contains(search, StringComparison.OrdinalIgnoreCase)
                || question.SubjectName.Contains(search, StringComparison.OrdinalIgnoreCase)
                || question.TeacherName.Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        Questions.Clear();
        foreach (var question in filtered)
            Questions.Add(question);
        OnPropertyChanged(nameof(EmptyMessage));
    }
}

public sealed record AdminQuestionItem(
    Guid Id,
    string TeacherName,
    string SubjectName,
    string Prompt,
    IReadOnlyList<string> Options,
    string Status,
    DateTimeOffset? ReleaseAt,
    DateTimeOffset CreatedAt,
    string? ReviewNote,
    int? CorrectOptionIndex,
    string Explanation)
{
    public AdminQuestionItem(AdminQuestionInfo question) : this(question.Id, question.TeacherName,
        question.SubjectName, question.Prompt, question.Options, question.Status, question.ReleaseAt,
        question.CreatedAt, question.ReviewNote, question.CorrectOptionIndex, question.Explanation) { }

    public bool IsPendingReview => Status == "pending_review";
    public bool HasReviewNote => !string.IsNullOrWhiteSpace(ReviewNote);
    public bool CanRelease => Status == "approved" && (ReleaseAt is null || ReleaseAt > DateTimeOffset.UtcNow);
    public string StatusText => IsPendingReview ? "Pending review" : CanRelease ? "Approved · not released" : "Released";
    public string SubmittedByText => $"{SubjectName} · submitted by {TeacherName} · {CreatedAt.ToLocalTime():g}";
    public string AnswerText => CorrectOptionIndex is >= 0 && CorrectOptionIndex < Options.Count
        ? $"Correct answer: {Options[CorrectOptionIndex.Value]}"
        : "Answer key missing or invalid";
    public string OptionsText => string.Join(Environment.NewLine,
        Options.Select((option, index) => $"{(char)('A' + index)}. {option}"));
    public string ReleaseText => CanRelease ? "Approved question is not yet available to students." : "";
}
