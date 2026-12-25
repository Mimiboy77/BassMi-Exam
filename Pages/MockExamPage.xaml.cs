using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class MockExamPage : ContentPage
{
    private bool _isTimerRunning;

    public MockExamPage(FullMockExamPageModel model)
    {
        InitializeComponent();
        BindingContext = model;
        Shell.SetBackButtonBehavior(this, new BackButtonBehavior
        {
            Command = new Command(async () => await model.HandleBackAsync())
        });
    }

    protected override bool OnBackButtonPressed()
    {
        if (BindingContext is FullMockExamPageModel model)
            Dispatcher.Dispatch(async () => await model.HandleBackAsync());
        return true;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _isTimerRunning = true;
        Dispatcher.StartTimer(TimeSpan.FromSeconds(1), TickTimer);
    }

    protected override void OnDisappearing()
    {
        _isTimerRunning = false;
        base.OnDisappearing();
    }

    private bool TickTimer()
    {
        if (!_isTimerRunning || BindingContext is not FullMockExamPageModel model)
            return false;

        if (!model.UpdateTimer())
            return true;

        _isTimerRunning = false;
        Dispatcher.Dispatch(async () => await model.SubmitAutomaticallyAsync());
        return false;
    }
}
