using AcademiaDigital.Application.UseCases.Attendance;
using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Exceptions;
using AcademiaDigital.Domain.Interfaces.Repositories;
using NSubstitute;
using Xunit;

namespace AcademiaDigital.Application.UnitTests.UseCases.Attendance;

public sealed class LatenessRuleHandlersTests
{
    // 10/03/2027 01:00 UTC = 09/03/2027 22:00 en Argentina: "hoy" para el instituto es el 9.
    private static readonly DateTimeOffset Now = new(2027, 3, 10, 1, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2027, 3, 9);

    [Fact]
    public async Task Without_a_configured_rule_the_default_of_two_applies()
    {
        var repository = Substitute.For<IAttendanceRepository>();
        repository.GetPositionTeacherIdAsync(5, Arg.Any<CancellationToken>()).Returns(13L);
        repository.GetLatenessRulesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<TeacherLatenessRule>());
        var handler = new GetPositionLatenessRuleQueryHandler(repository, new FixedTimeProvider(Now));

        var result = await handler.Handle(new GetPositionLatenessRuleQuery(5, 1, IsAdmin: true), TestContext.Current.CancellationToken);

        Assert.Equal(2, result.LatesPerAbsence);
        Assert.True(result.IsDefault);
        Assert.Equal(13L, result.TeacherId);
    }

    [Fact]
    public async Task The_teacher_of_the_position_sets_the_rule_from_today()
    {
        var repository = Substitute.For<IAttendanceRepository>();
        repository.GetTeacherAssignmentStartAsync(45, 5, Arg.Any<CancellationToken>()).Returns(new DateOnly(2027, 3, 1));
        repository.GetPositionTeacherIdAsync(5, Arg.Any<CancellationToken>()).Returns(13L);
        repository.GetLatenessRulesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([new TeacherLatenessRule { TeacherId = 13, LatesPerAbsence = 3, EffectiveFrom = Today }]);
        var handler = new SetPositionLatenessRuleCommandHandler(repository, new FixedTimeProvider(Now));

        var result = await handler.Handle(new SetPositionLatenessRuleCommand(5, 3, 45, IsAdmin: false), TestContext.Current.CancellationToken);

        await repository.Received(1).SaveLatenessRuleAsync(
            Arg.Is<TeacherLatenessRule>(rule => rule.TeacherId == 13 && rule.LatesPerAbsence == 3
                && rule.EffectiveFrom == Today && rule.CreatedByUserId == 45),
            Arg.Any<CancellationToken>());
        Assert.Equal(3, result.LatesPerAbsence);
        Assert.False(result.IsDefault);
    }

    [Fact]
    public async Task A_teacher_without_the_position_cannot_change_the_rule()
    {
        var repository = Substitute.For<IAttendanceRepository>();
        repository.GetTeacherAssignmentStartAsync(46, 5, Arg.Any<CancellationToken>()).Returns((DateOnly?)null);
        var handler = new SetPositionLatenessRuleCommandHandler(repository, new FixedTimeProvider(Now));

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            handler.Handle(new SetPositionLatenessRuleCommand(5, 3, 46, IsAdmin: false), TestContext.Current.CancellationToken));
        await repository.DidNotReceive().SaveLatenessRuleAsync(Arg.Any<TeacherLatenessRule>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Only_two_or_three_are_accepted()
    {
        var repository = Substitute.For<IAttendanceRepository>();
        var handler = new SetPositionLatenessRuleCommandHandler(repository, new FixedTimeProvider(Now));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            handler.Handle(new SetPositionLatenessRuleCommand(5, 4, 1, IsAdmin: true), TestContext.Current.CancellationToken));
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
