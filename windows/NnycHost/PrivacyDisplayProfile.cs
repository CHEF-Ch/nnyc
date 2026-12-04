namespace NnycHost;

// Builds a proposed configuration only. The caller must establish the virtual
// target from Windows display topology and the current Sunshine display list.
internal static class PrivacyDisplayProfile
{
    internal static IReadOnlyDictionary<string, string> Build(Guid target, IReadOnlySet<Guid> verifiedVirtualDisplays)
    {
        if (target == Guid.Empty || !verifiedVirtualDisplays.Contains(target))
            throw new InvalidOperationException(HostText.Get("VirtualDisplayRequired"));

        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["output_name"] = target.ToString("B"),
            ["dd_configuration_option"] = "ensure_only_display",
            ["dd_config_revert_on_disconnect"] = "enabled"
        };
    }
}
