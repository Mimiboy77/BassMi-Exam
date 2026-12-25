using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BassMi_Exam.Services;

public sealed class SupabaseAuthService
{
    private const string AccessTokenStorageKey = "bassmi.supabase.access_token";
    private const string RefreshTokenStorageKey = "bassmi.supabase.refresh_token";
    private const string UserIdStorageKey = "bassmi.supabase.user_id";
    private const string EmailStorageKey = "bassmi.supabase.email";
    private const string ExpiryStorageKey = "bassmi.supabase.expires_at";
    private const string DisplayNameStorageKey = "bassmi.supabase.display_name";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _httpClient;
    private readonly SupabaseBackendOptions _options;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    public SupabaseAuthService(HttpClient httpClient, SupabaseBackendOptions options)
    {
        _httpClient = httpClient;
        _options = options;
    }

    public async Task<SignInResult> SignInAsync(string email, string password, CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(
            HttpMethod.Post,
            "auth/v1/token?grant_type=password",
            new { email = email.Trim(), password },
            cancellationToken: cancellationToken);
        var session = await ReadSessionAsync(response, cancellationToken);
        await SaveSessionAsync(session);
        var role = await GetMyRoleAsync(cancellationToken);
        return new SignInResult(role, session.Email);
    }

    public async Task<SignUpResult> SignUpStudentAsync(string displayName, string email, string password, CancellationToken cancellationToken = default)
    {
        AuthResponse? payload;
        using (var response = await SendAsync(
            HttpMethod.Post,
            "auth/v1/signup",
            new { email = email.Trim(), password, data = new { display_name = displayName.Trim() } },
            cancellationToken: cancellationToken))
        {
            payload = await response.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions, cancellationToken);
        }

        if (payload?.AccessToken is null || payload.RefreshToken is null)
            return new SignUpResult(false, "Account created. Check your email to confirm it, then sign in.");

        var session = ToSession(payload, email);
        await SaveSessionAsync(session);
        var role = await GetMyRoleAsync(cancellationToken);
        if (role.Role != "student")
            throw new InvalidOperationException("Public registration is restricted to student accounts.");
        return new SignUpResult(true, "Account created and signed in.");
    }

    public async Task SendPasswordResetAsync(string email, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(HttpMethod.Post, "auth/v1/recover", new { email = email.Trim() }, cancellationToken: cancellationToken);
    }

    public async Task ChangeTemporaryPasswordAsync(string newPassword, CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using (await SendAsync(
            HttpMethod.Put,
            "auth/v1/user",
            new { password = newPassword },
            accessToken,
            cancellationToken))
        {
        }

        using var response = await SendAsync(
            HttpMethod.Post,
            "rest/v1/rpc/complete_my_password_change",
            new { },
            accessToken,
            cancellationToken);
    }

    public async Task<UserRoleInfo> GetMyRoleAsync(CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(
            HttpMethod.Post,
            "rest/v1/rpc/get_my_role",
            new { },
            accessToken,
            cancellationToken);
        var roles = await response.Content.ReadFromJsonAsync<List<RoleResponse>>(JsonOptions, cancellationToken);
        var role = roles?.SingleOrDefault();
        if (role is null)
            throw new InvalidOperationException("Your account profile was not found. Ask the administrator to check the account setup.");
        if (!role.IsActive)
            throw new InvalidOperationException("This account is currently inactive. Contact the administrator.");
        if (role.Role is not ("student" or "teacher" or "admin"))
            throw new InvalidOperationException("This account has an unsupported role. Contact the administrator.");
        if (role.Role == "teacher" && string.IsNullOrWhiteSpace(role.AssignedSubjectId))
            throw new InvalidOperationException("No subject is assigned to this teacher account. Contact the administrator.");
        return new UserRoleInfo(role.Role, role.MustChangePassword, role.AssignedSubjectId);
    }

    public async Task<bool> TryRestoreSessionAsync(CancellationToken cancellationToken = default)
    {
        string? refreshToken = await SecureStorage.Default.GetAsync(RefreshTokenStorageKey);
        if (string.IsNullOrWhiteSpace(refreshToken))
            return false;

        try
        {
            await RefreshSessionAsync(refreshToken, cancellationToken);
            return true;
        }
        catch (SupabaseRequestException exception) when (exception.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
        {
            await ClearSessionAsync();
            return false;
        }
    }

    public async Task<AccountProfile> GetProfileAsync(CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        string userId = await SecureStorage.Default.GetAsync(UserIdStorageKey) ?? string.Empty;
        if (string.IsNullOrWhiteSpace(userId))
            throw new InvalidOperationException("Your sign-in session is missing its account ID. Sign out and sign in again.");
        using var response = await SendAsync(
            HttpMethod.Get,
            $"rest/v1/profiles?select=id,display_name,role,must_change_password,is_active,is_initial_admin&id=eq.{Uri.EscapeDataString(userId)}&limit=1",
            null,
            accessToken,
            cancellationToken);
        var profiles = await response.Content.ReadFromJsonAsync<List<ProfileResponse>>(JsonOptions, cancellationToken);
        var profile = profiles?.SingleOrDefault();
        if (profile is null)
            throw new InvalidOperationException("Your account profile could not be found. Sign out and sign in again, or ask the administrator to check your account setup.");

        string displayName = profile.DisplayName.Trim();
        if (string.IsNullOrWhiteSpace(displayName))
        {
            displayName = await SecureStorage.Default.GetAsync(DisplayNameStorageKey) ?? string.Empty;
            if (string.IsNullOrWhiteSpace(displayName))
                displayName = await GetAuthUserDisplayNameAsync(accessToken, cancellationToken);

            if (!string.IsNullOrWhiteSpace(displayName))
            {
                await SecureStorage.Default.SetAsync(DisplayNameStorageKey, displayName);
                await UpdateProfileAsync(displayName, cancellationToken: cancellationToken);
            }
        }
        else
        {
            await SecureStorage.Default.SetAsync(DisplayNameStorageKey, displayName);
        }

        string? avatarUrl = null;
        bool avatarColumnAvailable = true;
        try
        {
            using var avatarResponse = await SendAsync(
                HttpMethod.Get,
                $"rest/v1/profiles?select=avatar_url&id=eq.{Uri.EscapeDataString(profile.Id)}&limit=1",
                null,
                accessToken,
                cancellationToken);
            var avatarRows = await avatarResponse.Content.ReadFromJsonAsync<List<AvatarResponse>>(JsonOptions, cancellationToken);
            avatarUrl = avatarRows?.SingleOrDefault()?.AvatarUrl;
        }
        catch (SupabaseRequestException exception) when (
            exception.Message.Contains("avatar_url", StringComparison.OrdinalIgnoreCase)
            && (exception.Message.Contains("does not exist", StringComparison.OrdinalIgnoreCase)
                || exception.Message.Contains("could not find", StringComparison.OrdinalIgnoreCase)))
        {
            avatarColumnAvailable = false;
        }

        string email = await SecureStorage.Default.GetAsync(EmailStorageKey) ?? string.Empty;
        return new AccountProfile(profile.Id, displayName, profile.Role, email, profile.IsActive,
            profile.MustChangePassword, avatarUrl, avatarColumnAvailable);
    }

    private async Task<string> GetAuthUserDisplayNameAsync(string accessToken, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, "auth/v1/user", null, accessToken, cancellationToken);
        var user = await response.Content.ReadFromJsonAsync<AuthUserProfileResponse>(JsonOptions, cancellationToken);
        return (user?.UserMetadata?.DisplayName ?? user?.UserMetadata?.FullName ?? user?.UserMetadata?.Name)?.Trim() ?? string.Empty;
    }

    public async Task UpdateProfileAsync(string displayName, string? avatarUrl = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            throw new InvalidOperationException("Enter your name.");

        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        var changes = new Dictionary<string, object?> { ["display_name"] = displayName.Trim() };
        if (avatarUrl is not null)
        {
            var profile = await GetProfileAsync(cancellationToken);
            if (!profile.AvatarColumnAvailable)
                throw new InvalidOperationException("Profile photo storage is not configured in the database yet. Run supabase\\student_profile_patch.sql in Supabase SQL Editor, then try again.");
            changes["avatar_url"] = avatarUrl;
        }
        using var response = await SendAsync(
            HttpMethod.Patch,
            "rest/v1/profiles?id=eq." + Uri.EscapeDataString(await SecureStorage.Default.GetAsync(UserIdStorageKey) ?? string.Empty),
            changes,
            accessToken,
            cancellationToken);
        await SecureStorage.Default.SetAsync(DisplayNameStorageKey, displayName.Trim());
    }

    public async Task<string> UploadAvatarAsync(Stream imageStream, string fileName, string contentType, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(imageStream);
        string userId = await SecureStorage.Default.GetAsync(UserIdStorageKey)
            ?? throw new InvalidOperationException("Please sign in again to upload a profile photo.");
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        var profile = await GetProfileAsync(cancellationToken);
        if (!profile.AvatarColumnAvailable)
            throw new InvalidOperationException("Profile photo storage is not configured in the database yet. Run supabase\\student_profile_patch.sql in Supabase SQL Editor, then try again.");
        string objectPath = $"{userId}/{Guid.NewGuid():N}{Path.GetExtension(fileName).ToLowerInvariant()}";
        var requestUri = new Uri(_options.ProjectUrl, $"storage/v1/object/avatars/{objectPath}");
        using var request = new HttpRequestMessage(HttpMethod.Post, requestUri);
        request.Headers.Add("apikey", _options.PublishableKey);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.Add("x-upsert", "false");
        request.Content = new StreamContent(imageStream);
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        using var response = await _httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            string responseText = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new SupabaseRequestException(response.StatusCode, TryGetErrorMessage(responseText) ?? "Profile photo upload failed.");
        }

        string publicUrl = new Uri(_options.ProjectUrl, $"storage/v1/object/public/avatars/{objectPath}").ToString();
        await UpdateProfileAsync(profile.DisplayName, publicUrl, cancellationToken);
        return publicUrl;
    }

    public async Task<List<NotificationInfo>> GetNotificationsAsync(CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Get,
            "rest/v1/notifications?select=id,title,message,kind,related_id,created_at,read_at&order=created_at.desc&limit=100",
            null, accessToken, cancellationToken);
        var notifications = await response.Content.ReadFromJsonAsync<List<NotificationResponse>>(JsonOptions, cancellationToken);
        return notifications?.Select(item => new NotificationInfo(item.Id, item.Title, item.Message, item.Kind, item.CreatedAt, item.ReadAt)).ToList() ?? [];
    }

    public async Task MarkNotificationsReadAsync(CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Patch,
            "rest/v1/notifications?read_at=is.null",
            new { read_at = DateTimeOffset.UtcNow }, accessToken, cancellationToken);
    }

    public async Task<List<StudentAttemptInfo>> GetStudentHistoryAsync(CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post,
            "rest/v1/rpc/get_student_attempt_history", new { }, accessToken, cancellationToken);
        var attempts = await response.Content.ReadFromJsonAsync<List<StudentAttemptResponse>>(JsonOptions, cancellationToken);
        return attempts?.Select(item => new StudentAttemptInfo(item.AttemptId, item.Mode, item.Status, item.SubmittedAt,
            item.ResultReleasedAt, item.Score, item.TotalQuestions, item.TotalMarks)).ToList() ?? [];
    }

    public async Task<AdminDashboardSummary> GetAdminDashboardSummaryAsync(CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Get,
            "rest/v1/rpc/get_admin_dashboard_summary", null, accessToken, cancellationToken);
        var summaries = await response.Content.ReadFromJsonAsync<List<AdminDashboardSummaryResponse>>(JsonOptions, cancellationToken);
        var summary = summaries?.FirstOrDefault()
            ?? throw new InvalidOperationException("Supabase returned no administrator dashboard summary.");
        return new AdminDashboardSummary(summary.TotalUsers, summary.TotalQuestions, summary.CompletedExams,
            summary.PendingApprovals, summary.PendingReleases, summary.PendingResults);
    }

    public async Task<List<AdminPendingResult>> GetPendingMockResultsAsync(CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Get,
            "rest/v1/exam_attempts?select=id,student_id,submitted_at&mode=eq.mock&status=eq.submitted&result_released_at=is.null&order=submitted_at.asc",
            null, accessToken, cancellationToken);
        var attempts = await response.Content.ReadFromJsonAsync<List<AdminPendingAttemptResponse>>(JsonOptions, cancellationToken) ?? [];
        if (attempts.Count == 0)
            return [];

        string studentIds = string.Join(",", attempts.Select(attempt => attempt.StudentId));
        using var profilesResponse = await SendAsync(HttpMethod.Get,
            $"rest/v1/profiles?select=id,display_name&id=in.({studentIds})",
            null, accessToken, cancellationToken);
        var profiles = await profilesResponse.Content.ReadFromJsonAsync<List<AdminStudentProfileResponse>>(JsonOptions, cancellationToken) ?? [];
        var displayNames = profiles.ToDictionary(profile => profile.Id, profile => profile.DisplayName);

        return attempts.Select(attempt => new AdminPendingResult(
            attempt.Id,
            displayNames.TryGetValue(attempt.StudentId, out string? displayName) && !string.IsNullOrWhiteSpace(displayName)
                ? displayName
                : "Student",
            attempt.SubmittedAt)).ToList();
    }

    public async Task<int> ReleaseMockResultsAsync(IReadOnlyCollection<Guid> attemptIds, CancellationToken cancellationToken = default)
    {
        if (attemptIds.Count == 0)
            throw new InvalidOperationException("Select at least one pending result to release.");

        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post,
            "rest/v1/rpc/admin_release_exam_results",
            new { p_attempt_ids = attemptIds }, accessToken, cancellationToken);
        return await response.Content.ReadFromJsonAsync<int>(JsonOptions, cancellationToken);
    }

    public async Task<List<ReleasedQuestionInfo>> GetReleasedQuestionsAsync(CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Get,
            "rest/v1/released_questions?select=id,subject_id,prompt,options,created_at&order=created_at.desc",
            null, accessToken, cancellationToken);
        var questions = await response.Content.ReadFromJsonAsync<List<ReleasedQuestionResponse>>(JsonOptions, cancellationToken);
        return questions?.Select(item => new ReleasedQuestionInfo(item.Id, item.SubjectId, item.Prompt, item.Options, item.ReleaseAt)).ToList() ?? [];
    }

    public async Task<List<AdminQuestionInfo>> GetAdminQuestionQueueAsync(CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Get,
            "rest/v1/admin_question_queue?select=id,teacher_name,subject_name,prompt,options,status,admin_release_at,created_at,review_note&status=in.(pending_review,approved)&admin_release_at=is.null&order=created_at.desc&limit=250",
            null, accessToken, cancellationToken);
        var questions = await response.Content.ReadFromJsonAsync<List<AdminQuestionQueueResponse>>(JsonOptions, cancellationToken) ?? [];
        if (questions.Count == 0)
            return [];

        string questionIds = string.Join(',', questions.Select(question => question.Id));
        using var answerResponse = await SendAsync(HttpMethod.Get,
            $"rest/v1/question_answer_keys?select=question_id,correct_option_index,explanation&question_id=in.({questionIds})",
            null, accessToken, cancellationToken);
        var answerKeys = await answerResponse.Content.ReadFromJsonAsync<List<AdminQuestionAnswerKeyResponse>>(JsonOptions, cancellationToken) ?? [];
        var answerByQuestion = answerKeys.ToDictionary(answer => answer.QuestionId);
        return questions.Select(question =>
        {
            answerByQuestion.TryGetValue(question.Id, out var answer);
            return new AdminQuestionInfo(question.Id, question.TeacherName, question.SubjectName, question.Prompt,
                question.Options, question.Status, question.ReleaseAt, question.CreatedAt, question.ReviewNote,
                answer?.CorrectOptionIndex, answer?.Explanation ?? string.Empty);
        }).ToList();
    }

    public async Task<int> ReviewAdminQuestionAsync(Guid questionId, bool approve, string? note = null, CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "rest/v1/rpc/admin_review_questions",
            new { p_question_ids = new[] { questionId }, p_decision = approve ? "approved" : "rejected", p_note = note },
            accessToken, cancellationToken);
        return await response.Content.ReadFromJsonAsync<int>(JsonOptions, cancellationToken);
    }

    public async Task<int> ReleaseAdminQuestionNowAsync(Guid questionId, CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "rest/v1/rpc/admin_release_questions_now",
            new { p_question_ids = new[] { questionId } }, accessToken, cancellationToken);
        return await response.Content.ReadFromJsonAsync<int>(JsonOptions, cancellationToken);
    }

    public async Task<List<TeacherQuestionInfo>> GetTeacherQuestionsAsync(CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Get,
            "rest/v1/my_teacher_questions?select=id,subject_id,prompt,status,review_note,created_at&order=created_at.desc&limit=100",
            null, accessToken, cancellationToken);
        var questions = await response.Content.ReadFromJsonAsync<List<TeacherQuestionResponse>>(JsonOptions, cancellationToken) ?? [];
        return questions.Select(question => new TeacherQuestionInfo(question.Id, question.SubjectId, question.Prompt,
            question.Status, question.ReviewNote, question.CreatedAt)).ToList();
    }

    public async Task<Guid> SubmitTeacherQuestionAsync(Guid subjectId, string prompt, IReadOnlyList<string> options,
        int correctOptionIndex, string explanation, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(prompt) || options.Count != 4 || options.Any(string.IsNullOrWhiteSpace)
            || correctOptionIndex is < 0 or > 3)
            throw new InvalidOperationException("Enter the question, all four options, and select the correct answer.");

        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "rest/v1/rpc/teacher_submit_question",
            new
            {
                p_subject_id = subjectId,
                p_topic_id = (Guid?)null,
                p_prompt = prompt.Trim(),
                p_options = options,
                p_correct_option_index = correctOptionIndex,
                p_explanation = explanation.Trim()
            }, accessToken, cancellationToken);
        return await response.Content.ReadFromJsonAsync<Guid>(JsonOptions, cancellationToken);
    }

    public async Task<List<AdminExamSubjectPlan>> GetAdminExamSubjectPlanAsync(Guid examId, CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Get,
            $"rest/v1/exam_subjects?select=subject_id,question_count&exam_id=eq.{examId}", null, accessToken, cancellationToken);
        var rows = await response.Content.ReadFromJsonAsync<List<ExamSubjectPlanResponse>>(JsonOptions, cancellationToken) ?? [];
        return rows.Select(row => new AdminExamSubjectPlan(row.SubjectId, row.QuestionCount)).ToList();
    }

    public async Task<List<Guid>> GetCourseSubjectIdsAsync(Guid courseId, CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Get,
            $"rest/v1/course_subject_requirements?select=subject_id&course_id=eq.{courseId}", null, accessToken, cancellationToken);
        var rows = await response.Content.ReadFromJsonAsync<List<CourseSubjectResponse>>(JsonOptions, cancellationToken) ?? [];
        return rows.Select(row => row.SubjectId).ToList();
    }

    public async Task<List<AdminExamInfo>> GetAdminExamsAsync(CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Get,
            "rest/v1/exams?select=id,title,description,course_name,duration_minutes,total_marks,pass_mark,starts_at,ends_at,max_attempts,question_count,status,created_at&order=created_at.desc",
            null, accessToken, cancellationToken);
        var exams = await response.Content.ReadFromJsonAsync<List<AdminExamResponse>>(JsonOptions, cancellationToken) ?? [];
        return exams.Select(exam => new AdminExamInfo(exam.Id, exam.Title, exam.Description, exam.CourseName,
            exam.DurationMinutes, exam.TotalMarks, exam.PassMark, exam.StartsAt, exam.EndsAt, exam.MaxAttempts,
            exam.QuestionCount, exam.Status, exam.CreatedAt)).ToList();
    }

    public async Task<List<AvailableExamInfo>> GetAvailableExamsAsync(CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Get,
            "rest/v1/available_exams?select=id,title,description,course_name,duration_minutes,total_marks,pass_mark,starts_at,ends_at,max_attempts,question_count&order=starts_at.asc.nullsfirst",
            null, accessToken, cancellationToken);
        var exams = await response.Content.ReadFromJsonAsync<List<AvailableExamResponse>>(JsonOptions, cancellationToken) ?? [];
        return exams.Select(exam => new AvailableExamInfo(exam.Id, exam.Title, exam.Description, exam.CourseName,
            exam.DurationMinutes, exam.TotalMarks, exam.PassMark, exam.StartsAt, exam.EndsAt, exam.MaxAttempts,
            exam.QuestionCount)).ToList();
    }

    public async Task<Guid> SaveAdminExamAsync(AdminExamDraft exam, CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        var subjectPlan = exam.SubjectPlan.Select(item => new { subject_id = item.SubjectId, question_count = item.QuestionCount });
        using var response = await SendAsync(HttpMethod.Post, "rest/v1/rpc/admin_save_exam",
            new { p_exam_id = exam.Id, p_title = exam.Title, p_description = exam.Description,
                p_course_name = exam.CourseName, p_duration_minutes = exam.DurationMinutes,
                p_total_marks = exam.TotalMarks, p_pass_mark = exam.PassMark,
                p_starts_at = exam.StartsAt, p_ends_at = exam.EndsAt,
                p_max_attempts = exam.MaxAttempts, p_subject_plan = subjectPlan }, accessToken, cancellationToken);
        return await response.Content.ReadFromJsonAsync<Guid>(JsonOptions, cancellationToken);
    }

    public async Task SetAdminExamStatusAsync(Guid examId, string status, CancellationToken cancellationToken = default)
    {
        if (status is not ("draft" or "published" or "closed"))
            throw new ArgumentOutOfRangeException(nameof(status));
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "rest/v1/rpc/admin_set_exam_status",
            new { p_exam_id = examId, p_status = status }, accessToken, cancellationToken);
    }

    public async Task<Guid> StartPublishedExamAsync(Guid examId, CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "rest/v1/rpc/start_published_exam",
            new { p_exam_id = examId }, accessToken, cancellationToken);
        return await response.Content.ReadFromJsonAsync<Guid>(JsonOptions, cancellationToken);
    }

    public async Task<List<ActiveExamAttemptInfo>> GetMyActiveExamAttemptsAsync(CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "rest/v1/rpc/get_my_active_exam_attempts", new { }, accessToken, cancellationToken);
        var attempts = await response.Content.ReadFromJsonAsync<List<ActiveExamAttemptResponse>>(JsonOptions, cancellationToken) ?? [];
        return attempts.Select(item => new ActiveExamAttemptInfo(item.AttemptId, item.ExamTitle, item.StartedAt, item.DurationMinutes)).ToList();
    }

    public async Task<List<OnlineExamQuestionInfo>> GetMyExamAttemptAsync(Guid attemptId, CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "rest/v1/rpc/get_my_exam_attempt",
            new { p_attempt_id = attemptId }, accessToken, cancellationToken);
        var rows = await response.Content.ReadFromJsonAsync<List<OnlineExamQuestionResponse>>(JsonOptions, cancellationToken) ?? [];
        return rows.Select(row => new OnlineExamQuestionInfo(row.AttemptId, row.ExamTitle, row.DurationMinutes,
            row.StartedAt, row.QuestionId, row.SubjectName, row.Prompt, row.Options, row.DisplayOrder,
            row.SelectedOption, row.Flagged)).ToList();
    }

    public async Task SaveOnlineExamAnswerAsync(Guid attemptId, Guid questionId, int? selectedOption, bool flagged,
        CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "rest/v1/rpc/save_attempt_answer",
            new { p_attempt_id = attemptId, p_question_id = questionId, p_selected_option = selectedOption, p_flagged = flagged },
            accessToken, cancellationToken);
    }

    public async Task SubmitOnlineExamAsync(Guid attemptId, CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "rest/v1/rpc/submit_exam_attempt",
            new { p_attempt_id = attemptId }, accessToken, cancellationToken);
    }

    public async Task<List<AdminExamResultInfo>> GetAdminExamResultsAsync(CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "rest/v1/rpc/admin_list_exam_results",
            new { }, accessToken, cancellationToken);
        var results = await response.Content.ReadFromJsonAsync<List<AdminExamResultResponse>>(JsonOptions, cancellationToken) ?? [];
        return results.Select(item => new AdminExamResultInfo(item.AttemptId, item.StudentName, item.ExamTitle,
            item.CourseName, item.Mode, item.SubmittedAt, item.ResultReleasedAt, item.Score,
            item.TotalQuestions, item.TotalMarks, item.SubjectBreakdown)).ToList();
    }

    public async Task<int> UnreleaseExamResultsAsync(IReadOnlyCollection<Guid> attemptIds, CancellationToken cancellationToken = default)
    {
        if (attemptIds.Count == 0) throw new InvalidOperationException("Select at least one released result to withdraw.");
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "rest/v1/rpc/admin_unrelease_exam_results",
            new { p_attempt_ids = attemptIds }, accessToken, cancellationToken);
        return await response.Content.ReadFromJsonAsync<int>(JsonOptions, cancellationToken);
    }

    public async Task<List<CourseInfo>> GetCoursesAsync(CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Get,
            "rest/v1/courses?select=id,name,description,is_active&order=name.asc", null, accessToken, cancellationToken);
        var courses = await response.Content.ReadFromJsonAsync<List<CourseResponse>>(JsonOptions, cancellationToken) ?? [];
        return courses.Select(course => new CourseInfo(course.Id, course.Name, course.Description, course.IsActive)).ToList();
    }

    public async Task<Guid> CreateCourseAsync(string name, string description, CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "rest/v1/rpc/admin_create_course",
            new { p_name = name.Trim(), p_description = description.Trim() }, accessToken, cancellationToken);
        return await response.Content.ReadFromJsonAsync<Guid>(JsonOptions, cancellationToken);
    }

    public async Task SetCourseActiveAsync(Guid courseId, bool isActive, CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "rest/v1/rpc/admin_set_course_active",
            new { p_course_id = courseId, p_is_active = isActive }, accessToken, cancellationToken);
    }

    public async Task<int> SetCourseSubjectsAsync(Guid courseId, IReadOnlyCollection<Guid> subjectIds,
        CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "rest/v1/rpc/admin_set_course_subjects",
            new { p_course_id = courseId, p_subject_ids = subjectIds }, accessToken, cancellationToken);
        return await response.Content.ReadFromJsonAsync<int>(JsonOptions, cancellationToken);
    }

    public async Task<ExamRulesInfo> GetExamRulesAsync(CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Get,
            "rest/v1/system_settings?select=setting_value&setting_key=eq.exam_rules&limit=1", null, accessToken, cancellationToken);
        var rows = await response.Content.ReadFromJsonAsync<List<SystemSettingResponse>>(JsonOptions, cancellationToken) ?? [];
        if (rows.Count == 0 || rows[0].SettingValue.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("Exam rules are not configured in Supabase.");
        var value = rows[0].SettingValue;
        return new ExamRulesInfo(value.GetProperty("app_name").GetString() ?? "BassMi Exam",
            value.GetProperty("pass_mark").GetInt32(), value.GetProperty("default_duration_minutes").GetInt32(),
            value.GetProperty("max_attempts").GetInt32());
    }

    public async Task UpdateExamRulesAsync(ExamRulesInfo rules, CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "rest/v1/rpc/admin_update_exam_rules",
            new { p_app_name = rules.AppName, p_pass_mark = rules.PassMark,
                p_default_duration_minutes = rules.DefaultDurationMinutes, p_max_attempts = rules.MaxAttempts },
            accessToken, cancellationToken);
    }

    public async Task<JsonElement> GetAdminReportAsync(CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "rest/v1/rpc/get_admin_report_summary", new { }, accessToken, cancellationToken);
        return await response.Content.ReadFromJsonAsync<JsonElement>(JsonOptions, cancellationToken);
    }

    public async Task<List<AdminAnnouncementInfo>> GetAdminAnnouncementsAsync(CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Get,
            "rest/v1/announcements?select=id,title,message,audience,created_at&order=created_at.desc&limit=100", null, accessToken, cancellationToken);
        var rows = await response.Content.ReadFromJsonAsync<List<AdminAnnouncementResponse>>(JsonOptions, cancellationToken) ?? [];
        return rows.Select(item => new AdminAnnouncementInfo(item.Id, item.Title, item.Message, item.Audience, item.CreatedAt)).ToList();
    }

    public async Task<Guid> SendAdminAnnouncementAsync(string title, string message, string audience,
        Guid? courseId, Guid? recipientId, CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "rest/v1/rpc/admin_send_announcement",
            new { p_title = title.Trim(), p_message = message.Trim(), p_audience = audience,
                p_course_id = courseId, p_recipient_id = recipientId }, accessToken, cancellationToken);
        return await response.Content.ReadFromJsonAsync<Guid>(JsonOptions, cancellationToken);
    }

    public async Task<List<SubjectInfo>> GetActiveSubjectsForAssignmentAsync(CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Get,
            "rest/v1/subjects?select=id,name,code,description,is_active&is_active=eq.true&order=name.asc",
            null, accessToken, cancellationToken);
        var subjects = await response.Content.ReadFromJsonAsync<List<SubjectResponse>>(JsonOptions, cancellationToken) ?? [];
        return subjects.Select(subject => new SubjectInfo(subject.Id, subject.Name, subject.Code,
            subject.Description, subject.IsActive)).ToList();
    }

    public async Task<List<SubjectInfo>> GetSubjectsAsync(bool includeInactive = false, CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        string path = includeInactive
            ? "rest/v1/subjects?select=id,name,code,description,is_active&order=name.asc"
            : "rest/v1/subjects?select=id,name,code,description,is_active&is_active=eq.true&order=name.asc";
        using var response = await SendAsync(HttpMethod.Get, path, null, accessToken, cancellationToken);
        var subjects = await response.Content.ReadFromJsonAsync<List<SubjectResponse>>(JsonOptions, cancellationToken) ?? [];
        using var countsResponse = await SendAsync(HttpMethod.Post,
            "rest/v1/rpc/get_subject_question_counts", new { }, accessToken, cancellationToken);
        var questionCounts = await countsResponse.Content.ReadFromJsonAsync<List<SubjectQuestionCountResponse>>(JsonOptions, cancellationToken) ?? [];
        var countsBySubject = questionCounts.ToDictionary(item => item.SubjectId, item => item.QuestionCount);
        return subjects.Select(subject => new SubjectInfo(subject.Id, subject.Name, subject.Code,
            subject.Description, subject.IsActive,
            countsBySubject.TryGetValue(Guid.Parse(subject.Id), out long count) ? count : 0)).ToList();
    }

    public async Task<SubjectInfo> AddSubjectAsync(string name, CancellationToken cancellationToken = default)
    {
        string normalized = name.Trim();
        string code = new string(normalized.Where(char.IsLetterOrDigit).Take(6).ToArray()).ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(code))
            throw new InvalidOperationException("Enter a subject name containing letters or numbers.");
        return await AddSubjectAsync(normalized, code, string.Empty, true, cancellationToken);
    }

    public async Task<SubjectInfo> AddSubjectAsync(string name, string code, string description, bool isActive = true,
        CancellationToken cancellationToken = default)
    {
        ValidateSubject(name, code);
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "rest/v1/subjects",
            new { name = name.Trim(), code = code.Trim().ToUpperInvariant(), description = description.Trim(), is_active = isActive },
            accessToken, cancellationToken);
        return await GetSubjectByNameAsync(name.Trim(), accessToken, cancellationToken);
    }

    public async Task<SubjectInfo> UpdateSubjectAsync(SubjectInfo subject, CancellationToken cancellationToken = default)
    {
        ValidateSubject(subject.Name, subject.Code);
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Patch,
            $"rest/v1/subjects?id=eq.{Uri.EscapeDataString(subject.Id)}",
            new { name = subject.Name.Trim(), code = subject.Code.Trim().ToUpperInvariant(),
                description = subject.Description.Trim(), is_active = subject.IsActive }, accessToken, cancellationToken);
        return await GetSubjectByIdAsync(subject.Id, accessToken, cancellationToken);
    }

    public async Task SetSubjectActiveAsync(string subjectId, bool isActive, CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Patch,
            $"rest/v1/subjects?id=eq.{Uri.EscapeDataString(subjectId)}", new { is_active = isActive },
            accessToken, cancellationToken);
    }

    public async Task DeleteSubjectAsync(string subjectId, CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Delete,
            $"rest/v1/subjects?id=eq.{Uri.EscapeDataString(subjectId)}", null, accessToken, cancellationToken);
    }

    private async Task<SubjectInfo> GetSubjectByNameAsync(string name, string accessToken, CancellationToken cancellationToken)
    {
        string escapedName = Uri.EscapeDataString(name);
        using var response = await SendAsync(HttpMethod.Get,
            $"rest/v1/subjects?select=id,name,code,description,is_active&name=eq.{escapedName}&limit=1",
            null, accessToken, cancellationToken);
        var subjects = await response.Content.ReadFromJsonAsync<List<SubjectResponse>>(JsonOptions, cancellationToken);
        return MapSubject(subjects?.FirstOrDefault());
    }

    private async Task<SubjectInfo> GetSubjectByIdAsync(string id, string accessToken, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get,
            $"rest/v1/subjects?select=id,name,code,description,is_active&id=eq.{Uri.EscapeDataString(id)}&limit=1",
            null, accessToken, cancellationToken);
        var subjects = await response.Content.ReadFromJsonAsync<List<SubjectResponse>>(JsonOptions, cancellationToken);
        return MapSubject(subjects?.FirstOrDefault());
    }

    private static SubjectInfo MapSubject(SubjectResponse? subject) => subject is null
        ? throw new InvalidOperationException("The subject was saved but could not be loaded.")
        : new SubjectInfo(subject.Id, subject.Name, subject.Code, subject.Description, subject.IsActive);

    private static void ValidateSubject(string name, string code)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("Enter a subject name.");
        if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 12 || code.Any(character => !char.IsLetterOrDigit(character)))
            throw new InvalidOperationException("Enter a subject code with up to 12 letters or numbers.");
    }

    public async Task<List<AdminUserInfo>> GetAdminUsersAsync(CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "functions/v1/admin-users",
            new { action = "list_users" }, accessToken, cancellationToken);
        var result = await response.Content.ReadFromJsonAsync<AdminUsersResponse>(JsonOptions, cancellationToken);
        return result?.Users ?? throw new InvalidOperationException("The admin-users function returned no user list.");
    }

    public async Task<string> CreateTeacherAsync(string displayName, string email, string subjectId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(subjectId))
            throw new InvalidOperationException("Enter the teacher's name, email, and one active subject.");
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "functions/v1/admin-users",
            new { action = "create_teacher", email = email.Trim(), displayName = displayName.Trim(), subjectId },
            accessToken, cancellationToken);
        var result = await response.Content.ReadFromJsonAsync<TemporaryPasswordResponse>(JsonOptions, cancellationToken);
        return result?.TemporaryPassword ?? throw new InvalidOperationException("Teacher was created, but no temporary password was returned.");
    }

    public async Task<string?> ManageAdminUserAsync(string action, string userId, CancellationToken cancellationToken = default)
    {
        if (action is not ("suspend" or "restore" or "reset_password"))
            throw new ArgumentOutOfRangeException(nameof(action), "Unsupported account-management action.");
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "functions/v1/admin-users",
            new { action, userId }, accessToken, cancellationToken);
        if (action != "reset_password")
            return null;
        var result = await response.Content.ReadFromJsonAsync<TemporaryPasswordResponse>(JsonOptions, cancellationToken);
        return result?.TemporaryPassword ?? throw new InvalidOperationException("Password reset succeeded without returning a temporary password.");
    }

    public async Task SetAdminUserRoleAsync(string userId, string role, CancellationToken cancellationToken = default)
    {
        if (role is not ("student" or "teacher" or "admin")) throw new ArgumentOutOfRangeException(nameof(role));
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "functions/v1/admin-users",
            new { action = "set_role", userId, role }, accessToken, cancellationToken);
    }

    public async Task SetStudentCourseAsync(string userId, Guid? courseId, CancellationToken cancellationToken = default)
    {
        string accessToken = await GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "functions/v1/admin-users",
            new { action = "set_course", userId, courseId }, accessToken, cancellationToken);
    }

    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        string? accessToken = await SecureStorage.Default.GetAsync(AccessTokenStorageKey);
        try
        {
            if (!string.IsNullOrWhiteSpace(accessToken))
            {
                using var response = await SendAsync(HttpMethod.Post, "auth/v1/logout", null, accessToken, cancellationToken);
            }
        }
        catch (InvalidOperationException)
        {
            // Network and Supabase errors must not prevent local sign-out.
        }
        catch (SupabaseRequestException)
        {
            // The local session is cleared below even if remote logout fails.
        }
        finally
        {
            await ClearSessionAsync();
        }
    }

    private async Task<string> GetValidAccessTokenAsync(CancellationToken cancellationToken)
    {
        string? accessToken = await SecureStorage.Default.GetAsync(AccessTokenStorageKey);
        string? refreshToken = await SecureStorage.Default.GetAsync(RefreshTokenStorageKey);
        string? expiryText = await SecureStorage.Default.GetAsync(ExpiryStorageKey);
        if (string.IsNullOrWhiteSpace(accessToken) || string.IsNullOrWhiteSpace(refreshToken))
            throw new InvalidOperationException("Please sign in again to continue.");

        if (DateTimeOffset.TryParse(expiryText, out var expiresAt) && expiresAt > DateTimeOffset.UtcNow.AddMinutes(1))
            return accessToken;

        var refreshed = await RefreshSessionAsync(refreshToken, cancellationToken);
        return refreshed.AccessToken;
    }

    private async Task<AuthSession> RefreshSessionAsync(string refreshToken, CancellationToken cancellationToken)
    {
        await _refreshLock.WaitAsync(cancellationToken);
        try
        {
            string? latestToken = await SecureStorage.Default.GetAsync(RefreshTokenStorageKey);
            if (latestToken is not null && latestToken != refreshToken)
            {
                refreshToken = latestToken;
                string? currentAccess = await SecureStorage.Default.GetAsync(AccessTokenStorageKey);
                string? expiryText = await SecureStorage.Default.GetAsync(ExpiryStorageKey);
                if (!string.IsNullOrWhiteSpace(currentAccess)
                    && DateTimeOffset.TryParse(expiryText, out var currentExpiry)
                    && currentExpiry > DateTimeOffset.UtcNow.AddMinutes(1))
                    return new AuthSession(currentAccess, refreshToken, await SecureStorage.Default.GetAsync(UserIdStorageKey) ?? string.Empty,
                        await SecureStorage.Default.GetAsync(EmailStorageKey) ?? string.Empty, currentExpiry);
            }

            using var response = await SendAsync(
                HttpMethod.Post,
                "auth/v1/token?grant_type=refresh_token",
                new { refresh_token = refreshToken },
                cancellationToken: cancellationToken);
            var payload = await response.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions, cancellationToken);
            if (payload?.AccessToken is null || payload.RefreshToken is null)
                throw new InvalidOperationException("The sign-in session could not be refreshed. Please sign in again.");

            var session = ToSession(payload, payload.User?.Email ?? await SecureStorage.Default.GetAsync(EmailStorageKey) ?? string.Empty);
            await SaveSessionAsync(session);
            return session;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string relativePath,
        object? body,
        string? accessToken = null,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(method, new Uri(_options.ProjectUrl, relativePath));
        request.Headers.Add("apikey", _options.PublishableKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrWhiteSpace(accessToken))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        if (body is not null)
            request.Content = JsonContent.Create(body, options: JsonOptions);

        HttpResponseMessage response;
        try
        {
            response = await _httpClient.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            throw new InvalidOperationException("Could not reach Supabase. Check your internet connection and try again.", exception);
        }
        if (!response.IsSuccessStatusCode)
        {
            string responseText = await response.Content.ReadAsStringAsync(cancellationToken);
            string message = TryGetErrorMessage(responseText) ?? $"Supabase request failed ({(int)response.StatusCode}).";
            var statusCode = response.StatusCode;
            response.Dispose();
            throw new SupabaseRequestException(statusCode, message);
        }
        return response;
    }

    private static string? TryGetErrorMessage(string responseText)
    {
        try
        {
            using var document = JsonDocument.Parse(responseText);
            foreach (string key in new[] { "msg", "message", "error_description", "error", "details" })
            {
                if (document.RootElement.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String)
                    return value.GetString();
            }
        }
        catch (JsonException)
        {
        }
        return null;
    }

    private static async Task<AuthSession> ReadSessionAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        using (response)
        {
            var payload = await response.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions, cancellationToken);
            if (payload?.AccessToken is null || payload.RefreshToken is null || payload.User?.Id is null)
                throw new InvalidOperationException("Supabase did not return a valid sign-in session.");
            return ToSession(payload, payload.User.Email ?? string.Empty);
        }
    }

    private static AuthSession ToSession(AuthResponse payload, string email) => new(
        payload.AccessToken!,
        payload.RefreshToken!,
        payload.User?.Id ?? string.Empty,
        email,
        DateTimeOffset.UtcNow.AddSeconds(Math.Max(payload.ExpiresIn, 60)));

    private static async Task SaveSessionAsync(AuthSession session)
    {
        await SecureStorage.Default.SetAsync(AccessTokenStorageKey, session.AccessToken);
        await SecureStorage.Default.SetAsync(RefreshTokenStorageKey, session.RefreshToken);
        await SecureStorage.Default.SetAsync(UserIdStorageKey, session.UserId);
        await SecureStorage.Default.SetAsync(EmailStorageKey, session.Email);
        await SecureStorage.Default.SetAsync(ExpiryStorageKey, session.ExpiresAt.ToString("O"));
    }

    private static Task ClearSessionAsync()
    {
        SecureStorage.Default.Remove(AccessTokenStorageKey);
        SecureStorage.Default.Remove(RefreshTokenStorageKey);
        SecureStorage.Default.Remove(UserIdStorageKey);
        SecureStorage.Default.Remove(EmailStorageKey);
        SecureStorage.Default.Remove(ExpiryStorageKey);
        SecureStorage.Default.Remove(DisplayNameStorageKey);
        return Task.CompletedTask;
    }

    private sealed record AuthSession(string AccessToken, string RefreshToken, string UserId, string Email, DateTimeOffset ExpiresAt);

    private sealed class AuthResponse
    {
        [JsonPropertyName("access_token")]
        public string? AccessToken { get; init; }

        [JsonPropertyName("refresh_token")]
        public string? RefreshToken { get; init; }

        [JsonPropertyName("expires_in")]
        public int ExpiresIn { get; init; }

        public AuthUser? User { get; init; }
    }

    private sealed class AuthUser
    {
        public string? Id { get; init; }
        public string? Email { get; init; }
    }

    private sealed class AuthUserProfileResponse
    {
        [JsonPropertyName("user_metadata")]
        public AuthUserMetadata? UserMetadata { get; init; }
    }

    private sealed class AuthUserMetadata
    {
        [JsonPropertyName("display_name")]
        public string? DisplayName { get; init; }

        [JsonPropertyName("full_name")]
        public string? FullName { get; init; }

        [JsonPropertyName("name")]
        public string? Name { get; init; }
    }

    private sealed class RoleResponse
    {
        public string Role { get; init; } = string.Empty;

        [JsonPropertyName("must_change_password")]
        public bool MustChangePassword { get; init; }

        [JsonPropertyName("assigned_subject_id")]
        public string? AssignedSubjectId { get; init; }

        [JsonPropertyName("is_active")]
        public bool IsActive { get; init; }
    }

    private sealed class AvatarResponse
    {
        [JsonPropertyName("avatar_url")]
        public string? AvatarUrl { get; init; }
    }

    private sealed class ProfileResponse
    {
        public string Id { get; init; } = string.Empty;

        [JsonPropertyName("display_name")]
        public string DisplayName { get; init; } = string.Empty;

        [JsonPropertyName("avatar_url")]
        public string? AvatarUrl { get; init; }

        public string Role { get; init; } = string.Empty;

        [JsonPropertyName("must_change_password")]
        public bool MustChangePassword { get; init; }

        [JsonPropertyName("is_active")]
        public bool IsActive { get; init; }

        [JsonPropertyName("is_initial_admin")]
        public bool IsInitialAdmin { get; init; }
    }

    private sealed class SubjectResponse
    {
        public string Id { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Code { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;

        [JsonPropertyName("is_active")]
        public bool IsActive { get; init; }
    }

    private sealed class SubjectQuestionCountResponse
    {
        [JsonPropertyName("subject_id")]
        public Guid SubjectId { get; init; }
        [JsonPropertyName("question_count")]
        public long QuestionCount { get; init; }
    }

    private sealed class AdminUsersResponse
    {
        public List<AdminUserInfo> Users { get; init; } = [];
    }

    private class AdminExamResponse
    {
        public Guid Id { get; init; }
        public string Title { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        [JsonPropertyName("course_name")] public string CourseName { get; init; } = string.Empty;
        [JsonPropertyName("duration_minutes")] public int DurationMinutes { get; init; }
        [JsonPropertyName("total_marks")] public int TotalMarks { get; init; }
        [JsonPropertyName("pass_mark")] public int PassMark { get; init; }
        [JsonPropertyName("starts_at")] public DateTimeOffset? StartsAt { get; init; }
        [JsonPropertyName("ends_at")] public DateTimeOffset? EndsAt { get; init; }
        [JsonPropertyName("max_attempts")] public int MaxAttempts { get; init; }
        [JsonPropertyName("question_count")] public int QuestionCount { get; init; }
        public string Status { get; init; } = string.Empty;
        [JsonPropertyName("created_at")] public DateTimeOffset CreatedAt { get; init; }
    }

    private sealed class AvailableExamResponse : AdminExamResponse { }

    private sealed class ActiveExamAttemptResponse
    {
        [JsonPropertyName("attempt_id")] public Guid AttemptId { get; init; }
        [JsonPropertyName("exam_title")] public string ExamTitle { get; init; } = string.Empty;
        [JsonPropertyName("started_at")] public DateTimeOffset StartedAt { get; init; }
        [JsonPropertyName("duration_minutes")] public int DurationMinutes { get; init; }
    }

    private sealed class OnlineExamQuestionResponse
    {
        [JsonPropertyName("attempt_id")] public Guid AttemptId { get; init; }
        [JsonPropertyName("exam_title")] public string ExamTitle { get; init; } = string.Empty;
        [JsonPropertyName("duration_minutes")] public int DurationMinutes { get; init; }
        [JsonPropertyName("started_at")] public DateTimeOffset StartedAt { get; init; }
        [JsonPropertyName("question_id")] public Guid QuestionId { get; init; }
        [JsonPropertyName("subject_name")] public string SubjectName { get; init; } = string.Empty;
        public string Prompt { get; init; } = string.Empty;
        public List<string> Options { get; init; } = [];
        [JsonPropertyName("display_order")] public int DisplayOrder { get; init; }
        [JsonPropertyName("selected_option")] public int? SelectedOption { get; init; }
        public bool Flagged { get; init; }
    }

    private sealed class AdminExamResultResponse
    {
        [JsonPropertyName("attempt_id")] public Guid AttemptId { get; init; }
        [JsonPropertyName("student_name")] public string StudentName { get; init; } = string.Empty;
        [JsonPropertyName("exam_title")] public string ExamTitle { get; init; } = string.Empty;
        [JsonPropertyName("course_name")] public string CourseName { get; init; } = string.Empty;
        public string Mode { get; init; } = string.Empty;
        [JsonPropertyName("submitted_at")] public DateTimeOffset? SubmittedAt { get; init; }
        [JsonPropertyName("result_released_at")] public DateTimeOffset? ResultReleasedAt { get; init; }
        public int? Score { get; init; }
        [JsonPropertyName("total_questions")] public int? TotalQuestions { get; init; }
        [JsonPropertyName("total_marks")] public int? TotalMarks { get; init; }
        [JsonPropertyName("subject_breakdown")] public JsonElement SubjectBreakdown { get; init; }
    }

    private sealed class ExamSubjectPlanResponse
    {
        [JsonPropertyName("subject_id")] public Guid SubjectId { get; init; }
        [JsonPropertyName("question_count")] public int QuestionCount { get; init; }
    }

    private sealed class CourseSubjectResponse
    {
        [JsonPropertyName("subject_id")] public Guid SubjectId { get; init; }
    }

    private sealed class CourseResponse
    {
        public Guid Id { get; init; }
        public string Name { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        [JsonPropertyName("is_active")] public bool IsActive { get; init; }
    }

    private sealed class SystemSettingResponse
    {
        [JsonPropertyName("setting_value")] public JsonElement SettingValue { get; init; }
    }

    private sealed class AdminAnnouncementResponse
    {
        public Guid Id { get; init; }
        public string Title { get; init; } = string.Empty;
        public string Message { get; init; } = string.Empty;
        public string Audience { get; init; } = string.Empty;
        [JsonPropertyName("created_at")] public DateTimeOffset CreatedAt { get; init; }
    }

    private sealed class TemporaryPasswordResponse
    {
        [JsonPropertyName("temporaryPassword")]
        public string? TemporaryPassword { get; init; }
    }

    private sealed class NotificationResponse
    {
        public Guid Id { get; init; }
        public string Title { get; init; } = string.Empty;
        public string Message { get; init; } = string.Empty;
        public string Kind { get; init; } = string.Empty;

        [JsonPropertyName("created_at")]
        public DateTimeOffset CreatedAt { get; init; }

        [JsonPropertyName("read_at")]
        public DateTimeOffset? ReadAt { get; init; }
    }

    private sealed class AdminDashboardSummaryResponse
    {
        [JsonPropertyName("total_users")]
        public long TotalUsers { get; init; }
        [JsonPropertyName("total_questions")]
        public long TotalQuestions { get; init; }
        [JsonPropertyName("completed_exams")]
        public long CompletedExams { get; init; }
        [JsonPropertyName("pending_approvals")]
        public long PendingApprovals { get; init; }
        [JsonPropertyName("pending_releases")]
        public long PendingReleases { get; init; }
        [JsonPropertyName("pending_results")]
        public long PendingResults { get; init; }
    }

    private sealed class AdminPendingAttemptResponse
    {
        public Guid Id { get; init; }
        [JsonPropertyName("student_id")]
        public Guid StudentId { get; init; }
        [JsonPropertyName("submitted_at")]
        public DateTimeOffset SubmittedAt { get; init; }
    }

    private sealed class AdminStudentProfileResponse
    {
        public Guid Id { get; init; }
        [JsonPropertyName("display_name")]
        public string DisplayName { get; init; } = string.Empty;
    }

    private sealed class StudentAttemptResponse
    {
        [JsonPropertyName("attempt_id")]
        public Guid AttemptId { get; init; }
        public string Mode { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;

        [JsonPropertyName("submitted_at")]
        public DateTimeOffset? SubmittedAt { get; init; }

        [JsonPropertyName("result_released_at")]
        public DateTimeOffset? ResultReleasedAt { get; init; }
        public int? Score { get; init; }

        [JsonPropertyName("total_questions")]
        public int? TotalQuestions { get; init; }
        [JsonPropertyName("total_marks")]
        public int? TotalMarks { get; init; }
    }

    private sealed class ReleasedQuestionResponse
    {
        public Guid Id { get; init; }

        [JsonPropertyName("subject_id")]
        public Guid SubjectId { get; init; }
        public string Prompt { get; init; } = string.Empty;
        public List<string> Options { get; init; } = [];

        [JsonPropertyName("created_at")]
        public DateTimeOffset ReleaseAt { get; init; }
    }

    private sealed class AdminQuestionQueueResponse
    {
        public Guid Id { get; init; }
        [JsonPropertyName("teacher_name")]
        public string TeacherName { get; init; } = string.Empty;
        [JsonPropertyName("subject_name")]
        public string SubjectName { get; init; } = string.Empty;
        public string Prompt { get; init; } = string.Empty;
        public List<string> Options { get; init; } = [];
        public string Status { get; init; } = string.Empty;
        [JsonPropertyName("admin_release_at")]
        public DateTimeOffset? ReleaseAt { get; init; }
        [JsonPropertyName("created_at")]
        public DateTimeOffset CreatedAt { get; init; }
        [JsonPropertyName("review_note")]
        public string? ReviewNote { get; init; }
    }

    private sealed class AdminQuestionAnswerKeyResponse
    {
        [JsonPropertyName("question_id")]
        public Guid QuestionId { get; init; }
        [JsonPropertyName("correct_option_index")]
        public int CorrectOptionIndex { get; init; }
        public string Explanation { get; init; } = string.Empty;
    }

    private sealed class TeacherQuestionResponse
    {
        public Guid Id { get; init; }
        [JsonPropertyName("subject_id")]
        public Guid SubjectId { get; init; }
        public string Prompt { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        [JsonPropertyName("review_note")]
        public string? ReviewNote { get; init; }
        [JsonPropertyName("created_at")]
        public DateTimeOffset CreatedAt { get; init; }
    }
}

public sealed record UserRoleInfo(string Role, bool MustChangePassword, string? AssignedSubjectId);
public sealed record SignInResult(UserRoleInfo Role, string Email);
public sealed record SignUpResult(bool SignedIn, string Message);
public sealed record AccountProfile(string Id, string DisplayName, string Role, string Email, bool IsActive,
    bool MustChangePassword, string? AvatarUrl, bool AvatarColumnAvailable);
public sealed record SubjectInfo(string Id, string Name, string Code, string Description, bool IsActive, long QuestionCount = 0)
{
    public string QuestionCountText => QuestionCount == 1 ? "1 released question" : $"{QuestionCount:N0} released questions";
}
public sealed record NotificationInfo(Guid Id, string Title, string Message, string Kind, DateTimeOffset CreatedAt, DateTimeOffset? ReadAt);
public sealed record StudentAttemptInfo(Guid AttemptId, string Mode, string Status, DateTimeOffset? SubmittedAt,
    DateTimeOffset? ResultReleasedAt, int? Score, int? TotalQuestions, int? TotalMarks);
public sealed record AdminDashboardSummary(long TotalUsers, long TotalQuestions, long CompletedExams,
    long PendingApprovals, long PendingReleases, long PendingResults);
public sealed record AdminPendingResult(Guid AttemptId, string StudentName, DateTimeOffset SubmittedAt);
public sealed record AdminQuestionInfo(Guid Id, string TeacherName, string SubjectName, string Prompt,
    List<string> Options, string Status, DateTimeOffset? ReleaseAt, DateTimeOffset CreatedAt,
    string? ReviewNote, int? CorrectOptionIndex, string Explanation);
public sealed record AdminExamSubjectPlan(Guid SubjectId, int QuestionCount);
public sealed record AdminExamDraft(Guid? Id, string Title, string Description, string CourseName,
    int DurationMinutes, int TotalMarks, int PassMark, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt,
    int MaxAttempts, IReadOnlyList<AdminExamSubjectPlan> SubjectPlan);
public sealed record AdminExamInfo(Guid Id, string Title, string Description, string CourseName,
    int DurationMinutes, int TotalMarks, int PassMark, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt,
    int MaxAttempts, int QuestionCount, string Status, DateTimeOffset CreatedAt);
public sealed record AvailableExamInfo(Guid Id, string Title, string Description, string CourseName,
    int DurationMinutes, int TotalMarks, int PassMark, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt,
    int MaxAttempts, int QuestionCount);
public sealed record OnlineExamQuestionInfo(Guid AttemptId, string ExamTitle, int DurationMinutes,
    DateTimeOffset StartedAt, Guid QuestionId, string SubjectName, string Prompt, List<string> Options,
    int DisplayOrder, int? SelectedOption, bool Flagged);
public sealed record ActiveExamAttemptInfo(Guid AttemptId, string ExamTitle, DateTimeOffset StartedAt, int DurationMinutes);
public sealed record AdminExamResultInfo(Guid AttemptId, string StudentName, string ExamTitle, string CourseName,
    string Mode, DateTimeOffset? SubmittedAt, DateTimeOffset? ResultReleasedAt, int? Score, int? TotalQuestions,
    int? TotalMarks, JsonElement SubjectBreakdown)
{
    public bool IsReleased => ResultReleasedAt.HasValue;
}
public sealed record CourseInfo(Guid Id, string Name, string Description, bool IsActive)
{
    public string StatusText => IsActive ? "Active · available for student and exam assignment" : "Inactive · hidden from new assignments";
    public string ToggleText => IsActive ? "Deactivate" : "Activate";
}
public sealed record ExamRulesInfo(string AppName, int PassMark, int DefaultDurationMinutes, int MaxAttempts);
public sealed record AdminAnnouncementInfo(Guid Id, string Title, string Message, string Audience, DateTimeOffset CreatedAt);
public sealed record TeacherQuestionInfo(Guid Id, Guid SubjectId, string Prompt, string Status,
    string? ReviewNote, DateTimeOffset CreatedAt);
public sealed record AdminUserInfo(string Id, string DisplayName, string Email, string Role, bool IsActive,
    string Subject, DateTimeOffset CreatedAt, bool IsInitialAdmin = false, string Course = "",
    int AttemptCount = 0, double? BestScorePercent = null)
{
    public bool HasSubject => !string.IsNullOrWhiteSpace(Subject);
    public bool IsStudent => Role == "student";
    public bool CanManage => Role != "admin";
    public bool CanPromoteAdmin => !IsInitialAdmin && Role != "admin";
    public bool CanDemoteAdmin => !IsInitialAdmin && Role == "admin";
    public bool HasCourse => !string.IsNullOrWhiteSpace(Course);
    public string SubjectText => HasSubject ? $"Subject · {Subject}" : string.Empty;
    public string CourseText => HasCourse ? $"Course · {Course}" : "Course not assigned";
    public string AttemptsText => $"{AttemptCount:N0} completed attempts · best {BestScorePercent?.ToString("0.#") + "%" ?? "—"}";
    public string StatusText => IsActive ? "Active" : "Suspended";
}
public sealed record ReleasedQuestionInfo(Guid Id, Guid SubjectId, string Prompt, List<string> Options, DateTimeOffset CreatedAt);

public sealed class SupabaseRequestException(HttpStatusCode statusCode, string message) : Exception(message)
{
    public HttpStatusCode StatusCode { get; } = statusCode;
}
