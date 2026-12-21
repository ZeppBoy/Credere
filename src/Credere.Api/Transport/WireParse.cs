using System.Globalization;
using Credere.Api.Transport.Wire;
using Credere.Core.Results;
using Credere.Core.ValueObjects;
using NodaTime;
using NodaTime.Text;

namespace Credere.Api.Transport;

/// <summary>
/// Reads the string forms of docs/api.md into domain values. A failure adds an entry to <see cref="FieldErrors"/> under
/// the request field and returns <see langword="null"/>; it never throws.
/// </summary>
internal static class WireParse
{
    private const int MoneyPlaces = 2;

    internal static Core.ValueObjects.Money? Money(Wire.Money? wire, string field, FieldErrors errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (wire is null)
        {
            errors.Add(field, "is required");
            return null;
        }

        var amount = Decimal(wire.Amount, FieldErrors.Join(field, "amount"), errors);
        if (amount is null)
        {
            return null;
        }

        if (Scale(amount.Value) > MoneyPlaces)
        {
            errors.Add(FieldErrors.Join(field, "amount"), "must have at most two decimal places");
            return null;
        }

        var money = Core.ValueObjects.Money.Create(amount.Value, wire.Currency);
        if (!money.IsSuccess)
        {
            // Money.Create fails only on the currency.
            errors.Add(FieldErrors.Join(field, "currency"), money.Error);
            return null;
        }

        return money.Value;
    }

    internal static Percentage? Percent(string? text, string field, FieldErrors errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        var value = Decimal(text, field, errors);
        if (value is null)
        {
            return null;
        }

        var percentage = Percentage.Create(value.Value);
        if (!percentage.IsSuccess)
        {
            errors.Add(field, percentage.Error);
            return null;
        }

        return percentage.Value;
    }

    internal static LoanTerm? Term(int months, string field, FieldErrors errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        var term = LoanTerm.Create(months);
        if (!term.IsSuccess)
        {
            errors.Add(field, term.Error);
            return null;
        }

        return term.Value;
    }

    internal static LocalDate? Date(string? text, string field, FieldErrors errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (text is not null)
        {
            var parsed = LocalDatePattern.Iso.Parse(text);
            if (parsed.Success)
            {
                return parsed.Value;
            }
        }

        errors.Add(field, "must be a date in the form yyyy-MM-dd");
        return null;
    }

    /// <summary>Parses an enum by its member name only: a number, or a name of another case, is rejected.</summary>
    internal static T? EnumName<T>(string? text, string field, FieldErrors errors)
        where T : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(errors);
        foreach (var name in Enum.GetNames<T>())
        {
            if (string.Equals(name, text, StringComparison.Ordinal))
            {
                return Enum.Parse<T>(name);
            }
        }

        errors.Add(field, "must be one of " + string.Join(", ", Enum.GetNames<T>()));
        return null;
    }

    private static decimal? Decimal(string? text, string field, FieldErrors errors)
    {
        if (text is not null
            && decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
        {
            return value;
        }

        errors.Add(field, "must be a decimal string such as \"10.50\"");
        return null;
    }

    // The number of decimal places that matter: 10.500 has one, because trailing zeros carry no value.
    private static int Scale(decimal value)
    {
        var stripped = value / 1.0000000000000000000000000000m;
        return (decimal.GetBits(stripped)[3] >> 16) & 0xFF;
    }
}
