using System.Text.Json;
using Microsoft.Maui.Networking;

namespace BassMi_Exam.Services;

public sealed class ReleasedQuestionSyncService
{
    private const string CacheFileName = "released-question-cache.json";
    private const string LocalNotificationsFileName = "student-local-notifications.json";
    private readonly SupabaseAuthService _authService;
    private readonly SemaphoreSlim _syncLock = new(1, 1);
    private bool _isMonitoring;

    public ReleasedQuestionSyncService(SupabaseAuthService authService)
    {
        _authService = authService;
    }

    public string LastSyncMessage { get; private set; } = string.Empty;
    public event EventHandler? SyncCompleted;

    public async Task<QuestionSyncResult> StartAsync(CancellationToken cancellationToken = default)
    {
        if (!_isMonitoring)
        {
            Connectivity.Current.ConnectivityChanged += OnConnectivityChanged;
            _isMonitoring = true;
        }

        return await SyncAsync(cancellationToken);
    }

    public async Task<QuestionSyncResult> SyncAsync(CancellationToken cancellationToken = default)
    {
        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            var downloaded = await _authService.GetReleasedQuestionsAsync(cancellationToken);
            var subjects = await _authService.GetSubjectsAsync(cancellationToken: cancellationToken);
            var subjectNames = subjects.ToDictionary(subject => Guid.Parse(subject.Id), subject => subject.Name);
            var cached = await ReadJsonAsync<List<CachedReleasedQuestion>>(CacheFileName, cancellationToken) ?? [];
            var byId = cached.ToDictionary(question => question.Id);
            int added = 0;

            foreach (var question in downloaded)
            {
                if (!byId.ContainsKey(question.Id))
                    added++;
                string subject = subjectNames.TryGetValue(question.SubjectId, out var name) ? name : "Subject";
                byId[question.Id] = new CachedReleasedQuestion(question.Id, subject, question.Prompt,
                    question.Options, question.CreatedAt);
            }

            var merged = byId.Values.OrderByDescending(question => question.ReleasedAt).ToList();
            await WriteJsonAsync(CacheFileName, merged, cancellationToken);
            if (added > 0)
            {
                var notifications = await GetLocalNotificationsAsync(cancellationToken);
                notifications.Insert(0, new LocalQuestionNotification(Guid.NewGuid(), "New questions available",
                    $"{added} new question{(added == 1 ? " is" : "s are")} now available and saved for offline study.",
                    DateTimeOffset.UtcNow, false));
                await WriteJsonAsync(LocalNotificationsFileName, notifications, cancellationToken);
                SyncCompleted?.Invoke(this, EventArgs.Empty);
            }

            LastSyncMessage = $"Question bank updated. {merged.Count} released questions are saved on this device.";
            return new QuestionSyncResult(merged.Count, added, true);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<List<CachedReleasedQuestion>> GetCachedQuestionsAsync(CancellationToken cancellationToken = default) =>
        await ReadJsonAsync<List<CachedReleasedQuestion>>(CacheFileName, cancellationToken) ?? [];

    public async Task<List<LocalQuestionNotification>> GetLocalNotificationsAsync(CancellationToken cancellationToken = default) =>
        await ReadJsonAsync<List<LocalQuestionNotification>>(LocalNotificationsFileName, cancellationToken) ?? [];

    public async Task MarkLocalNotificationsReadAsync(CancellationToken cancellationToken = default)
    {
        var notifications = await GetLocalNotificationsAsync(cancellationToken);
        await WriteJsonAsync(LocalNotificationsFileName,
            notifications.Select(notification => notification with { IsRead = true }).ToList(), cancellationToken);
    }

    private void OnConnectivityChanged(object? sender, ConnectivityChangedEventArgs eventArgs)
    {
        if (eventArgs.NetworkAccess == NetworkAccess.Internet)
            _ = SyncOnReconnectAsync();
    }

    private async Task SyncOnReconnectAsync()
    {
        try
        {
            await SyncAsync();
        }
        catch (Exception exception) when (exception is HttpRequestException or SupabaseRequestException or InvalidOperationException)
        {
            LastSyncMessage = exception.Message;
        }
    }

    private static async Task<T?> ReadJsonAsync<T>(string fileName, CancellationToken cancellationToken)
    {
        string path = Path.Combine(FileSystem.AppDataDirectory, fileName);
        if (!File.Exists(path))
            return default;
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<T>(stream, cancellationToken: cancellationToken);
    }

    private static async Task WriteJsonAsync<T>(string fileName, T value, CancellationToken cancellationToken)
    {
        string path = Path.Combine(FileSystem.AppDataDirectory, fileName);
        await using var stream = File.Create(path);
        await JsonSerializer.SerializeAsync(stream, value, cancellationToken: cancellationToken);
    }
}

public sealed record CachedReleasedQuestion(Guid Id, string Subject, string Prompt, List<string> Options, DateTimeOffset ReleasedAt);
public sealed record LocalQuestionNotification(Guid Id, string Title, string Message, DateTimeOffset CreatedAt, bool IsRead);
public sealed record QuestionSyncResult(int CachedQuestionCount, int NewQuestionCount, bool Connected);
