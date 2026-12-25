using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class SavedQuestionsPage : ContentPage
{
    public SavedQuestionsPage(SavedQuestionsPageModel model)
    {
        InitializeComponent();
        BindingContext = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is SavedQuestionsPageModel model)
            _ = model.LoadAsync();
    }

    private async void OnBackClicked(object? sender, EventArgs e) => await Shell.Current.GoToAsync("..");
}
