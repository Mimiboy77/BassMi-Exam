using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

[QueryProperty(nameof(Role), "role")]
public partial class RoleAccessPage : ContentPage
{
    public RoleAccessPage(RoleAccessPageModel model)
    {
        InitializeComponent();
        BindingContext = model;
    }

    public string Role
    {
        get => ((RoleAccessPageModel)BindingContext).Role;
        set => ((RoleAccessPageModel)BindingContext).Role = value;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is not RoleAccessPageModel model)
            return;
        if (string.IsNullOrWhiteSpace(model.Role))
            model.Role = "admin";
        else if (model.Role == "admin")
            _ = model.LoadAdminDataAsync();
    }

    private async void OnUsersClicked(object? sender, EventArgs e) =>
        await Shell.Current.GoToAsync("//AdminShell/AdminUsers");

    private async void OnSubjectsClicked(object? sender, EventArgs e) =>
        await Shell.Current.GoToAsync("AdminSubjects");

    private async void OnQuestionsClicked(object? sender, EventArgs e) =>
        await Shell.Current.GoToAsync("//AdminShell/AdminQuestions");

    private async void OnExamsClicked(object? sender, EventArgs e) =>
        await Shell.Current.GoToAsync("//AdminShell/AdminExams");

    private async void OnResultsClicked(object? sender, EventArgs e) =>
        await Shell.Current.GoToAsync("AdminResults");
}
