using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class ResultPage : ContentPage
{
    public ResultPage(ResultPageModel model)
    {
        InitializeComponent();
        BindingContext = model;
        Shell.SetBackButtonBehavior(this, new BackButtonBehavior
        {
            Command = new Command(async () => await model.ReturnToDashboardCommand.ExecuteAsync(null))
        });
    }

    protected override bool OnBackButtonPressed()
    {
        if (BindingContext is ResultPageModel model)
            Dispatcher.Dispatch(async () => await model.ReturnToDashboardCommand.ExecuteAsync(null));
        return true;
    }
}
