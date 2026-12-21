using System.Globalization;
using Credere.Api.Transport.Wire;
using Credere.Core.Results;
using Microsoft.AspNetCore.Http;

namespace Credere.Api.Transport;

/// <summary>The <c>limit</c> and <c>offset</c> of a list request, and the lookahead the facades need to fill a <see cref="Page{T}"/>.</summary>
internal readonly record struct PageQuery(int Limit, int Offset)
{
    internal const int DefaultLimit = 50;
    internal const int MaximumLimit = 100;

    /// <summary>The number of rows to ask a facade for: one more than the page, to learn whether another page exists.</summary>
    internal int FacadeLimit => Limit + 1;

    internal static Result<PageQuery, DomainError> Read(IQueryCollection query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!TryInteger(query, "limit", DefaultLimit, out var limit) || limit is < 1 or > MaximumLimit)
        {
            return Failure($"limit must be a whole number from 1 to {MaximumLimit.ToString(CultureInfo.InvariantCulture)}");
        }

        if (!TryInteger(query, "offset", 0, out var offset) || offset < 0 || offset > int.MaxValue - MaximumLimit - 1)
        {
            return Failure("offset must be a non-negative whole number");
        }

        return Result<PageQuery, DomainError>.Success(new PageQuery(limit, offset));
    }

    /// <summary>Builds the envelope from the up to <see cref="FacadeLimit"/> rows a facade returned.</summary>
    internal Page<TOut> ToPage<TIn, TOut>(IReadOnlyList<TIn> rows, Func<TIn, TOut> map)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(map);
        var items = rows.Take(Limit).Select(map).ToArray();
        return new Page<TOut>(items, rows.Count > Limit ? Offset + Limit : null);
    }

    private static bool TryInteger(IQueryCollection query, string name, int fallback, out int value)
    {
        value = fallback;
        if (!query.TryGetValue(name, out var values))
        {
            return true;
        }

        return values.Count == 1
            && int.TryParse(values[0], NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static Result<PageQuery, DomainError> Failure(string message) =>
        Result<PageQuery, DomainError>.Failure(new BadRequestError(message));
}
