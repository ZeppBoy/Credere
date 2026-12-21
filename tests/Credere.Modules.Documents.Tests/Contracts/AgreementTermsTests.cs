using Credere.Core.ValueObjects;
using Credere.Modules.Documents.Application.Commands.GenerateLoanAgreement;
using FluentAssertions;
using Xunit;

namespace Credere.Modules.Documents.Tests.Contracts;

public sealed class AgreementTermsTests
{
    [Fact]
    public void Equals_IndependentFeeLists_IgnoresOrderButPreservesEveryCharge()
    {
        // Reuse the Level30E360_24m terms and the drawdown charge from AprcCalculatorTests.ExactMidpoint.
        var drawdown = new ContractFee(nameof(ContractFee), null, Money.Create(50m, "EUR").Value);
        var scheduled = drawdown with { PaymentIndex = 1 };
        var terms = new AgreementTerms(
            Money.Create(10_000m, "EUR").Value, Percentage.Create(5m).Value, LoanTerm.FromMonths(24),
            [drawdown, scheduled, scheduled]);
        var copy = terms with { Fees = [drawdown with { }, scheduled, scheduled] };
        var reordered = terms with { Fees = [scheduled, scheduled, drawdown] };

        copy.Should().Be(terms);
        reordered.Should().Be(terms);
        reordered.GetHashCode().Should().Be(terms.GetHashCode());
        (terms with { Fees = [drawdown, scheduled] }).Should().NotBe(terms);
        (terms with { Fees = [drawdown, drawdown, scheduled] }).Should().NotBe(terms);
        (terms with { Fees = [drawdown with { Amount = Money.Zero("EUR") }, scheduled, scheduled] })
            .Should().NotBe(terms);
        (terms with { Fees = [drawdown with { Amount = Money.Create(50m, "USD").Value }, scheduled, scheduled] })
            .Should().NotBe(terms);
        (terms with { Fees = [drawdown with { Code = "OTHER" }, scheduled, scheduled] }).Should().NotBe(terms);
        (terms with { NominalRate = Percentage.Zero }).Should().NotBe(terms);
        (terms with { Principal = Money.Zero("EUR") }).Should().NotBe(terms);
        (terms with { Term = LoanTerm.FromMonths(12) }).Should().NotBe(terms);
    }

    [Fact]
    public void Fees_ChangingSourceAfterConstructionOrCopy_PreservesBothSnapshots()
    {
        // Principal, rate and term from the Servicing Level30E360_24m fixture.
        var fee = new ContractFee(nameof(ContractFee), null, Money.Zero("EUR"));
        var charges = new List<ContractFee> { fee, fee };
        var terms = new AgreementTerms(
            Money.Create(10_000m, "EUR").Value, Percentage.Create(5m).Value, LoanTerm.FromMonths(24), charges);
        charges.RemoveAt(0);
        var amended = terms with { Fees = charges };
        charges.Clear();

        terms.Fees.Should().Equal(fee, fee);
        amended.Fees.Should().Equal(fee);
        terms.Fees.Should().NotBeOfType<ContractFee[]>();
    }
}
