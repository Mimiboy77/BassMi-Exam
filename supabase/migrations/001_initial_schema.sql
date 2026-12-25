-- BassMi Exam initial Supabase schema.
-- Run in the Supabase SQL Editor. Do not put secret/service-role keys in the app.

create table if not exists public.profiles (
	id uuid primary key references auth.users (id) on delete cascade,
	display_name text not null default '',
	role text not null default 'student' check (role in ('student', 'teacher', 'admin')),
	created_at timestamptz not null default now()
);

create or replace function public.create_student_profile()
returns trigger
language plpgsql
security definer
set search_path = ''
as $$
begin
	insert into public.profiles (id, display_name, role)
	values (new.id, coalesce(new.raw_user_meta_data ->> 'display_name', ''), 'student')
	on conflict (id) do nothing;
	return new;
end;
$$;

drop trigger if exists create_student_profile_after_signup on auth.users;
create trigger create_student_profile_after_signup
after insert on auth.users
for each row execute function public.create_student_profile();

create or replace function public.current_app_role()
returns text
language sql
stable
security definer
set search_path = ''
as $$
	select p.role from public.profiles as p where p.id = (select auth.uid())
$$;

revoke all on function public.current_app_role() from public;
grant execute on function public.current_app_role() to authenticated;

create table if not exists public.subjects (
	id uuid primary key default gen_random_uuid(),
	name text not null unique,
	is_active boolean not null default true
);

create table if not exists public.topics (
	id uuid primary key default gen_random_uuid(),
	subject_id uuid not null references public.subjects (id) on delete restrict,
	name text not null,
	is_active boolean not null default true,
	unique (subject_id, name)
);

insert into public.subjects (name) values
	('Use of English'), ('Mathematics'), ('Physics'), ('Chemistry'), ('Biology')
on conflict (name) do nothing;

create table if not exists public.questions (
	id uuid primary key default gen_random_uuid(),
	subject_id uuid not null references public.subjects (id) on delete restrict,
	topic_id uuid references public.topics (id) on delete set null,
	created_by uuid not null references public.profiles (id) on delete restrict,
	prompt text not null check (length(trim(prompt)) > 0),
	options jsonb not null check (jsonb_typeof(options) = 'array' and jsonb_array_length(options) between 2 and 6),
	status text not null default 'draft' check (status in ('draft', 'pending_review', 'approved', 'rejected', 'published', 'archived')),
	review_note text,
	created_at timestamptz not null default now(),
	updated_at timestamptz not null default now()
);

create table if not exists public.question_answer_keys (
	question_id uuid primary key references public.questions (id) on delete cascade,
	correct_option_index smallint not null check (correct_option_index >= 0),
	explanation text not null default ''
);

create or replace function public.check_question_answer_key()
returns trigger
language plpgsql
security definer
set search_path = ''
as $$
begin
	if new.status = 'published' and not exists (
		select 1
		from public.question_answer_keys as answer_key
		where answer_key.question_id = new.id
		  and answer_key.correct_option_index < jsonb_array_length(new.options)
	) then
		raise exception 'A question must have a valid answer key before it can be published.';
	end if;
	return new;
end;
$$;

drop trigger if exists question_requires_answer_key_before_publish on public.questions;
create trigger question_requires_answer_key_before_publish
before insert or update of status, options on public.questions
for each row execute function public.check_question_answer_key();

create table if not exists public.exam_attempts (
	id uuid primary key default gen_random_uuid(),
	student_id uuid not null references public.profiles (id) on delete restrict,
	mode text not null check (mode in ('practice', 'mock')),
	status text not null default 'in_progress' check (status in ('in_progress', 'submitted')),
	subject_combination text[] not null default '{}',
	score integer,
	total_questions integer not null check (total_questions > 0),
	started_at timestamptz not null default now(),
	submitted_at timestamptz,
	check ((status = 'in_progress' and submitted_at is null and score is null)
		or (status = 'submitted' and submitted_at is not null and score is not null))
);

create table if not exists public.exam_attempt_questions (
	attempt_id uuid not null references public.exam_attempts (id) on delete cascade,
	question_id uuid not null references public.questions (id) on delete restrict,
	primary key (attempt_id, question_id)
);

create table if not exists public.exam_attempt_answers (
	attempt_id uuid not null,
	question_id uuid not null,
	selected_option smallint not null check (selected_option >= 0),
	updated_at timestamptz not null default now(),
	primary key (attempt_id, question_id),
	foreign key (attempt_id, question_id)
		references public.exam_attempt_questions (attempt_id, question_id) on delete cascade
);

create index if not exists questions_status_subject_idx on public.questions (status, subject_id);
create index if not exists questions_creator_status_idx on public.questions (created_by, status);
create index if not exists topics_subject_idx on public.topics (subject_id);
create index if not exists attempts_student_submitted_idx on public.exam_attempts (student_id, submitted_at desc);

alter table public.profiles enable row level security;
alter table public.subjects enable row level security;
alter table public.topics enable row level security;
alter table public.questions enable row level security;
alter table public.question_answer_keys enable row level security;
alter table public.exam_attempts enable row level security;
alter table public.exam_attempt_questions enable row level security;
alter table public.exam_attempt_answers enable row level security;

-- Profiles are created by the signup trigger. A user cannot promote their own role.
drop policy if exists profiles_read_self_or_admin on public.profiles;
create policy profiles_read_self_or_admin on public.profiles
for select to authenticated
using (id = (select auth.uid()) or (select public.current_app_role()) = 'admin');

drop policy if exists subjects_read_authenticated on public.subjects;
create policy subjects_read_authenticated on public.subjects
for select to authenticated
using (is_active or (select public.current_app_role()) = 'admin');
drop policy if exists subjects_admin_manage on public.subjects;
create policy subjects_admin_manage on public.subjects
for all to authenticated
using ((select public.current_app_role()) = 'admin')
with check ((select public.current_app_role()) = 'admin');

drop policy if exists topics_read_authenticated on public.topics;
create policy topics_read_authenticated on public.topics
for select to authenticated
using (is_active or (select public.current_app_role()) = 'admin');
drop policy if exists topics_admin_manage on public.topics;
create policy topics_admin_manage on public.topics
for all to authenticated
using ((select public.current_app_role()) = 'admin')
with check ((select public.current_app_role()) = 'admin');

drop policy if exists questions_read_published_or_own_or_admin on public.questions;
create policy questions_read_published_or_own_or_admin on public.questions
for select to authenticated
using (
	status = 'published'
	or created_by = (select auth.uid())
	or (select public.current_app_role()) = 'admin'
);
drop policy if exists teachers_insert_questions on public.questions;
create policy teachers_insert_questions on public.questions
for insert to authenticated
with check (
	created_by = (select auth.uid())
	and (select public.current_app_role()) = 'teacher'
	and status in ('draft', 'pending_review')
);
drop policy if exists teachers_update_own_unreviewed_questions on public.questions;
create policy teachers_update_own_unreviewed_questions on public.questions
for update to authenticated
using (
	created_by = (select auth.uid())
	and (select public.current_app_role()) = 'teacher'
	and status in ('draft', 'rejected')
)
with check (
	created_by = (select auth.uid())
	and (select public.current_app_role()) = 'teacher'
	and status in ('draft', 'pending_review')
);
drop policy if exists teachers_delete_own_drafts on public.questions;
create policy teachers_delete_own_drafts on public.questions
for delete to authenticated
using (
	created_by = (select auth.uid())
	and (select public.current_app_role()) = 'teacher'
	and status = 'draft'
);
drop policy if exists admins_manage_questions on public.questions;
create policy admins_manage_questions on public.questions
for all to authenticated
using ((select public.current_app_role()) = 'admin')
with check ((select public.current_app_role()) = 'admin');

drop policy if exists teachers_manage_own_answer_keys on public.question_answer_keys;
create policy teachers_manage_own_answer_keys on public.question_answer_keys
for all to authenticated
using (
	(select public.current_app_role()) = 'admin'
	or exists (
		select 1 from public.questions as q
		where q.id = public.question_answer_keys.question_id
		  and q.created_by = (select auth.uid())
		  and q.status in ('draft', 'pending_review', 'rejected')
		  and (select public.current_app_role()) = 'teacher'
	)
)
with check (
	(select public.current_app_role()) = 'admin'
	or exists (
		select 1 from public.questions as q
		where q.id = public.question_answer_keys.question_id
		  and q.created_by = (select auth.uid())
		  and q.status in ('draft', 'pending_review', 'rejected')
		  and (select public.current_app_role()) = 'teacher'
	)
);

drop policy if exists attempts_read_own_or_admin on public.exam_attempts;
create policy attempts_read_own_or_admin on public.exam_attempts
for select to authenticated
using (student_id = (select auth.uid()) or (select public.current_app_role()) = 'admin');
drop policy if exists attempt_questions_read_own_or_admin on public.exam_attempt_questions;
create policy attempt_questions_read_own_or_admin on public.exam_attempt_questions
for select to authenticated
using (
	exists (select 1 from public.exam_attempts as a where a.id = attempt_id and a.student_id = (select auth.uid()))
	or (select public.current_app_role()) = 'admin'
);

drop policy if exists attempt_answers_read_own_or_admin on public.exam_attempt_answers;
create policy attempt_answers_read_own_or_admin on public.exam_attempt_answers
for select to authenticated
using (
	exists (select 1 from public.exam_attempts as a where a.id = attempt_id and a.student_id = (select auth.uid()))
	or (select public.current_app_role()) = 'admin'
);
drop policy if exists students_write_answers_during_own_attempt on public.exam_attempt_answers;
create policy students_write_answers_during_own_attempt on public.exam_attempt_answers
for insert to authenticated
with check (
	exists (
		select 1 from public.exam_attempts as a
		join public.exam_attempt_questions as aq on aq.attempt_id = a.id
		join public.questions as q on q.id = aq.question_id
			where a.id = public.exam_attempt_answers.attempt_id
			  and a.student_id = (select auth.uid())
			  and a.status = 'in_progress'
			  and aq.question_id = public.exam_attempt_answers.question_id
			  and q.status = 'published'
			  and public.exam_attempt_answers.selected_option < jsonb_array_length(q.options)
			)
		);
		drop policy if exists students_update_answers_during_own_attempt on public.exam_attempt_answers;
		create policy students_update_answers_during_own_attempt on public.exam_attempt_answers
		for update to authenticated
		using (
			exists (
				select 1 from public.exam_attempts as a
				where a.id = public.exam_attempt_answers.attempt_id
				  and a.student_id = (select auth.uid()) and a.status = 'in_progress'
			)
		)
		with check (
			exists (
				select 1
				from public.exam_attempts as a
				join public.exam_attempt_questions as aq on aq.attempt_id = a.id
				join public.questions as q on q.id = aq.question_id
				where a.id = public.exam_attempt_answers.attempt_id
				  and a.student_id = (select auth.uid()) and a.status = 'in_progress'
				  and aq.question_id = public.exam_attempt_answers.question_id
				  and q.status = 'published'
				  and public.exam_attempt_answers.selected_option < jsonb_array_length(q.options)
			)
		);

-- Clients can read published question content without ever selecting answer keys.
create or replace view public.released_questions
with (security_invoker = true)
as
select id, subject_id, topic_id, prompt, options, created_at
from public.questions
where status = 'published';

create or replace function public.start_exam_attempt(
	p_mode text,
	p_question_ids uuid[],
	p_subject_combination text[] default '{}'
)
returns uuid
language plpgsql
security definer
set search_path = ''
as $$
declare
	v_user_id uuid := auth.uid();
	v_attempt_id uuid;
	v_question_count integer;
begin
	if v_user_id is null then
		raise exception 'Sign in is required to start an attempt.' using errcode = '28000';
	end if;
	if p_mode not in ('practice', 'mock') or p_question_ids is null or cardinality(p_question_ids) = 0 then
		raise exception 'A valid mode and at least one question are required.' using errcode = '22023';
	end if;
	if cardinality(p_question_ids) <> (select count(distinct ids.question_id) from unnest(p_question_ids) as ids(question_id)) then
		raise exception 'Question IDs must not contain duplicates.' using errcode = '22023';
	end if;
	select count(*) into v_question_count
	from public.questions as q
	where q.id = any(p_question_ids) and q.status = 'published';
	if v_question_count <> cardinality(p_question_ids) then
		raise exception 'Every selected question must be published.' using errcode = '22023';
	end if;

	insert into public.exam_attempts (student_id, mode, subject_combination, total_questions)
	values (v_user_id, p_mode, coalesce(p_subject_combination, '{}'), cardinality(p_question_ids))
	returning id into v_attempt_id;
	insert into public.exam_attempt_questions (attempt_id, question_id)
	select v_attempt_id, ids.question_id from unnest(p_question_ids) as ids(question_id);
	return v_attempt_id;
end;
$$;

create or replace function public.submit_exam_attempt(p_attempt_id uuid)
returns table (score integer, total_questions integer, submitted_at timestamptz)
language plpgsql
security definer
set search_path = ''
as $$
declare
	v_student_id uuid := auth.uid();
begin
	if v_student_id is null then
		raise exception 'Sign in is required to submit an attempt.' using errcode = '28000';
	end if;
	return query
	update public.exam_attempts as a
	set status = 'submitted', submitted_at = now(),
		score = (
			select count(*)::integer
			from public.exam_attempt_questions as aq
			join public.exam_attempt_answers as aa
			  on aa.attempt_id = aq.attempt_id and aa.question_id = aq.question_id
			join public.question_answer_keys as ak on ak.question_id = aq.question_id
			where aq.attempt_id = a.id and aa.selected_option = ak.correct_option_index
		)
	where a.id = p_attempt_id and a.student_id = v_student_id and a.status = 'in_progress'
	returning a.score, a.total_questions, a.submitted_at;
	if not found then
		raise exception 'Attempt not found, not yours, or already submitted.' using errcode = '42501';
	end if;
end;
$$;

create or replace function public.get_submitted_attempt_review(p_attempt_id uuid)
returns table (
	question_id uuid,
	subject_id uuid,
	topic_id uuid,
	prompt text,
	options jsonb,
	selected_option smallint,
	correct_option_index smallint,
	explanation text,
	is_correct boolean
)
language plpgsql
stable
security definer
set search_path = ''
as $$
declare
	v_student_id uuid := auth.uid();
begin
	if v_student_id is null or not exists (
		select 1 from public.exam_attempts as a
		where a.id = p_attempt_id and a.student_id = v_student_id and a.status = 'submitted'
	) then
		raise exception 'Only the owner can review a submitted attempt.' using errcode = '42501';
	end if;
	return query
	select q.id, q.subject_id, q.topic_id, q.prompt, q.options,
		   aa.selected_option, ak.correct_option_index, ak.explanation,
		   (aa.selected_option = ak.correct_option_index)
	from public.exam_attempt_questions as aq
	join public.questions as q on q.id = aq.question_id
	join public.question_answer_keys as ak on ak.question_id = q.id
	left join public.exam_attempt_answers as aa
	  on aa.attempt_id = aq.attempt_id and aa.question_id = aq.question_id
	where aq.attempt_id = p_attempt_id
	order by q.subject_id, q.created_at, q.id;
end;
$$;

revoke all on function public.start_exam_attempt(text, uuid[], text[]) from public;
revoke all on function public.submit_exam_attempt(uuid) from public;
revoke all on function public.get_submitted_attempt_review(uuid) from public;
grant execute on function public.start_exam_attempt(text, uuid[], text[]) to authenticated;
grant execute on function public.submit_exam_attempt(uuid) to authenticated;
grant execute on function public.get_submitted_attempt_review(uuid) to authenticated;

grant select on public.subjects, public.topics, public.released_questions to authenticated;
grant select, insert, update, delete on public.questions, public.question_answer_keys to authenticated;
grant select on public.exam_attempts to authenticated;
grant select on public.exam_attempt_questions to authenticated;
grant select, insert, update on public.exam_attempt_answers to authenticated;
grant select on public.profiles to authenticated;

-- After your first admin account exists, promote it from the SQL Editor using:
-- update public.profiles set role = 'admin' where id = (select id from auth.users where email = 'YOUR_ADMIN_EMAIL');
-- Admins can promote a teacher by updating that user's role to 'teacher'.
