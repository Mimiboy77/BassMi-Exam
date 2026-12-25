using System.Collections.ObjectModel;
using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BassMi_Exam.PageModels;

public partial class SavedQuestionsPageModel : ObservableObject
{
    private readonly ReleasedQuestionSyncService _syncService;

    public ObservableCollection<SavedQuestionItem> Questions { get; } = [];

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    public SavedQuestionsPageModel(ReleasedQuestionSyncService syncService)
    {
        _syncService = syncService;
    }

    public async Task LoadAsync()
    {
        if (IsBusy)
            return;

        IsBusy = true;
        try
        {
            var questions = await _syncService.GetCachedQuestionsAsync();
            Questions.Clear();
            foreach (var question in questions)
            {
                Questions.Add(new SavedQuestionItem(question.Subject, question.Prompt,
                    string.Join(Environment.NewLine, question.Options.Select((option, index) => $"{(char)('A' + index)}. {option}")),
                    question.ReleasedAt.ToLocalTime().ToString("dd MMM yyyy")));
            }
            StatusMessage = questions.Count == 0
                ? "No released questions are saved yet. Connect to the internet and tap Sync in Notifications."
                : $"{questions.Count} released question{(questions.Count == 1 ? string.Empty : "s")} available offline.";
        }
        catch (Exception exception) when (exception is IOException or System.Text.Json.JsonException)
        {
            StatusMessage = $"Saved questions could not be loaded: {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }
}

public sealed record SavedQuestionItem(string Subject, string Prompt, string OptionsText, string ReleaseDate);
