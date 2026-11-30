using Credere.Core.Results;
using NodaTime;

namespace Credere.Modules.Servicing.Application;

internal static class BusinessDates
{
    internal static ValidationError? Validate(LocalDate date, string field)
    {
        if (date.Calendar != CalendarSystem.Iso)
        {
            return new ValidationError(field, "must use the ISO calendar");
        }

        return date.Year < 1 ? new ValidationError(field, "must be in year 1 or later") : null;
    }
}
