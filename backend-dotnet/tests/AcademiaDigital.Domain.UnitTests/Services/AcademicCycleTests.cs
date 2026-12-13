using AcademiaDigital.Domain.Services;
using Xunit;

namespace AcademiaDigital.Domain.UnitTests.Services;

public sealed class AcademicCycleTests
{
    [Theory]
    [InlineData(2015, false)]
    [InlineData(2025, false)]
    [InlineData(2026, true)]
    [InlineData(2027, true)]
    [InlineData(2028, false)]
    public void Only_current_and_next_year_are_allowed_after_march(int year, bool allowed)
    {
        var today = new DateOnly(2026, 12, 12);
        if (allowed) AcademicCycle.EnsureYearAllowed(year, today);
        else Assert.Throws<ArgumentException>(() => AcademicCycle.EnsureYearAllowed(year, today));
    }

    [Fact]
    public void Previous_year_is_still_allowed_until_march_31()
    {
        AcademicCycle.EnsureYearAllowed(2025, new DateOnly(2026, 3, 31));
        Assert.Throws<ArgumentException>(() => AcademicCycle.EnsureYearAllowed(2025, new DateOnly(2026, 4, 1)));
    }

    [Fact]
    public void Cycle_closes_on_march_31_of_next_year()
    {
        AcademicCycle.EnsureOpen(2026, new DateOnly(2027, 3, 31));
        var error = Assert.Throws<InvalidOperationException>(() => AcademicCycle.EnsureOpen(2015, new DateOnly(2026, 12, 12)));
        Assert.Contains("31/03/2016", error.Message);
    }
}
