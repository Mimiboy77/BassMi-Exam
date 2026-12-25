using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class SubjectCombinationPage : ContentPage
{
    public SubjectCombinationPage(SubjectCombinationPageModel model)
    {
        InitializeComponent();
        BindingContext = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is SubjectCombinationPageModel model)
            _ = model.LoadAsync();
    }
}
