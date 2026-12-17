namespace Ticketline.Api.Tickets;

/// <summary>Reads enum filters from the query string.</summary>
public static class QueryLists
{
    /// <summary>
    /// Reads values sent as repeated parameters (<c>status=New&amp;status=Open</c>), as a comma-separated list
    /// (<c>status=New,Open</c>), or both. Only names count, in any letter case. Numbers and unknown names are
    /// refused rather than read the way <see cref="Enum.Parse(Type, string)"/> would, which turns "New,Open" into
    /// the two values OR-ed together and accepts any number. Blank entries are skipped, so an empty parameter
    /// means "no filter". Duplicates are dropped.
    /// </summary>
    public static bool TryParse<TEnum>(string[]? values, out TEnum[] parsed)
        where TEnum : struct, Enum
    {
        List<TEnum> result = [];
        foreach (var value in values ?? [])
        {
            foreach (var part in (value ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var name = Enum.GetNames<TEnum>().FirstOrDefault(n => string.Equals(n, part, StringComparison.OrdinalIgnoreCase));
                if (name is null)
                {
                    parsed = [];
                    return false;
                }

                var item = Enum.Parse<TEnum>(name);
                if (!result.Contains(item))
                {
                    result.Add(item);
                }
            }
        }

        parsed = [.. result];
        return true;
    }

    /// <summary>The names <see cref="TryParse{TEnum}"/> accepts, for error messages: "New, Open, Pending, …".</summary>
    public static string Names<TEnum>()
        where TEnum : struct, Enum => string.Join(", ", Enum.GetNames<TEnum>());
}
