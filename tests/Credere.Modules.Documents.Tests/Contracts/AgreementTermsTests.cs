using Credere.Core.ValueObjects;
using Credere.Modules.Documents.Application.Commands.GenerateLoanAgreement;
using FluentAssertions;
using Xunit;

namespace Credere.Modules.Documents.Tests.Contracts;

public sealed class AgreementTermsTests
{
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
