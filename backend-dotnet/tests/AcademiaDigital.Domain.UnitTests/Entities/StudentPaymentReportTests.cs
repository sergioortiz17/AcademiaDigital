using AcademiaDigital.Domain.Entities;
using Xunit;

namespace AcademiaDigital.Domain.UnitTests.Entities;

public sealed class StudentPaymentReportTests
{
    private static readonly DateTime Now = new(2026, 12, 15, 15, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = new(2026, 12, 15);

    private static StudentPaymentReport Report(decimal amount = 1500m, PaymentConceptType concept = PaymentConceptType.Cooperadora,
        string? detail = null, DateOnly? paidOn = null)
        => StudentPaymentReport.Create(7, concept, detail, amount, paidOn ?? Today, Today, Now);

    [Fact]
    public void Create_keeps_the_data_and_starts_unverified_without_receipt()
    {
        var report = Report(detail: "  cuota de diciembre ");
        Assert.Equal(1500m, report.Amount);
        Assert.Equal("cuota de diciembre", report.Detail);
        Assert.Equal(PaymentChannel.Transfer, report.Channel);
        Assert.False(report.IsVerified);
        Assert.False(report.HasReceipt);
        Assert.False(report.RecordedByTreasury);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    [InlineData(10.555)]
    public void Create_rejects_invalid_amounts(decimal amount)
        => Assert.Throws<ArgumentException>(() => Report(amount));

    [Fact]
    public void Create_rejects_future_dates_and_dates_older_than_a_year()
    {
        Assert.Throws<ArgumentException>(() => Report(paidOn: Today.AddDays(1)));
        Assert.Throws<ArgumentException>(() => Report(paidOn: Today.AddYears(-1).AddDays(-1)));
    }

    [Fact]
    public void Other_concept_requires_a_detail()
    {
        Assert.Throws<ArgumentException>(() => Report(concept: PaymentConceptType.Other, detail: " "));
        Assert.Equal("Fotocopias", Report(concept: PaymentConceptType.Other, detail: "Fotocopias").Detail);
    }

    [Fact]
    public void Verified_report_cannot_change_its_receipt_and_verification_can_be_undone()
    {
        var report = Report();
        report.AttachReceipt("payment-reports/7/a.pdf", "application/pdf", "a.pdf", Now);
        report.SetVerified(true, 3, Now);
        Assert.True(report.IsVerified);
        Assert.Equal(3, report.VerifiedByUserId);
        Assert.Throws<InvalidOperationException>(() => report.AttachReceipt("k", "application/pdf", "b.pdf", Now));

        report.SetVerified(false, 3, Now);
        Assert.False(report.IsVerified);
        Assert.Null(report.VerifiedByUserId);
    }

    [Fact]
    public void Treasury_record_is_born_verified_by_whoever_recorded_it()
    {
        var report = StudentPaymentReport.RecordByTreasury(
            7, PaymentConceptType.Cooperadora, null, 2000m, Today, PaymentChannel.Cash, 3, Today, Now);
        Assert.True(report.RecordedByTreasury);
        Assert.True(report.IsVerified);
        Assert.Equal(3, report.VerifiedByUserId);
        Assert.Equal(PaymentChannel.Cash, report.Channel);
    }
}

public sealed class InstitutionPaymentAccountTests
{
    private static readonly DateTime Now = new(2026, 12, 15, 15, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Requires_alias_or_cbu_and_cleans_the_cbu()
    {
        Assert.Throws<ArgumentException>(() => InstitutionPaymentAccount.Create("Cooperadora", "ITSC", null, null, null, null, Now));
        var account = InstitutionPaymentAccount.Create("Cooperadora", "ITSC", "Banco", null, "00000031 00090000001234", null, Now);
        Assert.Equal(22, account.Cbu!.Length);
        Assert.True(account.IsActive);
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("12345678901234567890AB")]
    public void Rejects_a_cbu_that_is_not_22_digits(string cbu)
        => Assert.Throws<ArgumentException>(() => InstitutionPaymentAccount.Create("Aranceles", "ITSC", null, null, cbu, null, Now));

    [Theory]
    [InlineData("abc")]
    [InlineData("alias con espacios")]
    public void Rejects_invalid_aliases(string alias)
        => Assert.Throws<ArgumentException>(() => InstitutionPaymentAccount.Create("Aranceles", "ITSC", null, alias, null, null, Now));

    [Fact]
    public void Update_can_deactivate_the_account()
    {
        var account = InstitutionPaymentAccount.Create("Cooperadora", "ITSC", null, "itsc.cooperadora", null, null, Now);
        account.Update("Cooperadora", "ITSC", null, "itsc.cooperadora", null, null, false, Now);
        Assert.False(account.IsActive);
    }
}
