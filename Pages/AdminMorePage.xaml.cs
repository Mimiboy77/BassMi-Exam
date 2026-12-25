using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class AdminMorePage : ContentPage
{
    public AdminMorePage(AdminMorePageModel model)
    {
        InitializeComponent();
        BindingContext = model;
    }
}
