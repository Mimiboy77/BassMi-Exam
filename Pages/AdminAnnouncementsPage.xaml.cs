using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class AdminAnnouncementsPage : ContentPage
{
    public AdminAnnouncementsPage(AdminAnnouncementsPageModel model)
    {
        InitializeComponent();
        BindingContext = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is AdminAnnouncementsPageModel model)
            _ = model.LoadAsync();
    }
}
