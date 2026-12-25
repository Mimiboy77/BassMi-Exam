import { createClient } from "https://esm.sh/@supabase/supabase-js@2";

const corsHeaders = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Headers": "authorization, x-client-info, apikey, content-type",
  "Access-Control-Allow-Methods": "POST, OPTIONS",
};

const respond = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { ...corsHeaders, "Content-Type": "application/json" },
  });

Deno.serve(async (request) => {
  if (request.method === "OPTIONS") return new Response("ok", { headers: corsHeaders });
  if (request.method !== "POST") return respond(405, { error: "Method not allowed." });

  const authorization = request.headers.get("Authorization");
  if (!authorization?.startsWith("Bearer ")) return respond(401, { error: "Sign-in required." });
  const projectUrl = Deno.env.get("SUPABASE_URL");
  const publishableKey = Deno.env.get("SUPABASE_ANON_KEY") ?? Deno.env.get("SUPABASE_PUBLISHABLE_KEY");
  const serviceRoleKey = Deno.env.get("SUPABASE_SERVICE_ROLE_KEY");
  if (!projectUrl || !publishableKey || !serviceRoleKey) return respond(500, { error: "Password update is not configured." });

  const token = authorization.slice("Bearer ".length);
  const authClient = createClient(projectUrl, publishableKey, { auth: { persistSession: false, autoRefreshToken: false } });
  const { data: { user }, error: authError } = await authClient.auth.getUser(token);
  if (authError || !user) return respond(401, { error: "Session is invalid or expired." });

  let payload: Record<string, unknown>;
  try {
    payload = await request.json();
  } catch {
    return respond(400, { error: "Request body must be valid JSON." });
  }
  const password = typeof payload.newPassword === "string" ? payload.newPassword : "";
  if (password.length < 10 || !/[A-Z]/.test(password) || !/[a-z]/.test(password) || !/[0-9]/.test(password)) {
    return respond(400, { error: "Choose a password with at least 10 characters, upper- and lowercase letters, and a number." });
  }

  const adminClient = createClient(projectUrl, serviceRoleKey, { auth: { persistSession: false, autoRefreshToken: false } });
  const { data: profile, error: profileError } = await adminClient
    .from("profiles")
    .select("is_active,deleted_at")
    .eq("id", user.id)
    .maybeSingle();
  if (profileError) return respond(500, { error: "Could not verify the account status." });
  if (!profile?.is_active || profile.deleted_at) return respond(403, { error: "This account is inactive." });

  const { error: passwordError } = await adminClient.auth.admin.updateUserById(user.id, { password });
  if (passwordError) return respond(400, { error: passwordError.message });
  const { error: flagError } = await adminClient
    .from("profiles")
    .update({ must_change_password: false })
    .eq("id", user.id);
  if (flagError) return respond(500, { error: "Password was changed, but the account setup flag could not be updated. Contact the administrator." });

  return respond(200, { changed: true });
});
