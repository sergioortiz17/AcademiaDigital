using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Services;
using Xunit;

namespace AcademiaDigital.Domain.UnitTests.Services;

/// <summary>Fechas de instancias coherentes con la cursada y recuperatorios solo para quien corresponde.</summary>
public sealed class GradebookDatesAndRecoveryTests
{
    private static Gradebook Book(params (string Name, bool Recovery, DateOnly? Date)[] items)
    {
        var book = new Gradebook();
        var order = 1;
        foreach (var (name, recovery, date) in items)
            book.Evaluations.Add(new GradebookEvaluation { Name = name, IsRecovery = recovery, EvaluationDate = date, DisplayOrder = order++ });
        return book;
    }

    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    [Fact]
    public void Dates_inside_cycle_and_in_order_are_accepted()
    {
        var book = Book(("1.ª instancia", false, D(2026, 4, 10)), ("2.ª instancia", false, D(2026, 6, 10)),
            ("Recuperación 1", true, D(2026, 6, 20)), ("IEFI", false, D(2026, 7, 1)));
        GradebookPolicy.EnsureEvaluationDatesConsistent(book, 2026);
    }

    [Fact]
    public void Undated_instances_are_not_checked()
        => GradebookPolicy.EnsureEvaluationDatesConsistent(Book(("1.ª instancia", false, null)), 2026);

    [Fact]
    public void Testing_case_with_2016_2021_2030_and_early_iefi_is_rejected_with_each_problem()
    {
        var book = Book(("1.ª instancia", false, D(2021, 2, 19)), ("2.ª instancia", false, D(2026, 11, 13)),
            ("3.ª instancia", false, D(2030, 10, 23)), ("Recuperación 1", true, D(2016, 1, 11)),
            ("Recuperación 2", true, D(2026, 11, 29)), ("IEFI", false, D(2025, 6, 25)));
        var ex = Assert.Throws<InvalidOperationException>(() => GradebookPolicy.EnsureEvaluationDatesConsistent(book, 2026));
        Assert.Contains("«1.ª instancia» (19/02/2021) está fuera del ciclo 2026", ex.Message);
        Assert.Contains("«3.ª instancia» (23/10/2030)", ex.Message);
        Assert.Contains("«Recuperación 1» (11/01/2016)", ex.Message);
        Assert.Contains("«IEFI» (25/06/2025) es la instancia final", ex.Message);
    }

    [Fact]
    public void Final_exams_until_march_of_next_year_are_inside_the_cycle()
        => GradebookPolicy.EnsureEvaluationDatesConsistent(Book(("1.ª instancia", false, D(2026, 5, 1)), ("IEFI", false, D(2027, 3, 31))), 2026);

    [Theory]
    [InlineData(1, true)]   // aprobó las tres: ningún recuperatorio
    public void Recovery_is_not_allowed_when_all_regular_instances_are_passed(int position, bool _)
    {
        var grades = new[] { (true, false, 10m, 10m), (true, false, 7m, 10m), (true, false, 8m, 10m) };
        Assert.False(GradebookPolicy.IsRecoveryAllowed(position, grades));
    }

    [Fact]
    public void Each_recovery_needs_one_more_failed_or_absent_instance()
    {
        var oneFailed = new[] { (true, false, 2m, 10m), (true, false, 8m, 10m), (true, false, 7m, 10m) };
        Assert.True(GradebookPolicy.IsRecoveryAllowed(1, oneFailed));
        Assert.False(GradebookPolicy.IsRecoveryAllowed(2, oneFailed));
        var failedAndAbsent = new[] { (true, false, 4m, 10m), (true, true, 0m, 10m), (true, false, 9m, 10m) };
        Assert.True(GradebookPolicy.IsRecoveryAllowed(2, failedAndAbsent));
    }

    [Fact]
    public void Equal_weights_always_sum_exactly_100()
    {
        var book = Book(("1", false, null), ("2", false, null), ("3", false, null), ("R", true, null));
        GradebookPolicy.DistributeEqualWeights(book.Evaluations);
        Assert.Equal(100m, book.Evaluations.Where(e => !e.IsRecovery).Sum(e => e.WeightPercentage));
        Assert.Equal(0m, book.Evaluations.Single(e => e.IsRecovery).WeightPercentage);
    }

    [Fact]
    public void Institution_today_uses_argentina_time_not_utc()
    {
        Assert.Equal(new DateOnly(2027, 6, 1), GradebookPolicy.InstitutionToday(new DateTimeOffset(2027, 6, 2, 1, 0, 0, TimeSpan.Zero)));
        Assert.Equal(new DateOnly(2027, 6, 2), GradebookPolicy.InstitutionToday(new DateTimeOffset(2027, 6, 2, 3, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void A_new_or_changed_date_cannot_be_before_today()
    {
        var today = new DateOnly(2027, 6, 1);
        Assert.Throws<ArgumentException>(() => GradebookPolicy.EnsureDateNotInPast("Recuperatorio", null, new DateOnly(2027, 5, 31), today));
        Assert.Throws<ArgumentException>(() => GradebookPolicy.EnsureDateNotInPast("Parcial", new DateOnly(2027, 5, 1), new DateOnly(2027, 5, 2), today));
        GradebookPolicy.EnsureDateNotInPast("Parcial", new DateOnly(2027, 5, 1), new DateOnly(2027, 5, 1), today);
        GradebookPolicy.EnsureDateNotInPast("Parcial", null, today, today);
        GradebookPolicy.EnsureDateNotInPast("Parcial", null, null, today);
    }
}
