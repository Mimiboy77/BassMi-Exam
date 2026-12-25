using System.Collections.ObjectModel;
using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BassMi_Exam.PageModels;

public partial class AdminExamsPageModel : ObservableObject
{
    private readonly SupabaseAuthService _authService;
    private List<AdminExamItem> _allExams = [];

    public ObservableCollection<AdminExamItem> Exams { get; } = [];
    public ObservableCollection<ExamSubjectOption> SubjectOptions { get; } = [];

    [ObservableProperty] public partial string SearchText { get; set; } = string.Empty;
    [ObservableProperty] public partial string Title { get; set; } = string.Empty;
    [ObservableProperty] public partial string Description { get; set; } = string.Empty;
    [ObservableProperty] public partial string CourseName { get; set; } = string.Empty;
    [ObservableProperty] public partial int DurationMinutes { get; set; } = 60;
    [ObservableProperty] public partial int TotalMarks { get; set; } = 100;
    [ObservableProperty] public partial int PassMark { get; set; } = 50;
    [ObservableProperty] public partial int MaxAttempts { get; set; } = 1;
    [ObservableProperty] public partial DateTime StartsOn { get; set; } = DateTime.Today;
    [ObservableProperty] public partial TimeSpan StartsAtTime { get; set; } = TimeSpan.Zero;
    [ObservableProperty] public partial DateTime EndsOn { get; set; } = DateTime.Today.AddDays(7);
    [ObservableProperty] public partial TimeSpan EndsAtTime { get; set; } = TimeSpan.Zero;
    [ObservableProperty] public partial bool HasSchedule { get; set; } = true;
    [ObservableProperty] public partial bool IsEditing { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string StatusMessage { get; set; } = string.Empty;

    public bool IsNotBusy => !IsBusy;
    public string SaveButtonText => IsEditing ? "Save exam changes" : "Create exam draft";
    public string FormTitle => IsEditing ? "Edit exam" : "Create exam";
    public int PlannedQuestionCount => SubjectOptions.Where(item => item.IsSelected).Sum(item => item.QuestionCount);

    public AdminExamsPageModel(SupabaseAuthService authService) => _authService = authService;

    partial void OnSearchTextChanged(string value) => ApplySearch();
    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(IsNotBusy));
    partial void OnIsEditingChanged(bool value)
    {
        OnPropertyChanged(nameof(SaveButtonText));
        OnPropertyChanged(nameof(FormTitle));
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            var rules = await _authService.GetExamRulesAsync();
            if (!IsEditing && string.IsNullOrWhiteSpace(Title))
            {
                DurationMinutes = rules.DefaultDurationMinutes;
                PassMark = rules.PassMark;
                MaxAttempts = rules.MaxAttempts;
            }
            var subjects = await _authService.GetSubjectsAsync();
            SubjectOptions.Clear();
            foreach (var subject in subjects)
                SubjectOptions.Add(new ExamSubjectOption(subject.Id, subject.Name, subject.QuestionCount));
            var exams = await _authService.GetAdminExamsAsync();
            _allExams = exams.Select(exam => new AdminExamItem(exam)).ToList();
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
    private void NewExam()
    {
        ClearForm();
        StatusMessage = "New exam draft. Select active subjects and set a question count for each.";
    }

    [RelayCommand]
    private async Task SaveExam()
    {
        if (IsBusy) return;
        var subjectPlan = SubjectOptions.Where(item => item.IsSelected && item.QuestionCount > 0)
            .Select(item => new AdminExamSubjectPlan(Guid.Parse(item.SubjectId), item.QuestionCount)).ToList();
        if (string.IsNullOrWhiteSpace(Title) || DurationMinutes is < 1 or > 600 || TotalMarks <= 0
            || PassMark is < 0 or > 100 || MaxAttempts is < 1 or > 100 || subjectPlan.Count == 0)
        {
            StatusMessage = "Enter a title, valid exam rules, and at least one subject with a positive question count.";
            return;
        }
        if (HasSchedule && StartsOn.Date.Add(StartsAtTime) >= EndsOn.Date.Add(EndsAtTime))
        {
            StatusMessage = "The exam end time must be later than its start time.";
            return;
        }

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            DateTimeOffset? startsAt = HasSchedule ? new DateTimeOffset(DateTime.SpecifyKind(StartsOn.Date.Add(StartsAtTime), DateTimeKind.Local)) : null;
            DateTimeOffset? endsAt = HasSchedule ? new DateTimeOffset(DateTime.SpecifyKind(EndsOn.Date.Add(EndsAtTime), DateTimeKind.Local)) : null;
            var draft = new AdminExamDraft(_editingExamId, Title.Trim(), Description.Trim(), CourseName.Trim(),
                DurationMinutes, TotalMarks, PassMark, startsAt, endsAt, MaxAttempts, subjectPlan);
            _editingExamId = await _authService.SaveAdminExamAsync(draft);
            StatusMessage = "Exam saved as a draft. Publish it after checking its details.";
            await LoadExamsCoreAsync();
            IsEditing = true;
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

    private Guid? _editingExamId;

    [RelayCommand]
    private async Task EditExam(AdminExamItem exam)
    {
        if (IsBusy || exam.Status == "closed") return;
        IsBusy = true;
        try
        {
            _editingExamId = exam.Id;
            Title = exam.Title;
            Description = exam.Description;
            CourseName = exam.CourseName;
            DurationMinutes = exam.DurationMinutes;
            TotalMarks = exam.TotalMarks;
            PassMark = exam.PassMark;
            MaxAttempts = exam.MaxAttempts;
            HasSchedule = exam.StartsAt.HasValue || exam.EndsAt.HasValue;
            StartsOn = exam.StartsAt?.LocalDateTime.Date ?? DateTime.Today;
            StartsAtTime = exam.StartsAt?.LocalDateTime.TimeOfDay ?? TimeSpan.Zero;
            EndsOn = exam.EndsAt?.LocalDateTime.Date ?? DateTime.Today.AddDays(7);
            EndsAtTime = exam.EndsAt?.LocalDateTime.TimeOfDay ?? TimeSpan.Zero;
            var plan = await _authService.GetAdminExamSubjectPlanAsync(exam.Id);
            foreach (var option in SubjectOptions)
            {
                var selected = plan.FirstOrDefault(item => item.SubjectId == Guid.Parse(option.SubjectId));
                option.IsSelected = selected is not null;
                if (selected is not null) option.QuestionCount = selected.QuestionCount;
            }
            IsEditing = true;
            StatusMessage = $"Editing {exam.Title}. Published exams can be returned to draft before updating.";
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
    private async Task PublishExam(AdminExamItem exam)
    {
        if (IsBusy || exam.Status == "closed") return;
        if (!await Shell.Current.DisplayAlertAsync("Publish exam?",
            $"The app will select the configured count of currently released questions for {exam.Title}. Students can start during the scheduled window.",
            "Publish", "Cancel")) return;
        await ChangeStatusAsync(exam, "published");
    }

    [RelayCommand]
    private async Task UnpublishExam(AdminExamItem exam)
    {
        if (IsBusy || exam.Status != "published") return;
        if (!await Shell.Current.DisplayAlertAsync("Unpublish exam?", "Students can no longer start this exam until you publish it again.", "Unpublish", "Cancel")) return;
        await ChangeStatusAsync(exam, "draft");
    }

    [RelayCommand]
    private async Task CloseExam(AdminExamItem exam)
    {
        if (IsBusy || exam.Status == "closed") return;
        if (!await Shell.Current.DisplayAlertAsync("Close exam permanently?", "A closed exam cannot be edited or reopened. Existing attempts and results remain in history.", "Close exam", "Cancel")) return;
        await ChangeStatusAsync(exam, "closed");
    }

    private async Task ChangeStatusAsync(AdminExamItem exam, string status)
    {
        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            await _authService.SetAdminExamStatusAsync(exam.Id, status);
            StatusMessage = status == "published" ? "Exam published and eligible students notified." : $"Exam set to {status}.";
            await LoadExamsCoreAsync();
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

    private async Task LoadExamsCoreAsync()
    {
        _allExams = (await _authService.GetAdminExamsAsync()).Select(exam => new AdminExamItem(exam)).ToList();
        ApplySearch();
    }

    private void ApplySearch()
    {
        IEnumerable<AdminExamItem> filtered = _allExams;
        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            string text = SearchText.Trim();
            filtered = filtered.Where(item => item.Title.Contains(text, StringComparison.OrdinalIgnoreCase)
                || item.CourseName.Contains(text, StringComparison.OrdinalIgnoreCase)
                || item.StatusText.Contains(text, StringComparison.OrdinalIgnoreCase));
        }
        Exams.Clear();
        foreach (var item in filtered) Exams.Add(item);
    }

    private void ClearForm()
    {
        _editingExamId = null;
        Title = string.Empty;
        Description = string.Empty;
        CourseName = string.Empty;
        DurationMinutes = 60;
        TotalMarks = 100;
        PassMark = 50;
        MaxAttempts = 1;
        StartsOn = DateTime.Today;
        StartsAtTime = TimeSpan.Zero;
        EndsOn = DateTime.Today.AddDays(7);
        EndsAtTime = TimeSpan.Zero;
        HasSchedule = true;
        foreach (var subject in SubjectOptions) subject.IsSelected = false;
        IsEditing = false;
    }
}

public partial class ExamSubjectOption : ObservableObject
{
    public string SubjectId { get; }
    public string Name { get; }
    public long ReleasedQuestionCount { get; }
    [ObservableProperty] public partial int QuestionCount { get; set; } = 10;
    [ObservableProperty] public partial bool IsSelected { get; set; }
    public string AvailabilityText => $"{ReleasedQuestionCount:N0} released questions";

    public ExamSubjectOption(string subjectId, string name, long releasedQuestionCount)
    {
        SubjectId = subjectId;
        Name = name;
        ReleasedQuestionCount = releasedQuestionCount;
    }
}

public sealed record AdminExamItem(Guid Id, string Title, string Description, string CourseName,
    int DurationMinutes, int TotalMarks, int PassMark, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt,
    int MaxAttempts, int QuestionCount, string Status, DateTimeOffset CreatedAt)
{
    public AdminExamItem(AdminExamInfo exam) : this(exam.Id, exam.Title, exam.Description, exam.CourseName,
        exam.DurationMinutes, exam.TotalMarks, exam.PassMark, exam.StartsAt, exam.EndsAt,
        exam.MaxAttempts, exam.QuestionCount, exam.Status, exam.CreatedAt) { }
    public string StatusText => Status switch { "published" => "Published", "closed" => "Closed", _ => "Draft" };
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
    public string DetailsText => $"{CourseName} · {DurationMinutes} min · {QuestionCount} questions · {TotalMarks} marks · {MaxAttempts} attempt(s)";
    public bool CanPublish => Status is "draft";
    public bool CanUnpublish => Status is "published";
    public bool CanClose => Status is not "closed";
    public bool CanEdit => Status is not "closed";
    public string ScheduleText => StartsAt.HasValue || EndsAt.HasValue
        ? $"{StartsAt?.ToLocalTime().ToString("dd MMM yyyy h:mm tt") ?? "Now"} – {EndsAt?.ToLocalTime().ToString("dd MMM yyyy h:mm tt") ?? "No end"}"
        : "Available until closed";
}
