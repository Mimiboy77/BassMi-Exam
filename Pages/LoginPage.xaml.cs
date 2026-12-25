using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class LoginPage : ContentPage
{
    public LoginPage(LoginPageModel model)
    {
        InitializeComponent();
        BindingContext = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is LoginPageModel model)
            _ = model.RestoreSessionAsync();
    }
}
