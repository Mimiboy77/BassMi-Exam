using System.Collections.ObjectModel;
using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BassMi_Exam.PageModels;

public partial class StudentNotificationsPageModel : ObservableObject
{
    private readonly SupabaseAuthService _authService;
    private readonly ReleasedQuestionSyncService _questionSyncService;

    public ObservableCollection<StudentNotificationItem> Notifications { get; } = [];

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string OfflineBankSummary { get; set; } = "Question bank has not synced yet.";

    [ObservableProperty]
    public partial string UnreadSummary { get; set; } = string.Empty;

    public StudentNotificationsPageModel(SupabaseAuthService authService, ReleasedQuestionSyncService questionSyncService)
    {
        _authService = authService;
        _questionSyncService = questionSyncService;
        _questionSyncService.SyncCompleted += OnSyncCompleted;
    }

    public async Task LoadAsync()
    {
        if (IsBusy)
            return;

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            try
            {
                var sync = await _questionSyncService.StartAsync();
                OfflineBankSummary = sync.Connected
                    ? sync.CachedQuestionCount == 0
                        ? "Connected · no released questions yet"
                        : $"Connected · {sync.CachedQuestionCount} questions saved for offline study"
                    : $"Offline · {sync.CachedQuestionCount} saved questions available";
            }
            catch (Exception exception) when (exception is HttpRequestException or SupabaseRequestException or InvalidOperationException)
            {
                StatusMessage = exception.Message;
            }

            var items = new List<StudentNotificationItem>();
            try
            {
                var serverItems = await _authService.GetNotificationsAsync();
                items.AddRange(serverItems.Select(item => new StudentNotificationItem(
                    item.Id.ToString(), item.Title, item.Message, item.Kind,
                    item.CreatedAt, item.ReadAt is not null, false)));
            }
            catch (Exception exception) when (exception is HttpRequestException or SupabaseRequestException or InvalidOperationException)
            {
                if (string.IsNullOrEmpty(StatusMessage))
                    StatusMessage = exception.Message;
            }

            var localItems = await _questionSyncService.GetLocalNotificationsAsync();
            items.AddRange(localItems.Select(item => new StudentNotificationItem(
                item.Id.ToString(), item.Title, item.Message, "question_sync", item.CreatedAt, item.IsRead, true)));

            Notifications.Clear();
            foreach (var item in items.OrderByDescending(item => item.CreatedAt))
                Notifications.Add(item);
            int unread = items.Count(item => !item.IsRead);
            UnreadSummary = unread == 0 ? "You're all caught up" : $"{unread} unread update{(unread == 1 ? string.Empty : "s")}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task MarkAllRead()
    {
        if (IsBusy)
            return;

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            await _questionSyncService.MarkLocalNotificationsReadAsync();
            await _authService.MarkNotificationsReadAsync();
            await LoadItemsAfterMarkingAsync();
        }
        catch (Exception exception) when (exception is HttpRequestException or SupabaseRequestException or InvalidOperationException)
        {
            StatusMessage = exception.Message;
            await LoadItemsAfterMarkingAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SyncQuestions()
    {
        if (IsBusy)
            return;

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            var result = await _questionSyncService.SyncAsync();
            OfflineBankSummary = result.Connected
                ? result.CachedQuestionCount == 0
                    ? "Connected · no released questions yet"
                    : $"Connected · {result.CachedQuestionCount} questions saved for offline study"
                : $"Offline · {result.CachedQuestionCount} saved questions available";
            StatusMessage = !result.Connected
                ? "The question sync did not reach the server. Check your connection and try again."
                : result.NewQuestionCount > 0
                    ? $"Downloaded {result.NewQuestionCount} new question{(result.NewQuestionCount == 1 ? string.Empty : "s")} for offline use."
                    : result.CachedQuestionCount == 0
                        ? "Connected to BassMi Exam. No released questions are available yet."
                        : "Connected to BassMi Exam. Your saved question bank is up to date.";
            await LoadItemsAfterMarkingAsync();
        }
        catch (Exception exception) when (exception is HttpRequestException or SupabaseRequestException or InvalidOperationException)
        {
            StatusMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadItemsAfterMarkingAsync()
    {
        var items = new List<StudentNotificationItem>();
        try
        {
            items.AddRange((await _authService.GetNotificationsAsync()).Select(item => new StudentNotificationItem(
                item.Id.ToString(), item.Title, item.Message, item.Kind, item.CreatedAt, item.ReadAt is not null, false)));
        }
        catch (Exception exception) when (exception is HttpRequestException or SupabaseRequestException or InvalidOperationException)
        {
            if (string.IsNullOrEmpty(StatusMessage))
                StatusMessage = exception.Message;
        }

        var local = await _questionSyncService.GetLocalNotificationsAsync();
        items.AddRange(local.Select(item => new StudentNotificationItem(item.Id.ToString(), item.Title, item.Message,
            "question_sync", item.CreatedAt, item.IsRead, true)));
        Notifications.Clear();
        foreach (var item in items.OrderByDescending(item => item.CreatedAt))
            Notifications.Add(item);
        int unread = items.Count(item => !item.IsRead);
        UnreadSummary = unread == 0 ? "You're all caught up" : $"{unread} unread update{(unread == 1 ? string.Empty : "s")}";
    }

    private void OnSyncCompleted(object? sender, EventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(() => _ = LoadAsync());
    }
}

public sealed record StudentNotificationItem(string Id, string Title, string Message, string Kind,
    DateTimeOffset CreatedAt, bool IsRead, bool IsLocal)
{
    public string TimeLabel => CreatedAt.ToLocalTime().ToString("dd MMM, h:mm tt");
    public string UnreadDot => IsRead ? string.Empty : "●";
    public string Icon => Kind switch
    {
        "result_released" => "✓",
        "release_scheduled" => "◷",
        "question_sync" => "⬇",
        "question_approved" => "✓",
        "question_rejected" => "!",
        _ => "♢"
    };
}
