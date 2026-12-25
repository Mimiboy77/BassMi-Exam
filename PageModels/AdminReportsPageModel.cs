using System.Collections.ObjectModel;
using System.Text.Json;
using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BassMi_Exam.PageModels;

public partial class AdminReportsPageModel : ObservableObject
{
    private readonly SupabaseAuthService _authService;
    public ObservableCollection<string> TopSubjects { get; } = [];
    public ObservableCollection<string> MostFailedQuestions { get; } = [];

    [ObservableProperty] public partial string TotalUsersText { get; set; } = "—";
    [ObservableProperty] public partial string ActiveStudentsText { get; set; } = "—";
    [ObservableProperty] public partial string QuestionBankText { get; set; } = "—";
    [ObservableProperty] public partial string CompletedExamsText { get; set; } = "—";
    [ObservableProperty] public partial string PendingResultsText { get; set; } = "—";
    [ObservableProperty] public partial string AverageScoreText { get; set; } = "—";
    [ObservableProperty] public partial string StatusMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsBusy { get; set; }

    public AdminReportsPageModel(SupabaseAuthService authService) => _authService = authService;

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            JsonElement report = await _authService.GetAdminReportAsync();
            TotalUsersText = Number(report, "total_users");
            ActiveStudentsText = Number(report, "active_students");
            QuestionBankText = Number(report, "question_bank_size");
            CompletedExamsText = Number(report, "completed_exams");
            PendingResultsText = Number(report, "pending_results");
            AverageScoreText = $"{report.GetProperty("average_score_percent").GetDouble():0.#}%";
            TopSubjects.Clear();
            foreach (var row in report.GetProperty("top_subjects").EnumerateArray())
                TopSubjects.Add($"{row.GetProperty("subject").GetString()} · {row.GetProperty("question_count").GetInt64():N0} released");
            MostFailedQuestions.Clear();
            foreach (var row in report.GetProperty("most_failed_questions").EnumerateArray())
                MostFailedQuestions.Add($"{row.GetProperty("prompt").GetString()} · {row.GetProperty("wrong_answers").GetInt64():N0} incorrect");
        }
        catch (Exception exception) { StatusMessage = exception.Message; }
        finally { IsBusy = false; }
    }

    private static string Number(JsonElement root, string name) => root.GetProperty(name).GetInt64().ToString("N0");
}
