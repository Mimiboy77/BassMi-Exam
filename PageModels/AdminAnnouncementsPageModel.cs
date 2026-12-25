using System.Collections.ObjectModel;
using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BassMi_Exam.PageModels;

public partial class AdminAnnouncementsPageModel : ObservableObject
{
    private readonly SupabaseAuthService _authService;
    private List<AdminAnnouncementItem> _allAnnouncements = [];
    public IReadOnlyList<string> AudienceOptions { get; } = ["All students", "Course", "One student"];
    public ObservableCollection<CourseInfo> Courses { get; } = [];
    public ObservableCollection<AdminUserInfo> Students { get; } = [];
    public ObservableCollection<AdminAnnouncementItem> Announcements { get; } = [];

    [ObservableProperty] public partial string Title { get; set; } = string.Empty;
    [ObservableProperty] public partial string Message { get; set; } = string.Empty;
    [ObservableProperty] public partial string SelectedAudience { get; set; } = "All students";
    [ObservableProperty] public partial CourseInfo? SelectedCourse { get; set; }
    [ObservableProperty] public partial AdminUserInfo? SelectedStudent { get; set; }
    [ObservableProperty] public partial string SearchText { get; set; } = string.Empty;
    [ObservableProperty] public partial string StatusMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsBusy { get; set; }

    public bool IsCourseAudience => SelectedAudience == "Course";
    public bool IsStudentAudience => SelectedAudience == "One student";

    public AdminAnnouncementsPageModel(SupabaseAuthService authService) => _authService = authService;
    partial void OnSelectedAudienceChanged(string value)
    {
        OnPropertyChanged(nameof(IsCourseAudience));
        OnPropertyChanged(nameof(IsStudentAudience));
    }
    partial void OnSearchTextChanged(string value) => ApplySearch();

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            Courses.Clear();
            foreach (var course in (await _authService.GetCoursesAsync()).Where(course => course.IsActive)) Courses.Add(course);
            Students.Clear();
            foreach (var student in (await _authService.GetAdminUsersAsync()).Where(user => user.IsStudent && user.IsActive)) Students.Add(student);
            _allAnnouncements = (await _authService.GetAdminAnnouncementsAsync()).Select(item => new AdminAnnouncementItem(item)).ToList();
            ApplySearch();
        }
        catch (Exception exception) { StatusMessage = exception.Message; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task SendAnnouncement()
    {
        if (IsBusy) return;
        if (string.IsNullOrWhiteSpace(Title) || string.IsNullOrWhiteSpace(Message))
        {
            StatusMessage = "Enter an announcement title and message.";
            return;
        }
        if (IsCourseAudience && SelectedCourse is null)
        {
            StatusMessage = "Select a course audience.";
            return;
        }
        if (IsStudentAudience && SelectedStudent is null)
        {
            StatusMessage = "Select one student.";
            return;
        }
        string audience = SelectedAudience switch { "Course" => "course", "One student" => "student", _ => "all_students" };
        string audienceDescription = SelectedAudience switch
        {
            "Course" => $"students in {SelectedCourse!.Name}",
            "One student" => SelectedStudent!.DisplayName,
            _ => "all active students"
        };
        if (!await Shell.Current.DisplayAlertAsync("Send announcement?",
            $"Send this announcement to {audienceDescription}? It will appear in their in-app notifications when they connect.",
            "Send", "Cancel")) return;

        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            await _authService.SendAdminAnnouncementAsync(Title, Message, audience,
                IsCourseAudience ? SelectedCourse?.Id : null,
                IsStudentAudience ? Guid.Parse(SelectedStudent!.Id) : null);
            Title = string.Empty;
            Message = string.Empty;
            StatusMessage = "Announcement sent and recorded in history.";
            _allAnnouncements = (await _authService.GetAdminAnnouncementsAsync()).Select(item => new AdminAnnouncementItem(item)).ToList();
            ApplySearch();
        }
        catch (Exception exception) { StatusMessage = exception.Message; }
        finally { IsBusy = false; }
    }

    private void ApplySearch()
    {
        IEnumerable<AdminAnnouncementItem> filtered = _allAnnouncements;
        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            string value = SearchText.Trim();
            filtered = filtered.Where(item => item.Title.Contains(value, StringComparison.OrdinalIgnoreCase)
                || item.Message.Contains(value, StringComparison.OrdinalIgnoreCase)
                || item.AudienceText.Contains(value, StringComparison.OrdinalIgnoreCase));
        }
        Announcements.Clear();
        foreach (var item in filtered) Announcements.Add(item);
    }
}

public sealed record AdminAnnouncementItem(Guid Id, string Title, string Message, string Audience, DateTimeOffset CreatedAt)
{
    public AdminAnnouncementItem(AdminAnnouncementInfo item) : this(item.Id, item.Title, item.Message, item.Audience, item.CreatedAt) { }
    public string AudienceText => Audience switch { "all_students" => "All students", "course" => "Course group", "student" => "One student", _ => Audience };
    public string DateText => CreatedAt.ToLocalTime().ToString("dd MMM yyyy h:mm tt");
}
