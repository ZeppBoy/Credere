using Credere.Core.Schedules;
using NodaTime;
using Xunit;

namespace Credere.Modules.Origination.Tests.Domain.Disclosure;

/// <summary>
/// Fee-free interest-only bullet cases. Amounts are EUR, rates are percent units.
/// Each name identifies the input terms and complete dated payment rows in the reviewed M1
/// Credere.Core.Tests/Schedules/BulletScheduleGeneratorInterestOnlyVectorTests.cs fixture.
/// These dates are explicit test inputs, never defaults for a product.
/// </summary>
/// <remarks>
/// All rows use Directive (EU) 2023/2225, Article 3(5)–(6), OJ L 30.10.2023 p. 21,
/// for total payable (principal once plus the sum of the posted interest amounts).
/// Article 21(1)(g), p. 35, fixes the figures and assumptions at conclusion.
/// For each row, solve Article 30(1) and Annex III, Part I, basic equation and remarks (b)–(d),
/// p. 62, using the named fixture's dated total payments and one drawdown of the full principal.
/// The expected APRC uses the two-place half-up rule in docs/domain/aprc.md, Rounding.
/// Independent decimal bisection on the fixture cash flows supplied these values without running Core.
/// See https://eur-lex.europa.eu/eli/dir/2023/2225/oj/eng.
/// </remarks>
public sealed record AcceptanceDisclosureVector(
    string Name,
    decimal Principal,
    decimal NominalPercent,
    int Months,
    string DayCountConvention,
    PaymentFrequency Frequency,
    LocalDate AssumedDisbursementDate,
    LocalDate AssumedFirstPaymentDate,
    decimal TotalPayable,
    decimal DisclosedPercent)
{
    public static TheoryData<AcceptanceDisclosureVector> Cases => new()
    {
        // Article 3(6), Annex III I(b)–(d). All 24 interest postings are 41.67, including the final one.
        new AcceptanceDisclosureVector("Level30E360_24m", 10_000m, 5m, 24, "30E/360", PaymentFrequency.Monthly,
            new LocalDate(2026, 1, 15), new LocalDate(2026, 2, 15), 11_000.08m, 5.12m),

        // Article 3(6), Annex III I(b)–(d). Leap February affects interest, while APRC uses whole months.
        new AcceptanceDisclosureVector("Act365Fixed_leapYear_12m", 10_000m, 6m, 12, "ACT/365 Fixed", PaymentFrequency.Monthly,
            new LocalDate(2027, 12, 10), new LocalDate(2028, 1, 10), 10_601.67m, 6.19m),

        // Article 3(6), Annex III I(b)–(d). Eight unequal interest payments at quarter-year intervals.
        new AcceptanceDisclosureVector("QuarterlyActActIsda_24m", 30_000m, 6.25m, 24, "ACT/ACT (ISDA)", PaymentFrequency.Quarterly,
            new LocalDate(2027, 12, 15), new LocalDate(2028, 3, 15), 33_750.00m, 6.40m),

        // Article 3(6), Annex III I(b)–(d). Month ends count as equal months under the D4 rule in aprc.md.
        new AcceptanceDisclosureVector("Thirty360Isda_monthEnd_12m", 20_000m, 7m, 12, "30/360 ISDA", PaymentFrequency.Monthly,
            new LocalDate(2025, 12, 31), new LocalDate(2026, 1, 31), 21_403.92m, 7.25m),

        // Article 3(6), Annex III I(b)–(d). Each payment k has exponent k/12 + 22/365 (1 February anchor).
        new AcceptanceDisclosureVector("Level30E360_brokenFirstPeriod_12m", 8_000m, 8m, 12, "30E/360", PaymentFrequency.Monthly,
            new LocalDate(2026, 1, 10), new LocalDate(2026, 3, 1), 8_677.30m, 8.28m),

        // Article 3(6), Annex III I(b)–(d). The only payment contains both principal and interest.
        new AcceptanceDisclosureVector("SinglePayment_quarterly", 7_500m, 3m, 3, "ACT/360", PaymentFrequency.Quarterly,
            new LocalDate(2026, 1, 15), new LocalDate(2026, 4, 15), 7_556.25m, 3.03m),

        // Article 3(6), Annex III I(b)–(d). Four zero payments followed by the principal alone.
        new AcceptanceDisclosureVector("TinyPrincipal_zeroRate_5m", 1m, 0m, 5, "30E/360", PaymentFrequency.Monthly,
            new LocalDate(2026, 1, 15), new LocalDate(2026, 2, 15), 1.00m, 0.00m),
    };
}
