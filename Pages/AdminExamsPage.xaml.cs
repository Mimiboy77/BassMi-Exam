using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class AdminExamsPage : ContentPage
{
    public AdminExamsPage(AdminExamsPageModel model)
    {
        InitializeComponent();
        BindingContext = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is AdminExamsPageModel model)
            _ = model.LoadAsync();
    }
}
