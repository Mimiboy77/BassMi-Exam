using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class AdminQuestionsPage : ContentPage
{
    public AdminQuestionsPage(AdminQuestionsPageModel model)
    {
        InitializeComponent();
        BindingContext = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is AdminQuestionsPageModel model)
            _ = model.LoadAsync();
    }
}
