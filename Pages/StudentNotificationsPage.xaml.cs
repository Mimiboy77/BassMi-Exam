using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class StudentNotificationsPage : ContentPage
{
    public StudentNotificationsPage(StudentNotificationsPageModel model)
    {
        InitializeComponent();
        BindingContext = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is StudentNotificationsPageModel model)
            _ = model.LoadAsync();
    }

    private async void OnHomeClicked(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("//student");
    private async void OnHistoryClicked(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("history");
    private async void OnProfileClicked(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("profile");
    private async void OnSavedQuestionsClicked(object? sender, EventArgs e) => await Shell.Current.GoToAsync("savedquestions");
}
