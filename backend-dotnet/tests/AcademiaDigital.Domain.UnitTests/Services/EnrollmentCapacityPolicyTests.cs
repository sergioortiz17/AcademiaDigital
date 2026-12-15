using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Services;
using Xunit;

namespace AcademiaDigital.Domain.UnitTests.Services;

public sealed class EnrollmentCapacityPolicyTests
{
    private readonly EnrollmentCapacityPolicy _policy = new();

    [Theory]
    [InlineData(EnrollmentCapacityPolicy.MorningShift)]
    [InlineData(EnrollmentCapacityPolicy.EveningShift)]
    public void EnsureValidShift_accepts_supported_values(string shift)
        => _policy.EnsureValidShift(shift);

    [Fact]
    public void EnsureValidShift_rejects_unknown_values()
    {
        var exception = Assert.Throws<ArgumentException>(() => _policy.EnsureValidShift("Morning"));

        Assert.Contains("Valores válidos: Mañana, Noche", exception.Message);
    }

    [Fact]
    public void EnsureValidShift_rejects_the_afternoon_shift_that_is_no_longer_offered()
    {
        var exception = Assert.Throws<ArgumentException>(() => _policy.EnsureValidShift(EnrollmentCapacityPolicy.AfternoonShift));

        Assert.Contains("ya no se ofrece", exception.Message);
    }

    [Fact]
    public void EnsureValidQuotas_rejects_afternoon_quotas()
        => Assert.Throws<ArgumentException>(() => _policy.EnsureValidQuotas(10, 5, 10));

    [Fact]
    public void EnsureVacancy_rejects_a_full_shift()
    {
        var period = Period(morning: 2, afternoon: 0, evening: 3);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            _policy.EnsureVacancy(period, (Morning: 0, Afternoon: 0, Evening: 3), "Noche"));

        Assert.Equal("No hay vacantes disponibles para el turno 'Noche'.", exception.Message);
    }

    [Fact]
    public void EnsureVacancy_accepts_capacity_remaining_in_selected_shift()
        => _policy.EnsureVacancy(
            Period(morning: 2, afternoon: 1, evening: 3),
            (Morning: 1, Afternoon: 1, Evening: 3),
            "Mañana");

    [Fact]
    public void EnsureQuotasCoverCurrentEnrollment_rejects_reducing_below_occupancy()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            _policy.EnsureQuotasCoverCurrentEnrollment(
                (Morning: 2, Afternoon: 0, Evening: 0),
                morning: 1,
                afternoon: 0,
                evening: 0));

        Assert.Equal("Los cupos de inscripción no pueden ser menores que la ocupación actual.", exception.Message);
    }

    [Fact]
    public void EnsureValidQuotas_rejects_negative_values()
        => Assert.Throws<ArgumentOutOfRangeException>(() => _policy.EnsureValidQuotas(1, 0, -1));

    private static EnrollmentPeriod Period(int morning, int afternoon, int evening)
        => new()
        {
            QuotasMorning = morning,
            QuotasAfternoon = afternoon,
            QuotasEvening = evening
        };
}
