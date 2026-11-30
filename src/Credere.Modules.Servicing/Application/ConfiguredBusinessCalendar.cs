using Credere.Modules.Servicing.Domain;
using NodaTime;

namespace Credere.Modules.Servicing.Application;

internal sealed class ConfiguredBusinessCalendar(
    IReadOnlySet<IsoDayOfWeek> nonBusinessWeekdays, IReadOnlySet<LocalDate> holidays) : IBusinessCalendar
{
    public bool IsBusinessDay(LocalDate date) =>
        !nonBusinessWeekdays.Contains(date.DayOfWeek) && !holidays.Contains(date);
}
