using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class StudentDashboardPage : ContentPage
{
    public StudentDashboardPage(StudentDashboardPageModel model)
    {
        InitializeComponent();
        BindingContext = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is StudentDashboardPageModel model)
        {
            model.RefreshStatus();
            _ = model.LoadProfileAsync();
        }
    }
}
