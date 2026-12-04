using System.Globalization;
using System.Resources;

namespace NnycHost;

internal static class HostText
{
    private static readonly ResourceManager Messages = new("NnycHost.HostStrings", typeof(HostText).Assembly);

    internal static string Get(string key) => Messages.GetString(key, CultureInfo.CurrentUICulture)
        ?? throw new InvalidOperationException($"Missing Windows host text resource: {key}");

    internal static string Format(string key, params object?[] arguments) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), arguments);
}
