using BassMi_Exam.Models;
using BassMi_Exam.PageModels;

namespace BassMi_Exam.Pages
{
    public partial class MainPage : ContentPage
    {
        public MainPage(MainPageModel model)
        {
            InitializeComponent();
            BindingContext = model;
        }
    }
}