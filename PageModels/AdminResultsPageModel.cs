using System.Collections.ObjectModel;
using System.Text.Json;
using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BassMi_Exam.PageModels;

public partial class AdminResultsPageModel : ObservableObject
{
    private readonly SupabaseAuthService _authService;
    private List<AdminExamResultItem> _allResults = [];
    public ObservableCollection<AdminExamResultItem> Results { get; } = [];

    [ObservableProperty] public partial string SearchText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string StatusMessage { get; set; } = string.Empty;
    public int PendingCount => _allResults.Count(item => !item.IsReleased);
    public int ReleasedCount => _allResults.Count(item => item.IsReleased);

    public AdminResultsPageModel(SupabaseAuthService authService) => _authService = authService;
    partial void OnSearchTextChanged(string value) => ApplySearch();

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            var rows = await _authService.GetAdminExamResultsAsync();
            _allResults = rows.Select(row => new AdminExamResultItem(row)).ToList();
            OnPropertyChanged(nameof(PendingCount));
            OnPropertyChanged(nameof(ReleasedCount));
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
    private async Task ReleaseSelected()
    {
        var selected = _allResults.Where(item => item.IsSelected && !item.IsReleased).ToArray();
        if (IsBusy || selected.Length == 0)
        {
            StatusMessage = "Select at least one pending result to release.";
            return;
        }
        if (!await Shell.Current.DisplayAlertAsync("Release results?",
            $"Release {selected.Length} selected score(s)? Students will see the score breakdown and answer review.", "Release", "Cancel")) return;
        await ChangeReleaseStateAsync(selected.Select(item => item.AttemptId).ToArray(), release: true);
    }

    [RelayCommand]
    private async Task UnreleaseSelected()
    {
        var selected = _allResults.Where(item => item.IsSelected && item.IsReleased).ToArray();
        if (IsBusy || selected.Length == 0)
        {
            StatusMessage = "Select at least one released result to withdraw.";
            return;
        }
        if (!await Shell.Current.DisplayAlertAsync("Withdraw released results?",
            $"Withdraw {selected.Length} result(s)? Students will no longer see their score or answer review until it is released again.", "Withdraw", "Cancel")) return;
        await ChangeReleaseStateAsync(selected.Select(item => item.AttemptId).ToArray(), release: false);
    }

    private async Task ChangeReleaseStateAsync(Guid[] ids, bool release)
    {
        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            int changed = release
                ? await _authService.ReleaseMockResultsAsync(ids)
                : await _authService.UnreleaseExamResultsAsync(ids);
            StatusMessage = release
                ? $"Released {changed} result(s). Students were notified."
                : $"Withdrew {changed} result(s). Students were notified.";
            await LoadCoreAsync();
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

    private async Task LoadCoreAsync()
    {
        _allResults = (await _authService.GetAdminExamResultsAsync()).Select(row => new AdminExamResultItem(row)).ToList();
        OnPropertyChanged(nameof(PendingCount));
        OnPropertyChanged(nameof(ReleasedCount));
        ApplySearch();
    }

    private void ApplySearch()
    {
        IEnumerable<AdminExamResultItem> items = _allResults;
        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            string text = SearchText.Trim();
            items = items.Where(item => item.StudentName.Contains(text, StringComparison.OrdinalIgnoreCase)
                || item.ExamTitle.Contains(text, StringComparison.OrdinalIgnoreCase)
                || item.CourseName.Contains(text, StringComparison.OrdinalIgnoreCase));
        }
        Results.Clear();
        foreach (var item in items) Results.Add(item);
    }
}

public partial class AdminExamResultItem : ObservableObject
{
    public Guid AttemptId { get; }
    public string StudentName { get; }
    public string ExamTitle { get; }
    public string CourseName { get; }
    public string Mode { get; }
    public DateTimeOffset? SubmittedAt { get; }
    public bool IsReleased { get; }
    public string ScoreText { get; }
    public string BreakdownText { get; }

    [ObservableProperty] public partial bool IsSelected { get; set; }

    public AdminExamResultItem(AdminExamResultInfo result)
    {
        AttemptId = result.AttemptId;
        StudentName = result.StudentName;
        ExamTitle = result.ExamTitle;
        CourseName = result.CourseName;
        Mode = result.Mode;
        SubmittedAt = result.SubmittedAt;
        IsReleased = result.IsReleased;
        ScoreText = IsReleased ? $"{result.Score ?? 0} / {result.TotalMarks ?? result.TotalQuestions ?? 0} marks" : "Pending release · score hidden from student";
        BreakdownText = FormatBreakdown(result.SubjectBreakdown);
    }

    public string StatusText => IsReleased ? "RELEASED" : "PENDING";
    public string SummaryText => $"{CourseName} · {Mode} · Submitted {SubmittedAt?.ToLocalTime().ToString("dd MMM yyyy h:mm tt") ?? "—"}";

    private static string FormatBreakdown(JsonElement breakdown)
    {
        if (breakdown.ValueKind != JsonValueKind.Array || breakdown.GetArrayLength() == 0)
            return "No subject-level breakdown";
        return string.Join(" · ", breakdown.EnumerateArray().Select(item =>
            $"{item.GetProperty("subject").GetString()}: {item.GetProperty("score").GetInt32()}/{item.GetProperty("total").GetInt32()}"));
    }
}
