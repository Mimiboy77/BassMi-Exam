using System.Collections.ObjectModel;
using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BassMi_Exam.PageModels;

public partial class RoleAccessPageModel : ObservableObject
{
    private readonly SupabaseAuthService _authService;

    [ObservableProperty]
    public partial string Role { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string NewSubjectName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SubjectsSummary { get; set; } = "";

    [ObservableProperty]
    public partial bool IsAdmin { get; set; }

    [ObservableProperty]
    public partial string TotalUsersText { get; set; } = "—";

    [ObservableProperty]
    public partial string TotalQuestionsText { get; set; } = "—";

    [ObservableProperty]
    public partial string CompletedExamsText { get; set; } = "—";

    [ObservableProperty]
    public partial string PendingResultsText { get; set; } = "—";

    public ObservableCollection<AdminPendingResultItem> PendingResults { get; } = [];

    public string RoleTitle => Role switch
    {
        "teacher" => "Teacher account",
        "admin" => "Admin dashboard",
        _ => "Account access"
    };

    public RoleAccessPageModel(SupabaseAuthService authService)
    {
        _authService = authService;
    }

    partial void OnRoleChanged(string value)
    {
        OnPropertyChanged(nameof(RoleTitle));
        IsAdmin = value == "admin";
        if (value == "admin")
            _ = LoadAdminDataAsync();
    }

    public async Task LoadAdminDataAsync()
    {
        if (Role != "admin" || IsBusy)
            return;

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            await LoadAdminDataCoreAsync();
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

    private async Task LoadAdminDataCoreAsync()
    {
        var summary = await _authService.GetAdminDashboardSummaryAsync();
        TotalUsersText = summary.TotalUsers.ToString("N0");
        TotalQuestionsText = summary.TotalQuestions.ToString("N0");
        CompletedExamsText = summary.CompletedExams.ToString("N0");
        PendingResultsText = summary.PendingResults.ToString("N0");

        var subjects = await _authService.GetSubjectsAsync(includeInactive: true);
        SubjectsSummary = subjects.Count == 0
            ? "No subjects have been created."
            : string.Join("\n", subjects.Select(subject => $"• {subject.Name}{(subject.IsActive ? string.Empty : " (inactive)")}"));

        var pendingResults = await _authService.GetPendingMockResultsAsync();
        PendingResults.Clear();
        foreach (var result in pendingResults)
            PendingResults.Add(new AdminPendingResultItem(result.AttemptId, result.StudentName, result.SubmittedAt));
    }

    [RelayCommand]
    private Task RefreshAdminData() => LoadAdminDataAsync();

    [RelayCommand]
    private async Task AddSubject()
    {
        if (Role != "admin" || IsBusy)
            return;

        if (string.IsNullOrWhiteSpace(NewSubjectName))
        {
            StatusMessage = "Enter a subject name.";
            return;
        }

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            await _authService.AddSubjectAsync(NewSubjectName);
            NewSubjectName = string.Empty;
            var subjects = await _authService.GetSubjectsAsync(includeInactive: true);
            SubjectsSummary = subjects.Count == 0
                ? "No subjects have been created."
                : string.Join("\n", subjects.Select(subject => $"• {subject.Name}{(subject.IsActive ? string.Empty : " (inactive)")}"));
            StatusMessage = "Subject created successfully.";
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
    private async Task ReleaseSelectedResults()
    {
        if (Role != "admin" || IsBusy)
            return;

        var selectedResults = PendingResults.Where(result => result.IsSelected).ToArray();
        if (selectedResults.Length == 0)
        {
            StatusMessage = "Select at least one pending mock result.";
            return;
        }

        bool confirmed = await Shell.Current.DisplayAlertAsync(
            "Release selected results",
            $"Release {selectedResults.Length} result{(selectedResults.Length == 1 ? string.Empty : "s")}? Students will be able to see their scores and review.",
            "Release",
            "Cancel");
        if (!confirmed)
            return;

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            int releasedCount = await _authService.ReleaseMockResultsAsync(selectedResults.Select(result => result.AttemptId).ToArray());
            StatusMessage = $"Released {releasedCount} result{(releasedCount == 1 ? string.Empty : "s")}. Students have been notified.";
            await LoadAdminDataCoreAsync();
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
        if (IsBusy)
            return;

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            await _authService.SignOutAsync();
            if (Shell.Current is AppShell appShell)
                appShell.ShowAuthenticationShell();
            await Shell.Current.GoToAsync("//login");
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
}

public partial class AdminPendingResultItem : ObservableObject
{
    public Guid AttemptId { get; }
    public string StudentName { get; }
    public string Subtitle { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public AdminPendingResultItem(Guid attemptId, string studentName, DateTimeOffset submittedAt)
    {
        AttemptId = attemptId;
        StudentName = studentName;
        Subtitle = $"Mock exam · submitted {submittedAt.ToLocalTime():dd MMM yyyy, h:mm tt}";
    }
}
