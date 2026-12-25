using BassMi_Exam.Models;
using System.Text.Json;

namespace BassMi_Exam.Services;

public sealed class OfflineDemoExamService
{
    private const string StatePreferenceKey = "offline_demo_exam_state_v4";
    private const string SubjectCombinationPreferenceKey = "student_subject_combination_v1";
    private const string AttemptHistoryPreferenceKey = "offline_demo_exam_history_v1";
    public static readonly TimeSpan ExamDuration = TimeSpan.FromHours(2);
    private static readonly string[] SuggestedSubjectCombination = ["Mathematics", "Physics", "Chemistry"];
    private readonly DemoExamState _state;
    private readonly List<ExamAttemptRecord> _attemptHistory;
    private IReadOnlyList<string> _selectedSubjectCombination = [];

    public IReadOnlyList<DemoQuestion> AllQuestions { get; } =
    [
        new(1, "Use of English", "Choose the word closest in meaning to 'brief'.", ["Lengthy", "Concise", "Unclear", "Distant"], 1, "'Concise' means brief and expressed in few words."),
        new(2, "Use of English", "Choose the correctly punctuated sentence.", ["The teacher said, 'Begin now.'", "The teacher said 'Begin now'.", "The teacher, said 'Begin now.'", "The teacher said, Begin now."], 0, "A direct quotation is enclosed in quotation marks, with the sentence's punctuation inside."),
        new(3, "Mathematics", "If 3x + 5 = 20, what is the value of x?", ["3", "5", "7", "15"], 1, "Subtract 5 from both sides, then divide 15 by 3. Therefore x = 5."),
        new(4, "Mathematics", "What is 25% of 80?", ["15", "20", "25", "40"], 1, "25% is one quarter; one quarter of 80 is 20."),
        new(5, "Physics", "Which quantity is measured in newtons?", ["Work", "Force", "Power", "Energy"], 1, "The newton is the SI unit of force."),
        new(6, "Physics", "An object travels 120 m in 10 s. What is its average speed?", ["12 m/s", "1200 m/s", "0.083 m/s", "110 m/s"], 0, "Average speed is distance divided by time: 120 m ÷ 10 s = 12 m/s."),
        new(7, "Chemistry", "The atomic number of an element is equal to its number of:", ["Neutrons", "Electron shells", "Protons", "Isotopes"], 2, "The atomic number is the number of protons in an atom's nucleus."),
        new(8, "Chemistry", "Which formula represents water?", ["CO2", "O2", "H2O", "NaCl"], 2, "A water molecule contains two hydrogen atoms and one oxygen atom: H2O."),
        new(9, "Biology", "Which cell structure is the main site of photosynthesis in green plants?", ["Mitochondrion", "Nucleus", "Chloroplast", "Ribosome"], 2, "Chloroplasts contain chlorophyll and are the main site of photosynthesis."),
        new(10, "Biology", "Which blood vessels carry blood away from the heart?", ["Veins", "Arteries", "Capillaries", "Venules"], 1, "Arteries carry blood away from the heart.")
    ];

    public IReadOnlyList<string> AvailableOptionalSubjects => AllQuestions
        .Select(question => question.Subject)
        .Where(subject => subject != "Use of English")
        .Distinct()
        .ToArray();

    public IReadOnlyList<string> SelectedSubjectCombination => _selectedSubjectCombination;
    public IReadOnlyList<string> SuggestedOptionalSubjects => SuggestedSubjectCombination;
    public IReadOnlyList<ExamAttemptRecord> AttemptHistory => _attemptHistory.OrderByDescending(attempt => attempt.SubmittedAt).ToArray();

    public IReadOnlyList<DemoQuestion> Questions => _state.IsPractice && _state.SessionSubject is { } subject
        ? AllQuestions.Where(question => question.Subject == subject).ToArray()
        : AllQuestions.Where(question => question.Subject == "Use of English" || GetAttemptSubjects().Contains(question.Subject)).ToArray();

    private IReadOnlyList<string> GetAttemptSubjects() =>
        _state.AttemptSubjects.Count == 3 ? _state.AttemptSubjects : _selectedSubjectCombination;

    public OfflineDemoExamService()
    {
        var savedState = Preferences.Default.Get(StatePreferenceKey, string.Empty);
        _state = string.IsNullOrWhiteSpace(savedState)
            ? new DemoExamState()
            : JsonSerializer.Deserialize<DemoExamState>(savedState) ?? new DemoExamState();
        _state.Answers ??= [];
        _state.FlaggedQuestionIds ??= [];
        _state.AttemptSubjects ??= [];
        var savedHistory = Preferences.Default.Get(AttemptHistoryPreferenceKey, string.Empty);
        _attemptHistory = string.IsNullOrWhiteSpace(savedHistory)
            ? []
            : JsonSerializer.Deserialize<List<ExamAttemptRecord>>(savedHistory) ?? [];
        _selectedSubjectCombination = LoadSubjectCombination();
        if (_state.SessionSubject is { } subject && !AllQuestions.Any(question => question.Subject == subject))
        {
            _state.SessionSubject = null;
            _state.IsPractice = false;
        }
        _state.CurrentQuestionIndex = Math.Clamp(_state.CurrentQuestionIndex, 0, Questions.Count - 1);
        if (HasUnsubmittedAttempt && _state.DurationSeconds is null)
        {
            _state.DurationSeconds = (int)GetSessionDuration(_state.IsPractice ? _state.SessionSubject : null).TotalSeconds;
            _state.StartedAtUtc = DateTimeOffset.UtcNow;
            Save();
        }
    }

    public bool IsSubmitted => _state.IsSubmitted;
    public bool HasUnsubmittedAttempt => _state.StartedAtUtc is not null && !IsSubmitted;
    public bool HasUnsubmittedMockAttempt => HasUnsubmittedAttempt && !_state.IsPractice;
    public bool IsPractice => _state.IsPractice;
    public string? SessionSubject => _state.SessionSubject;
    public string SessionTitle => IsPractice ? $"{_state.SessionSubject} practice" : "Combined sample mock";
    public int CurrentQuestionIndex => _state.CurrentQuestionIndex;
    public int AnsweredCount => Questions.Count(question => _state.Answers.ContainsKey(question.Id));
    public int UnansweredCount => Questions.Count - AnsweredCount;
    public int Score => Questions.Count(question =>
        _state.Answers.TryGetValue(question.Id, out int answer) && answer == question.CorrectOptionIndex);

    public DemoQuestion CurrentQuestion => Questions[_state.CurrentQuestionIndex];

    public int GetQuestionCount(string? subject = null) =>
        subject is null
            ? AllQuestions.Count(question => question.Subject == "Use of English" || _selectedSubjectCombination.Contains(question.Subject))
            : AllQuestions.Count(question => question.Subject == subject);

    public bool TrySaveSubjectCombination(IEnumerable<string> subjects)
    {
        var selected = subjects.Distinct().ToArray();
        if (HasUnsubmittedAttempt || selected.Length != 3 || selected.Any(subject => !AvailableOptionalSubjects.Contains(subject)))
            return false;

        _selectedSubjectCombination = selected;
        Preferences.Default.Set(SubjectCombinationPreferenceKey, JsonSerializer.Serialize(selected));
        return true;
    }

    private IReadOnlyList<string> LoadSubjectCombination()
    {
        var saved = Preferences.Default.Get(SubjectCombinationPreferenceKey, string.Empty);
        if (!string.IsNullOrWhiteSpace(saved))
        {
            var subjects = JsonSerializer.Deserialize<List<string>>(saved);
            if (subjects is { Count: 3 } && subjects.Distinct().Count() == 3 && subjects.All(AvailableOptionalSubjects.Contains))
                return subjects;
        }

        var suggested = SuggestedSubjectCombination.Where(AvailableOptionalSubjects.Contains).ToArray();
        if (suggested.Length != 3)
            throw new InvalidOperationException("The sample question bank must provide three suggested optional subjects.");

        Preferences.Default.Set(SubjectCombinationPreferenceKey, JsonSerializer.Serialize(suggested));
        return suggested;
    }

    public TimeSpan GetSessionDuration(string? subject = null)
    {
        if (subject is null)
            return ExamDuration;

        int fullSectionQuestionCount = subject == "Use of English" ? 60 : 40;
        return TimeSpan.FromSeconds(fullSectionQuestionCount * 40);
    }

    public void StartNewAttempt(string? subject = null)
    {
        if (subject is not null && !AllQuestions.Any(question => question.Subject == subject))
            throw new ArgumentException($"No preview questions are available for '{subject}'.", nameof(subject));

        _state.SessionSubject = subject;
        _state.IsPractice = subject is not null;
        _state.AttemptSubjects = subject is null ? _selectedSubjectCombination.ToList() : [];
        _state.Answers.Clear();
        _state.FlaggedQuestionIds.Clear();
        _state.CurrentQuestionIndex = 0;
        _state.StartedAtUtc = DateTimeOffset.UtcNow;
        _state.DurationSeconds = (int)GetSessionDuration(subject).TotalSeconds;
        _state.IsSubmitted = false;
        Save();
    }

    public DemoQuestion MoveToQuestion(int index)
    {
        _state.CurrentQuestionIndex = Math.Clamp(index, 0, Questions.Count - 1);
        Save();
        return CurrentQuestion;
    }

    public int? GetSelectedOption(int questionId) =>
        _state.Answers.TryGetValue(questionId, out int index) ? index : null;

    public void SaveAnswer(int questionId, int optionIndex)
    {
        if (IsSubmitted || !Questions.Any(question => question.Id == questionId))
            return;

        if (optionIndex < 0 || optionIndex >= Questions.First(question => question.Id == questionId).Options.Count)
            return;

        _state.Answers[questionId] = optionIndex;
        Save();
    }

    public bool ToggleFlag(int questionId)
    {
        if (IsSubmitted)
            return false;

        if (!_state.FlaggedQuestionIds.Add(questionId))
            _state.FlaggedQuestionIds.Remove(questionId);

        Save();
        return _state.FlaggedQuestionIds.Contains(questionId);
    }

    public bool IsFlagged(int questionId) => _state.FlaggedQuestionIds.Contains(questionId);

    public TimeSpan GetRemainingTime()
    {
        var duration = TimeSpan.FromSeconds(_state.DurationSeconds ?? ExamDuration.TotalSeconds);
        if (_state.StartedAtUtc is null)
            return duration;

        var remaining = duration - (DateTimeOffset.UtcNow - _state.StartedAtUtc.Value);
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    public void Submit()
    {
        if (IsSubmitted)
            return;

        _state.IsSubmitted = true;
        _attemptHistory.Add(new ExamAttemptRecord
        {
            Title = SessionTitle,
            Score = Score,
            TotalQuestions = Questions.Count,
            AnsweredQuestions = AnsweredCount,
            SubmittedAt = DateTimeOffset.UtcNow
        });
        if (_attemptHistory.Count > 50)
            _attemptHistory.RemoveAt(0);
        Preferences.Default.Set(AttemptHistoryPreferenceKey, JsonSerializer.Serialize(_attemptHistory));
        Save();
    }

    private void Save() =>
        Preferences.Default.Set(StatePreferenceKey, JsonSerializer.Serialize(_state));

    private sealed class DemoExamState
    {
        public DemoExamState()
        {
        }

        public Dictionary<int, int> Answers { get; set; } = [];
        public HashSet<int> FlaggedQuestionIds { get; set; } = [];
        public int CurrentQuestionIndex { get; set; }
        public DateTimeOffset? StartedAtUtc { get; set; }
        public int? DurationSeconds { get; set; }
        public string? SessionSubject { get; set; }
        public List<string> AttemptSubjects { get; set; } = [];
        public bool IsPractice { get; set; }
        public bool IsSubmitted { get; set; }
    }
}
