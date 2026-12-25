using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages;

public partial class ExamInstructionsPage : ContentPage
{
    public ExamInstructionsPage(ExamInstructionsPageModel model)
    {
        InitializeComponent();
        BindingContext = model;
    }
}
