-- Compatibility patch for existing BassMi Exam databases.
-- Run this in the Supabase SQL Editor if admin-users reports that it cannot verify the administrator role.
begin;

alter table public.profiles add column if not exists must_change_password boolean not null default false;
alter table public.profiles add column if not exists course_id uuid references public.courses(id) on delete set null;
alter table public.profiles add column if not exists is_active boolean not null default true;
alter table public.profiles add column if not exists is_initial_admin boolean not null default false;
alter table public.profiles add column if not exists deleted_at timestamptz;
alter table public.profiles add column if not exists updated_at timestamptz not null default now();

-- The admin-users Edge Function uses the service role server-side; it must have SQL table privileges.
grant usage on schema public to service_role;
grant select, insert, update, delete on public.profiles, public.teacher_assignments,
    public.subjects, public.courses, public.exam_attempts, public.exam_attempt_results to service_role;

notify pgrst, 'reload schema';
commit;
