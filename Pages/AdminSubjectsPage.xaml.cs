using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class AdminSubjectsPage : ContentPage
{
    public AdminSubjectsPage(AdminSubjectsPageModel model)
    {
        InitializeComponent();
        BindingContext = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is AdminSubjectsPageModel model)
            _ = model.LoadAsync();
    }
}
