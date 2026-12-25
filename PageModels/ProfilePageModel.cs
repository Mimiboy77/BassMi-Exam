using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BassMi_Exam.PageModels;

public partial class ProfilePageModel : ObservableObject
{
    private const long MaximumPhotoSize = 5 * 1024 * 1024;
    private readonly SupabaseAuthService _authService;

    [ObservableProperty]
    public partial string DisplayName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditableDisplayName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Email { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Role { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsStudentNavigationVisible { get; set; }

    [ObservableProperty]
    public partial string ProfileSubtitle { get; set; } = "Your account details";

    [ObservableProperty]
    public partial string AvatarInitial { get; set; } = "S";

    [ObservableProperty]
    public partial string? AvatarImageUrl { get; set; }

    [ObservableProperty]
    public partial bool HasAvatar { get; set; }

    [ObservableProperty]
    public partial bool AvatarStorageReady { get; set; } = true;

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    public string AvatarHint => AvatarStorageReady
        ? "Profile photo is optional. Tap the edit icon to add or change one."
        : "Profile photo is optional. Run the provided Supabase profile patch to enable photo uploads.";

    public ProfilePageModel(SupabaseAuthService authService)
    {
        _authService = authService;
    }

    partial void OnAvatarStorageReadyChanged(bool value) => OnPropertyChanged(nameof(AvatarHint));

    public async Task LoadAsync()
    {
        if (IsBusy)
            return;

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            var profile = await _authService.GetProfileAsync();
            Role = profile.Role;
            IsStudentNavigationVisible = string.Equals(profile.Role, "student", StringComparison.OrdinalIgnoreCase);
            ProfileSubtitle = profile.Role.ToLowerInvariant() switch
            {
                "admin" => "Administrator account and access",
                "teacher" => "Teacher account and assigned subject",
                _ => "Your account and study details"
            };
            DisplayName = string.IsNullOrWhiteSpace(profile.DisplayName)
                ? profile.Role.Equals("admin", StringComparison.OrdinalIgnoreCase) ? "BassMi administrator"
                    : profile.Role.Equals("teacher", StringComparison.OrdinalIgnoreCase) ? "BassMi teacher" : "BassMi student"
                : profile.DisplayName.Trim();
            EditableDisplayName = DisplayName;
            AvatarInitial = DisplayName[..1].ToUpperInvariant();
            AvatarImageUrl = profile.AvatarUrl;
            HasAvatar = !string.IsNullOrWhiteSpace(profile.AvatarUrl);
            AvatarStorageReady = profile.AvatarColumnAvailable;
            Email = profile.Email;
        }
        catch (Exception exception) when (exception is HttpRequestException or SupabaseRequestException or InvalidOperationException)
        {
            StatusMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SaveProfile()
    {
        if (IsBusy)
            return;
        if (string.IsNullOrWhiteSpace(EditableDisplayName))
        {
            StatusMessage = "Enter your name before saving.";
            return;
        }

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            await _authService.UpdateProfileAsync(EditableDisplayName);
            DisplayName = EditableDisplayName.Trim();
            AvatarInitial = DisplayName[..1].ToUpperInvariant();
            StatusMessage = "Your profile has been updated.";
        }
        catch (Exception exception) when (exception is HttpRequestException or SupabaseRequestException or InvalidOperationException)
        {
            StatusMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ChangePhoto()
    {
        if (IsBusy)
            return;
        if (!AvatarStorageReady)
        {
            StatusMessage = "Profile photos are optional. To enable them, run supabase\\student_profile_patch.sql in Supabase SQL Editor.";
            return;
        }

        try
        {
            var photo = await MediaPicker.Default.PickPhotoAsync(new MediaPickerOptions { Title = "Choose a profile photo" });
            if (photo is null)
                return;

            string extension = Path.GetExtension(photo.FileName).ToLowerInvariant();
            string contentType = extension switch
            {
                ".jpg" or ".jpeg" => "image/jpeg",
                ".png" => "image/png",
                ".webp" => "image/webp",
                _ => string.Empty
            };
            if (string.IsNullOrEmpty(contentType))
            {
                StatusMessage = "Choose a JPG, PNG, or WebP image.";
                return;
            }

            IsBusy = true;
            StatusMessage = string.Empty;
            await using var photoStream = await photo.OpenReadAsync();
            if (photoStream.CanSeek && photoStream.Length > MaximumPhotoSize)
            {
                StatusMessage = "Choose an image smaller than 5 MB.";
                return;
            }

            using var imageBuffer = new MemoryStream();
            var chunk = new byte[81920];
            int bytesRead;
            while ((bytesRead = await photoStream.ReadAsync(chunk)) > 0)
            {
                if (imageBuffer.Length + bytesRead > MaximumPhotoSize)
                {
                    StatusMessage = "Choose an image smaller than 5 MB.";
                    return;
                }
                await imageBuffer.WriteAsync(chunk.AsMemory(0, bytesRead));
            }

            imageBuffer.Position = 0;
            AvatarImageUrl = await _authService.UploadAvatarAsync(imageBuffer, photo.FileName, contentType);
            HasAvatar = true;
            StatusMessage = "Profile photo updated.";
        }
        catch (FeatureNotSupportedException)
        {
            StatusMessage = "Photo selection is not supported on this device.";
        }
        catch (PermissionException)
        {
            StatusMessage = "Allow photo access in your device settings to choose a profile photo.";
        }
        catch (Exception exception) when (exception is HttpRequestException or SupabaseRequestException or InvalidOperationException or IOException)
        {
            StatusMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task OpenChangePassword() => Shell.Current.GoToAsync("changepassword");

    [RelayCommand]
    private Task GoBack() => Shell.Current.GoToAsync("..");

    [RelayCommand]
    private async Task SignOut()
    {
        if (IsBusy)
            return;

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            await _authService.SignOutAsync();
            await Shell.Current.GoToAsync("//login");
        }
        catch (Exception exception) when (exception is HttpRequestException or SupabaseRequestException or InvalidOperationException)
        {
            StatusMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
