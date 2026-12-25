using BassMi_Exam.Models;
using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;

namespace BassMi_Exam.PageModels;

public partial class FullMockExamPageModel : ObservableObject
{
    private readonly OfflineDemoExamService _examService;

    [ObservableProperty]
    public partial DemoQuestion CurrentQuestion { get; set; } = null!;

    [ObservableProperty]
    public partial ObservableCollection<DemoAnswerOption> AnswerOptions { get; set; } = [];

    [ObservableProperty]
    public partial ObservableCollection<QuestionPaletteItem> QuestionPalette { get; set; } = [];

    [ObservableProperty]
    public partial ObservableCollection<SubjectSectionTab> SubjectTabs { get; set; } = [];

    [ObservableProperty]
    public partial bool IsSubjectTabsVisible { get; set; }

    [ObservableProperty]
    public partial string PaletteTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AnswerStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ReviewUnansweredText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasUnansweredQuestions { get; set; }

    [ObservableProperty]
    public partial string ProgressText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AssessmentModeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TimerCaption { get; set; } = string.Empty;

    [ObservableProperty]
    public partial double Progress { get; set; }

    [ObservableProperty]
    public partial string TimerText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsFlagged { get; set; }

    public string FlagButtonText => IsFlagged ? "Marked for review" : "Flag for review";

    [ObservableProperty]
    public partial bool CanGoPrevious { get; set; }

    [ObservableProperty]
    public partial bool CanGoNext { get; set; }

    public FullMockExamPageModel(OfflineDemoExamService examService)
    {
        _examService = examService;
        SubjectTabs = new ObservableCollection<SubjectSectionTab>(
            _examService.Questions
                .GroupBy(question => question.Subject)
                .Select(group => new SubjectSectionTab
                {
                    Subject = group.Key,
                    Label = $"{GetShortSubjectName(group.Key)} {group.Count()}/{GetFullExamQuestionCount(group.Key)}"
                }));
        IsSubjectTabsVisible = !_examService.IsPractice;
        LoadCurrentQuestion();
    }

    private void LoadCurrentQuestion()
    {
        CurrentQuestion = _examService.CurrentQuestion;
        var selectedOption = _examService.GetSelectedOption(CurrentQuestion.Id);
        AnswerOptions = new ObservableCollection<DemoAnswerOption>(
            CurrentQuestion.Options.Select((text, index) => new DemoAnswerOption
            {
                Index = index,
                Text = text,
                IsSelected = selectedOption == index
            }));
        ProgressText = $"Question {_examService.CurrentQuestionIndex + 1} of {_examService.Questions.Count}";
        AssessmentModeText = _examService.SessionTitle;
        TimerCaption = "TIME LEFT";
        foreach (var tab in SubjectTabs)
            tab.IsSelected = tab.Subject == CurrentQuestion.Subject;
        var currentSubjectQuestions = _examService.Questions
            .Select((question, index) => new { question, index })
            .Where(item => item.question.Subject == CurrentQuestion.Subject)
            .ToList();
        PaletteTitle = $"{CurrentQuestion.Subject} questions · {currentSubjectQuestions.Count} sample / {GetFullExamQuestionCount(CurrentQuestion.Subject)}";
        QuestionPalette = new ObservableCollection<QuestionPaletteItem>(
            currentSubjectQuestions.Select((item, subjectIndex) => new QuestionPaletteItem
            {
                QuestionNumber = subjectIndex + 1,
                QuestionIndex = item.index,
                IsCurrent = item.question.Id == CurrentQuestion.Id,
                IsAnswered = _examService.GetSelectedOption(item.question.Id).HasValue,
                IsFlagged = _examService.IsFlagged(item.question.Id)
            }));
        Progress = (double)(_examService.CurrentQuestionIndex + 1) / _examService.Questions.Count;
        IsFlagged = _examService.IsFlagged(CurrentQuestion.Id);
        CanGoPrevious = _examService.CurrentQuestionIndex > 0;
        CanGoNext = _examService.CurrentQuestionIndex < _examService.Questions.Count - 1;
        AnswerStatusText = $"{_examService.AnsweredCount} answered  ·  {_examService.UnansweredCount} unanswered";
        HasUnansweredQuestions = _examService.UnansweredCount > 0;
        ReviewUnansweredText = $"Go to unanswered ({_examService.UnansweredCount})";

        UpdateTimer();
    }

    [RelayCommand]
    private void SelectAnswer(DemoAnswerOption option)
    {
        _examService.SaveAnswer(CurrentQuestion.Id, option.Index);
        LoadCurrentQuestion();
    }

    [RelayCommand]
    private void Previous()
    {
        if (CanGoPrevious)
            _examService.MoveToQuestion(_examService.CurrentQuestionIndex - 1);
        LoadCurrentQuestion();
    }

    [RelayCommand]
    private void Next()
    {
        if (_examService.CurrentQuestionIndex < _examService.Questions.Count - 1)
            _examService.MoveToQuestion(_examService.CurrentQuestionIndex + 1);
        LoadCurrentQuestion();
    }

    [RelayCommand]
    private void ToggleFlag()
    {
        IsFlagged = _examService.ToggleFlag(CurrentQuestion.Id);
        LoadCurrentQuestion();
    }

    [RelayCommand]
    private void NavigateToQuestion(QuestionPaletteItem item)
    {
        _examService.MoveToQuestion(item.QuestionIndex);
        LoadCurrentQuestion();
    }

    [RelayCommand]
    private void SelectSubject(SubjectSectionTab tab)
    {
        int index = _examService.Questions.ToList().FindIndex(question => question.Subject == tab.Subject);
        if (index < 0)
            return;

        _examService.MoveToQuestion(index);
        LoadCurrentQuestion();
    }

    [RelayCommand]
    private void GoToFirstUnanswered()
    {
        int index = _examService.Questions
            .Select((question, questionIndex) => new { question, questionIndex })
            .Where(item => !_examService.GetSelectedOption(item.question.Id).HasValue)
            .Select(item => item.questionIndex)
            .DefaultIfEmpty(-1)
            .First();

        if (index >= 0)
        {
            _examService.MoveToQuestion(index);
            LoadCurrentQuestion();
        }
    }

    private static int GetFullExamQuestionCount(string subject) =>
        subject == "Use of English" ? 60 : 40;

    private static string GetShortSubjectName(string subject) =>
        subject == "Use of English" ? "English" : subject;

    partial void OnIsFlaggedChanged(bool value) =>
        OnPropertyChanged(nameof(FlagButtonText));

    [RelayCommand]
    private async Task Submit()
    {
        if (_examService.UnansweredCount > 0)
        {
            bool confirm = await Shell.Current.DisplayAlertAsync(
                "Submit preview?",
                $"{_examService.UnansweredCount} sample question(s) are unanswered. You can submit now or continue reviewing.",
                "Submit",
                "Keep reviewing");
            if (!confirm)
                return;
        }
        else if (!await Shell.Current.DisplayAlertAsync("Submit preview?", "Finish this sample assessment?", "Submit", "Keep reviewing"))
        {
            return;
        }

        await SubmitAutomaticallyAsync();
    }

    public bool UpdateTimer()
    {
        var remaining = _examService.GetRemainingTime();
        TimerText = $"{(int)remaining.TotalHours:00}:{remaining.Minutes:00}:{remaining.Seconds:00}";
        return remaining == TimeSpan.Zero;
    }

    public async Task SubmitAutomaticallyAsync()
    {
        if (_examService.IsSubmitted)
            return;

        _examService.Submit();
        await Shell.Current.GoToAsync("result");
    }

    public async Task HandleBackAsync()
    {
        if (_examService.IsSubmitted)
        {
            await Shell.Current.GoToAsync("result");
            return;
        }

        bool leave = await Shell.Current.DisplayAlertAsync(
            "Leave assessment?",
            "Your answers are saved, and the timer continues while you are away. You can resume this attempt from Home.",
            "Leave",
            "Continue assessment");
        if (leave)
            await Shell.Current.GoToAsync("//student");
    }
}
