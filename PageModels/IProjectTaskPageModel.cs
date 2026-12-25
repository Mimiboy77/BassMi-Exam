using BassMi_Exam.Models;
using CommunityToolkit.Mvvm.Input;

namespace BassMi_Exam.PageModels
{
    public interface IProjectTaskPageModel
    {
        IAsyncRelayCommand<ProjectTask> NavigateToTaskCommand { get; }
        bool IsBusy { get; }
    }
}