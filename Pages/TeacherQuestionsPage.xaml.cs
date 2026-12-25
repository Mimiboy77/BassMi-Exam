using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class TeacherQuestionsPage : ContentPage
{
    public TeacherQuestionsPage(TeacherQuestionsPageModel model)
    {
        InitializeComponent();
        BindingContext = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is TeacherQuestionsPageModel model)
            _ = model.LoadAsync();
    }
}
