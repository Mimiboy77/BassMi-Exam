using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BassMi_Exam.PageModels;

public partial class ChangePasswordPageModel : ObservableObject
{
    private readonly SupabaseAuthService _authService;

    [ObservableProperty]
    public partial string NewPassword { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ConfirmPassword { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    public ChangePasswordPageModel(SupabaseAuthService authService)
    {
        _authService = authService;
    }

    [RelayCommand]
    private async Task ChangePassword()
    {
        if (IsBusy)
            return;
        if (NewPassword.Length < 10 || !NewPassword.Any(char.IsUpper)
            || !NewPassword.Any(char.IsLower) || !NewPassword.Any(char.IsDigit))
        {
            StatusMessage = "Use at least 10 characters, including uppercase, lowercase, and a number.";
            return;
        }
        if (NewPassword != ConfirmPassword)
        {
            StatusMessage = "The passwords do not match.";
            return;
        }

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            await _authService.ChangeTemporaryPasswordAsync(NewPassword);
            var role = await _authService.GetMyRoleAsync();
            NewPassword = string.Empty;
            ConfirmPassword = string.Empty;
            await LoginPageModel.NavigateForRoleAsync(role);
        }
        catch (Exception exception)
        {
            StatusMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SignOut()
    {
        if (IsBusy)
            return;

        IsBusy = true;
        try
        {
            await _authService.SignOutAsync();
            await Shell.Current.GoToAsync("//login");
        }
        catch (Exception exception)
        {
            StatusMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
