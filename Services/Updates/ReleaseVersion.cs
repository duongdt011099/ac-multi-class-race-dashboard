using System.Text.RegularExpressions;

namespace MulticlassRace.Services.Updates;

/// <summary>
/// A version as it appears in a release tag or the assembly: "2.0.7.2", or "v1.0.0-rc1" for a
/// pre-release. A pre-release sorts before the release it leads up to (1.0.0-rc1, then 1.0.0-rc2, then
/// 1.0.0), so somebody on a release candidate is still offered the final version.
/// </summary>
public sealed partial record ReleaseVersion(Version Number, string? PreRelease) : IComparable<ReleaseVersion>
{
    public bool IsPreRelease => PreRelease is not null;

    public static ReleaseVersion? Parse(string? value)
    {
        // Anything after a '+' is build metadata, which says nothing about the order.
        var text = (value ?? string.Empty).Split('+')[0].Trim();

        if (text.StartsWith('v') || text.StartsWith('V'))
        {
            text = text[1..];
        }

        var parts = text.Split('-', 2);

        if (!Version.TryParse(parts[0], out var number))
        {
            return null;
        }

        return new ReleaseVersion(
            new Version(number.Major, number.Minor, Math.Max(number.Build, 0), Math.Max(number.Revision, 0)),
            parts.Length > 1 && parts[1].Length > 0 ? parts[1] : null);
    }

    public int CompareTo(ReleaseVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var byNumber = Number.CompareTo(other.Number);

        if (byNumber != 0)
        {
            return byNumber;
        }

        return (PreRelease, other.PreRelease) switch
        {
            (null, null) => 0,
            (null, _) => 1,
            (_, null) => -1,
            var (left, right) => ComparePreRelease(left, right)
        };
    }

    public override string ToString()
    {
        var number = Number.Revision > 0 ? Number.ToString() : Number.ToString(3);
        return IsPreRelease ? $"{number}-{PreRelease}" : number;
    }

    // Compared piece by piece, numbers as numbers: rc10 comes after rc9.
    private static int ComparePreRelease(string left, string right)
    {
        var leftParts = PartPattern().Matches(left);
        var rightParts = PartPattern().Matches(right);

        for (var i = 0; i < Math.Min(leftParts.Count, rightParts.Count); i++)
        {
            var a = leftParts[i].Value;
            var b = rightParts[i].Value;

            var result = int.TryParse(a, out var x) && int.TryParse(b, out var y)
                ? x.CompareTo(y)
                : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);

            if (result != 0)
            {
                return result;
            }
        }

        return leftParts.Count.CompareTo(rightParts.Count);
    }

    [GeneratedRegex(@"[0-9]+|[^0-9.\-]+")]
    private static partial Regex PartPattern();
}
