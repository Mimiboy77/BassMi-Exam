using System.Collections.ObjectModel;
using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BassMi_Exam.PageModels;

public partial class OnlineExamPageModel : ObservableObject
{
    private readonly SupabaseAuthService _authService;
    private List<OnlineExamQuestionInfo> _questions = [];
    private Guid _attemptId;
    private bool _submissionStarted;

    public ObservableCollection<OnlineExamAnswerOption> AnswerOptions { get; } = [];

    [ObservableProperty] public partial OnlineExamQuestionInfo? CurrentQuestion { get; set; }
    [ObservableProperty] public partial string ExamTitle { get; set; } = "Online exam";
    [ObservableProperty] public partial string ProgressText { get; set; } = string.Empty;
    [ObservableProperty] public partial string TimerText { get; set; } = string.Empty;
    [ObservableProperty] public partial string StatusMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial bool CanGoPrevious { get; set; }
    [ObservableProperty] public partial bool CanGoNext { get; set; }
    [ObservableProperty] public partial bool IsFlagged { get; set; }

    public bool IsNotBusy => !IsBusy;
    public string FlagButtonText => IsFlagged ? "Remove review flag" : "Flag for review";

    public OnlineExamPageModel(SupabaseAuthService authService) => _authService = authService;
    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(IsNotBusy));
    partial void OnIsFlaggedChanged(bool value) => OnPropertyChanged(nameof(FlagButtonText));

    public async Task LoadAsync(Guid attemptId)
    {
        if (IsBusy) return;
        IsBusy = true;
        _attemptId = attemptId;
        StatusMessage = string.Empty;
        try
        {
            _questions = await _authService.GetMyExamAttemptAsync(attemptId);
            if (_questions.Count == 0)
                throw new InvalidOperationException("The exam attempt contains no questions.");
            ExamTitle = _questions[0].ExamTitle;
            DisplayQuestion(0);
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

    public bool Tick()
    {
        if (_questions.Count == 0 || _submissionStarted) return false;
        var first = _questions[0];
        var elapsed = DateTimeOffset.UtcNow - first.StartedAt;
        var remaining = TimeSpan.FromMinutes(first.DurationMinutes) - elapsed;
        if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
        TimerText = $"{(int)remaining.TotalHours:00}:{remaining.Minutes:00}:{remaining.Seconds:00}";
        if (remaining == TimeSpan.Zero)
        {
            _ = SubmitExamAsync(automatic: true);
            return false;
        }
        return true;
    }

    [RelayCommand]
    private async Task SelectAnswer(OnlineExamAnswerOption option)
    {
        if (CurrentQuestion is null || IsBusy) return;
        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            await _authService.SaveOnlineExamAnswerAsync(_attemptId, CurrentQuestion.QuestionId, option.Index, IsFlagged);
            CurrentQuestion = CurrentQuestion with { SelectedOption = option.Index };
            UpdateOptionSelection();
            UpdateProgress();
        }
        catch (Exception exception)
        {
            StatusMessage = $"Answer was not saved. Check your connection and retry. {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ToggleFlag()
    {
        if (CurrentQuestion is null || IsBusy) return;
        IsBusy = true;
        try
        {
            bool newFlag = !IsFlagged;
            await _authService.SaveOnlineExamAnswerAsync(_attemptId, CurrentQuestion.QuestionId,
                CurrentQuestion.SelectedOption, newFlag);
            IsFlagged = newFlag;
        }
        catch (Exception exception)
        {
            StatusMessage = $"Flag was not saved. {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Previous()
    {
        int index = CurrentIndex;
        if (index > 0) DisplayQuestion(index - 1);
    }

    [RelayCommand]
    private void Next()
    {
        int index = CurrentIndex;
        if (index >= 0 && index < _questions.Count - 1) DisplayQuestion(index + 1);
    }

    [RelayCommand]
    private async Task SubmitExam()
    {
        if (_questions.Count == 0 || _submissionStarted) return;
        bool confirmed = await Shell.Current.DisplayAlertAsync(
            "Submit exam?",
            "Your saved answers will be submitted. The result will stay pending until an administrator releases it.",
            "Submit", "Keep working");
        if (confirmed) await SubmitExamAsync(automatic: false);
    }

    private async Task SubmitExamAsync(bool automatic)
    {
        if (_submissionStarted || _attemptId == Guid.Empty) return;
        _submissionStarted = true;
        IsBusy = true;
        StatusMessage = automatic ? "Time is up. Submitting your saved answers..." : "Submitting your exam...";
        try
        {
            await _authService.SubmitOnlineExamAsync(_attemptId);
            await Shell.Current.DisplayAlertAsync("Exam submitted", "Your attempt is submitted. The score and answer review will remain pending until an administrator releases the result.", "OK");
            await Shell.Current.GoToAsync("//student");
        }
        catch (Exception exception)
        {
            _submissionStarted = false;
            StatusMessage = $"Submission failed. Your attempt is still saved. {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private int CurrentIndex => CurrentQuestion is null
        ? -1
        : _questions.FindIndex(question => question.QuestionId == CurrentQuestion.QuestionId);

    private void DisplayQuestion(int index)
    {
        if (index < 0 || index >= _questions.Count) return;
        CurrentQuestion = _questions[index];
        IsFlagged = CurrentQuestion.Flagged;
        AnswerOptions.Clear();
        for (int i = 0; i < CurrentQuestion.Options.Count; i++)
            AnswerOptions.Add(new OnlineExamAnswerOption(i, CurrentQuestion.Options[i], CurrentQuestion.SelectedOption == i));
        ProgressText = $"Question {index + 1} of {_questions.Count} · {CurrentQuestion.SubjectName}";
        CanGoPrevious = index > 0;
        CanGoNext = index < _questions.Count - 1;
        Tick();
    }

    private void UpdateOptionSelection()
    {
        if (CurrentQuestion is null) return;
        for (int i = 0; i < AnswerOptions.Count; i++)
            AnswerOptions[i].IsSelected = CurrentQuestion.SelectedOption == i;
    }

    private void UpdateProgress()
    {
        int index = CurrentIndex;
        int answered = _questions.Count(question => question.SelectedOption.HasValue);
        ProgressText = $"Question {index + 1} of {_questions.Count} · {CurrentQuestion?.SubjectName} · {answered} answered";
    }
}

public partial class OnlineExamAnswerOption : ObservableObject
{
    public int Index { get; }
    public string Text { get; }
    [ObservableProperty] public partial bool IsSelected { get; set; }
    public string Letter => ((char)('A' + Index)).ToString();
    public Color FillColor => IsSelected ? Color.FromArgb("#E6F4ED") : Colors.White;
    public Color BorderColor => IsSelected ? Color.FromArgb("#0F6B4C") : Color.FromArgb("#E5E7EB");
    partial void OnIsSelectedChanged(bool value)
    {
        OnPropertyChanged(nameof(FillColor));
        OnPropertyChanged(nameof(BorderColor));
    }
    public OnlineExamAnswerOption(int index, string text, bool isSelected)
    {
        Index = index;
        Text = text;
        IsSelected = isSelected;
    }
}
