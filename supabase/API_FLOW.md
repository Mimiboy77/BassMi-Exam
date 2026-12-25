# BassMi Exam backend API and role flow

## Workflow and trust boundaries

This folder defines the server schema and API contract. The MAUI client connects sign-in, student-only signup, password recovery email requests, secure session storage/refresh, role lookup, profile editing and avatar upload, student attempt history, notifications, active subject listings, and a released-question cache that refreshes on connectivity restoration. The admin client supports teacher and user management, subject/course configuration, exam authoring and publication, result review/release/withdrawal, announcements, system defaults, and reports. Published online exams snapshot released questions, persist answers on the server, and keep scores hidden until an admin releases them. Teachers can submit four-option questions and inspect their own submission statuses.

1. Student signup uses Supabase Auth. The database signup trigger always creates the profile as `student`; the app has no role selector.
2. The project owner creates one initial Auth account, then promotes that account once in the SQL Editor and marks it `is_initial_admin`. That account cannot be changed through normal admin management.
3. An authenticated admin calls the `admin-users` Edge Function to create a teacher. The function verifies the caller's live profile, creates the Auth user with a random temporary password, assigns exactly one subject, and returns the password once. The teacher signs in and must change it before reaching the dashboard.
4. A teacher's active subject assignment is enforced by database row-level security, not only by the UI. Teachers cannot review or release questions.
5. Teachers submit a four-option question and private answer key in one `teacher_submit_question` RPC; the subject assignment is enforced server-side and the question enters `pending_review`. Approved question content is immutable; an edit must create a new version. Admin review uses protected review RPCs, then releases approved questions immediately or schedules a release.
6. Students can query released question content only. Practice review returns its explanation immediately. Mock answer keys and scores remain private; submission returns `pending_release`. Only an admin release makes the score and answer review available.
7. Notifications are recipient-scoped. Released-question sync retries when connectivity returns and stores downloaded prompts/options for offline browsing. Teacher question submissions currently require an active connection; offline submission queues and bulk import remain future work.

## Connection values

The MAUI client uses the public Project URL and publishable key registered in `Services/SupabaseBackendOptions.cs`. Those values are not passwords. Never place a `service_role` or `sb_secret_...` key in MAUI, a template, or a request from the app.

Edge Functions need their server-side Supabase URL, public/anon key, and service-role key configured as function secrets by the project owner. The service-role key is used only inside Edge Functions and must never be sent to the app or chat.

## Email confirmation setup

Supabase Email confirmation is controlled in **Authentication → Providers → Email**. When testing in this app, you may temporarily enable or disable **Confirm email** according to whether you want sign-up confirmation.

For a mobile confirmation link, add an app redirect URL in **Authentication → URL Configuration → Redirect URLs**. This MAUI app should use the custom scheme `bassmi://auth/callback`; do not leave the development link as `http://localhost:3000`. The app must also be configured with that Android intent-filter/deep-link route before the confirmation link can return to the installed app. If email confirmation is disabled for a local emulator test, new users receive a session immediately; for production, keep confirmation enabled and configure the custom redirect.

## Supabase Auth routes

Use the standard Supabase Auth API with `apikey: <publishable key>`:

- `POST /auth/v1/signup` — student registration only; do not send a role value.
- `POST /auth/v1/token?grant_type=password` — sign in.
- `POST /auth/v1/recover` — send a password recovery email.
- `GET /auth/v1/user` — validate the current access token.
- `PUT /auth/v1/user` — change the signed-in user's password using the current bearer token.
- `POST /rest/v1/rpc/complete_my_password_change` — clear only the signed-in user's `must_change_password` flag after Auth accepts the new password. Apply the updated `supabase/setup.sql` to install this RPC; no password-change Edge Function is required.
- `POST /rest/v1/rpc/get_my_role` — load role, forced-password-change flag, active status, and (for teachers) assigned subject before choosing a role route.

## Admin APIs

All calls use a current admin bearer token. The `admin-users` Edge Function checks the caller's profile role; database RPCs and row-level security independently enforce admin access for REST operations.

- `POST /functions/v1/admin-users` with `{ "action":"create_teacher", "email":"...", "displayName":"...", "subjectId":"..." }` — creates teacher, assigns exactly one subject, and returns the one-time temporary password.
- `POST /functions/v1/admin-users` with `{ "action":"assign_subject", "userId":"...", "subjectId":"..." }` — replace the teacher's single assignment; function verifies the active subject and records the acting admin.
- `POST /functions/v1/admin-users` with `{ "action":"revoke_subject", "userId":"..." }` — revoke the subject assignment.
- Same endpoint actions `suspend`, `restore`, and `soft_delete` — suspend/restore student or teacher Auth access, or mark the account deleted without removing historical questions/results. Teacher assignments are revoked on soft-delete and restored on restore; administrator accounts are protected.
- `POST /functions/v1/admin-users` with `{ "action":"reset_password", "userId":"..." }` — generate a temporary student password, require a password change at next sign-in, and return it once for private delivery.
- `GET /rest/v1/rpc/get_admin_dashboard_summary` — counts for users, questions, completed exams, approvals, scheduled releases, and submitted mock results pending release.
- `GET /rest/v1/exam_attempts?select=id,student_id,submitted_at&mode=eq.mock&status=eq.submitted&result_released_at=is.null` — administrator-only queue of mock results awaiting release; join student profile names through the admin-only profile policy.
- `POST /rest/v1/rpc/admin_release_exam_results` with `{ "p_attempt_ids":[...] }` — release selected pending mock or published-exam results atomically and notify the affected students. Practice results are released automatically and cannot be held or released through this action.
- `POST /rest/v1/rpc/admin_unrelease_exam_results` with `{ "p_attempt_ids":[...] }` — withdraw already-released mock/exam results and notify affected students while preserving the stored score.
- `POST /rest/v1/rpc/admin_save_exam` — create or edit an exam draft with schedule, configured course name (or blank for all students), marks, attempts, and per-subject question counts. Course-scoped exams are visible and startable only by students assigned to that active course.
- `POST /rest/v1/rpc/admin_set_exam_status` with `{ "p_exam_id":"...", "p_status":"published"|"draft"|"closed" }` — publish, unpublish, or close an exam. Publishing snapshots a random selection of approved, released questions and notifies students.
- `POST /rest/v1/rpc/admin_send_announcement` — record an announcement and create in-app notification rows for all active students, a course, or one student.
- `POST /rest/v1/rpc/admin_update_exam_rules`, `admin_create_course`, `admin_set_course_subjects`, and `admin_set_course_active` — manage defaults and course requirements.
- `POST /rest/v1/rpc/get_admin_report_summary` — aggregate user, question-bank, attempt, pending-result, score, subject, and missed-question metrics.
- `GET /rest/v1/admin_question_queue?status=in.(pending_review,approved)&admin_release_at=is.null` — the app loads pending review and approved-but-unreleased rows, then fetches answer keys separately for admin review.
- `POST /rest/v1/rpc/admin_review_questions` with `{ "p_question_ids":[...], "p_decision":"approved"|"rejected", "p_note":"..." }` — review selected questions; approval validates every answer key and notifies the teacher.
- `POST /rest/v1/rpc/admin_release_questions_now` with `{ "p_question_ids":[...] }` — immediately release approved questions transactionally and notify their authors. Students receive released question content on the next successful sync.
- `POST /rest/v1/rpc/admin_schedule_question_release` with `{ "p_question_ids":[...], "p_release_at":"ISO-8601 timestamp" }` — schedule a future release through the backend API; the current admin screen exposes immediate release only.

## Teacher APIs

- `POST /rest/v1/rpc/get_teacher_dashboard_summary` — status counts scoped to the teacher's one assigned subject.
- `GET /rest/v1/my_teacher_questions` — teacher's own question/version list with review status and feedback.
- `POST /rest/v1/rpc/teacher_submit_question` — atomically submit a question with exactly four non-empty options and its private answer key; the server verifies the assigned subject.
- `POST /rest/v1/rpc/teacher_submit_question_revision` — create a new pending version from an approved question; the released version is unchanged.
- Bulk Word/Excel/offline import UI and row-specific validation remain future work.
- `POST /rest/v1/rpc/get_teacher_subject_results` — released results for the assigned subject only.
- Teachers do not have any approval or release RPC. Editing approved content must submit a new version instead of changing the released row.

## Student APIs

- `GET /rest/v1/released_questions` — released question text/options only; answer keys are in a separate protected table. The app selects only columns already exposed by the original view (`id`, `subject_id`, `prompt`, `options`, and `created_at`), not the internal `admin_release_at` column. It merges released question content into its local cache when online and automatically retries after connectivity returns. It generates an on-device notification for newly downloaded questions; those public prompts/options remain browsable offline. Existing demo exam attempts do not yet use this remote question bank.
- `POST /rest/v1/rpc/get_subject_question_counts` — active subjects with question counts scoped to published content for students and role-allowed content for teachers/admins.
- `GET/PATCH /rest/v1/profiles` — read/update the current user's display name and avatar URL; RLS and column grants prohibit changing role or account state.
- `POST /storage/v1/object/avatars/{userId}/{file}` — upload a profile image to the public `avatars` bucket; RLS confines authenticated uploads to the caller's own folder.
- `GET/PATCH /rest/v1/notifications` — read recipient-scoped notifications and mark them read.
- `POST /rest/v1/rpc/get_student_attempt_history` — retrieve the student's online attempt history with scores withheld until release.
- `POST /rest/v1/rpc/practice_question_feedback` with `{ "p_attempt_id":"...", "p_question_id":"...", "p_selected_option":1 }` — records the selection and returns its correctness/explanation only for the student's own active practice attempt.
- `POST /rest/v1/rpc/start_exam_attempt` with `{ "p_mode":"practice"|"mock", "p_question_ids":[...], "p_subject_combination":[...] }` — create an attempt from released questions. A full mock is validated as 60 English + 40 each in three selected subjects (180 total).
- `POST /rest/v1/rpc/save_attempt_answer` with `{ "p_attempt_id":"...", "p_question_id":"...", "p_selected_option":1, "p_flagged":false }` — persist an answer/flag. Send `null` to clear the answer while keeping the flag state.
- `POST /rest/v1/rpc/submit_exam_attempt` with `{ "p_attempt_id":"..." }` — finalize. Practice is available immediately; a full mock remains `pending_release` with score hidden.
- `GET /rest/v1/available_exams` — published exams currently within their start/end window, without answer keys.
- `POST /rest/v1/rpc/start_published_exam` with `{ "p_exam_id":"..." }` — enforce schedule and attempt limits, then create an attempt using the exam's question snapshot.
- `POST /rest/v1/rpc/get_my_active_exam_attempts` and `get_my_exam_attempt` — resume an in-progress online exam; delivered question payloads omit answer keys.
- `POST /rest/v1/rpc/save_attempt_answer` — save an online-exam answer/flag. The server rejects changes after the exam duration expires.
- `POST /rest/v1/rpc/submit_exam_attempt` — finalize the exam; the score remains hidden as pending until administrator release. Published-exam scores are proportionally scaled to the configured total marks; practice and legacy mock scores remain correct-answer counts.
- `POST /rest/v1/rpc/get_student_attempt_history` — history; score fields remain null until release.
- `POST /rest/v1/rpc/get_released_attempt_result` and `get_released_attempt_review` — owner-only and require admin release for mocks and online exams. The review supports All/Correct/Wrong/Flagged filters in the app.

## First setup sequence

1. Run `supabase/setup.sql` in the Supabase SQL Editor. It safely repairs blank student profile names from `auth.users.raw_user_meta_data` (`display_name` or `full_name`) and updates the signup trigger for future accounts. Do not run the obsolete `supabase/migrations/001_initial_schema.sql` draft. To enable optional profile photos on an existing setup, also run `supabase/student_profile_patch.sql`; it adds `profiles.avatar_url`, the public avatar bucket, and per-user upload policies, then reloads the PostgREST schema cache.
2. Create the first account using Supabase Auth, then run the one-time admin promotion SQL at the end of `setup.sql` with that account's email.
3. Deploy the `admin-users` Edge Function and configure its server-side secrets without sharing the service-role key. Password changes use the authenticated Supabase Auth API and `complete_my_password_change` RPC; no password-change Edge Function is needed.
4. Smoke-test signup as student, role lookup, teacher creation/temporary-password change, teacher question submission, admin approve and release, student question sync, exam creation/publication, student start/resume/submit, pending score visibility, result release/withdrawal, announcement delivery, course requirements, user suspension/course assignment, and reports before turning on production accounts.
