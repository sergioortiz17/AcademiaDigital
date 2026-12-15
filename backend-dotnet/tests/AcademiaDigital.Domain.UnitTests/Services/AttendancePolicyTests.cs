using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Services;
using Xunit;

namespace AcademiaDigital.Domain.UnitTests.Services;

public sealed class AttendancePolicyTests
{
    private readonly AttendancePolicy policy = new();
    private static readonly DateTime Now = new(2027, 3, 10, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Class_hour_session_gets_a_48_hour_deadline()
    {
        var deadline = policy.EnsureCanCreateSession(
            Position(), new DateOnly(2027, 3, 10), new TimeOnly(18, 0), new TimeOnly(20, 0),
            AttendanceScope.ClassHour, 2, Now);

        Assert.Equal(new DateTime(2027, 3, 12, 20, 0, 0, DateTimeKind.Utc), deadline);
    }

    [Fact]
    public void Session_rejects_future_or_incompatible_dates()
    {
        Assert.Throws<ArgumentException>(() => policy.EnsureCanCreateSession(
            Position(), new DateOnly(2027, 3, 11), new TimeOnly(18, 0), new TimeOnly(20, 0),
            AttendanceScope.ClassHour, 2, Now));
        Assert.Throws<ArgumentException>(() => policy.EnsureCanCreateSession(
            Position(), new DateOnly(2026, 3, 10), new TimeOnly(18, 0), new TimeOnly(20, 0),
            AttendanceScope.ClassHour, 2, Now));
    }

    [Fact]
    public void Class_hour_requires_an_ordered_time_range()
        => Assert.Throws<ArgumentException>(() => policy.EnsureCanCreateSession(
            Position(), new DateOnly(2027, 3, 10), new TimeOnly(20, 0), new TimeOnly(18, 0),
            AttendanceScope.ClassHour, 2, Now));

    [Fact]
    public void Full_day_rejects_times_and_multiple_units()
    {
        Assert.Throws<ArgumentException>(() => policy.EnsureCanCreateSession(
            Position(), new DateOnly(2027, 3, 10), new TimeOnly(8, 0), null,
            AttendanceScope.FullDay, 1, Now));
        Assert.Throws<ArgumentException>(() => policy.EnsureCanCreateSession(
            Position(), new DateOnly(2027, 3, 10), null, null,
            AttendanceScope.FullDay, 2, Now));
    }

    [Fact]
    public void Expired_session_requires_an_administrative_reopening()
    {
        var session = Session();
        session.EditDeadlineUtc = Now.AddMinutes(-1);
        Assert.Throws<InvalidOperationException>(() => policy.EnsureEditable(session, Now));
        session.IsAdministrativelyReopened = true;
        policy.EnsureEditable(session, Now);
    }

    [Fact]
    public void Administration_edits_an_open_session_after_the_48_hour_window()
    {
        var session = Session();
        session.EditDeadlineUtc = Now.AddDays(-30);
        policy.EnsureEditable(session, Now, isAdministration: true);
        Assert.Throws<InvalidOperationException>(() => policy.EnsureEditable(session, Now));
    }

    [Fact]
    public void Closed_session_is_never_editable()
    {
        var session = Session();
        session.Status = AttendanceSessionStatus.Closed;
        session.IsAdministrativelyReopened = true;
        Assert.Throws<InvalidOperationException>(() => policy.EnsureEditable(session, Now));
    }

    [Fact]
    public void Administration_cannot_edit_a_closed_session_without_reopening_it()
    {
        var session = Session();
        session.Status = AttendanceSessionStatus.Closed;
        Assert.Throws<InvalidOperationException>(() => policy.EnsureEditable(session, Now, isAdministration: true));
    }

    [Fact]
    public void Bulk_load_cannot_set_justified_directly()
        => Assert.Throws<ArgumentException>(() =>
            policy.EnsureRecordStatusCanBeLoaded(AttendanceRecordStatus.Justified));

    [Fact]
    public void Justification_requires_an_absence_or_late_arrival_and_safe_evidence()
    {
        var absent = new AttendanceRecord { Status = AttendanceRecordStatus.Absent };
        policy.EnsureCanJustify(absent, "Medical", "Valid certificate", "storage://attendance/evidence.pdf");
        absent.Status = AttendanceRecordStatus.Present;
        Assert.Throws<InvalidOperationException>(() =>
            policy.EnsureCanJustify(absent, "Medical", "Valid certificate", null));
        absent.Status = AttendanceRecordStatus.Absent;
        Assert.Throws<ArgumentException>(() =>
            policy.EnsureCanJustify(absent, "Medical", "Valid certificate", "file:///tmp/private.pdf"));
    }

    private static readonly DateOnly Day = new(2026, 9, 1);
    private static readonly (DateOnly, int)[] NoRules = [];

    [Fact]
    public void Calculation_counts_present_and_late_and_excludes_justified()
    {
        var result = policy.Calculate(new[]
        {
            (AttendanceRecordStatus.Present, 2, Day),
            (AttendanceRecordStatus.Late, 1, Day),
            (AttendanceRecordStatus.Absent, 2, Day),
            (AttendanceRecordStatus.Justified, 4, Day)
        }, NoRules, 75m);

        // Una sola tardanza no completa el grupo de 2 (regla por defecto): no resta.
        Assert.Equal(3m, result.EarnedUnits);
        Assert.Equal(5m, result.PossibleUnits);
        Assert.Equal(60m, result.Percentage);
        Assert.True(result.IsAtRisk);
    }

    [Theory]
    [InlineData(2, 5, 8)]  // 5 tardanzas con regla 2: 2 grupos completos, 10 - 2 = 8
    [InlineData(3, 5, 9)]  // 5 tardanzas con regla 3: 1 grupo completo, 10 - 1 = 9
    [InlineData(3, 6, 8)]  // 6 tardanzas con regla 3: 2 grupos completos
    public void Each_complete_group_of_lates_counts_as_one_absence(int latesPerAbsence, int lates, int earned)
    {
        var records = Enumerable.Range(0, 10)
            .Select(i => (i < lates ? AttendanceRecordStatus.Late : AttendanceRecordStatus.Present, 1, Day.AddDays(i)));

        var result = policy.Calculate(records, [(new DateOnly(2026, 1, 1), latesPerAbsence)], 75m);

        Assert.Equal((decimal)earned, result.EarnedUnits);
        Assert.Equal(10m, result.PossibleUnits);
    }

    [Fact]
    public void A_rule_change_only_applies_from_its_date()
    {
        // Regla 3 hasta el 10/09, regla 2 desde el 10/09. 2 tardanzas antes (no completan 3) y
        // 2 después (completan 2): resta 1 sola clase.
        var records = new[]
        {
            (AttendanceRecordStatus.Late, 1, new DateOnly(2026, 9, 1)),
            (AttendanceRecordStatus.Late, 1, new DateOnly(2026, 9, 8)),
            (AttendanceRecordStatus.Late, 1, new DateOnly(2026, 9, 15)),
            (AttendanceRecordStatus.Late, 1, new DateOnly(2026, 9, 22))
        };

        var result = policy.Calculate(records,
            [(new DateOnly(2026, 3, 1), 3), (new DateOnly(2026, 9, 10), 2)], null);

        Assert.Equal(3m, result.EarnedUnits);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void Only_two_or_three_lates_per_absence_are_allowed(int value)
        => Assert.Throws<ArgumentException>(() => AttendancePolicy.EnsureValidLatesPerAbsence(value));

    [Fact]
    public void Calculation_without_denominator_has_no_percentage_or_risk()
    {
        var result = policy.Calculate(new[] { (AttendanceRecordStatus.Justified, 2, Day) }, NoRules, 75m);
        Assert.Null(result.Percentage);
        Assert.False(result.IsAtRisk);
    }

    private static CourseSection Position() => new()
    {
        Id = 5,
        IsActive = true,
        DivisionId = 3,
        AcademicYear = 2027
    };

    private static AttendanceSession Session() => new()
    {
        Status = AttendanceSessionStatus.Open,
        EditDeadlineUtc = Now.AddHours(1)
    };
}
