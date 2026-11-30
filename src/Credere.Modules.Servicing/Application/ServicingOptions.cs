using System.Globalization;
using Credere.Core.Schedules;
using Credere.Modules.Servicing.Contracts;
using Credere.Modules.Servicing.Domain;
using Credere.Modules.Servicing.Infrastructure.Serialization;
using Microsoft.Extensions.Configuration;
using NodaTime;
using NodaTime.Text;

namespace Credere.Modules.Servicing.Application;

/// <summary>Host-configured products and calendars. A loan stores its product terms at disbursement.</summary>
internal sealed class ServicingOptions(IConfiguration configuration)
{
    internal ProductTerms? FindProduct(string name)
    {
        var product = FindSection("Products", name);
        if (product is null)
        {
            return null;
        }

        var dayCountName = Required(product, "DayCountConvention");
        if (!DayCountConventionJsonConverter.Conventions.TryGetValue(dayCountName, out var dayCount))
        {
            throw new InvalidOperationException($"Unknown day-count convention at {product.Path}:DayCountConvention.");
        }

        var calendar = Required(product, "Calendar");
        _ = GetCalendar(calendar);
        return new ProductTerms(
            dayCount,
            ReadEnum<PaymentFrequency>(Required(product, "Frequency"), product.Path),
            ReadEnum<RepaymentType>(Required(product, "Repayment"), product.Path),
            ReadThreshold(product.GetSection("PastDueThreshold"), 1),
            ReadThreshold(product.GetSection("DefaultThreshold"), 90),
            calendar);
    }

    internal IBusinessCalendar GetCalendar(string name)
    {
        var section = FindSection("Calendars", name)
            ?? throw new InvalidOperationException($"No Servicing business calendar named '{name}' is configured.");
        var weekdays = section.GetSection("NonBusinessWeekdays").GetChildren()
            .Select(day => ReadEnum<IsoDayOfWeek>(RequiredValue(day), day.Path))
            .ToHashSet();
        if (weekdays.Contains(IsoDayOfWeek.None) || weekdays.Count == 7)
        {
            throw new InvalidOperationException($"Invalid non-business weekdays at {section.Path}.");
        }

        var holidays = section.GetSection("Holidays").GetChildren().Select(ReadDate).ToHashSet();
        return new ConfiguredBusinessCalendar(weekdays, holidays);
    }

    private IConfigurationSection? FindSection(string collection, string name) =>
        configuration.GetSection($"Servicing:{collection}").GetChildren()
            .FirstOrDefault(section => string.Equals(section.Key, name, StringComparison.Ordinal));

    private static string Required(IConfigurationSection section, string key) =>
        RequiredValue(section.GetSection(key));

    private static string RequiredValue(IConfigurationSection section) =>
        section.Value is { } value && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException($"Missing configuration value at {section.Path}.");

    private static T ReadEnum<T>(string value, string path) where T : struct, Enum =>
        Enum.GetNames<T>().Contains(value, StringComparer.OrdinalIgnoreCase)
            ? Enum.Parse<T>(value, ignoreCase: true)
            : throw new InvalidOperationException($"Invalid {typeof(T).Name} at {path}.");

    private static int ReadThreshold(IConfigurationSection section, int defaultValue)
    {
        if (section.Value is not { } value)
        {
            return defaultValue;
        }

        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var threshold)
            ? threshold
            : throw new InvalidOperationException($"Expected an integer at {section.Path}.");
    }

    private static LocalDate ReadDate(IConfigurationSection section)
    {
        var parsed = LocalDatePattern.Iso.Parse(RequiredValue(section));
        return parsed.Success
            ? parsed.Value
            : throw new InvalidOperationException($"Expected an ISO date at {section.Path}.");
    }
}
