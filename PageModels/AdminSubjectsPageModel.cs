using System.Collections.ObjectModel;
using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BassMi_Exam.PageModels;

public partial class AdminSubjectsPageModel : ObservableObject
{
    private readonly SupabaseAuthService _authService;
    private List<AdminSubjectItem> _allSubjects = [];
    private string? _editingSubjectId;

    public ObservableCollection<AdminSubjectItem> Subjects { get; } = [];

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SubjectName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SubjectCode { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Description { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsSubjectActive { get; set; } = true;

    [ObservableProperty]
    public partial bool IsEditing { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    public string SaveButtonText => IsEditing ? "Save changes" : "Create subject";
    public string FormHeading => IsEditing ? "Edit subject" : "Add subject";

    public AdminSubjectsPageModel(SupabaseAuthService authService) => _authService = authService;

    partial void OnSearchTextChanged(string value) => ApplySearch();

    partial void OnIsEditingChanged(bool value)
    {
        OnPropertyChanged(nameof(SaveButtonText));
        OnPropertyChanged(nameof(FormHeading));
    }

    public async Task LoadAsync()
    {
        if (IsBusy)
            return;
        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            var subjects = await _authService.GetSubjectsAsync(includeInactive: true);
            _allSubjects = subjects.Select(subject => new AdminSubjectItem(subject)).ToList();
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
    private async Task SaveSubject()
    {
        if (IsBusy)
            return;
        if (string.IsNullOrWhiteSpace(SubjectName) || string.IsNullOrWhiteSpace(SubjectCode))
        {
            StatusMessage = "Subject name and code are required.";
            return;
        }

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            if (IsEditing && _editingSubjectId is not null)
            {
                await _authService.UpdateSubjectAsync(new SubjectInfo(_editingSubjectId, SubjectName.Trim(),
                    SubjectCode.Trim().ToUpperInvariant(), Description.Trim(), IsSubjectActive));
                StatusMessage = "Subject changes saved.";
            }
            else
            {
                await _authService.AddSubjectAsync(SubjectName.Trim(), SubjectCode.Trim(), Description.Trim(), IsSubjectActive);
                StatusMessage = "Subject created.";
            }

            ResetForm();
            await LoadSubjectsCoreAsync();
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
    private void EditSubject(AdminSubjectItem subject)
    {
        _editingSubjectId = subject.Id;
        SubjectName = subject.Name;
        SubjectCode = subject.Code;
        Description = subject.Description;
        IsSubjectActive = subject.IsActive;
        IsEditing = true;
        StatusMessage = $"Editing {subject.Name}.";
    }

    [RelayCommand]
    private void CancelEdit() => ResetForm();

    [RelayCommand]
    private async Task ToggleActive(AdminSubjectItem subject)
    {
        if (IsBusy)
            return;
        bool nextActive = !subject.IsActive;
        string action = nextActive ? "activate" : "deactivate";
        if (!await Shell.Current.DisplayAlertAsync($"{char.ToUpperInvariant(action[0])}{action[1..]} subject?",
                $"{subject.Name} will {(nextActive ? "become visible" : "no longer be visible")} to students.",
                nextActive ? "Activate" : "Deactivate", "Cancel"))
            return;

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            await _authService.SetSubjectActiveAsync(subject.Id, nextActive);
            StatusMessage = $"{subject.Name} {action}d.";
            await LoadSubjectsCoreAsync();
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
    private async Task DeleteSubject(AdminSubjectItem subject)
    {
        if (IsBusy)
            return;
        if (!await Shell.Current.DisplayAlertAsync("Delete subject?",
                $"Delete {subject.Name}? This cannot be undone. Subjects used by questions, assignments, or attempts cannot be deleted; deactivate those instead.",
                "Delete", "Cancel"))
            return;

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            await _authService.DeleteSubjectAsync(subject.Id);
            StatusMessage = $"{subject.Name} deleted.";
            await LoadSubjectsCoreAsync();
        }
        catch (Exception exception)
        {
            StatusMessage = $"Subject was not deleted. If it is already in use, deactivate it instead. {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadSubjectsCoreAsync()
    {
        var subjects = await _authService.GetSubjectsAsync(includeInactive: true);
        _allSubjects = subjects.Select(subject => new AdminSubjectItem(subject)).ToList();
        ApplySearch();
    }

    private void ApplySearch()
    {
        IEnumerable<AdminSubjectItem> filtered = _allSubjects;
        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            string search = SearchText.Trim();
            filtered = filtered.Where(subject => subject.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || subject.Code.Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        Subjects.Clear();
        foreach (var subject in filtered.OrderBy(subject => subject.Name))
            Subjects.Add(subject);
    }

    private void ResetForm()
    {
        _editingSubjectId = null;
        SubjectName = string.Empty;
        SubjectCode = string.Empty;
        Description = string.Empty;
        IsSubjectActive = true;
        IsEditing = false;
        StatusMessage = string.Empty;
    }
}

public sealed record AdminSubjectItem(string Id, string Name, string Code, string Description, bool IsActive, long QuestionCount)
{
    public AdminSubjectItem(SubjectInfo subject) : this(subject.Id, subject.Name, subject.Code,
        subject.Description, subject.IsActive, subject.QuestionCount) { }

    public string StatusText => IsActive ? "Active · visible to students" : "Inactive · hidden from students";
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
    public string QuestionCountText => $"{QuestionCount:N0} questions";
    public string ToggleText => IsActive ? "Deactivate" : "Activate";
}
