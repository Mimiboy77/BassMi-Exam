using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class AdminSettingsPage : ContentPage
{
    public AdminSettingsPage(AdminSettingsPageModel model)
    {
        InitializeComponent();
        BindingContext = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is AdminSettingsPageModel model)
            _ = model.LoadAsync();
    }
}
