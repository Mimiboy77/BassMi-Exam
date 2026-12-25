-- Apply this once in the Supabase SQL Editor to enable optional profile photos.
-- This is separate from the main setup and safe to rerun.

begin;

alter table public.profiles add column if not exists avatar_url text;

grant update (display_name, avatar_url) on public.profiles to authenticated;

drop policy if exists profiles_update_self on public.profiles;
create policy profiles_update_self on public.profiles for update to authenticated
using (id = (select auth.uid()) and is_active and deleted_at is null)
with check (id = (select auth.uid()) and is_active and deleted_at is null);

insert into storage.buckets(id, name, public)
values ('avatars', 'avatars', true)
on conflict (id) do update set public = true;

drop policy if exists bassmi_avatar_upload_self on storage.objects;
create policy bassmi_avatar_upload_self on storage.objects for insert to authenticated
with check (bucket_id = 'avatars' and (storage.foldername(name))[1] = (select auth.uid())::text);

drop policy if exists bassmi_avatar_read_self on storage.objects;
create policy bassmi_avatar_read_self on storage.objects for select to authenticated
using (bucket_id = 'avatars' and (storage.foldername(name))[1] = (select auth.uid())::text);

notify pgrst, 'reload schema';

commit;
