using System.Collections.ObjectModel;
using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.ApplicationModel.DataTransfer;

namespace BassMi_Exam.PageModels;

public partial class AdminUsersPageModel : ObservableObject
{
    private readonly SupabaseAuthService _authService;
    private List<AdminUserInfo> _allUsers = [];

    public ObservableCollection<AdminUserInfo> Users { get; } = [];
    public ObservableCollection<SubjectInfo> Subjects { get; } = [];
    public ObservableCollection<CourseInfo> Courses { get; } = [];

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TeacherName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TeacherEmail { get; set; } = string.Empty;

    [ObservableProperty]
    public partial SubjectInfo? SelectedSubject { get; set; }

    [ObservableProperty]
    public partial string TemporaryPassword { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasTemporaryPassword { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial int ActiveSubjectCount { get; set; }

    [ObservableProperty]
    public partial bool HasActiveSubjects { get; set; }

    [ObservableProperty]
    public partial bool HasNoActiveSubjects { get; set; } = true;

    [ObservableProperty]
    public partial string SubjectAvailabilityText { get; set; } = "Loading active subjects...";

    [ObservableProperty]
    public partial string UsersEmptyMessage { get; set; } = "Loading accounts...";

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    public AdminUsersPageModel(SupabaseAuthService authService) => _authService = authService;

    partial void OnSearchTextChanged(string value) => ApplySearch();

    public async Task LoadAsync()
    {
        if (IsBusy)
            return;
        IsBusy = true;
        StatusMessage = string.Empty;
        SubjectAvailabilityText = "Loading active subjects...";
        UsersEmptyMessage = "Loading accounts...";
        try
        {
            var loadErrors = new List<string>();
            try
            {
                var subjects = await _authService.GetActiveSubjectsForAssignmentAsync();
                Subjects.Clear();
                foreach (var subject in subjects)
                    Subjects.Add(subject);
                ActiveSubjectCount = Subjects.Count;
                HasActiveSubjects = ActiveSubjectCount > 0;
                HasNoActiveSubjects = !HasActiveSubjects;
                SubjectAvailabilityText = ActiveSubjectCount == 0
                    ? "No active subjects are available. Add or activate one below."
                    : $"{ActiveSubjectCount} active subject{(ActiveSubjectCount == 1 ? string.Empty : "s")} available.";
                if (SelectedSubject is not null && !Subjects.Any(subject => subject.Id == SelectedSubject.Id))
                    SelectedSubject = null;
            }
            catch (Exception exception)
            {
                Subjects.Clear();
                ActiveSubjectCount = 0;
                HasActiveSubjects = false;
                HasNoActiveSubjects = true;
                SelectedSubject = null;
                SubjectAvailabilityText = "Could not load subjects. See the error below.";
                loadErrors.Add($"Subjects could not be loaded: {exception.Message}");
            }

            try
            {
                _allUsers = await _authService.GetAdminUsersAsync();
                ApplySearch();
            }
            catch (Exception exception)
            {
                _allUsers = [];
                Users.Clear();
                UsersEmptyMessage = "Accounts could not be loaded. See the error message below.";
                loadErrors.Add($"User records could not be loaded: {exception.Message}");
            }

            try
            {
                Courses.Clear();
                foreach (var course in (await _authService.GetCoursesAsync()).Where(item => item.IsActive))
                    Courses.Add(course);
            }
            catch (Exception exception)
            {
                loadErrors.Add($"Course assignments could not be loaded: {exception.Message}");
            }
            StatusMessage = string.Join(Environment.NewLine, loadErrors);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task OpenSubjectManagement() => Shell.Current.GoToAsync("AdminSubjects");

    [RelayCommand]
    private async Task CreateTeacher()
    {
        if (IsBusy)
            return;
        if (Subjects.Count == 0)
        {
            StatusMessage = "No active subjects are available. Add or activate a subject, then return here to refresh the list.";
            return;
        }
        if (SelectedSubject is null)
        {
            StatusMessage = "Create or activate a subject before assigning a teacher.";
            return;
        }

        IsBusy = true;
        StatusMessage = string.Empty;
        HasTemporaryPassword = false;
        try
        {
            TemporaryPassword = await _authService.CreateTeacherAsync(TeacherName, TeacherEmail, SelectedSubject.Id);
            HasTemporaryPassword = true;
            TeacherName = string.Empty;
            TeacherEmail = string.Empty;
            StatusMessage = "Teacher account created. Copy and deliver this temporary password privately; it will not be shown again after leaving this page.";
            _allUsers = await _authService.GetAdminUsersAsync();
            ApplySearch();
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
    private async Task CopyTemporaryPassword()
    {
        if (!HasTemporaryPassword || string.IsNullOrWhiteSpace(TemporaryPassword))
            return;
        await Clipboard.Default.SetTextAsync(TemporaryPassword);
        StatusMessage = "Temporary password copied. Send it through a private channel.";
    }

    [RelayCommand]
    private async Task ToggleUserStatus(AdminUserInfo user)
    {
        if (IsBusy || user.Role == "admin")
            return;
        string action = user.IsActive ? "suspend" : "restore";
        string prompt = user.IsActive
            ? $"Suspend {user.DisplayName}? They will no longer be able to sign in."
            : $"Restore {user.DisplayName}'s access?";
        if (!await Shell.Current.DisplayAlertAsync(user.IsActive ? "Suspend account?" : "Restore account?", prompt,
                user.IsActive ? "Suspend" : "Restore", "Cancel"))
            return;

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            await _authService.ManageAdminUserAsync(action, user.Id);
            StatusMessage = user.IsActive ? "Account suspended." : "Account restored.";
            _allUsers = await _authService.GetAdminUsersAsync();
            ApplySearch();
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
    private async Task PromoteAdmin(AdminUserInfo user) => await ChangeAdminRoleAsync(user, "admin");

    [RelayCommand]
    private async Task DemoteAdmin(AdminUserInfo user) => await ChangeAdminRoleAsync(user, "student");

    private async Task ChangeAdminRoleAsync(AdminUserInfo user, string role)
    {
        if (IsBusy || user.IsInitialAdmin) return;
        string verb = role == "admin" ? "promote" : "demote";
        if (!await Shell.Current.DisplayAlertAsync($"{char.ToUpperInvariant(verb[0])}{verb[1..]} administrator?",
            role == "admin" ? $"Give {user.DisplayName} administrator access? They will be able to manage the entire project." : $"Remove administrator access from {user.DisplayName}?",
            role == "admin" ? "Promote" : "Demote", "Cancel")) return;
        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            await _authService.SetAdminUserRoleAsync(user.Id, role);
            StatusMessage = role == "admin" ? "Account promoted to administrator." : "Account demoted to student.";
            _allUsers = await _authService.GetAdminUsersAsync();
            ApplySearch();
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
    private async Task AssignCourse(AdminUserInfo user)
    {
        if (IsBusy || !user.IsStudent) return;
        var options = new List<string> { "No course" };
        options.AddRange(Courses.Select(course => course.Name));
        string? selected = await Shell.Current.DisplayActionSheetAsync($"Course for {user.DisplayName}", "Cancel", null, options.ToArray());
        if (string.IsNullOrWhiteSpace(selected) || selected == "Cancel") return;
        Guid? courseId = selected == "No course" ? null : Courses.FirstOrDefault(course => course.Name == selected)?.Id;
        if (selected != "No course" && courseId is null) return;
        IsBusy = true;
        try
        {
            await _authService.SetStudentCourseAsync(user.Id, courseId);
            StatusMessage = courseId.HasValue ? $"Assigned {selected} to {user.DisplayName}." : $"Removed course assignment for {user.DisplayName}.";
            _allUsers = await _authService.GetAdminUsersAsync();
            ApplySearch();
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
    private async Task ResetStudentPassword(AdminUserInfo user)
    {
        if (IsBusy || user.Role != "student")
            return;
        if (!await Shell.Current.DisplayAlertAsync("Reset student password?",
                $"A new one-time password will be generated for {user.DisplayName}. They must change it at next sign in.",
                "Reset password", "Cancel"))
            return;

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            TemporaryPassword = await _authService.ManageAdminUserAsync("reset_password", user.Id) ?? string.Empty;
            HasTemporaryPassword = true;
            StatusMessage = $"Password reset for {user.DisplayName}. Copy and deliver it privately; it will not be shown again after leaving this page.";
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

    private void ApplySearch()
    {
        IEnumerable<AdminUserInfo> filtered = _allUsers;
        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            string query = SearchText.Trim();
            filtered = filtered.Where(user => user.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || user.Email.Contains(query, StringComparison.OrdinalIgnoreCase)
                || user.Role.Contains(query, StringComparison.OrdinalIgnoreCase));
        }
        var matches = filtered.ToList();
        UsersEmptyMessage = _allUsers.Count == 0
            ? "No accounts found."
            : "No accounts match your search.";
        Users.Clear();
        foreach (var user in matches)
            Users.Add(user);
    }
}
