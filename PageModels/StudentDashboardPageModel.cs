using System.Collections.ObjectModel;
using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BassMi_Exam.PageModels;

public partial class StudentDashboardPageModel : ObservableObject
{
    private readonly OfflineDemoExamService _examService;
    private readonly SupabaseAuthService _authService;
    private readonly ReleasedQuestionSyncService _questionSyncService;

    [ObservableProperty]
    public partial bool HasUnsubmittedAttempt { get; set; }

    [ObservableProperty]
    public partial string SubjectCombinationText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DisplayName { get; set; } = "student";

    [ObservableProperty]
    public partial string QuestionBankStatus { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ProfileStatus { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SubjectStatus { get; set; } = string.Empty;

    [ObservableProperty]
    public partial ObservableCollection<SubjectInfo> ActiveSubjects { get; set; } = [];

    [ObservableProperty]
    public partial string? AvatarImageUrl { get; set; }

    [ObservableProperty]
    public partial bool HasAvatar { get; set; }

    public bool ShowAvatarInitial => !HasAvatar;
    public string GreetingName => DisplayName;
    public string AvatarInitial => DisplayName.Length > 0 ? DisplayName[..1].ToUpperInvariant() : "S";

    public int QuestionCount => _examService.AllQuestions.Count;
    public int SubjectCount => ActiveSubjects.Count;
    public string SubjectCountText => $"{SubjectCount} active subjects";
    public string StartButtonText => HasUnsubmittedAttempt ? "Resume combined sample mock" : "Start combined sample mock";

    public StudentDashboardPageModel(OfflineDemoExamService examService, SupabaseAuthService authService,
        ReleasedQuestionSyncService questionSyncService)
    {
        _examService = examService;
        _authService = authService;
        _questionSyncService = questionSyncService;
        RefreshStatus();
    }

    partial void OnHasUnsubmittedAttemptChanged(bool value) =>
        OnPropertyChanged(nameof(StartButtonText));

    partial void OnDisplayNameChanged(string value)
    {
        OnPropertyChanged(nameof(GreetingName));
        OnPropertyChanged(nameof(AvatarInitial));
    }

    partial void OnHasAvatarChanged(bool value) => OnPropertyChanged(nameof(ShowAvatarInitial));

    partial void OnActiveSubjectsChanged(ObservableCollection<SubjectInfo> value)
    {
        OnPropertyChanged(nameof(SubjectCount));
        OnPropertyChanged(nameof(SubjectCountText));
    }

    public async Task LoadProfileAsync()
    {
        try
        {
            var syncResult = await _questionSyncService.StartAsync();
            QuestionBankStatus = syncResult.Connected
                ? syncResult.CachedQuestionCount == 0
                    ? "Connected · no released questions yet"
                    : $"Connected · {syncResult.CachedQuestionCount} released questions saved for offline study"
                : $"Offline · {syncResult.CachedQuestionCount} saved questions available";
        }
        catch (Exception exception) when (exception is HttpRequestException or SupabaseRequestException or InvalidOperationException)
        {
            QuestionBankStatus = exception.Message;
        }

        try
        {
            var subjects = await _authService.GetSubjectsAsync();
            ActiveSubjects = new ObservableCollection<SubjectInfo>(subjects);
            SubjectStatus = subjects.Count == 0
                ? "No active subjects are available yet."
                : "Subjects are managed by BassMi Exam administrators. Only released questions are counted.";
        }
        catch (Exception exception) when (exception is HttpRequestException or SupabaseRequestException or InvalidOperationException)
        {
            SubjectStatus = exception.Message;
        }

        try
        {
            var profile = await _authService.GetProfileAsync();
            DisplayName = string.IsNullOrWhiteSpace(profile.DisplayName)
                ? "student"
                : profile.DisplayName.Trim();
            AvatarImageUrl = profile.AvatarUrl;
            HasAvatar = !string.IsNullOrWhiteSpace(profile.AvatarUrl);
        }
        catch (Exception exception) when (exception is HttpRequestException or SupabaseRequestException or InvalidOperationException)
        {
            ProfileStatus = exception.Message;
            return;
        }

        ProfileStatus = string.IsNullOrWhiteSpace(DisplayName) || DisplayName == "student"
            ? "Your account name is not set yet. Update it from Profile."
            : string.Empty;
    }

    public void RefreshStatus()
    {
        HasUnsubmittedAttempt = _examService.HasUnsubmittedMockAttempt;
        SubjectCombinationText = $"English + {string.Join(", ", _examService.SelectedSubjectCombination)}";
    }

    [RelayCommand]
    private async Task ChooseSubjectCombination()
    {
        if (_examService.HasUnsubmittedAttempt)
        {
            await Shell.Current.DisplayAlertAsync("Assessment in progress", "Finish or submit your current assessment before changing its subject combination.", "OK");
            return;
        }

        await Shell.Current.GoToAsync("subjects");
    }

    [RelayCommand]
    private async Task StartPreview()
    {
        if (_examService.HasUnsubmittedAttempt)
        {
            if (_examService.HasUnsubmittedMockAttempt)
            {
                await Shell.Current.GoToAsync("instructions?resume=true");
                return;
            }

            await ResumeExistingAttemptAsync();
            return;
        }

        await Shell.Current.GoToAsync("instructions");
    }

    [RelayCommand]
    private async Task StartSubjectPractice(SubjectInfo subject)
    {
        if (_examService.HasUnsubmittedAttempt)
        {
            await ResumeExistingAttemptAsync();
            return;
        }

        bool localSampleExists = _examService.AllQuestions.Any(question => question.Subject == subject.Name);
        if (!localSampleExists)
        {
            await Shell.Current.DisplayAlertAsync(
                "Questions not available yet",
                subject.QuestionCount == 0
                    ? $"{subject.Name} is active, but an administrator has not released questions for it yet."
                    : $"{subject.QuestionCount} released questions exist for {subject.Name}, but the current student practice screen is still the offline sample preview.",
                "OK");
            return;
        }

        await Shell.Current.DisplayAlertAsync(
            "Sample preview",
            $"This opens the local sample preview for {subject.Name}; it is not an official question bank or a real exam result.",
            "Continue");
        await Shell.Current.GoToAsync($"instructions?subject={Uri.EscapeDataString(subject.Name)}");
    }

    private async Task ResumeExistingAttemptAsync()
    {
        bool resume = await Shell.Current.DisplayAlertAsync(
            "Assessment in progress",
            $"Your {_examService.SessionTitle} is still in progress. Resume it before starting another assessment?",
            "Resume",
            "Cancel");
        if (resume)
            await Shell.Current.GoToAsync("instructions?resume=true");
    }

    [RelayCommand]
    private async Task SignOut()
    {
        await _authService.SignOutAsync();
        await Shell.Current.GoToAsync("//login");
    }

    [RelayCommand]
    private Task OpenPractice() =>
        Shell.Current.DisplayAlertAsync("Practice by subject", "Tap any subject card to practice that subject independently. The combined sample mock is a separate option below.", "OK");

    [RelayCommand]
    private Task OpenAvailableExams() =>
        Shell.Current.GoToAsync("studentexams");

    [RelayCommand]
    private Task OpenHistory() =>
        Shell.Current.GoToAsync("history");

    [RelayCommand]
    private Task OpenNotifications() =>
        Shell.Current.GoToAsync("notifications");

    [RelayCommand]
    private Task OpenProfile() =>
        Shell.Current.GoToAsync("profile");

    }
