using System.Collections.ObjectModel;
using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BassMi_Exam.PageModels;

public partial class AdminSettingsPageModel : ObservableObject
{
    private readonly SupabaseAuthService _authService;
    private List<CourseInfo> _allCourses = [];
    public ObservableCollection<CourseInfo> Courses { get; } = [];
    public ObservableCollection<SubjectInfo> Subjects { get; } = [];
    public ObservableCollection<CourseSubjectOption> CourseSubjects { get; } = [];

    [ObservableProperty] public partial string AppName { get; set; } = "BassMi Exam";
    [ObservableProperty] public partial int PassMark { get; set; } = 50;
    [ObservableProperty] public partial int DefaultDurationMinutes { get; set; } = 120;
    [ObservableProperty] public partial int MaxAttempts { get; set; } = 3;
    [ObservableProperty] public partial string NewCourseName { get; set; } = string.Empty;
    [ObservableProperty] public partial string NewCourseDescription { get; set; } = string.Empty;
    [ObservableProperty] public partial CourseInfo? SelectedCourse { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string StatusMessage { get; set; } = string.Empty;

    public AdminSettingsPageModel(SupabaseAuthService authService) => _authService = authService;

    partial void OnSelectedCourseChanged(CourseInfo? value)
    {
        if (value is not null) _ = LoadCourseSubjectsAsync(value);
    }

    public async Task LoadAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            var rules = await _authService.GetExamRulesAsync();
            AppName = rules.AppName;
            PassMark = rules.PassMark;
            DefaultDurationMinutes = rules.DefaultDurationMinutes;
            MaxAttempts = rules.MaxAttempts;
            var courses = await _authService.GetCoursesAsync();
            _allCourses = courses;
            RefreshCourses();
            Subjects.Clear();
            foreach (var subject in await _authService.GetSubjectsAsync()) Subjects.Add(subject);
            if (SelectedCourse is not null)
                await LoadCourseSubjectsCoreAsync(SelectedCourse);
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
    private async Task SaveRules()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            await _authService.UpdateExamRulesAsync(new ExamRulesInfo(AppName.Trim(), PassMark, DefaultDurationMinutes, MaxAttempts));
            StatusMessage = "Exam rules saved. They apply as defaults to newly created exams.";
        }
        catch (Exception exception) { StatusMessage = exception.Message; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task CreateCourse()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(NewCourseName))
        {
            StatusMessage = "Enter a course name.";
            return;
        }
        IsBusy = true;
        try
        {
            Guid id = await _authService.CreateCourseAsync(NewCourseName, NewCourseDescription);
            NewCourseName = string.Empty;
            NewCourseDescription = string.Empty;
            _allCourses = await _authService.GetCoursesAsync();
            RefreshCourses();
            SelectedCourse = Courses.FirstOrDefault(course => course.Id == id);
            if (SelectedCourse is not null)
                await LoadCourseSubjectsCoreAsync(SelectedCourse);
            StatusMessage = "Course created. Select its required subjects and save the combination.";
        }
        catch (Exception exception) { StatusMessage = exception.Message; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task SaveCourseSubjects()
    {
        if (IsBusy || SelectedCourse is null)
        {
            StatusMessage = "Select a course first.";
            return;
        }
        var subjectIds = CourseSubjects.Where(item => item.IsSelected).Select(item => Guid.Parse(item.SubjectId)).ToArray();
        if (subjectIds.Length == 0)
        {
            StatusMessage = "Select at least one subject required for this course.";
            return;
        }
        IsBusy = true;
        try
        {
            await _authService.SetCourseSubjectsAsync(SelectedCourse.Id, subjectIds);
            StatusMessage = $"Required subjects saved for {SelectedCourse.Name}.";
        }
        catch (Exception exception) { StatusMessage = exception.Message; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task ToggleCourseActive(CourseInfo course)
    {
        if (IsBusy) return;
        bool next = !course.IsActive;
        if (!await Shell.Current.DisplayAlertAsync(next ? "Activate course?" : "Deactivate course?",
            $"{course.Name} will {(next ? "be available" : "be hidden from new assignments")}.", next ? "Activate" : "Deactivate", "Cancel")) return;
        IsBusy = true;
        try
        {
            await _authService.SetCourseActiveAsync(course.Id, next);
            _allCourses = await _authService.GetCoursesAsync();
            RefreshCourses();
            if (SelectedCourse?.Id == course.Id)
                SelectedCourse = Courses.FirstOrDefault(item => item.Id == course.Id);
            StatusMessage = $"{course.Name} {(next ? "activated" : "deactivated")}.";
        }
        catch (Exception exception) { StatusMessage = exception.Message; }
        finally { IsBusy = false; }
    }

    private async Task LoadCourseSubjectsAsync(CourseInfo course)
    {
        if (IsBusy) return;
        IsBusy = true;
        try { await LoadCourseSubjectsCoreAsync(course); }
        catch (Exception exception) { StatusMessage = exception.Message; }
        finally { IsBusy = false; }
    }

    private async Task LoadCourseSubjectsCoreAsync(CourseInfo course)
    {
        var selected = (await _authService.GetCourseSubjectIdsAsync(course.Id)).ToHashSet();
        CourseSubjects.Clear();
        foreach (var subject in Subjects)
            CourseSubjects.Add(new CourseSubjectOption(subject.Id, subject.Name, subject.QuestionCount, selected.Contains(Guid.Parse(subject.Id))));
    }

    private void RefreshCourses()
    {
        Courses.Clear();
        foreach (var course in _allCourses) Courses.Add(course);
    }
}

public partial class CourseSubjectOption : ObservableObject
{
    public string SubjectId { get; }
    public string Name { get; }
    public string QuestionCountText { get; }
    [ObservableProperty] public partial bool IsSelected { get; set; }
    public CourseSubjectOption(string id, string name, long questionCount, bool selected)
    {
        SubjectId = id;
        Name = name;
        QuestionCountText = $"{questionCount:N0} released questions";
        IsSelected = selected;
    }
}
