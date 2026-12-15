using AcademiaDigital.Application.Dtos;
using AcademiaDigital.Application.UseCases.StudyPlanCourses;
using AcademiaDigital.Application.UseCases.StudyPlanDiff;
using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Interfaces.Repositories;
using NSubstitute;
using Xunit;

namespace AcademiaDigital.Application.UnitTests.UseCases.StudyPlans;

/// <summary>La marca de materia anual tiene que sobrevivir a la edición del plan y verse en la comparación.</summary>
public sealed class StudyPlanAnnualCourseTests
{
    private static StudyPlanCourse Course(bool isAnnual, int semester = 1) => new()
    {
        Id = 10,
        StudyPlanId = 5,
        CourseId = 3,
        YearNumber = 1,
        Semester = semester,
        IsAnnual = isAnnual
    };

    private static UpdateStudyPlanCourseCommand Update(int semester, bool? isAnnual) =>
        new(5, 10, new AddCourseToStudyPlanRequest { CourseId = 3, YearNumber = 1, Semester = semester, IsAnnual = isAnnual });

    [Fact]
    public async Task Update_WithoutIsAnnual_KeepsAnnualCourseAnnual()
    {
        var course = Course(isAnnual: true);
        var repository = Substitute.For<IStudyPlanCourseRepository>();
        repository.GetByIdAsync(10, Arg.Any<CancellationToken>()).Returns(course);

        await new UpdateStudyPlanCourseCommandHandler(repository).Handle(Update(semester: 2, isAnnual: null));

        Assert.True(course.IsAnnual);
        Assert.Equal(1, course.Semester);
    }

    [Fact]
    public async Task Update_MarkingAsAnnual_MovesItToFirstSemester()
    {
        var course = Course(isAnnual: false, semester: 2);
        var repository = Substitute.For<IStudyPlanCourseRepository>();
        repository.GetByIdAsync(10, Arg.Any<CancellationToken>()).Returns(course);

        await new UpdateStudyPlanCourseCommandHandler(repository).Handle(Update(semester: 2, isAnnual: true));

        Assert.True(course.IsAnnual);
        Assert.Equal(1, course.Semester);
    }

    [Fact]
    public async Task Update_UnmarkingAnnual_UsesRequestedSemester()
    {
        var course = Course(isAnnual: true);
        var repository = Substitute.For<IStudyPlanCourseRepository>();
        repository.GetByIdAsync(10, Arg.Any<CancellationToken>()).Returns(course);

        await new UpdateStudyPlanCourseCommandHandler(repository).Handle(Update(semester: 2, isAnnual: false));

        Assert.False(course.IsAnnual);
        Assert.Equal(2, course.Semester);
    }

    [Fact]
    public void Diff_ReportsAnnualChange()
    {
        PlanCourseSnapshot Snapshot(bool isAnnual) =>
            new("SYO", "Sistemas y organizaciones", 1, 1, null, null, true, [], isAnnual);

        var diff = StudyPlanDiffCalculator.Compute([Snapshot(false)], [Snapshot(true)]);

        var change = Assert.Single(Assert.Single(diff.ModifiedCourses).FieldChanges);
        Assert.Equal("is_annual", change.Field);
        Assert.Equal("False", change.OldValue);
        Assert.Equal("True", change.NewValue);
    }

    [Fact]
    public void Diff_AddedCourseCarriesAnnualFlag()
    {
        var diff = StudyPlanDiffCalculator.Compute(
            [],
            [new PlanCourseSnapshot("SYO", "Sistemas y organizaciones", 1, 1, null, null, true, [], IsAnnual: true)]);

        Assert.True(Assert.Single(diff.AddedCourses).IsAnnual);
    }
}
