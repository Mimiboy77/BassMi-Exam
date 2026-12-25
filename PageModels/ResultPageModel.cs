using BassMi_Exam.Models;
using BassMi_Exam.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;

namespace BassMi_Exam.PageModels;

public partial class ResultPageModel : ObservableObject
{
    [ObservableProperty]
    public partial int Score { get; set; }

    [ObservableProperty]
    public partial int TotalQuestions { get; set; }

    [ObservableProperty]
    public partial string AnswerSummary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial ObservableCollection<QuestionReviewItem> QuestionReviews { get; set; } = [];

    public bool IsMockAttempt { get; }
    public bool ShowScore => !IsMockAttempt;
    public bool ShowAnswerReview => !IsMockAttempt;
    public string ResultHeading => IsMockAttempt ? "Mock result pending release" : "Practice complete";
    public string ResultDescription => IsMockAttempt
        ? "Your mock score and answer key stay hidden until an administrator releases the result. This sample preview is stored only on this device and has not been submitted for admin release."
        : "Your practice answers and explanations are available immediately.";

    public ResultPageModel(OfflineDemoExamService examService)
    {
        IsMockAttempt = !examService.IsPractice;
        Score = IsMockAttempt ? 0 : examService.Score;
        TotalQuestions = examService.Questions.Count;
        AnswerSummary = IsMockAttempt
            ? "Score hidden until administrator release"
            : $"{examService.AnsweredCount} of {examService.Questions.Count} answered";
        QuestionReviews = new ObservableCollection<QuestionReviewItem>(
            (IsMockAttempt ? Enumerable.Empty<DemoQuestion>() : examService.Questions).Select((question, index) =>
            {
                int? selectedOption = examService.GetSelectedOption(question.Id);
                return new QuestionReviewItem
                {
                    QuestionNumber = index + 1,
                    Subject = question.Subject,
                    Prompt = question.Prompt,
                    StatusText = selectedOption is null
                        ? "Not answered"
                        : selectedOption == question.CorrectOptionIndex ? "Correct" : "Incorrect",
                    IsAnswered = selectedOption.HasValue,
                    IsCorrect = selectedOption == question.CorrectOptionIndex,
                    YourAnswerText = selectedOption is int answerIndex
                        ? $"Your answer: {((char)('A' + answerIndex))}. {question.Options[answerIndex]}"
                        : "Your answer: Not answered",
                    CorrectAnswerText = $"Correct answer: {((char)('A' + question.CorrectOptionIndex))}. {question.Options[question.CorrectOptionIndex]}",
                    Explanation = question.Explanation
                };
            }));
    }

    [RelayCommand]
    private Task ReturnToDashboard() =>
        Shell.Current.GoToAsync("//student");
}
