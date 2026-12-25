using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class ChangePasswordPage : ContentPage
{
    public ChangePasswordPage(ChangePasswordPageModel model)
    {
        InitializeComponent();
        BindingContext = model;
    }
}
