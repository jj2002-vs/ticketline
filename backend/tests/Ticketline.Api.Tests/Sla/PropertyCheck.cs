using System.Globalization;
using Xunit.Sdk;

namespace Ticketline.Api.Tests.Sla;

/// <summary>
/// A small property-test runner on plain xUnit: runs a check against many generated cases, each from its own seeded
/// <see cref="Random"/>, and reports the seed and case number on failure so the exact case can be replayed.
/// </summary>
/// <remarks>
/// Every property has a fixed default seed (from its name), so runs are repeatable. Environment variables:
/// <list type="bullet">
/// <item><c>SLA_PROPERTY_CASES</c>: how many cases each property runs (default <see cref="DefaultCases"/>), e.g. 20000 for a long soak.</item>
/// <item><c>SLA_PROPERTY_SEED</c>: explore a different seed.</item>
/// <item><c>SLA_PROPERTY_CASE</c>: with the seed a failure reported, replay just that case.</item>
/// </list>
/// </remarks>
internal static class PropertyCheck
{
    public const int DefaultCases = 300;

    public static void ForAll(string property, Action<Random> check)
    {
        var seed = EnvironmentInt("SLA_PROPERTY_SEED") ?? StableHash(property);
        var only = EnvironmentInt("SLA_PROPERTY_CASE");
        var count = EnvironmentInt("SLA_PROPERTY_CASES") ?? DefaultCases;

        for (var index = only ?? 0; index < (only is null ? count : only.Value + 1); index++)
        {
            try
            {
                check(new Random(CaseSeed(seed, index)));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                throw new XunitException(
                    $"Property \"{property}\" failed on case {index} of seed {seed}. "
                    + $"Replay it with SLA_PROPERTY_SEED={seed} SLA_PROPERTY_CASE={index}."
                    + Environment.NewLine + ex.Message,
                    ex);
            }
        }
    }

    private static int CaseSeed(int seed, int index) => unchecked((seed * 1_000_003) + index);

    /// <summary>FNV-1a, so the default seed is the same on every machine and every run (string.GetHashCode isn't).</summary>
    private static int StableHash(string text)
    {
        var hash = 2166136261u;
        foreach (var c in text)
        {
            hash = unchecked((hash ^ c) * 16777619u);
        }
        return (int)(hash & 0x7FFFFFFF);
    }

    private static int? EnvironmentInt(string name) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
}
