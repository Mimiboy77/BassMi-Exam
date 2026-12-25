-- BassMi Exam proposal-aligned Supabase setup.
-- Run this file in Supabase SQL Editor. It is designed to be safely rerunnable for additive updates.
-- Existing installations can apply supabase/student_profile_patch.sql for optional avatar support.
-- Do not run supabase/migrations/001_initial_schema.sql; it is an obsolete draft.
-- The mobile app uses only the Project URL and publishable key. Never put a secret/service-role key in the app.

begin;

create table if not exists public.courses (
	id uuid primary key default gen_random_uuid(),
	name text not null unique,
	description text not null default '',
	is_active boolean not null default true,
	created_at timestamptz not null default now()
);

create table if not exists public.profiles (
	id uuid primary key references auth.users(id) on delete cascade,
	display_name text not null default '',
	avatar_url text,
	role text not null default 'student' check (role in ('student', 'teacher', 'admin')),
	must_change_password boolean not null default false,
	is_active boolean not null default true,
	is_initial_admin boolean not null default false,
	deleted_at timestamptz,
	created_at timestamptz not null default now(),
	updated_at timestamptz not null default now()
);

alter table public.profiles add column if not exists avatar_url text;
alter table public.profiles add column if not exists course_id uuid references public.courses(id) on delete set null;
alter table public.profiles add column if not exists must_change_password boolean not null default false;
alter table public.profiles add column if not exists is_active boolean not null default true;
alter table public.profiles add column if not exists is_initial_admin boolean not null default false;
alter table public.profiles add column if not exists deleted_at timestamptz;
alter table public.profiles add column if not exists updated_at timestamptz not null default now();

create table if not exists public.system_settings (
	setting_key text primary key,
	setting_value jsonb not null,
	updated_by uuid references public.profiles(id) on delete set null,
	updated_at timestamptz not null default now()
);

insert into public.system_settings(setting_key, setting_value) values
	('exam_rules', '{"app_name":"BassMi Exam","pass_mark":50,"default_duration_minutes":120,"max_attempts":3}'::jsonb)
on conflict (setting_key) do nothing;

create table if not exists public.announcements (
	id uuid primary key default gen_random_uuid(),
	title text not null check (length(trim(title)) > 0),
	message text not null check (length(trim(message)) > 0),
	audience text not null check (audience in ('all_students', 'course', 'student')),
	course_id uuid references public.courses(id) on delete set null,
	recipient_id uuid references public.profiles(id) on delete set null,
	created_by uuid not null references public.profiles(id) on delete restrict,
	created_at timestamptz not null default now()
);

create table if not exists public.subjects (
	id uuid primary key default gen_random_uuid(),
	name text not null unique,
	code text,
	description text not null default '',
	is_active boolean not null default true
);

alter table public.subjects add column if not exists code text;
alter table public.subjects add column if not exists description text not null default '';
with candidates as (
	select id, upper(left(regexp_replace(name, '[^A-Za-z0-9]', '', 'g'), 6)) as candidate,
		row_number() over (partition by upper(left(regexp_replace(name, '[^A-Za-z0-9]', '', 'g'), 6)) order by name) as duplicate_number
	from public.subjects where code is null or trim(code) = ''
)
update public.subjects s
set code = case when c.duplicate_number = 1 then c.candidate
	else left(c.candidate, 3) || upper(substr(replace(c.id::text, '-', ''), 1, 3)) end
from candidates c where s.id = c.id;
alter table public.subjects alter column code set not null;
create unique index if not exists subjects_code_unique_idx on public.subjects(code);

insert into public.subjects(name, code) values
	('Use of English', 'ENG'), ('Mathematics', 'MAT'), ('Physics', 'PHY'), ('Chemistry', 'CHM'), ('Biology', 'BIO')
on conflict (name) do nothing;

create table if not exists public.course_subject_requirements (
	course_id uuid not null references public.courses(id) on delete cascade,
	subject_id uuid not null references public.subjects(id) on delete restrict,
	is_required boolean not null default true,
	primary key (course_id, subject_id)
);

create table if not exists public.teacher_assignments (
	teacher_id uuid primary key references public.profiles(id) on delete restrict,
	subject_id uuid not null references public.subjects(id) on delete restrict,
	assigned_by uuid not null references public.profiles(id) on delete restrict,
	assigned_at timestamptz not null default now(),
	revoked_at timestamptz
);

create table if not exists public.topics (
	id uuid primary key default gen_random_uuid(),
	subject_id uuid not null references public.subjects(id) on delete restrict,
	name text not null,
	is_active boolean not null default true,
	unique(subject_id, name)
);

create table if not exists public.question_import_batches (
	id uuid primary key default gen_random_uuid(),
	teacher_id uuid not null references public.profiles(id) on delete restrict,
	source_type text not null check (source_type in ('manual', 'word', 'excel', 'text', 'offline_sync')),
	source_file_name text,
	row_count integer not null default 0 check (row_count >= 0),
	valid_row_count integer not null default 0 check (valid_row_count >= 0),
	invalid_row_count integer not null default 0 check (invalid_row_count >= 0),
	created_at timestamptz not null default now()
);

create table if not exists public.questions (
	id uuid primary key default gen_random_uuid(),
	version_group_id uuid not null default gen_random_uuid(),
	version_number integer not null default 1 check (version_number > 0),
	previous_version_id uuid references public.questions(id) on delete restrict,
	import_batch_id uuid references public.question_import_batches(id) on delete set null,
	import_row_number integer,
	subject_id uuid not null references public.subjects(id) on delete restrict,
	topic_id uuid references public.topics(id) on delete set null,
	created_by uuid not null references public.profiles(id) on delete restrict,
	prompt text not null check (length(trim(prompt)) > 0),
	options jsonb not null check (jsonb_typeof(options) = 'array' and jsonb_array_length(options) between 2 and 6),
	status text not null default 'draft' check (status in ('draft', 'pending_review', 'approved', 'rejected', 'archived')),
	teacher_suggested_release_at timestamptz,
	admin_release_at timestamptz,
	approved_by uuid references public.profiles(id) on delete restrict,
	approved_at timestamptz,
	review_note text,
	created_at timestamptz not null default now(),
	updated_at timestamptz not null default now(),
	unique(version_group_id, version_number),
	check (import_row_number is null or import_row_number > 0),
	check (topic_id is null or subject_id is not null),
	check (status <> 'approved' or (approved_by is not null and approved_at is not null))
);

create table if not exists public.question_answer_keys (
	question_id uuid primary key references public.questions(id) on delete cascade,
	correct_option_index smallint not null check (correct_option_index >= 0),
	explanation text not null default ''
);

create table if not exists public.question_reviews (
	id uuid primary key default gen_random_uuid(),
	question_id uuid not null references public.questions(id) on delete cascade,
	admin_id uuid not null references public.profiles(id) on delete restrict,
	decision text not null check (decision in ('approved', 'rejected')),
	note text,
	decided_at timestamptz not null default now()
);

create table if not exists public.exam_attempts (
	id uuid primary key default gen_random_uuid(),
	student_id uuid not null references public.profiles(id) on delete restrict,
	exam_id uuid,
	mode text not null check (mode in ('practice', 'mock', 'exam')),
	status text not null default 'in_progress' check (status in ('in_progress', 'submitted')),
	subject_combination uuid[] not null default '{}',
	started_at timestamptz not null default now(),
	submitted_at timestamptz,
	result_released_at timestamptz,
	check ((status = 'in_progress' and submitted_at is null and result_released_at is null)
		or (status = 'submitted' and submitted_at is not null))
);

create table if not exists public.exams (
	id uuid primary key default gen_random_uuid(),
	title text not null check (length(trim(title)) > 0),
	description text not null default '',
	course_name text not null default '',
	duration_minutes integer not null check (duration_minutes between 1 and 600),
	total_marks integer not null check (total_marks > 0),
	pass_mark integer not null default 50 check (pass_mark between 0 and 100),
	starts_at timestamptz,
	ends_at timestamptz,
	max_attempts integer not null default 1 check (max_attempts between 1 and 100),
	question_count integer not null default 0 check (question_count >= 0),
	status text not null default 'draft' check (status in ('draft', 'published', 'closed')),
	created_by uuid not null references public.profiles(id) on delete restrict,
	created_at timestamptz not null default now(),
	updated_at timestamptz not null default now(),
	check (starts_at is null or ends_at is null or ends_at > starts_at)
);

create table if not exists public.exam_subjects (
	exam_id uuid not null references public.exams(id) on delete cascade,
	subject_id uuid not null references public.subjects(id) on delete restrict,
	question_count integer not null check (question_count > 0),
	primary key (exam_id, subject_id)
);

create table if not exists public.exam_questions (
	exam_id uuid not null references public.exams(id) on delete cascade,
	question_id uuid not null references public.questions(id) on delete restrict,
	subject_id uuid not null references public.subjects(id) on delete restrict,
	display_order integer not null check (display_order > 0),
	primary key (exam_id, question_id),
	unique (exam_id, display_order)
);

create table if not exists public.exam_attempt_questions (
	attempt_id uuid not null references public.exam_attempts(id) on delete cascade,
	question_id uuid not null references public.questions(id) on delete restrict,
	subject_id uuid not null references public.subjects(id) on delete restrict,
	display_order integer not null check (display_order > 0),
	flagged boolean not null default false,
	primary key (attempt_id, question_id),
	unique (attempt_id, display_order)
);

create table if not exists public.exam_attempt_answers (
	attempt_id uuid not null,
	question_id uuid not null,
	selected_option smallint check (selected_option is null or selected_option >= 0),
	updated_at timestamptz not null default now(),
	primary key (attempt_id, question_id),
	foreign key (attempt_id, question_id) references public.exam_attempt_questions(attempt_id, question_id) on delete cascade
);

create table if not exists public.exam_attempt_results (
	attempt_id uuid primary key references public.exam_attempts(id) on delete cascade,
	score integer not null check (score >= 0),
	total_questions integer not null check (total_questions > 0),
	calculated_at timestamptz not null default now()
);
alter table public.exam_attempt_results add column if not exists total_marks integer not null default 0;
update public.exam_attempt_results set total_marks = total_questions where total_marks = 0;

create table if not exists public.exam_attempt_subject_results (
	attempt_id uuid not null references public.exam_attempts(id) on delete cascade,
	subject_id uuid not null references public.subjects(id) on delete restrict,
	score integer not null check (score >= 0),
	total_questions integer not null check (total_questions > 0),
	primary key (attempt_id, subject_id)
);

alter table public.exam_attempts add column if not exists exam_id uuid references public.exams(id) on delete restrict;
alter table public.exams add column if not exists question_count integer not null default 0;
alter table public.exam_attempts drop constraint if exists exam_attempts_mode_check;
alter table public.exam_attempts add constraint exam_attempts_mode_check check (mode in ('practice', 'mock', 'exam'));
create index if not exists exams_status_schedule_idx on public.exams(status, starts_at, ends_at);
create index if not exists exam_attempts_exam_student_idx on public.exam_attempts(exam_id, student_id, started_at desc);
create index if not exists exam_questions_order_idx on public.exam_questions(exam_id, display_order);

create table if not exists public.notifications (
	id uuid primary key default gen_random_uuid(),
	recipient_id uuid not null references public.profiles(id) on delete cascade,
	title text not null,
	message text not null,
	kind text not null check (kind in ('question_approved', 'question_rejected', 'release_scheduled', 'result_released', 'system')),
	related_id uuid,
	created_at timestamptz not null default now(),
	read_at timestamptz
);

create table if not exists public.audit_log (
	id bigint generated always as identity primary key,
	actor_id uuid references public.profiles(id) on delete set null,
	action text not null,
	entity_type text not null,
	entity_id uuid,
	details jsonb not null default '{}'::jsonb,
	created_at timestamptz not null default now()
);

create index if not exists questions_review_queue_idx on public.questions(status, subject_id, topic_id, created_by);
create index if not exists questions_teacher_idx on public.questions(created_by, created_at desc);
create index if not exists questions_release_idx on public.questions(status, admin_release_at);
create index if not exists attempts_student_history_idx on public.exam_attempts(student_id, submitted_at desc);
create index if not exists notifications_inbox_idx on public.notifications(recipient_id, created_at desc);

insert into storage.buckets(id, name, public)
values ('avatars', 'avatars', true)
on conflict (id) do update set public = true;

drop policy if exists bassmi_avatar_upload_self on storage.objects;
create policy bassmi_avatar_upload_self on storage.objects for insert to authenticated
with check (bucket_id = 'avatars' and (storage.foldername(name))[1] = (select auth.uid())::text);
drop policy if exists bassmi_avatar_read_self on storage.objects;
create policy bassmi_avatar_read_self on storage.objects for select to authenticated
using (bucket_id = 'avatars' and (storage.foldername(name))[1] = (select auth.uid())::text);

create or replace function public.touch_updated_at()
returns trigger language plpgsql set search_path = '' as $$
begin
	new.updated_at := now();
	return new;
end;
$$;

drop trigger if exists profiles_touch_updated_at on public.profiles;
create trigger profiles_touch_updated_at before update on public.profiles for each row execute function public.touch_updated_at();
drop trigger if exists questions_touch_updated_at on public.questions;
create trigger questions_touch_updated_at before update on public.questions for each row execute function public.touch_updated_at();

create or replace function public.create_student_profile()
returns trigger language plpgsql security definer set search_path = '' as $$
begin
	insert into public.profiles as existing_profile(id, display_name, role)
	values(new.id, coalesce(nullif(trim(new.raw_user_meta_data ->> 'display_name'), ''), nullif(trim(new.raw_user_meta_data ->> 'full_name'), ''), nullif(trim(new.raw_user_meta_data ->> 'name'), ''), ''), 'student')
	on conflict(id) do update
	set display_name = case
		when trim(existing_profile.display_name) = '' then coalesce(nullif(trim(excluded.display_name), ''), existing_profile.display_name)
		else existing_profile.display_name
	end;
	return new;
end;
$$;
revoke all on function public.create_student_profile() from public, anon, authenticated;
drop trigger if exists create_student_profile_after_signup on auth.users;
create trigger create_student_profile_after_signup after insert on auth.users
for each row execute function public.create_student_profile();

update public.profiles p
set display_name = coalesce(
	nullif(trim(u.raw_user_meta_data ->> 'display_name'), ''),
	nullif(trim(u.raw_user_meta_data ->> 'full_name'), ''),
	nullif(trim(u.raw_user_meta_data ->> 'name'), '')
)
from auth.users u
where p.id = u.id
  and trim(p.display_name) = ''
  and coalesce(nullif(trim(u.raw_user_meta_data ->> 'display_name'), ''), nullif(trim(u.raw_user_meta_data ->> 'full_name'), ''), nullif(trim(u.raw_user_meta_data ->> 'name'), '')) is not null;

create or replace function public.current_app_role()
returns text language sql stable security definer set search_path = '' as $$
	select coalesce((select p.role from public.profiles p where p.id = (select auth.uid()) and p.is_active and p.deleted_at is null), 'none')
$$;

create or replace function public.is_assigned_teacher(p_subject_id uuid)
returns boolean language sql stable security definer set search_path = '' as $$
	select exists (
		select 1 from public.teacher_assignments ta
		join public.profiles p on p.id = ta.teacher_id
		where ta.teacher_id = (select auth.uid()) and ta.subject_id = p_subject_id
		  and ta.revoked_at is null and p.role = 'teacher' and p.is_active and p.deleted_at is null
	)
$$;
revoke all on function public.current_app_role() from public, anon;
revoke all on function public.is_assigned_teacher(uuid) from public, anon;
grant execute on function public.current_app_role() to authenticated;
grant execute on function public.is_assigned_teacher(uuid) to authenticated;

create or replace function public.validate_question_answer_key()
returns trigger language plpgsql security definer set search_path = '' as $$
declare
	v_options jsonb;
begin
	select q.options into v_options from public.questions q where q.id = new.question_id;
	if v_options is null or new.correct_option_index >= jsonb_array_length(v_options) then
		raise exception 'Correct answer must point to an existing option.' using errcode = '22023';
	end if;
	return new;
end;
$$;
drop trigger if exists question_answer_key_validate on public.question_answer_keys;
create trigger question_answer_key_validate before insert or update on public.question_answer_keys
for each row execute function public.validate_question_answer_key();

create or replace function public.guard_question_changes()
returns trigger language plpgsql security definer set search_path = '' as $$
begin
	if tg_op = 'UPDATE' then
		if old.status in ('approved', 'archived') and (
			new.prompt is distinct from old.prompt
			or new.options is distinct from old.options
			or new.subject_id is distinct from old.subject_id
			or new.topic_id is distinct from old.topic_id
			or new.version_group_id is distinct from old.version_group_id
			or new.version_number is distinct from old.version_number
		) then
			raise exception 'Reviewed question content is immutable; create a new version.' using errcode = '42501';
		end if;
		if new.created_by <> old.created_by or new.subject_id <> old.subject_id
		   or new.version_group_id <> old.version_group_id or new.version_number <> old.version_number then
			raise exception 'Question owner, subject and version identity cannot be changed.' using errcode = '42501';
		end if;
	end if;
	if new.topic_id is not null and not exists (
		select 1 from public.topics t where t.id = new.topic_id and t.subject_id = new.subject_id
	) then
		raise exception 'Topic must belong to the selected subject.' using errcode = '22023';
	end if;
	if new.status = 'approved' and not exists (
		select 1 from public.question_answer_keys k where k.question_id = new.id
		  and k.correct_option_index < jsonb_array_length(new.options)
	) then
		raise exception 'A valid answer key is required before approval.' using errcode = '23514';
	end if;
	return new;
end;
$$;
drop trigger if exists questions_guard_changes on public.questions;
create trigger questions_guard_changes before insert or update on public.questions
for each row execute function public.guard_question_changes();

alter table public.profiles enable row level security;
alter table public.courses enable row level security;
alter table public.course_subject_requirements enable row level security;
alter table public.system_settings enable row level security;
alter table public.announcements enable row level security;
alter table public.exams enable row level security;
alter table public.exam_subjects enable row level security;
alter table public.exam_questions enable row level security;
alter table public.subjects enable row level security;
alter table public.teacher_assignments enable row level security;
alter table public.topics enable row level security;
alter table public.question_import_batches enable row level security;
alter table public.questions enable row level security;
alter table public.question_answer_keys enable row level security;
alter table public.question_reviews enable row level security;
alter table public.exam_attempts enable row level security;
alter table public.exam_attempt_questions enable row level security;
alter table public.exam_attempt_answers enable row level security;
alter table public.exam_attempt_results enable row level security;
alter table public.exam_attempt_subject_results enable row level security;
alter table public.notifications enable row level security;
alter table public.audit_log enable row level security;

-- This app owns these policies; drop them before recreating so a partial setup can be rerun safely.
do $$
declare
	policy_row record;
begin
	for policy_row in
		select schemaname, tablename, policyname
		from pg_policies
		where schemaname = 'public'
		  and tablename = any(array[
			'profiles', 'courses', 'course_subject_requirements', 'system_settings', 'announcements', 'exams', 'exam_subjects', 'exam_questions',
			'subjects', 'teacher_assignments', 'topics',
			'question_import_batches', 'questions', 'question_answer_keys',
			'question_reviews', 'exam_attempts', 'exam_attempt_questions',
			'exam_attempt_answers', 'exam_attempt_results',
			'exam_attempt_subject_results', 'notifications', 'audit_log'
		  ])
	loop
		execute format('drop policy if exists %I on %I.%I', policy_row.policyname, policy_row.schemaname, policy_row.tablename);
	end loop;
end;
$$;

-- Profiles are provisioned by signup or the admin Edge Function; users cannot change their own role.
create policy profiles_read_self_or_admin on public.profiles for select to authenticated
using (id = (select auth.uid()) or (select public.current_app_role()) = 'admin');
create policy profiles_admin_manage on public.profiles for all to authenticated
using ((select public.current_app_role()) = 'admin' and not is_initial_admin)
with check ((select public.current_app_role()) = 'admin' and not is_initial_admin);
create policy profiles_update_self on public.profiles for update to authenticated
using (id = (select auth.uid()) and is_active and deleted_at is null)
with check (id = (select auth.uid()) and is_active and deleted_at is null);

create policy courses_read_active on public.courses for select to authenticated
using (is_active or (select public.current_app_role()) = 'admin');
create policy courses_admin_manage on public.courses for all to authenticated
using ((select public.current_app_role()) = 'admin') with check ((select public.current_app_role()) = 'admin');
create policy course_subjects_read_active on public.course_subject_requirements for select to authenticated
using (exists (select 1 from public.courses c where c.id = course_id and (c.is_active or (select public.current_app_role()) = 'admin')));
create policy course_subjects_admin_manage on public.course_subject_requirements for all to authenticated
using ((select public.current_app_role()) = 'admin') with check ((select public.current_app_role()) = 'admin');
create policy settings_admin_manage on public.system_settings for all to authenticated
using ((select public.current_app_role()) = 'admin') with check ((select public.current_app_role()) = 'admin');
create policy announcements_admin_read on public.announcements for select to authenticated
using ((select public.current_app_role()) = 'admin');
create policy exams_read_allowed on public.exams for select to authenticated
using ((select public.current_app_role()) = 'admin' or (status = 'published' and (starts_at is null or starts_at <= now()) and (ends_at is null or ends_at > now())
	and (course_name = '' or exists (select 1 from public.profiles p join public.courses c on c.id = p.course_id
		where p.id = (select auth.uid()) and c.name = exams.course_name and c.is_active))));
create policy exams_admin_manage on public.exams for all to authenticated
using ((select public.current_app_role()) = 'admin') with check ((select public.current_app_role()) = 'admin');
create policy exam_subjects_read_allowed on public.exam_subjects for select to authenticated
using ((select public.current_app_role()) = 'admin' or exists (select 1 from public.exams e where e.id = exam_id and e.status = 'published'));
create policy exam_subjects_admin_manage on public.exam_subjects for all to authenticated
using ((select public.current_app_role()) = 'admin') with check ((select public.current_app_role()) = 'admin');
create policy exam_questions_admin_manage on public.exam_questions for all to authenticated
using ((select public.current_app_role()) = 'admin') with check ((select public.current_app_role()) = 'admin');

create policy subjects_read_active on public.subjects for select to authenticated
using (is_active or (select public.current_app_role()) = 'admin');
create policy subjects_admin_manage on public.subjects for all to authenticated
using ((select public.current_app_role()) = 'admin') with check ((select public.current_app_role()) = 'admin');
create policy teacher_assignment_read on public.teacher_assignments for select to authenticated
using (teacher_id = (select auth.uid()) or (select public.current_app_role()) = 'admin');
create policy teacher_assignment_admin_manage on public.teacher_assignments for all to authenticated
using ((select public.current_app_role()) = 'admin') with check ((select public.current_app_role()) = 'admin');
create policy topics_read_active on public.topics for select to authenticated
using (is_active or (select public.current_app_role()) = 'admin');
create policy topics_admin_manage on public.topics for all to authenticated
using ((select public.current_app_role()) = 'admin') with check ((select public.current_app_role()) = 'admin');

create policy import_batches_read_own_or_admin on public.question_import_batches for select to authenticated
using (teacher_id = (select auth.uid()) or (select public.current_app_role()) = 'admin');
create policy import_batches_teacher_create on public.question_import_batches for insert to authenticated
with check (teacher_id = (select auth.uid()) and (select public.current_app_role()) = 'teacher');

create policy questions_read_allowed on public.questions for select to authenticated
using (
	(select public.current_app_role()) = 'admin'
	or created_by = (select auth.uid())
	or (status = 'approved' and admin_release_at is not null and admin_release_at <= now())
);
create policy questions_teacher_create on public.questions for insert to authenticated
with check (
	created_by = (select auth.uid()) and status in ('draft', 'pending_review')
	and (select public.current_app_role()) = 'teacher'
	and (select public.is_assigned_teacher(subject_id))
);
create policy questions_teacher_edit_unreviewed on public.questions for update to authenticated
using (
	created_by = (select auth.uid()) and status in ('draft', 'rejected')
	and (select public.current_app_role()) = 'teacher'
	and (select public.is_assigned_teacher(subject_id))
)
with check (
	created_by = (select auth.uid()) and status in ('draft', 'pending_review', 'rejected')
	and (select public.current_app_role()) = 'teacher'
	and (select public.is_assigned_teacher(subject_id))
);
create policy questions_admin_manage on public.questions for all to authenticated
using ((select public.current_app_role()) = 'admin') with check ((select public.current_app_role()) = 'admin');

create policy answer_keys_admin_or_author_read on public.question_answer_keys for select to authenticated
using (
	(select public.current_app_role()) = 'admin'
	or exists (select 1 from public.questions q where q.id = question_id and q.created_by = (select auth.uid()))
);
create policy answer_keys_teacher_manage_unreviewed on public.question_answer_keys for all to authenticated
using (
	(select public.current_app_role()) = 'teacher'
	and exists (select 1 from public.questions q where q.id = question_id and q.created_by = (select auth.uid()) and q.status in ('draft', 'pending_review', 'rejected'))
)
with check (
	(select public.current_app_role()) = 'teacher'
	and exists (select 1 from public.questions q where q.id = question_id and q.created_by = (select auth.uid()) and q.status in ('draft', 'pending_review', 'rejected'))
);
create policy answer_keys_admin_manage on public.question_answer_keys for all to authenticated
using ((select public.current_app_role()) = 'admin') with check ((select public.current_app_role()) = 'admin');

create policy question_reviews_admin_read on public.question_reviews for select to authenticated
using ((select public.current_app_role()) = 'admin');
create policy attempts_read_own_or_admin on public.exam_attempts for select to authenticated
using (student_id = (select auth.uid()) or (select public.current_app_role()) = 'admin');
create policy attempt_questions_read_own_or_admin on public.exam_attempt_questions for select to authenticated
using (exists (select 1 from public.exam_attempts a where a.id = attempt_id and a.student_id = (select auth.uid())) or (select public.current_app_role()) = 'admin');
create policy exam_attempt_questions_admin_read on public.exam_attempt_questions for select to authenticated
using ((select public.current_app_role()) = 'admin');
create policy attempt_answers_read_own_or_admin on public.exam_attempt_answers for select to authenticated
using (exists (select 1 from public.exam_attempts a where a.id = attempt_id and a.student_id = (select auth.uid())) or (select public.current_app_role()) = 'admin');
create policy attempt_results_admin_only on public.exam_attempt_results for select to authenticated
using ((select public.current_app_role()) = 'admin');
create policy attempt_subject_results_admin_only on public.exam_attempt_subject_results for select to authenticated
using ((select public.current_app_role()) = 'admin');
create policy notifications_read_own on public.notifications for select to authenticated
using (recipient_id = (select auth.uid()));
create policy notifications_update_own on public.notifications for update to authenticated
using (recipient_id = (select auth.uid())) with check (recipient_id = (select auth.uid()));
create policy audit_log_admin_read on public.audit_log for select to authenticated
using ((select public.current_app_role()) = 'admin');

create or replace view public.released_questions
with (security_invoker = true)
as
select id, subject_id, topic_id, prompt, options, created_at, admin_release_at
from public.questions
where status = 'approved' and admin_release_at is not null and admin_release_at <= now();

create or replace view public.my_teacher_questions
with (security_invoker = true)
as
select q.id, q.version_group_id, q.version_number, q.previous_version_id,
	q.import_batch_id, q.import_row_number, q.subject_id, q.topic_id,
	q.prompt, q.options, q.status, q.teacher_suggested_release_at,
	q.admin_release_at, q.approved_at, q.review_note, q.created_at, q.updated_at
from public.questions q
where q.created_by = (select auth.uid()) and (select public.current_app_role()) = 'teacher';

create or replace view public.admin_question_queue
with (security_invoker = true)
as
select q.id, q.version_group_id, q.version_number, q.previous_version_id,
	q.created_by, p.display_name as teacher_name, q.subject_id, s.name as subject_name,
	q.topic_id, t.name as topic_name, q.prompt, q.options, q.status,
	q.teacher_suggested_release_at, q.admin_release_at, q.approved_by,
	q.approved_at, q.review_note, q.created_at
from public.questions q
join public.profiles p on p.id = q.created_by
join public.subjects s on s.id = q.subject_id
left join public.topics t on t.id = q.topic_id
where (select public.current_app_role()) = 'admin';

-- Deliberately no direct client grants for role management, approval, release, or attempt creation.
grant select on public.profiles, public.courses, public.course_subject_requirements, public.system_settings, public.announcements,
	public.exams, public.exam_subjects, public.exam_questions, public.subjects, public.teacher_assignments, public.topics,
	public.question_import_batches, public.question_answer_keys, public.question_reviews,
	public.exam_attempts, public.exam_attempt_questions, public.exam_attempt_answers,
	public.exam_attempt_results, public.exam_attempt_subject_results, public.notifications, public.audit_log
	to authenticated;
-- Service-role access is for trusted backend functions only; never use its key in the mobile app.
grant usage on schema public to service_role;
grant select, insert, update, delete on public.profiles, public.teacher_assignments,
	public.subjects, public.courses, public.exam_attempts, public.exam_attempt_results to service_role;
grant update (display_name, avatar_url) on public.profiles to authenticated;
grant select (id, version_group_id, version_number, previous_version_id, import_batch_id, import_row_number,
	subject_id, topic_id, created_by, prompt, options, status, teacher_suggested_release_at,
	admin_release_at, approved_by, approved_at, review_note, created_at, updated_at)
	on public.questions to authenticated;
grant select on public.released_questions, public.my_teacher_questions, public.admin_question_queue to authenticated;
grant insert on public.question_import_batches, public.questions, public.question_answer_keys to authenticated;
grant insert (name, code, description, is_active) on public.subjects to authenticated;
grant update (name, code, description, is_active) on public.subjects to authenticated;
grant delete on public.subjects to authenticated;
grant update (prompt, options, topic_id, teacher_suggested_release_at, status, review_note, updated_at) on public.questions to authenticated;
grant update on public.question_answer_keys to authenticated;
grant update (read_at) on public.notifications to authenticated;
grant delete on public.questions, public.question_answer_keys to authenticated;

create or replace function public.practice_question_feedback(
	p_attempt_id uuid, p_question_id uuid, p_selected_option smallint)
returns table (question_id uuid, subject_id uuid, topic_id uuid, prompt text, options jsonb,
	selected_option smallint, correct_option_index smallint, explanation text, is_correct boolean)
language plpgsql security definer set search_path = '' as $$
declare v_options_count integer;
begin
	if (select public.current_app_role()) <> 'student' then
		raise exception 'Student access is required for practice feedback.' using errcode = '42501';
	end if;
	if not exists(select 1 from public.exam_attempts a
		join public.exam_attempt_questions aq on aq.attempt_id = a.id
		where a.id = p_attempt_id and a.student_id = auth.uid() and a.mode = 'practice'
		  and a.status = 'in_progress' and aq.question_id = p_question_id) then
		raise exception 'Question is not part of your active subject-practice attempt.' using errcode = '42501';
	end if;
	select jsonb_array_length(q.options) into v_options_count from public.questions q where q.id = p_question_id;
	if p_selected_option is null or p_selected_option < 0 or p_selected_option >= v_options_count then
		raise exception 'Selected option is invalid.' using errcode = '22023';
	end if;
	insert into public.exam_attempt_answers(attempt_id, question_id, selected_option)
	values(p_attempt_id, p_question_id, p_selected_option)
	on conflict(attempt_id, question_id) do update set selected_option = excluded.selected_option, updated_at = now();
	return query
	select q.id, q.subject_id, q.topic_id, q.prompt, q.options, p_selected_option,
		k.correct_option_index, k.explanation, (p_selected_option = k.correct_option_index)
	from public.questions q join public.question_answer_keys k on k.question_id = q.id
	where q.id = p_question_id and q.status = 'approved'
	  and q.admin_release_at is not null and q.admin_release_at <= now();
end;
$$;

create or replace function public.start_exam_attempt(p_mode text, p_question_ids uuid[], p_subject_combination uuid[] default '{}')
returns uuid language plpgsql security definer set search_path = '' as $$
declare
	v_user_id uuid := auth.uid();
	v_attempt_id uuid;
	v_question_total integer;
	v_english_count integer;
begin
	if v_user_id is null or (select public.current_app_role()) <> 'student' then
		raise exception 'Student sign-in is required.' using errcode = '28000';
	end if;
	if p_mode not in ('practice', 'mock') or p_question_ids is null or cardinality(p_question_ids) = 0
	   or cardinality(p_question_ids) <> (select count(distinct x.id) from unnest(p_question_ids) x(id)) then
		raise exception 'Choose a valid mode and a non-empty list of unique questions.' using errcode = '22023';
	end if;
	select count(*) into v_question_total from public.questions q
	where q.id = any(p_question_ids) and q.status = 'approved'
	  and q.admin_release_at is not null and q.admin_release_at <= now();
	if v_question_total <> cardinality(p_question_ids) then
		raise exception 'All selected questions must be released.' using errcode = '22023';
	end if;
	if p_mode = 'practice' and (select count(distinct q.subject_id) from public.questions q where q.id = any(p_question_ids)) <> 1 then
		raise exception 'A subject practice attempt must contain questions from exactly one subject.' using errcode = '22023';
	end if;
	if p_mode = 'mock' then
		if cardinality(p_subject_combination) <> 4
		   or cardinality(p_subject_combination) <> (select count(distinct x.id) from unnest(p_subject_combination) x(id))
		   or not exists (select 1 from public.subjects s where s.id = any(p_subject_combination) and s.name = 'Use of English') then
			raise exception 'A full mock requires English plus exactly three distinct selected subjects.' using errcode = '22023';
		end if;
		select count(*) into v_english_count from public.questions q join public.subjects s on s.id = q.subject_id
		where q.id = any(p_question_ids) and s.name = 'Use of English';
		if v_question_total <> 180 or v_english_count <> 60 then
			raise exception 'A full mock requires 60 English and 40 questions in each of three other subjects.' using errcode = '22023';
		end if;
		if exists (
			select 1 from unnest(p_subject_combination) x(id)
			where not exists (select 1 from public.subjects s where s.id = x.id and s.is_active)
		) then raise exception 'Subject combination contains an unavailable subject.' using errcode = '22023'; end if;
		if exists (
			select 1 from unnest(p_subject_combination) x(id)
			join public.subjects s on s.id = x.id
			where s.name <> 'Use of English'
			  and not exists (select 1 from public.questions q where q.id = any(p_question_ids) and q.subject_id = x.id group by q.subject_id having count(*) = 40)
		) or exists (
			select 1 from public.questions q where q.id = any(p_question_ids)
			  and not (q.subject_id = any(p_subject_combination))
		) then raise exception 'A mock must contain 40 questions for each selected non-English subject and no other subjects.' using errcode = '22023'; end if;
	end if;
	insert into public.exam_attempts(student_id, mode, subject_combination)
	values(v_user_id, p_mode, coalesce(p_subject_combination, '{}')) returning id into v_attempt_id;
	insert into public.exam_attempt_questions(attempt_id, question_id, subject_id, display_order)
	select v_attempt_id, q.id, q.subject_id, ids.ordinality::integer
	from unnest(p_question_ids) with ordinality as ids(question_id, ordinality)
	join public.questions q on q.id = ids.question_id;
	return v_attempt_id;
end;
$$;

create or replace function public.save_attempt_answer(p_attempt_id uuid, p_question_id uuid, p_selected_option smallint, p_flagged boolean default false)
returns void language plpgsql security definer set search_path = '' as $$
declare
	v_options_count integer;
begin
	if not exists(select 1 from public.exam_attempts a where a.id = p_attempt_id and a.student_id = auth.uid() and a.status = 'in_progress') then
		raise exception 'Attempt is not active or does not belong to you.' using errcode = '42501';
	end if;
	if exists (select 1 from public.exam_attempts a join public.exams e on e.id = a.exam_id
		where a.id = p_attempt_id and a.mode = 'exam' and now() > a.started_at + make_interval(mins => e.duration_minutes)) then
		raise exception 'Exam time has expired. Submit the saved answers.' using errcode = '22023';
	end if;
	select jsonb_array_length(q.options) into v_options_count
	from public.exam_attempt_questions aq join public.questions q on q.id = aq.question_id
	where aq.attempt_id = p_attempt_id and aq.question_id = p_question_id;
	if v_options_count is null or (p_selected_option is not null and (p_selected_option < 0 or p_selected_option >= v_options_count)) then
		raise exception 'Selected option is invalid for this attempt.' using errcode = '22023';
	end if;
	if p_selected_option is null then
		delete from public.exam_attempt_answers where attempt_id = p_attempt_id and question_id = p_question_id;
	else
		insert into public.exam_attempt_answers(attempt_id, question_id, selected_option)
		values(p_attempt_id, p_question_id, p_selected_option)
		on conflict(attempt_id, question_id) do update set selected_option = excluded.selected_option, updated_at = now();
	end if;
	update public.exam_attempt_questions set flagged = p_flagged
	where attempt_id = p_attempt_id and question_id = p_question_id;
end;
$$;

create or replace function public.submit_exam_attempt(p_attempt_id uuid)
returns table(status text, submitted_at timestamptz)
language plpgsql security definer set search_path = '' as $$
declare v_student_id uuid := auth.uid();
begin
	if v_student_id is null then raise exception 'Sign-in required.' using errcode = '28000'; end if;
	update public.exam_attempts a set status = 'submitted', submitted_at = now(),
		result_released_at = case when a.mode = 'practice' then now() else null end
	where a.id = p_attempt_id and a.student_id = v_student_id and a.status = 'in_progress';
	if not found then raise exception 'Attempt not found, already submitted, or not yours.' using errcode = '42501'; end if;
	insert into public.exam_attempt_results(attempt_id, score, total_questions, total_marks)
	select p_attempt_id,
		case when a.mode = 'exam' then round((count(*) filter (where aa.selected_option = ak.correct_option_index)::numeric
			* coalesce(e.total_marks, count(*)::integer)) / nullif(count(*), 0))::integer
		else count(*) filter (where aa.selected_option = ak.correct_option_index)::integer end,
		count(*)::integer,
		case when a.mode = 'exam' then coalesce(e.total_marks, count(*)::integer) else count(*)::integer end
	from public.exam_attempt_questions aq
	join public.question_answer_keys ak on ak.question_id = aq.question_id
	join public.exam_attempts a on a.id = aq.attempt_id
	left join public.exams e on e.id = a.exam_id
	left join public.exam_attempt_answers aa on aa.attempt_id = aq.attempt_id and aa.question_id = aq.question_id
	where aq.attempt_id = p_attempt_id
	group by a.mode, e.total_marks;
	insert into public.exam_attempt_subject_results(attempt_id, subject_id, score, total_questions)
	select p_attempt_id, aq.subject_id,
		count(*) filter (where aa.selected_option = ak.correct_option_index)::integer,
		count(*)::integer
	from public.exam_attempt_questions aq
	join public.question_answer_keys ak on ak.question_id = aq.question_id
	left join public.exam_attempt_answers aa on aa.attempt_id = aq.attempt_id and aa.question_id = aq.question_id
	where aq.attempt_id = p_attempt_id
	group by aq.subject_id;
	return query select case when a.mode = 'practice' then 'released' else 'pending_release' end, a.submitted_at
	from public.exam_attempts a where a.id = p_attempt_id;
end;
$$;

drop function if exists public.get_released_attempt_result(uuid);
create function public.get_released_attempt_result(p_attempt_id uuid)
returns table(score integer, total_questions integer, total_marks integer, released_at timestamptz)
language plpgsql stable security definer set search_path = '' as $$
begin
	return query
	select r.score, r.total_questions, r.total_marks, a.result_released_at
	from public.exam_attempts a join public.exam_attempt_results r on r.attempt_id = a.id
	where a.id = p_attempt_id and a.student_id = auth.uid() and a.status = 'submitted' and a.result_released_at is not null;
	if not found then raise exception 'Result is pending admin release or the attempt does not belong to you.' using errcode = '42501'; end if;
end;
$$;

create or replace function public.get_released_attempt_review(p_attempt_id uuid)
returns table(question_id uuid, subject_id uuid, topic_id uuid, prompt text, options jsonb,
	selected_option smallint, correct_option_index smallint, explanation text, is_correct boolean, flagged boolean)
language plpgsql stable security definer set search_path = '' as $$
begin
	if not exists(select 1 from public.exam_attempts a where a.id = p_attempt_id and a.student_id = auth.uid() and a.status = 'submitted' and a.result_released_at is not null) then
		raise exception 'Review is available only after admin releases this result.' using errcode = '42501';
	end if;
	return query
	select q.id, q.subject_id, q.topic_id, q.prompt, q.options, aa.selected_option,
		ak.correct_option_index, ak.explanation, (aa.selected_option = ak.correct_option_index), aq.flagged
	from public.exam_attempt_questions aq join public.questions q on q.id = aq.question_id
	join public.question_answer_keys ak on ak.question_id = q.id
	left join public.exam_attempt_answers aa on aa.attempt_id = aq.attempt_id and aa.question_id = aq.question_id
	where aq.attempt_id = p_attempt_id order by aq.display_order;
end;
$$;

create or replace function public.admin_review_questions(p_question_ids uuid[], p_decision text, p_note text default null)
returns integer language plpgsql security definer set search_path = '' as $$
declare v_changed integer;
begin
	if (select public.current_app_role()) <> 'admin' then raise exception 'Admin role required.' using errcode = '42501'; end if;
	if p_decision not in ('approved', 'rejected') or p_question_ids is null or cardinality(p_question_ids) = 0 then
		raise exception 'Choose questions and a valid decision.' using errcode = '22023';
	end if;
	if p_decision = 'approved' and exists (
		select 1 from public.questions q left join public.question_answer_keys k on k.question_id = q.id
		where q.id = any(p_question_ids) and q.status = 'pending_review'
		  and (k.question_id is null or k.correct_option_index >= jsonb_array_length(q.options))
	) then raise exception 'Every selected question needs a valid answer key before approval.' using errcode = '23514'; end if;
	with changed_questions as (
		update public.questions q set status = p_decision,
			approved_by = case when p_decision = 'approved' then auth.uid() else null end,
			approved_at = case when p_decision = 'approved' then now() else null end,
			review_note = p_note
		where q.id = any(p_question_ids) and q.status = 'pending_review'
		returning q.id, q.created_by
	), logged_reviews as (
		insert into public.question_reviews(question_id, admin_id, decision, note)
		select id, auth.uid(), p_decision, p_note from changed_questions
		returning question_id
	)
	insert into public.notifications(recipient_id, title, message, kind, related_id)
	select c.created_by,
		case when p_decision = 'approved' then 'Question approved' else 'Question needs changes' end,
		coalesce(p_note, case when p_decision = 'approved' then 'Your question was approved.' else 'Please review the admin feedback.' end),
		case when p_decision = 'approved' then 'question_approved' else 'question_rejected' end,
		c.id
	from changed_questions c;
	get diagnostics v_changed = row_count;
	return v_changed;
end;
$$;

create or replace function public.admin_schedule_question_release(p_question_ids uuid[], p_release_at timestamptz)
returns integer language plpgsql security definer set search_path = '' as $$
declare v_changed integer;
begin
	if (select public.current_app_role()) <> 'admin' then raise exception 'Admin role required.' using errcode = '42501'; end if;
	if p_release_at is null or p_question_ids is null or cardinality(p_question_ids) = 0 then
		raise exception 'Release time and questions are required.' using errcode = '22023';
	end if;
	with scheduled_questions as (
		update public.questions set admin_release_at = p_release_at
		where id = any(p_question_ids) and status = 'approved'
		returning id, created_by
	)
	insert into public.notifications(recipient_id, title, message, kind, related_id)
	select created_by, 'Question release scheduled', 'An approved question has been scheduled for release.', 'release_scheduled', id
	from scheduled_questions;
	get diagnostics v_changed = row_count;
	if v_changed <> cardinality(p_question_ids) then raise exception 'Only approved questions can be scheduled.' using errcode = '22023'; end if;
	return v_changed;
end;
$$;

create or replace function public.admin_release_questions_now(p_question_ids uuid[])
returns integer language plpgsql security definer set search_path = '' as $$
declare v_changed integer;
begin
	if (select public.current_app_role()) <> 'admin' then raise exception 'Admin role required.' using errcode = '42501'; end if;
	if p_question_ids is null or cardinality(p_question_ids) = 0 then
		raise exception 'Select at least one approved question to release.' using errcode = '22023';
	end if;
	if cardinality(p_question_ids) <> (select count(distinct selected_id) from unnest(p_question_ids) as ids(selected_id)) then
		raise exception 'A question was selected more than once.' using errcode = '22023';
	end if;
	with released_questions as (
		update public.questions set admin_release_at = now()
		where id = any(p_question_ids) and status = 'approved'
		returning id, created_by
	)
	insert into public.notifications(recipient_id, title, message, kind, related_id)
	select created_by, 'Question released', 'An approved question is now available in the student question bank.', 'release_scheduled', id
	from released_questions;
	get diagnostics v_changed = row_count;
	if v_changed <> cardinality(p_question_ids) then
		raise exception 'Only approved questions can be released.' using errcode = '22023';
	end if;
	return v_changed;
end;
$$;

create or replace function public.admin_release_exam_results(p_attempt_ids uuid[])
returns integer language plpgsql security definer set search_path = '' as $$
declare v_changed integer;
begin
	if (select public.current_app_role()) <> 'admin' then raise exception 'Admin role required.' using errcode = '42501'; end if;
	if p_attempt_ids is null or cardinality(p_attempt_ids) = 0 then
		raise exception 'Select at least one pending mock result.' using errcode = '22023';
	end if;
	if cardinality(p_attempt_ids) <> (select count(distinct selected_id) from unnest(p_attempt_ids) as ids(selected_id)) then
		raise exception 'A result was selected more than once.' using errcode = '22023';
	end if;
	with released as (
		update public.exam_attempts set result_released_at = now()
			where id = any(p_attempt_ids) and mode in ('mock', 'exam') and status = 'submitted' and result_released_at is null
		returning id, student_id
	)
	insert into public.notifications(recipient_id, title, message, kind, related_id)
	select student_id, 'Mock result released', 'Your submitted mock result is now available to review.', 'result_released', id
	from released;
	get diagnostics v_changed = row_count;
	if v_changed <> cardinality(p_attempt_ids) then
		raise exception 'One or more selected mock results are no longer pending release.' using errcode = '22023';
	end if;
	return v_changed;
end;
$$;

create or replace function public.admin_assign_teacher(p_teacher_id uuid, p_subject_id uuid)
returns void language plpgsql security definer set search_path = '' as $$
begin
	if (select public.current_app_role()) <> 'admin' then raise exception 'Admin role required.' using errcode = '42501'; end if;
	if not exists(select 1 from public.profiles p where p.id = p_teacher_id and p.role = 'teacher' and p.is_active and p.deleted_at is null) then
		raise exception 'Active teacher account required.' using errcode = '22023';
	end if;
	if not exists(select 1 from public.subjects s where s.id = p_subject_id and s.is_active) then
		raise exception 'Active subject required.' using errcode = '22023';
	end if;
	insert into public.teacher_assignments(teacher_id, subject_id, assigned_by, revoked_at)
	values(p_teacher_id, p_subject_id, auth.uid(), null)
	on conflict(teacher_id) do update set subject_id = excluded.subject_id, assigned_by = excluded.assigned_by, assigned_at = now(), revoked_at = null;
end;
$$;

create or replace function public.admin_save_exam(
	p_exam_id uuid, p_title text, p_description text, p_course_name text,
	p_duration_minutes integer, p_total_marks integer, p_pass_mark integer,
	p_starts_at timestamptz, p_ends_at timestamptz, p_max_attempts integer, p_subject_plan jsonb)
returns uuid language plpgsql security definer set search_path = '' as $$
declare v_exam_id uuid;
begin
	if (select public.current_app_role()) <> 'admin' then raise exception 'Admin role required.' using errcode = '42501'; end if;
	if p_title is null or length(trim(p_title)) = 0 or p_duration_minutes not between 1 and 600
	   or p_total_marks <= 0 or p_pass_mark not between 0 and 100 or p_max_attempts not between 1 and 100
	   or (p_starts_at is not null and p_ends_at is not null and p_ends_at <= p_starts_at)
	   or jsonb_typeof(p_subject_plan) <> 'array' or jsonb_array_length(p_subject_plan) = 0 then
		raise exception 'Enter a title, valid duration, marks, schedule, attempts, and at least one subject.' using errcode = '22023';
	end if;
	if exists (select 1 from jsonb_to_recordset(p_subject_plan) as plan(subject_id uuid, question_count integer)
		where subject_id is null or question_count is null or question_count < 1) then
		raise exception 'Every selected subject needs a positive question count.' using errcode = '22023';
	end if;
	if (select count(*) from jsonb_to_recordset(p_subject_plan) as plan(subject_id uuid, question_count integer))
	   <> (select count(distinct subject_id) from jsonb_to_recordset(p_subject_plan) as plan(subject_id uuid, question_count integer)) then
		raise exception 'A subject can only appear once in an exam.' using errcode = '22023';
	end if;
	if exists (select 1 from jsonb_to_recordset(p_subject_plan) as plan(subject_id uuid, question_count integer)
		left join public.subjects s on s.id = plan.subject_id and s.is_active where s.id is null) then
		raise exception 'Select only active subjects.' using errcode = '22023';
	end if;
	if nullif(trim(p_course_name), '') is not null and not exists (
		select 1 from public.courses c where c.name = trim(p_course_name) and c.is_active
	) then raise exception 'Select a course that is already configured and active.' using errcode = '22023'; end if;
	if p_exam_id is null then
		insert into public.exams(title, description, course_name, duration_minutes, total_marks, pass_mark,
			starts_at, ends_at, max_attempts, created_by)
		values(trim(p_title), coalesce(trim(p_description), ''), coalesce(trim(p_course_name), ''),
			p_duration_minutes, p_total_marks, p_pass_mark, p_starts_at, p_ends_at, p_max_attempts, auth.uid())
		returning id into v_exam_id;
	else
		update public.exams set title = trim(p_title), description = coalesce(trim(p_description), ''),
			course_name = coalesce(trim(p_course_name), ''), duration_minutes = p_duration_minutes,
			total_marks = p_total_marks, pass_mark = p_pass_mark, starts_at = p_starts_at,
			ends_at = p_ends_at, max_attempts = p_max_attempts, updated_at = now()
		where id = p_exam_id and status in ('draft', 'published') returning id into v_exam_id;
		if v_exam_id is null then raise exception 'Exam not found or closed exams cannot be edited.' using errcode = '22023'; end if;
		delete from public.exam_questions where exam_id = v_exam_id;
	end if;
	delete from public.exam_subjects where exam_id = v_exam_id;
	insert into public.exam_subjects(exam_id, subject_id, question_count)
	select v_exam_id, plan.subject_id, plan.question_count
	from jsonb_to_recordset(p_subject_plan) as plan(subject_id uuid, question_count integer);
	return v_exam_id;
end;
$$;

create or replace function public.admin_set_exam_status(p_exam_id uuid, p_status text)
returns void language plpgsql security definer set search_path = '' as $$
declare v_plan record; v_selected integer; v_order integer := 0;
begin
	if (select public.current_app_role()) <> 'admin' then raise exception 'Admin role required.' using errcode = '42501'; end if;
	if p_status not in ('published', 'draft', 'closed') then raise exception 'Invalid exam status.' using errcode = '22023'; end if;
	if p_status = 'published' then
		if not exists (select 1 from public.exams e where e.id = p_exam_id and e.status <> 'closed') then
			raise exception 'Exam not found or closed.' using errcode = '22023'; end if;
		delete from public.exam_questions where exam_id = p_exam_id;
		for v_plan in select es.subject_id, es.question_count from public.exam_subjects es where es.exam_id = p_exam_id loop
			select count(*) into v_selected from public.questions q
			where q.subject_id = v_plan.subject_id and q.status = 'approved'
			  and q.admin_release_at is not null and q.admin_release_at <= now();
			if v_selected < v_plan.question_count then
				raise exception 'Subject % has % released questions; % are required.', v_plan.subject_id, v_selected, v_plan.question_count using errcode = '22023';
			end if;
			insert into public.exam_questions(exam_id, question_id, subject_id, display_order)
			select p_exam_id, q.id, q.subject_id, (v_order + row_number() over (order by random()))::integer
			from (select q.id, q.subject_id from public.questions q where q.subject_id = v_plan.subject_id
				and q.status = 'approved' and q.admin_release_at is not null and q.admin_release_at <= now()
				order by random() limit v_plan.question_count) q;
			v_order := v_order + v_plan.question_count;
		end loop;
	end if;
	update public.exams set status = p_status, updated_at = now(),
		question_count = case when p_status = 'published' then (select count(*)::integer from public.exam_questions where exam_id = p_exam_id) else question_count end
	where id = p_exam_id;
	if not found then raise exception 'Exam not found.' using errcode = 'P0002'; end if;
	if p_status = 'published' then
		insert into public.notifications(recipient_id, title, message, kind, related_id)
		select p.id, 'New exam published', (select e.title || ' is now available.' from public.exams e where e.id = p_exam_id), 'system', p_exam_id
		from public.profiles p where p.role = 'student' and p.is_active and p.deleted_at is null
		and exists (select 1 from public.exams e where e.id = p_exam_id
			and (e.course_name = '' or exists (select 1 from public.courses c where c.id = p.course_id and c.name = e.course_name and c.is_active)));
	end if;
end;
$$;

create or replace view public.available_exams with (security_invoker = true) as
select e.id, e.title, e.description, e.course_name, e.duration_minutes, e.total_marks, e.pass_mark,
	e.starts_at, e.ends_at, e.max_attempts, e.status, e.question_count
from public.exams e
where e.status = 'published' and (e.starts_at is null or e.starts_at <= now()) and (e.ends_at is null or e.ends_at > now());
grant select on public.available_exams to authenticated;

create or replace function public.start_published_exam(p_exam_id uuid)
returns uuid language plpgsql security definer set search_path = '' as $$
declare v_exam public.exams%rowtype; v_attempt_id uuid; v_attempt_count integer;
begin
	if (select public.current_app_role()) <> 'student' then raise exception 'Student sign-in is required.' using errcode = '42501'; end if;
	select * into v_exam from public.exams e where e.id = p_exam_id and e.status = 'published'
		and (e.starts_at is null or e.starts_at <= now()) and (e.ends_at is null or e.ends_at > now())
		and (e.course_name = '' or exists (select 1 from public.profiles p join public.courses c on c.id = p.course_id
			where p.id = auth.uid() and c.name = e.course_name and c.is_active)) for update;
	if not found then raise exception 'This exam is not currently open.' using errcode = '22023'; end if;
	select count(*) into v_attempt_count from public.exam_attempts where exam_id = p_exam_id and student_id = auth.uid();
	if v_attempt_count >= v_exam.max_attempts then raise exception 'You have used all attempts allowed for this exam.' using errcode = '22023'; end if;
	if not exists (select 1 from public.exam_questions where exam_id = p_exam_id) then raise exception 'This exam has no questions.' using errcode = '22023'; end if;
	insert into public.exam_attempts(student_id, exam_id, mode, subject_combination)
	values(auth.uid(), p_exam_id, 'exam', (select array_agg(subject_id) from public.exam_subjects where exam_id = p_exam_id))
	returning id into v_attempt_id;
	insert into public.exam_attempt_questions(attempt_id, question_id, subject_id, display_order)
	select v_attempt_id, question_id, subject_id, display_order from public.exam_questions where exam_id = p_exam_id;
	return v_attempt_id;
end;
$$;

create or replace function public.get_my_active_exam_attempts()
returns table(attempt_id uuid, exam_title text, started_at timestamptz, duration_minutes integer)
language plpgsql stable security definer set search_path = '' as $$
begin
	if (select public.current_app_role()) <> 'student' then raise exception 'Student sign-in is required.' using errcode = '42501'; end if;
	return query select a.id, e.title, a.started_at, e.duration_minutes
	from public.exam_attempts a join public.exams e on e.id = a.exam_id
	where a.student_id = auth.uid() and a.mode = 'exam' and a.status = 'in_progress'
	order by a.started_at desc;
end;
$$;

create or replace function public.get_my_exam_attempt(p_attempt_id uuid)
returns table(attempt_id uuid, exam_title text, duration_minutes integer, started_at timestamptz,
	question_id uuid, subject_name text, prompt text, options jsonb, display_order integer,
	selected_option smallint, flagged boolean)
language plpgsql stable security definer set search_path = '' as $$
begin
	if not exists (select 1 from public.exam_attempts a where a.id = p_attempt_id and a.student_id = auth.uid()
		and a.mode = 'exam' and a.status = 'in_progress') then raise exception 'Active exam attempt not found.' using errcode = '42501'; end if;
	return query select a.id, e.title, e.duration_minutes, a.started_at, q.id, s.name, q.prompt, q.options, aq.display_order,
		ans.selected_option, aq.flagged
	from public.exam_attempts a join public.exams e on e.id = a.exam_id
	join public.exam_attempt_questions aq on aq.attempt_id = a.id
	join public.questions q on q.id = aq.question_id join public.subjects s on s.id = aq.subject_id
	left join public.exam_attempt_answers ans on ans.attempt_id = a.id and ans.question_id = aq.question_id
	where a.id = p_attempt_id order by aq.display_order;
end;
$$;

drop function if exists public.admin_list_exam_results();
create function public.admin_list_exam_results()
returns table(attempt_id uuid, student_name text, exam_title text, course_name text, mode text,
	submitted_at timestamptz, result_released_at timestamptz, score integer, total_questions integer, total_marks integer, subject_breakdown jsonb)
language plpgsql stable security definer set search_path = '' as $$
begin
	if (select public.current_app_role()) <> 'admin' then raise exception 'Admin role required.' using errcode = '42501'; end if;
	return query select a.id, coalesce(nullif(p.display_name, ''), 'Student'), coalesce(e.title, 'Combined mock'),
		coalesce(e.course_name, ''), a.mode, a.submitted_at, a.result_released_at, r.score, r.total_questions, r.total_marks,
		coalesce((select jsonb_agg(jsonb_build_object('subject', s.name, 'score', sr.score, 'total', sr.total_questions)
			order by s.name) from public.exam_attempt_subject_results sr join public.subjects s on s.id = sr.subject_id
			where sr.attempt_id = a.id), '[]'::jsonb)
	from public.exam_attempts a join public.profiles p on p.id = a.student_id
	left join public.exams e on e.id = a.exam_id left join public.exam_attempt_results r on r.attempt_id = a.id
	where a.status = 'submitted' and a.mode in ('mock', 'exam') order by a.submitted_at desc;
end;
$$;

create or replace function public.admin_unrelease_exam_results(p_attempt_ids uuid[])
returns integer language plpgsql security definer set search_path = '' as $$
declare v_changed integer;
begin
	if (select public.current_app_role()) <> 'admin' then raise exception 'Admin role required.' using errcode = '42501'; end if;
	if p_attempt_ids is null or cardinality(p_attempt_ids) = 0 then raise exception 'Select released results to hide.' using errcode = '22023'; end if;
	with hidden as (
		update public.exam_attempts set result_released_at = null
		where id = any(p_attempt_ids) and status = 'submitted' and mode in ('mock', 'exam') and result_released_at is not null
		returning id, student_id
	)
	insert into public.notifications(recipient_id, title, message, kind, related_id)
	select student_id, 'Result temporarily withdrawn', 'Your result has been withdrawn for administrator review.', 'system', id from hidden;
	get diagnostics v_changed = row_count;
	if v_changed <> cardinality(p_attempt_ids) then raise exception 'One or more selected results are not currently released.' using errcode = '22023'; end if;
	return v_changed;
end;
$$;

create or replace function public.admin_unrelease_exam_results(p_attempt_ids uuid[])
returns integer language plpgsql security definer set search_path = '' as $$
declare v_changed integer;
begin
	if (select public.current_app_role()) <> 'admin' then raise exception 'Admin role required.' using errcode = '42501'; end if;
	if p_attempt_ids is null or cardinality(p_attempt_ids) = 0 then raise exception 'Select released results to hide.' using errcode = '22023'; end if;
	if cardinality(p_attempt_ids) <> (select count(distinct selected_id) from unnest(p_attempt_ids) as ids(selected_id)) then
		raise exception 'A result was selected more than once.' using errcode = '22023';
	end if;
	with hidden as (
		update public.exam_attempts set result_released_at = null
		where id = any(p_attempt_ids) and status = 'submitted' and mode in ('mock', 'exam') and result_released_at is not null
		returning id, student_id
	)
	insert into public.notifications(recipient_id, title, message, kind, related_id)
	select student_id, 'Result temporarily withdrawn', 'Your result has been withdrawn for administrator review.', 'system', id from hidden;
	get diagnostics v_changed = row_count;
	if v_changed <> cardinality(p_attempt_ids) then raise exception 'One or more selected results are not currently released.' using errcode = '22023'; end if;
	return v_changed;
end;
$$;

create or replace function public.admin_send_announcement(p_title text, p_message text, p_audience text,
	p_course_id uuid default null, p_recipient_id uuid default null)
returns uuid language plpgsql security definer set search_path = '' as $$
declare v_id uuid; v_count integer;
begin
	if (select public.current_app_role()) <> 'admin' then raise exception 'Admin role required.' using errcode = '42501'; end if;
	if p_title is null or length(trim(p_title)) = 0 or p_message is null or length(trim(p_message)) = 0
		or p_audience not in ('all_students', 'course', 'student') then raise exception 'Enter announcement title, message, and audience.' using errcode = '22023'; end if;
	if p_audience = 'course' and (p_course_id is null or not exists(select 1 from public.courses where id = p_course_id and is_active)) then
		raise exception 'Select an active course.' using errcode = '22023'; end if;
	if p_audience = 'student' and (p_recipient_id is null or not exists(select 1 from public.profiles where id = p_recipient_id and role = 'student' and is_active and deleted_at is null)) then
		raise exception 'Select an active student.' using errcode = '22023'; end if;
	insert into public.announcements(title, message, audience, course_id, recipient_id, created_by)
	values(trim(p_title), trim(p_message), p_audience, p_course_id, p_recipient_id, auth.uid()) returning id into v_id;
	insert into public.notifications(recipient_id, title, message, kind, related_id)
	select p.id, trim(p_title), trim(p_message), 'system', v_id from public.profiles p
	where p.role = 'student' and p.is_active and p.deleted_at is null
	and (p_audience = 'all_students' or (p_audience = 'course' and p.course_id = p_course_id)
		or (p_audience = 'student' and p.id = p_recipient_id));
	get diagnostics v_count = row_count;
	if v_count = 0 then raise exception 'Announcement audience has no active students.' using errcode = '22023'; end if;
	return v_id;
end;
$$;

create or replace function public.admin_update_exam_rules(p_app_name text, p_pass_mark integer,
	p_default_duration_minutes integer, p_max_attempts integer)
returns void language plpgsql security definer set search_path = '' as $$
begin
	if (select public.current_app_role()) <> 'admin' then raise exception 'Admin role required.' using errcode = '42501'; end if;
	if p_app_name is null or length(trim(p_app_name)) = 0 or p_pass_mark not between 0 and 100
		or p_default_duration_minutes not between 1 and 600 or p_max_attempts not between 1 and 100 then
		raise exception 'Settings are outside the allowed ranges.' using errcode = '22023'; end if;
	insert into public.system_settings(setting_key, setting_value, updated_by, updated_at)
	values('exam_rules', jsonb_build_object('app_name', trim(p_app_name), 'pass_mark', p_pass_mark,
		'default_duration_minutes', p_default_duration_minutes, 'max_attempts', p_max_attempts), auth.uid(), now())
	on conflict(setting_key) do update set setting_value = excluded.setting_value, updated_by = excluded.updated_by, updated_at = now();
end;
$$;

create or replace function public.admin_set_course_active(p_course_id uuid, p_is_active boolean)
returns void language plpgsql security definer set search_path = '' as $$
begin
	if (select public.current_app_role()) <> 'admin' then raise exception 'Admin role required.' using errcode = '42501'; end if;
	update public.courses set is_active = p_is_active where id = p_course_id;
	if not found then raise exception 'Course not found.' using errcode = 'P0002'; end if;
end;
$$;

create or replace function public.admin_set_course_subjects(p_course_id uuid, p_subject_ids uuid[])
returns integer language plpgsql security definer set search_path = '' as $$
declare v_count integer;
begin
	if (select public.current_app_role()) <> 'admin' then raise exception 'Admin role required.' using errcode = '42501'; end if;
	if p_course_id is null or not exists (select 1 from public.courses where id = p_course_id) then raise exception 'Course not found.' using errcode = 'P0002'; end if;
	if p_subject_ids is null or cardinality(p_subject_ids) = 0 or cardinality(p_subject_ids) <> (select count(distinct subject_id) from unnest(p_subject_ids) as selected(subject_id)) then
		raise exception 'Select at least one unique subject for the course.' using errcode = '22023'; end if;
	if exists (select 1 from unnest(p_subject_ids) as selected(subject_id) left join public.subjects s on s.id = selected.subject_id and s.is_active where s.id is null) then
		raise exception 'Course requirements can only use active subjects.' using errcode = '22023'; end if;
	delete from public.course_subject_requirements where course_id = p_course_id;
	insert into public.course_subject_requirements(course_id, subject_id, is_required)
	select p_course_id, selected.subject_id, true from unnest(p_subject_ids) as selected(subject_id);
	get diagnostics v_count = row_count;
	return v_count;
end;
$$;

create or replace function public.admin_create_course(p_name text, p_description text default '')
returns uuid language plpgsql security definer set search_path = '' as $$
declare v_id uuid;
begin
	if (select public.current_app_role()) <> 'admin' then raise exception 'Admin role required.' using errcode = '42501'; end if;
	if p_name is null or length(trim(p_name)) = 0 then raise exception 'Course name is required.' using errcode = '22023'; end if;
	insert into public.courses(name, description) values(trim(p_name), coalesce(trim(p_description), '')) returning id into v_id;
	return v_id;
end;
$$;

create or replace function public.get_admin_report_summary()
returns jsonb language plpgsql stable security definer set search_path = '' as $$
declare v_result jsonb;
begin
	if (select public.current_app_role()) <> 'admin' then raise exception 'Admin role required.' using errcode = '42501'; end if;
	select jsonb_build_object(
		'total_users', (select count(*) from public.profiles where deleted_at is null),
		'active_students', (select count(*) from public.profiles where role = 'student' and is_active and deleted_at is null),
		'question_bank_size', (select count(*) from public.questions where status = 'approved' and admin_release_at is not null and admin_release_at <= now()),
		'completed_exams', (select count(*) from public.exam_attempts where status = 'submitted'),
		'pending_results', (select count(*) from public.exam_attempts where mode in ('mock','exam') and status = 'submitted' and result_released_at is null),
		'average_score_percent', coalesce((select round(avg(100.0 * r.score / nullif(r.total_marks,0)), 1) from public.exam_attempt_results r join public.exam_attempts a on a.id = r.attempt_id where a.status = 'submitted' and a.result_released_at is not null), 0),
		'top_subjects', coalesce((select jsonb_agg(x) from (select jsonb_build_object('subject', s.name, 'question_count', count(q.id)) x from public.subjects s left join public.questions q on q.subject_id = s.id and q.status = 'approved' and q.admin_release_at is not null and q.admin_release_at <= now() group by s.name order by count(q.id) desc limit 5) x), '[]'::jsonb),
		'most_failed_questions', coalesce((select jsonb_agg(x) from (select jsonb_build_object('prompt', q.prompt, 'wrong_answers', count(*) filter (where aa.selected_option is distinct from ak.correct_option_index)) x from public.exam_attempt_questions aq join public.questions q on q.id = aq.question_id join public.question_answer_keys ak on ak.question_id = q.id join public.exam_attempts a on a.id = aq.attempt_id and a.status = 'submitted' and a.result_released_at is not null left join public.exam_attempt_answers aa on aa.attempt_id = aq.attempt_id and aa.question_id = aq.question_id group by q.id order by count(*) filter (where aa.selected_option is distinct from ak.correct_option_index) desc limit 5) x), '[]'::jsonb)
	) into v_result;
	return v_result;
end;
$$;

create or replace function public.get_my_role()
returns table(role text, must_change_password boolean, assigned_subject_id uuid, is_active boolean)
language sql stable security definer set search_path = '' as $$
	select p.role, p.must_change_password, ta.subject_id, p.is_active
	from public.profiles p left join public.teacher_assignments ta on ta.teacher_id = p.id and ta.revoked_at is null
	where p.id = (select auth.uid()) and p.deleted_at is null
$$;

create or replace function public.get_subject_question_counts()
returns table(subject_id uuid, question_count bigint)
language plpgsql stable security definer set search_path = '' as $$
declare v_role text := public.current_app_role();
begin
	if coalesce(v_role, '') not in ('student', 'teacher', 'admin') then
		raise exception 'An active signed-in account is required.' using errcode = '42501';
	end if;
	return query
	select s.id, count(q.id)::bigint
	from public.subjects s
	left join public.questions q on q.subject_id = s.id and (
		v_role = 'admin'
		or (v_role = 'student' and q.status = 'approved' and q.admin_release_at is not null and q.admin_release_at <= now())
		or (v_role = 'teacher' and q.created_by = auth.uid())
	)
	where s.is_active or v_role = 'admin'
	group by s.id;
end;
$$;
revoke all on function public.get_subject_question_counts() from public, anon;

create or replace function public.complete_my_password_change()
returns void language plpgsql security definer set search_path = '' as $$
begin
	if (select auth.uid()) is null then
		raise exception 'Sign in before completing a password change.' using errcode = '28000';
	end if;
	update public.profiles
	set must_change_password = false
	where id = (select auth.uid()) and is_active and deleted_at is null;
	if not found then
		raise exception 'An active account profile was not found.' using errcode = '42501';
	end if;
end;
$$;
revoke all on function public.complete_my_password_change() from public, anon;

create or replace function public.teacher_submit_question(
	p_subject_id uuid, p_topic_id uuid, p_prompt text, p_options jsonb,
	p_correct_option_index smallint, p_explanation text)
returns uuid language plpgsql security definer set search_path = '' as $$
declare v_question_id uuid;
begin
	if (select public.current_app_role()) <> 'teacher' then
		raise exception 'Teacher role required.' using errcode = '42501';
	end if;
	if not (select public.is_assigned_teacher(p_subject_id)) then
		raise exception 'This subject is not assigned to your account.' using errcode = '42501';
	end if;
	if p_prompt is null or length(trim(p_prompt)) = 0 or p_options is null
	   or jsonb_typeof(p_options) <> 'array' or jsonb_array_length(p_options) <> 4
	   or p_correct_option_index is null or p_correct_option_index < 0 or p_correct_option_index >= 4 then
		raise exception 'Enter question text, four options, and a valid correct answer.' using errcode = '22023';
	end if;
	if exists (
		select 1 from jsonb_array_elements(p_options) as option_rows(option_value)
		where jsonb_typeof(option_value) <> 'string' or length(trim(option_value #>> '{}')) = 0
	) then
		raise exception 'All four answer options must contain text.' using errcode = '22023';
	end if;
	if p_topic_id is not null and not exists (
		select 1 from public.topics t where t.id = p_topic_id and t.subject_id = p_subject_id and t.is_active
	) then
		raise exception 'Topic must be active and belong to the assigned subject.' using errcode = '22023';
	end if;
	insert into public.questions(subject_id, topic_id, created_by, prompt, options, status)
	values(p_subject_id, p_topic_id, auth.uid(), trim(p_prompt), p_options, 'pending_review')
	returning id into v_question_id;
	insert into public.question_answer_keys(question_id, correct_option_index, explanation)
	values(v_question_id, p_correct_option_index, coalesce(trim(p_explanation), ''));
	return v_question_id;
end;
$$;

create or replace function public.teacher_submit_question_revision(
	p_question_id uuid, p_topic_id uuid, p_prompt text, p_options jsonb,
	p_correct_option_index smallint, p_explanation text, p_suggested_release_at timestamptz default null)
returns uuid language plpgsql security definer set search_path = '' as $$
declare
	v_previous public.questions%rowtype;
	v_new_id uuid;
	v_next_version integer;
begin
	if (select public.current_app_role()) <> 'teacher' then raise exception 'Teacher role required.' using errcode = '42501'; end if;
	select q.* into v_previous from public.questions q
	where q.id = p_question_id and q.created_by = auth.uid() and q.status = 'approved';
	if not found then raise exception 'Only your approved questions can be revised.' using errcode = '42501'; end if;
	if not (select public.is_assigned_teacher(v_previous.subject_id)) then
		raise exception 'This subject is not assigned to your account.' using errcode = '42501';
	end if;
	if p_prompt is null or length(trim(p_prompt)) = 0 or jsonb_typeof(p_options) <> 'array'
	   or jsonb_array_length(p_options) not between 2 and 6
	   or p_correct_option_index < 0 or p_correct_option_index >= jsonb_array_length(p_options) then
		raise exception 'Question text, options, or correct answer is invalid.' using errcode = '22023';
	end if;
	if p_topic_id is not null and not exists (
		select 1 from public.topics t where t.id = p_topic_id and t.subject_id = v_previous.subject_id and t.is_active
	) then raise exception 'Topic must be active and belong to the assigned subject.' using errcode = '22023'; end if;
	select coalesce(max(q.version_number), 0) + 1 into v_next_version
	from public.questions q where q.version_group_id = v_previous.version_group_id;
	insert into public.questions(version_group_id, version_number, previous_version_id,
		subject_id, topic_id, created_by, prompt, options, status, teacher_suggested_release_at)
	values(v_previous.version_group_id, v_next_version, v_previous.id,
		v_previous.subject_id, p_topic_id, auth.uid(), trim(p_prompt), p_options, 'pending_review', p_suggested_release_at)
	returning id into v_new_id;
	insert into public.question_answer_keys(question_id, correct_option_index, explanation)
	values(v_new_id, p_correct_option_index, coalesce(p_explanation, ''));
	return v_new_id;
end;
$$;

drop function if exists public.get_student_attempt_history();
create function public.get_student_attempt_history()
returns table(attempt_id uuid, mode text, status text, submitted_at timestamptz,
	result_released_at timestamptz, score integer, total_questions integer, total_marks integer)
language plpgsql stable security definer set search_path = '' as $$
begin
	if (select public.current_app_role()) <> 'student' then raise exception 'Student role required.' using errcode = '42501'; end if;
	return query select a.id, a.mode, a.status, a.submitted_at, a.result_released_at,
		case when a.result_released_at is not null then r.score else null end,
		case when a.result_released_at is not null then r.total_questions else null end,
		case when a.result_released_at is not null then r.total_marks else null end
	from public.exam_attempts a left join public.exam_attempt_results r on r.attempt_id = a.id
	where a.student_id = auth.uid() order by a.started_at desc;
end;
$$;

create or replace function public.get_teacher_dashboard_summary()
returns table(subject_id uuid, total_questions bigint, pending_questions bigint,
	approved_questions bigint, rejected_questions bigint, completed_subject_results bigint)
language plpgsql stable security definer set search_path = '' as $$
declare v_subject_id uuid;
begin
	if (select public.current_app_role()) <> 'teacher' then raise exception 'Teacher role required.' using errcode = '42501'; end if;
	select ta.subject_id into v_subject_id from public.teacher_assignments ta
	where ta.teacher_id = auth.uid() and ta.revoked_at is null;
	if v_subject_id is null then raise exception 'No active subject is assigned.' using errcode = '42501'; end if;
	return query select v_subject_id,
		(select count(*) from public.questions q where q.created_by = auth.uid()),
		(select count(*) from public.questions q where q.created_by = auth.uid() and q.status = 'pending_review'),
		(select count(*) from public.questions q where q.created_by = auth.uid() and q.status = 'approved'),
		(select count(*) from public.questions q where q.created_by = auth.uid() and q.status = 'rejected'),
		(select count(*) from public.exam_attempt_subject_results sr join public.exam_attempts a on a.id = sr.attempt_id
		 where sr.subject_id = v_subject_id and a.status = 'submitted' and a.result_released_at is not null);
end;
$$;

create or replace function public.get_teacher_subject_results()
returns table(attempt_id uuid, mode text, submitted_at timestamptz, score integer, total_questions integer)
language plpgsql stable security definer set search_path = '' as $$
declare v_subject_id uuid;
begin
	if (select public.current_app_role()) <> 'teacher' then raise exception 'Teacher role required.' using errcode = '42501'; end if;
	select ta.subject_id into v_subject_id from public.teacher_assignments ta
	where ta.teacher_id = auth.uid() and ta.revoked_at is null;
	if v_subject_id is null then raise exception 'No active subject is assigned.' using errcode = '42501'; end if;
	return query select a.id, a.mode, a.submitted_at, sr.score, sr.total_questions
	from public.exam_attempt_subject_results sr join public.exam_attempts a on a.id = sr.attempt_id
	where sr.subject_id = v_subject_id and a.status = 'submitted' and a.result_released_at is not null
	order by a.submitted_at desc;
end;
$$;

create or replace function public.get_admin_dashboard_summary()
returns table(total_users bigint, total_questions bigint, completed_exams bigint,
	pending_approvals bigint, pending_releases bigint, pending_results bigint)
language plpgsql stable security definer set search_path = '' as $$
begin
	if (select public.current_app_role()) <> 'admin' then raise exception 'Admin role required.' using errcode = '42501'; end if;
	return query select
		(select count(*) from public.profiles p where p.deleted_at is null),
		(select count(*) from public.questions),
		(select count(*) from public.exam_attempts a where a.status = 'submitted'),
		(select count(*) from public.questions q where q.status = 'pending_review'),
		(select count(*) from public.questions q where q.status = 'approved' and (q.admin_release_at is null or q.admin_release_at > now())),
		(select count(*) from public.exam_attempts a where a.mode in ('mock', 'exam') and a.status = 'submitted' and a.result_released_at is null);
end;
$$;

-- Restrict table writes: role, approval, release, and score lifecycle are RPC-only.
revoke all on function public.practice_question_feedback(uuid, uuid, smallint) from public, anon;
revoke all on function public.start_exam_attempt(text, uuid[], uuid[]) from public, anon;
revoke all on function public.save_attempt_answer(uuid, uuid, smallint, boolean) from public, anon;
revoke all on function public.submit_exam_attempt(uuid) from public, anon;
revoke all on function public.get_released_attempt_result(uuid) from public, anon;
revoke all on function public.get_released_attempt_review(uuid) from public, anon;
revoke all on function public.admin_review_questions(uuid[], text, text) from public, anon;
revoke all on function public.admin_schedule_question_release(uuid[], timestamptz) from public, anon;
revoke all on function public.admin_release_questions_now(uuid[]) from public, anon;
revoke all on function public.admin_release_exam_results(uuid[]) from public, anon;
revoke all on function public.admin_list_exam_results() from public, anon;
revoke all on function public.admin_unrelease_exam_results(uuid[]) from public, anon;
revoke all on function public.admin_save_exam(uuid, text, text, text, integer, integer, integer, timestamptz, timestamptz, integer, jsonb) from public, anon;
revoke all on function public.admin_set_exam_status(uuid, text) from public, anon;
revoke all on function public.start_published_exam(uuid) from public, anon;
revoke all on function public.get_my_exam_attempt(uuid) from public, anon;
revoke all on function public.get_my_active_exam_attempts() from public, anon;
revoke all on function public.admin_send_announcement(text, text, text, uuid, uuid) from public, anon;
revoke all on function public.admin_update_exam_rules(text, integer, integer, integer) from public, anon;
revoke all on function public.admin_create_course(text, text) from public, anon;
revoke all on function public.admin_set_course_subjects(uuid, uuid[]) from public, anon;
revoke all on function public.admin_set_course_active(uuid, boolean) from public, anon;
revoke all on function public.get_admin_report_summary() from public, anon;
revoke all on function public.admin_assign_teacher(uuid, uuid) from public, anon;
revoke all on function public.get_my_role() from public, anon;
revoke all on function public.teacher_submit_question(uuid, uuid, text, jsonb, smallint, text) from public, anon;
revoke all on function public.teacher_submit_question_revision(uuid, uuid, text, jsonb, smallint, text, timestamptz) from public, anon;
revoke all on function public.get_student_attempt_history() from public, anon;
revoke all on function public.get_teacher_dashboard_summary() from public, anon;
revoke all on function public.get_teacher_subject_results() from public, anon;
revoke all on function public.get_admin_dashboard_summary() from public, anon;
grant execute on function public.current_app_role() to authenticated;
grant execute on function public.is_assigned_teacher(uuid) to authenticated;
grant execute on function public.practice_question_feedback(uuid, uuid, smallint) to authenticated;
grant execute on function public.start_exam_attempt(text, uuid[], uuid[]) to authenticated;
grant execute on function public.save_attempt_answer(uuid, uuid, smallint, boolean) to authenticated;
grant execute on function public.submit_exam_attempt(uuid) to authenticated;
grant execute on function public.get_released_attempt_result(uuid) to authenticated;
grant execute on function public.get_released_attempt_review(uuid) to authenticated;
grant execute on function public.admin_review_questions(uuid[], text, text) to authenticated;
grant execute on function public.admin_schedule_question_release(uuid[], timestamptz) to authenticated;
grant execute on function public.admin_release_questions_now(uuid[]) to authenticated;
grant execute on function public.admin_release_exam_results(uuid[]) to authenticated;
grant execute on function public.admin_list_exam_results() to authenticated;
grant execute on function public.admin_unrelease_exam_results(uuid[]) to authenticated;
grant execute on function public.admin_save_exam(uuid, text, text, text, integer, integer, integer, timestamptz, timestamptz, integer, jsonb) to authenticated;
grant execute on function public.admin_set_exam_status(uuid, text) to authenticated;
grant execute on function public.start_published_exam(uuid) to authenticated;
grant execute on function public.get_my_exam_attempt(uuid) to authenticated;
grant execute on function public.get_my_active_exam_attempts() to authenticated;
grant execute on function public.admin_send_announcement(text, text, text, uuid, uuid) to authenticated;
grant execute on function public.admin_update_exam_rules(text, integer, integer, integer) to authenticated;
grant execute on function public.admin_create_course(text, text) to authenticated;
grant execute on function public.admin_set_course_subjects(uuid, uuid[]) to authenticated;
grant execute on function public.admin_set_course_active(uuid, boolean) to authenticated;
grant execute on function public.get_admin_report_summary() to authenticated;
grant execute on function public.admin_assign_teacher(uuid, uuid) to authenticated;
grant execute on function public.get_my_role() to authenticated;
grant execute on function public.get_subject_question_counts() to authenticated;
grant execute on function public.complete_my_password_change() to authenticated;
grant execute on function public.teacher_submit_question(uuid, uuid, text, jsonb, smallint, text) to authenticated;
grant execute on function public.teacher_submit_question_revision(uuid, uuid, text, jsonb, smallint, text, timestamptz) to authenticated;
grant execute on function public.get_student_attempt_history() to authenticated;
grant execute on function public.get_teacher_dashboard_summary() to authenticated;
grant execute on function public.get_teacher_subject_results() to authenticated;
grant execute on function public.get_admin_dashboard_summary() to authenticated;

commit;

-- Initial setup (one-time only, run manually in SQL Editor after creating the first admin Auth user).
-- Do not rerun this promotion after the password has been changed; it resets the forced-change flag.
-- update public.profiles set role = 'admin', must_change_password = true, is_initial_admin = true
-- where id = (select id from auth.users where email = 'YOUR_ADMIN_EMAIL');
-- Then create teachers ONLY through supabase/functions/admin-users with the create_teacher action.
