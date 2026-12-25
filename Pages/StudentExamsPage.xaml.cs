using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class StudentExamsPage : ContentPage
{
    public StudentExamsPage(StudentExamsPageModel model)
    {
        InitializeComponent();
        BindingContext = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is StudentExamsPageModel model)
            _ = model.LoadAsync();
    }
}
