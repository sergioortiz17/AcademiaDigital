using AcademiaDigital.Application.UseCases.Attendance;
using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Exceptions;
using AcademiaDigital.Domain.Interfaces.Repositories;
using NSubstitute;
using Xunit;

namespace AcademiaDigital.Application.UnitTests.UseCases.Attendance;

public sealed class CourseScheduleHandlersTests
{
    // 10/03/2027 01:00 UTC = 09/03/2027 en Argentina.
    private static readonly DateTimeOffset Now = new(2027, 3, 10, 1, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2027, 3, 9);
    private readonly IAttendanceRepository _repository = Substitute.For<IAttendanceRepository>();
    private readonly ICourseSectionRepository _sections = Substitute.For<ICourseSectionRepository>();

    public CourseScheduleHandlersTests()
        => _sections.FindByIdAsync(5, Arg.Any<CancellationToken>())
            .Returns(new CourseSection { Id = 5, AcademicYear = 2027, IsActive = true });

    private static SetCourseScheduleCommand Command(bool isAdmin) => new(
        5, new DateOnly(2027, 3, 8), new DateOnly(2027, 7, 9),
        [new ScheduleBlockDto(3, new TimeOnly(18, 0), new TimeOnly(19, 20), 2),
         new ScheduleBlockDto(1, new TimeOnly(18, 0), new TimeOnly(19, 20), 2)],
        45, isAdmin);

    private SetCourseScheduleCommandHandler Handler() => new(_sections, _repository, new FixedTimeProvider(Now));

    [Fact]
    public async Task The_current_teacher_sets_the_schedule_ordered_from_monday()
    {
        _repository.CanTeacherManagePositionAsync(45, 5, Today, Arg.Any<CancellationToken>()).Returns(true);

        var result = await Handler().Handle(Command(isAdmin: false), TestContext.Current.CancellationToken);

        Assert.Equal([1, 3], result.Blocks.Select(block => block.DayOfWeek));
        await _repository.Received(1).SaveScheduleAsync(
            Arg.Is<CourseSectionSchedule>(schedule => schedule.CourseSectionId == 5 && schedule.Blocks.Count == 2
                && schedule.UpdatedByUserId == 45),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Another_teacher_cannot_change_or_delete_it()
    {
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            Handler().Handle(Command(isAdmin: false), TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            new DeleteCourseScheduleCommandHandler(_repository, new FixedTimeProvider(Now))
                .Handle(new DeleteCourseScheduleCommand(5, 45, false), TestContext.Current.CancellationToken));
        await _repository.DidNotReceive().SaveScheduleAsync(Arg.Any<CourseSectionSchedule>(), Arg.Any<CancellationToken>());
        await _repository.DidNotReceive().DeleteScheduleAsync(Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_section_without_schedule_returns_an_empty_one()
    {
        var result = await new GetCourseScheduleQueryHandler(_repository)
            .Handle(new GetCourseScheduleQuery(5, 1, true), TestContext.Current.CancellationToken);

        Assert.Null(result.StartsOn);
        Assert.Empty(result.Blocks);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
