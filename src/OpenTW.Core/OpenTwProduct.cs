using System.Globalization;

namespace OpenTW.Core;

public static class OpenTwProduct
{
    private static readonly Version Version = typeof(OpenTwProduct).Assembly.GetName().Version!;

    public const string Name = "OpenTW";
    public static string MajorVersion { get; } = Version.Major.ToString(CultureInfo.InvariantCulture);
    public static string MinorVersion { get; } = Version.Minor.ToString(CultureInfo.InvariantCulture);
    public static string ReleaseName { get; } = $"{MajorVersion}.{MinorVersion}";
    public static string Identity { get; } = $"{Name} {ReleaseName}";
}
