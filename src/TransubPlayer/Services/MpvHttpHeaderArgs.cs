namespace TransubPlayer.Services;

/// <summary>CLI args so headless mpv (ASR extract) matches the playing instance's HTTP headers.</summary>
internal static class MpvHttpHeaderArgs
{
    public static void Append(ICollection<string> args, IReadOnlyDictionary<string, string>? headers)
    {
        if (headers is null || headers.Count == 0)
            return;

        if (headers.TryGetValue("Referer", out var referer) && !string.IsNullOrWhiteSpace(referer))
        {
            var r = referer.Trim();
            args.Add("--referrer=" + r);
            try
            {
                var origin = new Uri(r).GetLeftPart(UriPartial.Authority);
                args.Add("--http-header-fields=Referer: " + r + "\r\nOrigin: " + origin + "\r\n");
            }
            catch
            {
                args.Add("--http-header-fields=Referer: " + r);
            }
        }

        if (headers.TryGetValue("User-Agent", out var ua) && !string.IsNullOrWhiteSpace(ua))
            args.Add("--user-agent=" + ua.Trim());

        // Extra fields (Cookie, Authorization, …) beyond Referer/UA.
        var extras = new List<string>();
        foreach (var kv in headers)
        {
            if (string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value))
                continue;
            if (kv.Key.Equals("Referer", StringComparison.OrdinalIgnoreCase)
                || kv.Key.Equals("User-Agent", StringComparison.OrdinalIgnoreCase)
                || kv.Key.Equals("Origin", StringComparison.OrdinalIgnoreCase))
                continue;
            extras.Add(kv.Key.Trim() + ": " + kv.Value.Trim());
        }

        if (extras.Count > 0)
            args.Add("--http-header-fields=" + string.Join("\r\n", extras) + "\r\n");
    }
}
