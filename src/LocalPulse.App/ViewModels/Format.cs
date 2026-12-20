namespace LocalPulse.App.ViewModels;

/// <summary>Shared display formatting. A missing value always renders as an em dash, never 0.</summary>
internal static class Format
{
    public const string Missing = "—";

    public static string Percent(double? v, string format = "0") => v is { } x ? x.ToString(format) + "%" : Missing;

    public static string Bytes(double? bytes)
    {
        if (bytes is not { } b) return Missing;
        double gib = b / 1073741824.0;
        if (gib >= 1) return $"{gib:0.0} GiB";
        return $"{b / 1048576.0:0} MiB";
    }

    public static string Gib(double bytes) => $"{bytes / 1073741824.0:0.0} GiB";

    public static string Duration(double seconds)
    {
        if (seconds < 1) return "none";
        if (seconds < 90) return $"{seconds:0} s";
        return $"{seconds / 60:0.#} min";
    }
}
