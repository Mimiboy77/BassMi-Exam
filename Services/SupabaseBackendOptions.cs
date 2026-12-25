namespace BassMi_Exam.Services;

public sealed class SupabaseBackendOptions
{
    public static SupabaseBackendOptions Production { get; } = new(
        new Uri("https://zpoeeqjovzcrwiebgbvn.supabase.co"),
        "sb_publishable_hWXKpwBDfkmCVxfcqPCmmw_WXAyeW3B");

    public Uri ProjectUrl { get; }
    public string PublishableKey { get; }

    private SupabaseBackendOptions(Uri projectUrl, string publishableKey)
    {
        ProjectUrl = projectUrl;
        PublishableKey = publishableKey;
    }
}
