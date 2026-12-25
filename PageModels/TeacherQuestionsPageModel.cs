using System.Collections.ObjectModel;
using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BassMi_Exam.PageModels;

public partial class TeacherQuestionsPageModel : ObservableObject
{
    private readonly SupabaseAuthService _authService;
    private Guid _subjectId;

    public ObservableCollection<TeacherQuestionItem> Questions { get; } = [];
    public IReadOnlyList<string> AnswerLabels { get; } = ["A", "B", "C", "D"];
    public bool IsNotBusy => !IsBusy;

    [ObservableProperty]
    public partial string SubjectName { get; set; } = "Assigned subject";

    [ObservableProperty]
    public partial string Prompt { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string OptionA { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string OptionB { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string OptionC { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string OptionD { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int CorrectAnswerIndex { get; set; } = -1;

    [ObservableProperty]
    public partial string Explanation { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    public TeacherQuestionsPageModel(SupabaseAuthService authService) => _authService = authService;

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(IsNotBusy));

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (IsBusy)
            return;

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            var role = await _authService.GetMyRoleAsync();
            if (role.Role != "teacher" || !Guid.TryParse(role.AssignedSubjectId, out _subjectId))
                throw new InvalidOperationException("This account does not have an active teacher subject assignment. Ask an administrator to assign one.");

            var subjects = await _authService.GetSubjectsAsync();
            SubjectName = subjects.SingleOrDefault(subject => Guid.Parse(subject.Id) == _subjectId)?.Name
                ?? throw new InvalidOperationException("Your assigned subject is inactive or unavailable. Ask an administrator to check it.");

            var questions = await _authService.GetTeacherQuestionsAsync();
            Questions.Clear();
            foreach (var question in questions)
                Questions.Add(new TeacherQuestionItem(question));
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
    private async Task SignOut()
    {
        await _authService.SignOutAsync();
        if (Shell.Current is AppShell appShell)
            appShell.ShowAuthenticationShell();
        await Shell.Current.GoToAsync("//login");
    }

    [RelayCommand]
    private async Task SubmitQuestion()
    {
        if (IsBusy)
            return;
        if (string.IsNullOrWhiteSpace(Prompt)
            || new[] { OptionA, OptionB, OptionC, OptionD }.Any(string.IsNullOrWhiteSpace)
            || CorrectAnswerIndex is < 0 or > 3)
        {
            StatusMessage = "Enter the question, all four options, and select the correct answer.";
            return;
        }
        if (_subjectId == Guid.Empty)
        {
            StatusMessage = "Your subject assignment has not loaded. Refresh and try again.";
            return;
        }

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            await _authService.SubmitTeacherQuestionAsync(_subjectId, Prompt,
                [OptionA.Trim(), OptionB.Trim(), OptionC.Trim(), OptionD.Trim()], CorrectAnswerIndex, Explanation);
            Prompt = string.Empty;
            OptionA = string.Empty;
            OptionB = string.Empty;
            OptionC = string.Empty;
            OptionD = string.Empty;
            Explanation = string.Empty;
            CorrectAnswerIndex = -1;
            StatusMessage = "Question submitted for administrator review. It will not appear in the student bank until it is approved and released.";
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
        var questions = await _authService.GetTeacherQuestionsAsync();
        Questions.Clear();
        foreach (var question in questions)
            Questions.Add(new TeacherQuestionItem(question));
    }
}

public sealed record TeacherQuestionItem(Guid Id, string Prompt, string Status, string? ReviewNote, DateTimeOffset CreatedAt)
{
    public TeacherQuestionItem(TeacherQuestionInfo question) : this(question.Id, question.Prompt,
        question.Status, question.ReviewNote, question.CreatedAt) { }

    public string StatusText => Status switch
    {
        "pending_review" => "Waiting for admin review",
        "approved" => "Approved",
        "rejected" => "Changes requested",
        "archived" => "Archived",
        _ => "Draft"
    };

    public bool HasReviewNote => !string.IsNullOrWhiteSpace(ReviewNote);
}
