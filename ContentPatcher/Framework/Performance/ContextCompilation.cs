namespace ContentPatcher.Framework.Performance;

/// <summary>Startup-only native context optimization switch for baseline comparisons.</summary>
internal static class ContextCompilation
{
    public static bool Enabled { get; set; } = true;
}
