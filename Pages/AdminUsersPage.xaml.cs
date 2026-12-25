using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class AdminUsersPage : ContentPage
{
    public AdminUsersPage(AdminUsersPageModel model)
    {
        InitializeComponent();
        BindingContext = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is AdminUsersPageModel model)
            _ = model.LoadAsync();
    }
}
