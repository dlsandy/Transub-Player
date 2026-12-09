using System.Diagnostics;

namespace TransubPlayer.Services;

/// <summary>Voluntary project support links (no unlocks, no feature gates).</summary>
internal static class ProjectSupport
{
    /// <summary>Direct Afdian checkout for voluntary Player support (no unlocks).</summary>
    public const string AfdianUrl =
        "https://afdian.com/order/create?user_id=67555ba68b0411f1839e5254001e7c00&remark=&affiliate_code=";

    public static bool OpenAfdian()
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = AfdianUrl, UseShellExecute = true });
            return true;
        }
        catch
        {
            return false;
        }
    }
}
