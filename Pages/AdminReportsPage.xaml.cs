using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class AdminReportsPage : ContentPage
{
    public AdminReportsPage(AdminReportsPageModel model)
    {
        InitializeComponent();
        BindingContext = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is AdminReportsPageModel model)
            _ = model.LoadAsync();
    }
}
