using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BassMi_Exam.PageModels;

public partial class LoginPageModel : ObservableObject
{
    private readonly SupabaseAuthService _authService;
    private bool _sessionRestoreStarted;

    [ObservableProperty]
    public partial string Email { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Password { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DisplayName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ConfirmPassword { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool IsLoginMode { get; set; } = true;

    [ObservableProperty]
    public partial bool IsRegisterMode { get; set; }

    [ObservableProperty]
    public partial bool IsForgotMode { get; set; }

    public LoginPageModel(SupabaseAuthService authService)
    {
        _authService = authService;
    }

    [RelayCommand]
    private async Task SignIn()
    {
        if (IsBusy)
            return;
        if (string.IsNullOrWhiteSpace(Email) || string.IsNullOrWhiteSpace(Password))
        {
            StatusMessage = "Enter your email and password.";
            return;
        }

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            var result = await _authService.SignInAsync(Email, Password);
            await NavigateForRoleAsync(result.Role);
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
    private async Task CreateAccount()
    {
        if (IsBusy)
            return;
        if (string.IsNullOrWhiteSpace(DisplayName) || string.IsNullOrWhiteSpace(Email)
            || string.IsNullOrWhiteSpace(Password) || string.IsNullOrWhiteSpace(ConfirmPassword))
        {
            StatusMessage = "Complete all fields to create your student account.";
            return;
        }
        if (Password != ConfirmPassword)
        {
            StatusMessage = "The passwords do not match.";
            return;
        }
        if (Password.Length < 10 || !Password.Any(char.IsUpper) || !Password.Any(char.IsLower) || !Password.Any(char.IsDigit))
        {
            StatusMessage = "Use at least 10 characters, including uppercase, lowercase, and a number.";
            return;
        }

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            var result = await _authService.SignUpStudentAsync(DisplayName, Email, Password);
            StatusMessage = result.Message;
            if (result.SignedIn)
            {
                var role = await _authService.GetMyRoleAsync();
                await NavigateForRoleAsync(role);
            }
            else
            {
                Password = string.Empty;
                ConfirmPassword = string.Empty;
                ShowLogin();
                StatusMessage = result.Message;
            }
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
    private async Task SendPasswordReset()
    {
        if (IsBusy)
            return;
        if (string.IsNullOrWhiteSpace(Email))
        {
            StatusMessage = "Enter your account email first.";
            return;
        }

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            await _authService.SendPasswordResetAsync(Email);
            StatusMessage = "If an account exists for that email, a password reset link has been sent.";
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
    private void ShowRegister()
    {
        IsLoginMode = false;
        IsRegisterMode = true;
        IsForgotMode = false;
        StatusMessage = string.Empty;
    }

    [RelayCommand]
    private void ShowLogin()
    {
        IsLoginMode = true;
        IsRegisterMode = false;
        IsForgotMode = false;
        StatusMessage = string.Empty;
    }

    [RelayCommand]
    private void ShowForgotPassword()
    {
        IsLoginMode = false;
        IsRegisterMode = false;
        IsForgotMode = true;
        StatusMessage = string.Empty;
    }

    public async Task RestoreSessionAsync()
    {
        if (_sessionRestoreStarted)
            return;
        _sessionRestoreStarted = true;

        IsBusy = true;
        try
        {
            if (await _authService.TryRestoreSessionAsync())
            {
                var role = await _authService.GetMyRoleAsync();
                await NavigateForRoleAsync(role);
            }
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
    private Task TryOfflinePreview()
    {
        if (Shell.Current is AppShell appShell)
            appShell.ShowStudentShell();
        return Shell.Current.GoToAsync("//student");
    }

    public static async Task NavigateForRoleAsync(UserRoleInfo role)
    {
        if (role.MustChangePassword)
        {
            if (Shell.Current is AppShell passwordShell)
                passwordShell.ShowAuthenticationShell();
            await Shell.Current.GoToAsync("changepassword");
            return;
        }

        if (Shell.Current is AppShell appShell)
        {
            if (role.Role == "admin")
            {
                appShell.ShowAdminShell();
                await Shell.Current.GoToAsync("//AdminShell/AdminDashboard");
                return;
            }
            appShell.ShowStudentShell();
        }

        switch (role.Role)
        {
            case "student":
                await Shell.Current.GoToAsync("//student");
                return;
            case "teacher":
                await Shell.Current.GoToAsync("teacherquestions");
                return;
            default:
                throw new InvalidOperationException("Your account role is not supported.");
        }
    }
}
