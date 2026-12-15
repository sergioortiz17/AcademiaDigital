using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Services;
using Xunit;

namespace AcademiaDigital.Domain.UnitTests.Services;

public sealed class CourseSchedulePolicyTests
{
    private static readonly CourseSection Section = new() { Id = 5, AcademicYear = 2027, IsActive = true };
    private static readonly DateOnly From = new(2027, 3, 8);
    private static readonly DateOnly To = new(2027, 7, 9);

    private static CourseSectionScheduleBlock Block(DayOfWeek day, int start, int end, int units = 1)
        => new() { DayOfWeek = day, StartTime = new TimeOnly(start, 0), EndTime = new TimeOnly(end, 0), Units = units };

    [Fact]
    public void Accepts_several_days_and_consecutive_blocks_on_the_same_day()
        => CourseSchedulePolicy.EnsureValid(Section, From, To,
            [Block(DayOfWeek.Monday, 18, 20), Block(DayOfWeek.Monday, 20, 22), Block(DayOfWeek.Wednesday, 18, 20)]);

    [Fact]
    public void Rejects_overlapping_blocks_on_the_same_day()
        => Assert.Throws<ArgumentException>(() => CourseSchedulePolicy.EnsureValid(Section, From, To,
            [Block(DayOfWeek.Monday, 19, 21), Block(DayOfWeek.Monday, 18, 20)]));

    [Fact]
    public void Rejects_invalid_ranges_times_units_and_empty_schedules()
    {
        CourseSectionScheduleBlock[] ok = [Block(DayOfWeek.Monday, 18, 20)];
        Assert.Throws<ArgumentException>(() => CourseSchedulePolicy.EnsureValid(Section, To, From, ok));
        Assert.Throws<ArgumentException>(() => CourseSchedulePolicy.EnsureValid(Section, From, new DateOnly(2028, 2, 1), ok));
        Assert.Throws<ArgumentException>(() => CourseSchedulePolicy.EnsureValid(Section, From, To, []));
        Assert.Throws<ArgumentException>(() => CourseSchedulePolicy.EnsureValid(Section, From, To, [Block(DayOfWeek.Monday, 20, 20)]));
        Assert.Throws<ArgumentException>(() => CourseSchedulePolicy.EnsureValid(Section, From, To, [Block(DayOfWeek.Monday, 18, 20, 13)]));
        Assert.Throws<ArgumentException>(() => CourseSchedulePolicy.EnsureValid(Section, From, To, [Block((DayOfWeek)9, 18, 20)]));
    }

    [Fact]
    public void Rejects_an_inactive_section()
        => Assert.Throws<InvalidOperationException>(() => CourseSchedulePolicy.EnsureValid(
            new CourseSection { AcademicYear = 2027, IsActive = false }, From, To, [Block(DayOfWeek.Monday, 18, 20)]));
}
