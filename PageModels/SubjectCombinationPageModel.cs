using BassMi_Exam.Models;
using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;

namespace BassMi_Exam.PageModels;

public partial class SubjectCombinationPageModel : ObservableObject
{
    private readonly OfflineDemoExamService _examService;
    private readonly SupabaseAuthService _authService;

    [ObservableProperty]
    public partial ObservableCollection<SubjectCombinationOption> SubjectOptions { get; set; } = [];

    [ObservableProperty]
    public partial int SelectedSubjectCount { get; set; }

    [ObservableProperty]
    public partial string SelectionSummary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanSaveSelection { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    public SubjectCombinationPageModel(OfflineDemoExamService examService, SupabaseAuthService authService)
    {
        _examService = examService;
        _authService = authService;
        LoadSampleFallback();
    }

    public async Task LoadAsync()
    {
        if (IsBusy)
            return;
        IsBusy = true;
        try
        {
            var subjects = await _authService.GetSubjectsAsync();
            var selectedSubjects = _examService.SelectedSubjectCombination;
            SubjectOptions = new ObservableCollection<SubjectCombinationOption>(subjects
                .Where(subject => !string.Equals(subject.Code, "ENG", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(subject.Name, "Use of English", StringComparison.OrdinalIgnoreCase))
                .Select(subject =>
                {
                    bool availableInPreview = _examService.AvailableOptionalSubjects.Contains(subject.Name);
                    return new SubjectCombinationOption
                    {
                        Subject = subject.Name,
                        IsSuggested = _examService.SuggestedOptionalSubjects.Contains(subject.Name),
                        CanSelect = availableInPreview,
                        AvailabilityText = availableInPreview
                            ? "Sample preview available · not an official question bank"
                            : subject.QuestionCount == 0
                                ? "No released questions yet"
                                : $"{subject.QuestionCount} released; online practice is not connected yet",
                        IsSelected = availableInPreview && selectedSubjects.Contains(subject.Name)
                    };
                }));
            StatusMessage = "Active subjects are managed by the administrator. Subjects without preview support cannot yet be selected for this local sample mock.";
            UpdateSelectionSummary();
        }
        catch (Exception exception)
        {
            StatusMessage = exception.Message;
            LoadSampleFallback();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void LoadSampleFallback()
    {
        var selectedSubjects = _examService.SelectedSubjectCombination;
        SubjectOptions = new ObservableCollection<SubjectCombinationOption>(
            _examService.AvailableOptionalSubjects.Select(subject => new SubjectCombinationOption
            {
                Subject = subject,
                IsSuggested = _examService.SuggestedOptionalSubjects.Contains(subject),
                AvailabilityText = "Local sample preview only",
                IsSelected = selectedSubjects.Contains(subject)
            }));
        UpdateSelectionSummary();
    }

    [RelayCommand]
    private async Task ToggleSubject(SubjectCombinationOption option)
    {
        if (!option.CanSelect)
        {
            await Shell.Current.DisplayAlertAsync("Subject not ready", "This subject is visible in your active subject list, but the current local sample exam cannot include it until the online exam flow is connected.", "OK");
            return;
        }

        if (!option.IsSelected && SelectedSubjectCount == 3)
        {
            await Shell.Current.DisplayAlertAsync("Choose three subjects", "English is compulsory. Select exactly three other subjects for your combination.", "OK");
            return;
        }

        option.IsSelected = !option.IsSelected;
        UpdateSelectionSummary();
    }

    [RelayCommand]
    private async Task SaveSelection()
    {
        var selectedSubjects = SubjectOptions.Where(option => option.IsSelected).Select(option => option.Subject).ToArray();
        if (selectedSubjects.Length != 3 || selectedSubjects.Any(subject => !_examService.AvailableOptionalSubjects.Contains(subject)))
        {
            await Shell.Current.DisplayAlertAsync("Choose three subjects", "Keep English and select exactly three other subjects.", "OK");
            return;
        }

        if (!_examService.TrySaveSubjectCombination(selectedSubjects))
        {
            await Shell.Current.DisplayAlertAsync("Assessment in progress", "Finish or submit your current assessment before changing its subject combination.", "OK");
            return;
        }

        await Shell.Current.GoToAsync("//student");
    }

    [RelayCommand]
    private Task Cancel() =>
        Shell.Current.GoToAsync("//student");

    private void UpdateSelectionSummary()
    {
        SelectedSubjectCount = SubjectOptions.Count(option => option.IsSelected);
        CanSaveSelection = SelectedSubjectCount == 3
            && SubjectOptions.Where(option => option.IsSelected).All(option => option.CanSelect);
        var selected = SubjectOptions.Where(option => option.IsSelected).Select(option => option.Subject);
        SelectionSummary = $"English (compulsory) + {string.Join(", ", selected)} · {SelectedSubjectCount}/3 selected";
        OnPropertyChanged(nameof(SelectionSummary));
    }
}
