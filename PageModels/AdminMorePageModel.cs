using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BassMi_Exam.PageModels;

public partial class AdminMorePageModel : ObservableObject
{
    private readonly SupabaseAuthService _authService;

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    public AdminMorePageModel(SupabaseAuthService authService) => _authService = authService;

    [RelayCommand]
    private Task OpenSubjects() => Shell.Current.GoToAsync("AdminSubjects");

    [RelayCommand]
    private Task OpenResults() => Shell.Current.GoToAsync("AdminResults");

    [RelayCommand]
    private Task OpenNotifications() => Shell.Current.GoToAsync("adminannouncements");

    [RelayCommand]
    private Task OpenProfile() => Shell.Current.GoToAsync("profile");

    [RelayCommand]
    private Task OpenSettings() => Shell.Current.GoToAsync("adminsettings");

    [RelayCommand]
    private Task OpenReports() => Shell.Current.GoToAsync("adminreports");

    [RelayCommand]
    private async Task SignOut()
    {
        try
        {
            await _authService.SignOutAsync();
            if (Shell.Current is AppShell appShell)
                appShell.ShowAuthenticationShell();
            await Shell.Current.GoToAsync("//login");
        }
        catch (Exception exception)
        {
            StatusMessage = exception.Message;
        }
    }
}
