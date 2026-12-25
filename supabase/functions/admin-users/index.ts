import { createClient } from "https://esm.sh/@supabase/supabase-js@2";

const corsHeaders = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Headers": "authorization, x-client-info, apikey, content-type",
  "Access-Control-Allow-Methods": "POST, OPTIONS",
};

const jsonResponse = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { ...corsHeaders, "Content-Type": "application/json" },
  });

const randomTemporaryPassword = () => {
  const alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%";
  const bytes = crypto.getRandomValues(new Uint8Array(32));
  return Array.from(bytes, (byte) => alphabet[byte % alphabet.length]).join("");
};

Deno.serve(async (request) => {
  if (request.method === "OPTIONS") return new Response("ok", { headers: corsHeaders });
  if (request.method !== "POST") return jsonResponse(405, { error: "Method not allowed." });

  const authorization = request.headers.get("Authorization");
  if (!authorization?.startsWith("Bearer ")) return jsonResponse(401, { error: "Sign-in required." });

  const projectUrl = Deno.env.get("SUPABASE_URL");
  const publishableKey = Deno.env.get("SUPABASE_ANON_KEY") ?? Deno.env.get("SUPABASE_PUBLISHABLE_KEY");
  const serviceRoleKey = Deno.env.get("SUPABASE_SERVICE_ROLE_KEY");
  if (!projectUrl || !publishableKey || !serviceRoleKey) {
    return jsonResponse(500, { error: "The admin-users function is not configured." });
  }

  const token = authorization.slice("Bearer ".length);
  const authClient = createClient(projectUrl, publishableKey, {
    auth: { persistSession: false, autoRefreshToken: false },
  });
  const { data: { user }, error: authError } = await authClient.auth.getUser(token);
  if (authError || !user) return jsonResponse(401, { error: "Session is invalid or expired." });

  const adminClient = createClient(projectUrl, serviceRoleKey, {
    auth: { persistSession: false, autoRefreshToken: false },
  });
  const { data: caller, error: profileError } = await adminClient
    .from("profiles")
    .select("role,is_active")
    .eq("id", user.id)
    .maybeSingle();
  if (profileError) {
    console.error("admin-users caller profile lookup failed", { code: profileError.code, message: profileError.message });
    return jsonResponse(500, {
      error: `Could not verify administrator access (${profileError.code ?? "unknown"}): ${profileError.message}. Run supabase/admin_users_profile_patch.sql in the Supabase SQL Editor, then redeploy this function.`,
      code: profileError.code,
      details: profileError.message,
    });
  }
  if (!caller) return jsonResponse(403, { error: "No account profile is associated with this signed-in user." });
  if (caller.role !== "admin" || !caller.is_active) {
    return jsonResponse(403, { error: "Administrator role required. Sign in with an active administrator account." });
  }

  let payload: Record<string, unknown>;
  try {
    payload = await request.json();
  } catch {
    return jsonResponse(400, { error: "Request body must be valid JSON." });
  }

  const action = payload.action;
  if (action === "list_users") {
    const [{ data: authUsers, error: usersError }, { data: profiles, error: profilesError },
      { data: assignments, error: assignmentsError }, { data: subjects, error: subjectsError },
      { data: courses, error: coursesError }, { data: attempts, error: attemptsError },
      { data: results, error: resultsError }] = await Promise.all([
      adminClient.auth.admin.listUsers({ page: 1, perPage: 1000 }),
      adminClient.from("profiles").select("id,display_name,role,is_active,is_initial_admin,deleted_at,course_id,created_at").order("created_at", { ascending: false }),
      adminClient.from("teacher_assignments").select("teacher_id,subject_id,revoked_at"),
      adminClient.from("subjects").select("id,name"),
      adminClient.from("courses").select("id,name"),
      adminClient.from("exam_attempts").select("id,student_id,status"),
      adminClient.from("exam_attempt_results").select("attempt_id,score,total_questions,total_marks"),
    ]);
    const listError = usersError || profilesError || assignmentsError || subjectsError || coursesError || attemptsError || resultsError;
    if (listError) {
      console.error("admin-users list query failed", { code: listError.code, message: listError.message });
      return jsonResponse(500, {
        error: `Could not load administrator user records (${listError.code ?? "unknown"}): ${listError.message}. Apply the latest supabase/setup.sql in the SQL Editor, then retry.`,
        code: listError.code,
        details: listError.message,
      });
    }

    const emailById = new Map((authUsers?.users ?? []).map((item) => [item.id, item.email ?? ""]));
    const subjectNameById = new Map((subjects ?? []).map((item) => [item.id, item.name]));
    const courseNameById = new Map((courses ?? []).map((item) => [item.id, item.name]));
    const subjectByTeacher = new Map((assignments ?? []).filter((item) => !item.revoked_at)
      .map((item) => [item.teacher_id, subjectNameById.get(item.subject_id) ?? ""]));
    const resultByAttempt = new Map((results ?? []).map((item) => [item.attempt_id, item]));
    const attemptSummary = new Map<string, { count: number; bestPercent: number | null }>();
    for (const attempt of attempts ?? []) {
      if (attempt.status !== "submitted") continue;
      const summary = attemptSummary.get(attempt.student_id) ?? { count: 0, bestPercent: null };
      summary.count++;
      const result = resultByAttempt.get(attempt.id);
      if (result && result.total_marks > 0) {
        const percent = Math.round((1000 * result.score) / result.total_marks) / 10;
        summary.bestPercent = summary.bestPercent === null ? percent : Math.max(summary.bestPercent, percent);
      }
      attemptSummary.set(attempt.student_id, summary);
    }
    return jsonResponse(200, {
      users: (profiles ?? []).map((profile) => {
        const summary = attemptSummary.get(profile.id) ?? { count: 0, bestPercent: null };
        return {
          id: profile.id,
          displayName: profile.display_name,
          email: emailById.get(profile.id) ?? "",
          role: profile.role,
          isActive: profile.is_active && !profile.deleted_at,
          isInitialAdmin: profile.is_initial_admin,
          subject: subjectByTeacher.get(profile.id) ?? "",
          course: profile.course_id ? courseNameById.get(profile.course_id) ?? "" : "",
          attemptCount: summary.count,
          bestScorePercent: summary.bestPercent,
          createdAt: profile.created_at,
        };
      }),
    });
  }

  if (action === "create_teacher") {
    const email = typeof payload.email === "string" ? payload.email.trim().toLowerCase() : "";
    const displayName = typeof payload.displayName === "string" ? payload.displayName.trim() : "";
    const subjectId = typeof payload.subjectId === "string" ? payload.subjectId : "";
    if (!email || !displayName || !subjectId || !email.includes("@")) {
      return jsonResponse(400, { error: "A valid email, teacher name, and one subject are required." });
    }

    const { data: subject, error: subjectError } = await adminClient
      .from("subjects")
      .select("id")
      .eq("id", subjectId)
      .eq("is_active", true)
      .maybeSingle();
    if (subjectError) return jsonResponse(500, { error: "Could not verify the selected subject." });
    if (!subject) return jsonResponse(400, { error: "Select an active subject." });

    const temporaryPassword = randomTemporaryPassword();
    const { data: created, error: createError } = await adminClient.auth.admin.createUser({
      email,
      password: temporaryPassword,
      email_confirm: true,
      user_metadata: { display_name: displayName },
    });
    if (createError || !created.user) {
      return jsonResponse(400, { error: createError?.message ?? "Teacher account could not be created." });
    }

    const { error: profileUpdateError } = await adminClient
      .from("profiles")
      .update({ display_name: displayName, role: "teacher", must_change_password: true, is_active: true })
      .eq("id", created.user.id);
    if (profileUpdateError) {
      await adminClient.auth.admin.deleteUser(created.user.id);
      return jsonResponse(500, { error: "Teacher profile setup failed; the temporary account was removed." });
    }

    const { error: assignmentError } = await adminClient
      .from("teacher_assignments")
      .insert({ teacher_id: created.user.id, subject_id: subjectId, assigned_by: user.id });
    if (assignmentError) {
      await adminClient.auth.admin.deleteUser(created.user.id);
      return jsonResponse(500, { error: "Teacher subject assignment failed; the temporary account was removed." });
    }

    return jsonResponse(201, {
      userId: created.user.id,
      email,
      subjectId,
      mustChangePassword: true,
      temporaryPassword,
      message: "Copy this temporary password now and deliver it to the teacher through a private channel. It will not be shown again.",
    });
  }

  const targetUserId = typeof payload.userId === "string" ? payload.userId : "";
  if (!targetUserId) return jsonResponse(400, { error: "A userId is required for this action." });

  const { data: target, error: targetError } = await adminClient
    .from("profiles")
    .select("id,role,is_active,is_initial_admin,deleted_at")
    .eq("id", targetUserId)
    .maybeSingle();
  if (targetError) return jsonResponse(500, { error: "Could not load the target account." });
  if (!target) return jsonResponse(404, { error: "Account not found." });
  if (target.is_initial_admin) {
    return jsonResponse(403, { error: "The initial administrator account is protected." });
  }
  if (action === "set_role") {
    const role = typeof payload.role === "string" ? payload.role : "";
    if (targetUserId === user.id) return jsonResponse(400, { error: "Administrators cannot change their own role." });
    if (!["student", "teacher", "admin"].includes(role)) return jsonResponse(400, { error: "Choose student, teacher, or admin." });
    if (role === "teacher") {
      const { data: assignment, error: assignmentError } = await adminClient.from("teacher_assignments")
        .select("teacher_id").eq("teacher_id", targetUserId).is("revoked_at", null).maybeSingle();
      if (assignmentError) return jsonResponse(500, { error: "Could not verify a teacher subject assignment." });
      if (!assignment) return jsonResponse(400, { error: "Assign a subject before promoting this account to teacher." });
    }
    if (target.role === "admin" && role !== "admin") {
      const { count, error: adminsError } = await adminClient.from("profiles")
        .select("id", { count: "exact", head: true }).eq("role", "admin").eq("is_active", true).is("deleted_at", null);
      if (adminsError) return jsonResponse(500, { error: "Could not verify the active administrator count." });
      if ((count ?? 0) <= 1) return jsonResponse(409, { error: "The project must retain at least one active administrator." });
    }
    const { error: roleError } = await adminClient.from("profiles").update({ role, must_change_password: false }).eq("id", targetUserId);
    if (roleError) return jsonResponse(500, { error: "Account role could not be updated." });
    return jsonResponse(200, { userId: targetUserId, role });
  }
  if (action === "set_course") {
    if (target.role !== "student") return jsonResponse(400, { error: "Course assignment is available for student accounts only." });
    const courseId = typeof payload.courseId === "string" ? payload.courseId : null;
    if (courseId) {
      const { data: course, error: courseError } = await adminClient.from("courses").select("id").eq("id", courseId).eq("is_active", true).maybeSingle();
      if (courseError) return jsonResponse(500, { error: "Could not verify the selected course." });
      if (!course) return jsonResponse(400, { error: "Select an active course." });
    }
    const { error: courseUpdateError } = await adminClient.from("profiles").update({ course_id: courseId }).eq("id", targetUserId);
    if (courseUpdateError) return jsonResponse(500, { error: "Student course assignment could not be saved." });
    return jsonResponse(200, { userId: targetUserId, courseId });
  }
  if (target.role === "admin") {
    return jsonResponse(403, { error: "Use the promote/demote action for administrator accounts." });
  }
  if (target.deleted_at && action !== "restore") {
    return jsonResponse(409, { error: "Restore this soft-deleted account before applying another action." });
  }
  if ((action === "assign_subject" || action === "revoke_subject") && target.role !== "teacher") {
    return jsonResponse(400, { error: "Subject assignment actions are limited to teacher accounts." });
  }

  if (action === "reset_password") {
    if (target.role !== "student") return jsonResponse(400, { error: "Password reset from this screen is available for student accounts only." });
    const temporaryPassword = randomTemporaryPassword();
    const { error: passwordError } = await adminClient.auth.admin.updateUserById(targetUserId, { password: temporaryPassword });
    if (passwordError) return jsonResponse(500, { error: "Student password could not be reset." });
    const { error: profileError } = await adminClient.from("profiles")
      .update({ must_change_password: true }).eq("id", targetUserId);
    if (profileError) return jsonResponse(500, { error: "Password was reset, but the forced-change flag could not be set. Contact the administrator." });
    return jsonResponse(200, { temporaryPassword });
  }

  if (action === "assign_subject") {
    const subjectId = typeof payload.subjectId === "string" ? payload.subjectId : "";
    if (!subjectId) return jsonResponse(400, { error: "A subjectId is required." });
    const { data: subject, error: subjectError } = await adminClient
      .from("subjects")
      .select("id")
      .eq("id", subjectId)
      .eq("is_active", true)
      .maybeSingle();
    if (subjectError) return jsonResponse(500, { error: "Could not verify the selected subject." });
    if (!subject) return jsonResponse(400, { error: "Select an active subject." });
    const { error } = await adminClient.from("teacher_assignments").upsert({
      teacher_id: targetUserId,
      subject_id: subjectId,
      assigned_by: user.id,
      assigned_at: new Date().toISOString(),
      revoked_at: null,
    });
    if (error) return jsonResponse(500, { error: "Teacher subject assignment could not be updated." });
    return jsonResponse(200, { userId: targetUserId, assigned: true });
  }

  if (action === "revoke_subject") {
    const { error } = await adminClient
      .from("teacher_assignments")
      .update({ revoked_at: new Date().toISOString() })
      .eq("teacher_id", targetUserId)
      .is("revoked_at", null);
    if (error) return jsonResponse(500, { error: "Subject assignment could not be revoked." });
    return jsonResponse(200, { userId: targetUserId, revoked: true });
  }

  if (action === "suspend" || action === "soft_delete" || action === "restore") {
    const isRestore = action === "restore";
    const update = isRestore
      ? { is_active: true, deleted_at: null }
      : { is_active: false, deleted_at: action === "soft_delete" ? new Date().toISOString() : null };
    const { error: updateError } = await adminClient.from("profiles").update(update).eq("id", targetUserId);
    if (updateError) return jsonResponse(500, { error: "Account status could not be updated." });

    const { error: banError } = await adminClient.auth.admin.updateUserById(targetUserId, {
      ban_duration: isRestore ? "none" : "876000h",
    });
    if (banError) {
      await adminClient.from("profiles").update({ is_active: target.is_active, deleted_at: target.deleted_at }).eq("id", targetUserId);
      return jsonResponse(500, { error: "Authentication access could not be updated; profile changes were rolled back." });
    }
    if (action === "soft_delete" && target.role === "teacher") {
      await adminClient.from("teacher_assignments").update({ revoked_at: new Date().toISOString() })
        .eq("teacher_id", targetUserId).is("revoked_at", null);
    } else if (isRestore && target.role === "teacher") {
      await adminClient.from("teacher_assignments").update({ revoked_at: null })
        .eq("teacher_id", targetUserId).not("revoked_at", "is", null);
    }
    return jsonResponse(200, { userId: targetUserId, status: action });
  }

  return jsonResponse(400, { error: "Unsupported action." });
});
