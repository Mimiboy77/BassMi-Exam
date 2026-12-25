using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class StudentHistoryPage : ContentPage
{
    public StudentHistoryPage(StudentHistoryPageModel model)
    {
        InitializeComponent();
        BindingContext = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is StudentHistoryPageModel model)
            _ = model.LoadAsync();
    }

    private async void OnBackClicked(object? sender, EventArgs e) => await Shell.Current.GoToAsync("..");
    private async void OnHomeClicked(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("//student");
    private async void OnNotificationsClicked(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("notifications");
    private async void OnProfileClicked(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("profile");
}
