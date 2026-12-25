using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class OnlineExamPage : ContentPage, IQueryAttributable
{
    private readonly OnlineExamPageModel _model;
    private bool _timerStarted;

    public OnlineExamPage(OnlineExamPageModel model)
    {
        InitializeComponent();
        BindingContext = model;
        _model = model;
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (!query.TryGetValue("attemptId", out var value) || !Guid.TryParse(Convert.ToString(value), out var attemptId))
        {
            _model.StatusMessage = "The exam attempt link is invalid. Return to Available exams and retry.";
            return;
        }
        _ = LoadAttemptAndStartTimerAsync(attemptId);
    }

    private async Task LoadAttemptAndStartTimerAsync(Guid attemptId)
    {
        await _model.LoadAsync(attemptId);
        if (_timerStarted || string.IsNullOrWhiteSpace(_model.TimerText)) return;
        _timerStarted = true;
        Dispatcher.StartTimer(TimeSpan.FromSeconds(1), () => _model.Tick());
    }
}
