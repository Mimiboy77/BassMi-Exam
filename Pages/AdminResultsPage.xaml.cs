using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class AdminResultsPage : ContentPage
{
    public AdminResultsPage(AdminResultsPageModel model)
    {
        InitializeComponent();
        BindingContext = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is AdminResultsPageModel model)
            _ = model.LoadAsync();
    }
}
