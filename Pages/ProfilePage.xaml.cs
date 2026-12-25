using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class ProfilePage : ContentPage
{
    public ProfilePage(ProfilePageModel model)
    {
        InitializeComponent();
        BindingContext = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is ProfilePageModel model)
            _ = model.LoadAsync();
    }

    private async void OnHomeClicked(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("//student");
    private async void OnHistoryClicked(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("history");
    private async void OnNotificationsClicked(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("notifications");
}
