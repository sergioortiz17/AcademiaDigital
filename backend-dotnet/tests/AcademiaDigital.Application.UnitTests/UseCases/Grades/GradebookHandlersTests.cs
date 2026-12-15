using AcademiaDigital.Application.Interfaces;
using AcademiaDigital.Application.UseCases.Grades;
using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Exceptions;
using AcademiaDigital.Domain.Interfaces.Repositories;
using AcademiaDigital.Domain.Services;
using NSubstitute;
using Xunit;

namespace AcademiaDigital.Application.UnitTests.UseCases.Grades;

public sealed class GradebookHandlersTests
{
    private static readonly DateTimeOffset Now = new(2027, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Create_gradebook_uses_position_snapshot_and_idempotency_key()
    {
        var positions = Substitute.For<ICourseSectionRepository>();
        var gradebooks = Substitute.For<IGradebookRepository>();
        positions.FindByIdAsync(5, Arg.Any<CancellationToken>()).Returns(Position());
        gradebooks.CreateIdempotentAsync(Arg.Any<Gradebook>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var gradebook = call.Arg<Gradebook>();
                gradebook.Id = 10;
                gradebook.CourseSection = Position();
                return (gradebook, true);
            });
        var handler = new CreateGradebookCommandHandler(
            positions, gradebooks, new GradebookPolicy(), new ImmediateUnitOfWork(), new FixedTimeProvider(Now));

        var result = await handler.Handle(new CreateGradebookCommand(
            "gradebook-request-001", 5,
            [new("Partial", 40m), new("Project", 60m)], 99, true),
            TestContext.Current.CancellationToken);

        Assert.Equal(10, result.Id);
        Assert.Equal(2, result.EvaluationCount);
        await gradebooks.Received(1).CreateIdempotentAsync(
            Arg.Is<Gradebook>(item => item.IdempotencyKey == "gradebook-request-001" && item.CourseSectionId == 5),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Section_students_are_listed_for_assigned_professor_without_gradebook()
    {
        var positions = Substitute.For<ICourseSectionRepository>();
        var gradebooks = Substitute.For<IGradebookRepository>();
        var position = Position();
        positions.FindByIdAsync(5, Arg.Any<CancellationToken>()).Returns(position);
        gradebooks.CanTeacherManagePositionAsync(88, 5, Arg.Any<CancellationToken>()).Returns(true);
        gradebooks.GetSectionRosterAsync(position, Arg.Any<CancellationToken>())
            .Returns([new GradebookRosterRow(1, 2, "Ana Perez", "L-1", "30111222")]);
        var handler = new GetSectionStudentsQueryHandler(positions, gradebooks);

        var result = await handler.Handle(new GetSectionStudentsQuery(5, 88, false),
            TestContext.Current.CancellationToken);

        var student = Assert.Single(result);
        Assert.Equal("Ana Perez", student.StudentName);
        Assert.Equal(1, student.EnrollmentId);
    }

    [Fact]
    public async Task Section_students_are_forbidden_for_unassigned_professor()
    {
        var positions = Substitute.For<ICourseSectionRepository>();
        var gradebooks = Substitute.For<IGradebookRepository>();
        positions.FindByIdAsync(5, Arg.Any<CancellationToken>()).Returns(Position());
        gradebooks.CanTeacherManagePositionAsync(88, 5, Arg.Any<CancellationToken>()).Returns(false);
        var handler = new GetSectionStudentsQueryHandler(positions, gradebooks);

        await Assert.ThrowsAsync<ForbiddenException>(() => handler.Handle(
            new GetSectionStudentsQuery(5, 88, false), TestContext.Current.CancellationToken));
        await gradebooks.DidNotReceive().GetSectionRosterAsync(Arg.Any<CourseSection>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Editing_the_layout_renames_adds_and_redistributes_weights()
    {
        var repository = Substitute.For<IGradebookRepository>();
        var gradebook = Gradebook();
        repository.FindForUpdateAsync(10, Arg.Any<CancellationToken>()).Returns(gradebook);
        repository.FindAsync(10, Arg.Any<CancellationToken>()).Returns(gradebook);
        repository.GetRosterAsync(gradebook, Arg.Any<CancellationToken>()).Returns([Roster()]);
        var handler = new UpdateGradebookEvaluationsCommandHandler(repository, new GradebookPolicy(), new ImmediateUnitOfWork());

        await handler.Handle(new UpdateGradebookEvaluationsCommand(10,
            [
                new(101, "Proyecto", 10m, false, new DateOnly(2027, 5, 2)),
                new(100, "Parcial", 10m, false, null),
                new(null, "Recuperatorio", 10m, true, null)
            ], 99, true), TestContext.Current.CancellationToken);

        var ordered = gradebook.Evaluations.OrderBy(item => item.DisplayOrder).ToArray();
        Assert.Equal(["Proyecto", "Parcial", "Recuperatorio"], ordered.Select(item => item.Name));
        Assert.Equal([50m, 50m, 0m], ordered.Select(item => item.WeightPercentage));
        Assert.Equal(new DateOnly(2027, 5, 2), ordered[0].EvaluationDate);
    }

    [Fact]
    public async Task Editing_the_layout_cannot_remove_an_instance_with_grades()
    {
        var repository = Substitute.For<IGradebookRepository>();
        var gradebook = Gradebook();
        gradebook.GradeRevisions = [new GradeEntryRevision { EvaluationId = 101, EnrollmentId = 30, IsCurrent = true, Score = 7m }];
        repository.FindForUpdateAsync(10, Arg.Any<CancellationToken>()).Returns(gradebook);
        var handler = new UpdateGradebookEvaluationsCommandHandler(repository, new GradebookPolicy(), new ImmediateUnitOfWork());

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => handler.Handle(
            new UpdateGradebookEvaluationsCommand(10, [new(100, "Partial", 10m, false, null)], 99, true),
            TestContext.Current.CancellationToken));

        Assert.Contains("Project", error.Message);
    }

    [Fact]
    public async Task Absent_students_are_saved_with_score_zero()
    {
        var repository = Substitute.For<IGradebookRepository>();
        var gradebook = Gradebook();
        repository.FindForUpdateAsync(10, Arg.Any<CancellationToken>()).Returns(gradebook);
        repository.FindAsync(10, Arg.Any<CancellationToken>()).Returns(gradebook);
        repository.GetRosterAsync(gradebook, Arg.Any<CancellationToken>()).Returns([Roster()]);
        var handler = new SaveGradeEntriesCommandHandler(
            repository, new GradebookPolicy(), new ImmediateUnitOfWork(), new FixedTimeProvider(Now));

        await handler.Handle(new SaveGradeEntriesCommand(10,
            [new GradeEntryInput(100, 30, 55m, null, IsAbsent: true)], 99, true),
            TestContext.Current.CancellationToken);

        await repository.Received(1).SaveGradeRevisionsAsync(
            Arg.Is<IReadOnlyList<GradeEntryRevision>>(items => items.Single().IsAbsent && items.Single().Score == 0m),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Professor_cannot_create_gradebook_outside_current_assignment()
    {
        var positions = Substitute.For<ICourseSectionRepository>();
        var gradebooks = Substitute.For<IGradebookRepository>();
        positions.FindByIdAsync(5, Arg.Any<CancellationToken>()).Returns(Position());
        gradebooks.CanTeacherManagePositionAsync(88, 5, Arg.Any<CancellationToken>()).Returns(false);
        var handler = new CreateGradebookCommandHandler(
            positions, gradebooks, new GradebookPolicy(), new ImmediateUnitOfWork(), new FixedTimeProvider(Now));

        await Assert.ThrowsAsync<ForbiddenException>(() => handler.Handle(new CreateGradebookCommand(
            "gradebook-request-002", 5, [new("Final", 100m)], 88, false),
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Bulk_grade_load_is_restricted_to_roster_and_evaluations()
    {
        var repository = Substitute.For<IGradebookRepository>();
        var gradebook = Gradebook();
        repository.FindForUpdateAsync(10, Arg.Any<CancellationToken>()).Returns(gradebook);
        repository.GetRosterAsync(gradebook, Arg.Any<CancellationToken>()).Returns([Roster()]);
        var handler = new SaveGradeEntriesCommandHandler(
            repository, new GradebookPolicy(), new ImmediateUnitOfWork(), new FixedTimeProvider(Now));

        await Assert.ThrowsAsync<ArgumentException>(() => handler.Handle(new SaveGradeEntriesCommand(
            10, [new GradeEntryInput(100, 999, 8m, null)], 99, true),
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Gradebook_detail_includes_published_latest_exam_result_for_student()
    {
        var detail = await LoadGradebookDetailWithExam([
            new GradebookExamResultRow(30, Now.UtcDateTime, Now.UtcDateTime, 2,
                ExamTableStatus.Published, 8.5m, ExamResultOutcome.Passed)
        ]);

        var latestExam = Assert.Single(detail.Students).LatestExam;
        Assert.NotNull(latestExam);
        Assert.Equal(Now.UtcDateTime, latestExam.ExamDateUtc);
        Assert.Equal(2, latestExam.AttemptNumber);
        Assert.Equal(8.5m, latestExam.Grade);
        Assert.Equal(ExamResultOutcome.Passed, latestExam.Outcome);
    }

    [Fact]
    public async Task Gradebook_detail_hides_exam_result_until_table_is_published()
    {
        var detail = await LoadGradebookDetailWithExam([
            new GradebookExamResultRow(30, Now.UtcDateTime, Now.UtcDateTime, 1,
                ExamTableStatus.Grading, 4m, ExamResultOutcome.Failed)
        ]);

        var latestExam = Assert.Single(detail.Students).LatestExam;
        Assert.NotNull(latestExam);
        Assert.Equal(ExamTableStatus.Grading, latestExam.Status);
        Assert.Null(latestExam.Grade);
        Assert.Null(latestExam.Outcome);
    }

    [Fact]
    public async Task Gradebook_detail_returns_no_exam_when_student_has_no_registration()
    {
        var detail = await LoadGradebookDetailWithExam([]);

        Assert.Null(Assert.Single(detail.Students).LatestExam);
    }

    [Fact]
    public async Task Close_gradebook_calculates_and_applies_enrollment_result()
    {
        var repository = Substitute.For<IGradebookRepository>();
        var gradebook = Gradebook();
        gradebook.Status = GradebookStatus.Published;
        var enrollment = Enrollment();
        gradebook.GradeRevisions =
        [
            Revision(gradebook.Evaluations.ElementAt(0), enrollment, 8m),
            Revision(gradebook.Evaluations.ElementAt(1), enrollment, 9m)
        ];
        repository.FindForUpdateAsync(10, Arg.Any<CancellationToken>()).Returns(gradebook);
        repository.FindAsync(10, Arg.Any<CancellationToken>()).Returns(gradebook);
        repository.GetRosterAsync(gradebook, Arg.Any<CancellationToken>()).Returns([Roster()]);
        var handler = new CloseGradebookCommandHandler(
            repository, new GradebookPolicy(), new ImmediateUnitOfWork(), new FixedTimeProvider(Now));

        var result = await handler.Handle(new CloseGradebookCommand(10, 99), TestContext.Current.CancellationToken);

        Assert.Equal(GradebookStatus.Closed, result.Status);
        await repository.Received(1).ApplyFinalResultsAsync(gradebook,
            Arg.Is<IReadOnlyList<EnrollmentGradebookResult>>(values =>
                values.Single().Average == 8.60m && values.Single().Status == EnrollmentStatus.Promoted),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Close_gradebook_gives_precedence_to_condition_assigned_by_admin()
    {
        var repository = Substitute.For<IGradebookRepository>();
        var gradebook = Gradebook();
        gradebook.Status = GradebookStatus.Published;
        var enrollment = Enrollment();
        gradebook.GradeRevisions =
        [
            Revision(gradebook.Evaluations.ElementAt(0), enrollment, 8m),
            Revision(gradebook.Evaluations.ElementAt(1), enrollment, 9m)
        ];
        gradebook.ConditionOverrides =
        [
            new GradebookConditionOverride { EnrollmentId = 30, Status = EnrollmentStatus.Regularized, Reason = "Excepción de prueba", IsCurrent = true }
        ];
        repository.FindForUpdateAsync(10, Arg.Any<CancellationToken>()).Returns(gradebook);
        repository.FindAsync(10, Arg.Any<CancellationToken>()).Returns(gradebook);
        repository.GetRosterAsync(gradebook, Arg.Any<CancellationToken>()).Returns([Roster()]);
        var handler = new CloseGradebookCommandHandler(
            repository, new GradebookPolicy(), new ImmediateUnitOfWork(), new FixedTimeProvider(Now));

        await handler.Handle(new CloseGradebookCommand(10, 99), TestContext.Current.CancellationToken);

        await repository.Received(1).ApplyFinalResultsAsync(gradebook,
            Arg.Is<IReadOnlyList<EnrollmentGradebookResult>>(values =>
                values.Single().Average == 8.60m && values.Single().Status == EnrollmentStatus.Regularized),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Admin_condition_override_wins_and_keeps_calculated_condition_and_history()
    {
        var repository = Substitute.For<IGradebookRepository>();
        var gradebook = Gradebook();
        var enrollment = Enrollment();
        gradebook.GradeRevisions =
        [
            Revision(gradebook.Evaluations.ElementAt(0), enrollment, 8m),
            Revision(gradebook.Evaluations.ElementAt(1), enrollment, 9m)
        ];
        repository.FindForUpdateAsync(10, Arg.Any<CancellationToken>()).Returns(gradebook);
        repository.FindAsync(10, Arg.Any<CancellationToken>()).Returns(gradebook);
        repository.GetRosterAsync(gradebook, Arg.Any<CancellationToken>()).Returns([Roster()]);
        repository.GetLatestExamResultsAsync(2, 2027, Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([]);
        var handler = new SetConditionOverrideCommandHandler(
            repository, new GradebookPolicy(), new ImmediateUnitOfWork(), new FixedTimeProvider(Now));

        await handler.Handle(new SetConditionOverrideCommand(10, 30, "Failed", "Primer cambio", 99), TestContext.Current.CancellationToken);
        var detail = await handler.Handle(new SetConditionOverrideCommand(10, 30, "Regularized", "Resolución de Dirección", 99), TestContext.Current.CancellationToken);

        var student = Assert.Single(detail.Students);
        Assert.Equal("Regularized", student.ResultStatus);
        Assert.Equal("Promoted", student.CalculatedStatus);
        Assert.Equal("Resolución de Dirección", student.ConditionOverride!.Reason);
        Assert.Equal(2, student.ConditionHistory!.Count);
        Assert.Single(gradebook.ConditionOverrides, item => item.IsCurrent);

        var cleared = await handler.Handle(new SetConditionOverrideCommand(10, 30, null, "Vuelve a la calculada", 99), TestContext.Current.CancellationToken);
        Assert.Equal("Promoted", cleared.Students.Single().ResultStatus);
        Assert.Null(cleared.Students.Single().ConditionOverride);
    }

    [Theory]
    [InlineData("Failed", "")]
    [InlineData("Approved", "Motivo válido")]
    public async Task Condition_override_requires_reason_and_a_valid_condition(string status, string reason)
    {
        var repository = Substitute.For<IGradebookRepository>();
        var handler = new SetConditionOverrideCommandHandler(
            repository, new GradebookPolicy(), new ImmediateUnitOfWork(), new FixedTimeProvider(Now));

        await Assert.ThrowsAsync<ArgumentException>(() => handler.Handle(
            new SetConditionOverrideCommand(10, 30, status, reason, 99), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Grades_cannot_be_loaded_in_a_closed_academic_cycle()
    {
        var repository = Substitute.For<IGradebookRepository>();
        var gradebook = Gradebook();
        gradebook.CourseSection.AcademicYear = 2015;
        repository.FindForUpdateAsync(10, Arg.Any<CancellationToken>()).Returns(gradebook);
        repository.GetRosterAsync(gradebook, Arg.Any<CancellationToken>()).Returns([Roster()]);
        var handler = new SaveGradeEntriesCommandHandler(
            repository, new GradebookPolicy(), new ImmediateUnitOfWork(), new FixedTimeProvider(Now));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => handler.Handle(new SaveGradeEntriesCommand(
            10, [new GradeEntryInput(100, 30, 8m, null)], 99, true), TestContext.Current.CancellationToken));
        Assert.Contains("2015", error.Message);
    }

    [Fact]
    public async Task Student_sees_saved_grades_of_an_unpublished_gradebook_without_a_condition_while_pending()
    {
        var gradebook = Gradebook();
        gradebook.GradeRevisions = [Revision(gradebook.Evaluations.ElementAt(0), Enrollment(), 9m, studentId: 40)];

        var mine = await LoadMyGrades(gradebook);

        Assert.Equal(GradebookStatus.Draft, mine.Status);
        Assert.Null(mine.PublishedAt);
        Assert.Equal(9m, mine.Grades.Single(item => item.EvaluationId == 100).Score);
        Assert.Null(mine.Grades.Single(item => item.EvaluationId == 101).Score);
        // Falta una instancia: está pendiente, no «Libre».
        Assert.Null(mine.ResultStatus);
        Assert.Null(mine.Average);
    }

    [Fact]
    public async Task Student_sees_the_assigned_condition_even_without_grades()
    {
        var gradebook = Gradebook();
        var enrollment = Enrollment();
        enrollment.StudentId = 40;
        gradebook.ConditionOverrides =
        [
            new GradebookConditionOverride
            {
                EnrollmentId = enrollment.Id, Enrollment = enrollment,
                Status = EnrollmentStatus.Regularized, Reason = "Equivalencia", IsCurrent = true
            }
        ];

        var mine = await LoadMyGrades(gradebook);

        Assert.Equal("Regularized", mine.ResultStatus);
    }

    // ── Libre e IEFI ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Final_instance_is_rejected_after_failing_every_partial()
    {
        var (repository, gradebook) = FinalScenario();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => SaveGrades(repository,
            new GradeEntryInput(100, 30, 2m, null), new GradeEntryInput(101, 30, 3m, null), new GradeEntryInput(102, 30, 8m, null)));

        Assert.Contains("IEFI", error.Message);
        Assert.Contains("parciales", error.Message);
        await repository.DidNotReceive().SaveGradeRevisionsAsync(Arg.Any<IReadOnlyList<GradeEntryRevision>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Final_instance_is_rejected_when_attendance_is_below_the_minimum()
    {
        var (repository, _) = FinalScenario();
        LowAttendance(repository);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => SaveGrades(repository,
            new GradeEntryInput(102, 30, 8m, null)));

        Assert.Contains("asistencia", error.Message);
        Assert.Contains("50 %", error.Message);
    }

    [Fact]
    public async Task A_saved_final_grade_can_be_sent_again_but_not_changed()
    {
        var (repository, gradebook) = FinalScenario();
        LowAttendance(repository);
        gradebook.GradeRevisions = [Revision(gradebook.Evaluations.ElementAt(2), Enrollment(), 8m)];

        await SaveGrades(repository, new GradeEntryInput(102, 30, 8m, null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => SaveGrades(repository, new GradeEntryInput(102, 30, 9m, null)));
    }

    [Fact]
    public async Task Closing_frees_the_student_who_failed_every_partial_without_requiring_the_final()
    {
        var (repository, gradebook) = FinalScenario();
        gradebook.Status = GradebookStatus.Published;
        var enrollment = Enrollment();
        gradebook.GradeRevisions =
        [
            Revision(gradebook.Evaluations.ElementAt(0), enrollment, 2m),
            Revision(gradebook.Evaluations.ElementAt(1), enrollment, 3m)
        ];
        var handler = new CloseGradebookCommandHandler(
            repository, new GradebookPolicy(), new ImmediateUnitOfWork(), new FixedTimeProvider(Now));

        await handler.Handle(new CloseGradebookCommand(10, 99), TestContext.Current.CancellationToken);

        await repository.Received(1).ApplyFinalResultsAsync(gradebook,
            Arg.Is<IReadOnlyList<EnrollmentGradebookResult>>(values =>
                values.Single().Average == null && values.Single().Status == EnrollmentStatus.Failed),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Detail_reports_low_attendance_as_free_with_its_reason()
    {
        var (repository, gradebook) = FinalScenario();
        LowAttendance(repository);
        var handler = new GetGradebookQueryHandler(repository, new GradebookPolicy());

        var detail = await handler.Handle(new GetGradebookQuery(10, 99, true), TestContext.Current.CancellationToken);

        var student = Assert.Single(detail.Students);
        Assert.Equal("Failed", student.ResultStatus);
        Assert.Contains("asistencia", student.AttendanceBlockReason);
    }

    [Fact]
    public async Task Student_is_told_why_the_final_cannot_be_taken()
    {
        var (_, gradebook) = FinalScenario();
        var enrollment = Enrollment();
        gradebook.GradeRevisions =
        [
            Revision(gradebook.Evaluations.ElementAt(0), enrollment, 2m, studentId: 40),
            Revision(gradebook.Evaluations.ElementAt(1), enrollment, 3m, studentId: 40)
        ];

        var mine = await LoadMyGrades(gradebook);

        Assert.Equal("Failed", mine.ResultStatus);
        Assert.Contains("parciales", mine.FinalBlockReason);
    }

    [Theory]
    [InlineData(EnrollmentStatus.Failed, "Failed")]
    [InlineData(EnrollmentStatus.Regularized, "Regularized")]
    public async Task Closed_gradebook_shows_the_condition_that_was_applied(EnrollmentStatus applied, string expected)
    {
        var (_, gradebook) = FinalScenario();
        gradebook.Status = GradebookStatus.Closed;
        var enrollment = Enrollment();
        enrollment.Status = applied;
        gradebook.GradeRevisions =
        [
            Revision(gradebook.Evaluations.ElementAt(0), enrollment, 2m, studentId: 40),
            Revision(gradebook.Evaluations.ElementAt(1), enrollment, 3m, studentId: 40)
        ];
        gradebook.Evaluations.Add(new GradebookEvaluation { Id = 103, Name = "Recuperatorio", IsRecovery = true, MaximumScore = 10m, DisplayOrder = 4 });

        var mine = await LoadMyGrades(gradebook);

        Assert.Equal(expected, mine.ResultStatus);
        if (applied == EnrollmentStatus.Failed) Assert.Equal("Libre: desaprobó todos los parciales.", mine.FinalBlockReason);
        else Assert.Null(mine.FinalBlockReason);
    }

    private static (IGradebookRepository Repository, Gradebook Gradebook) FinalScenario()
    {
        var repository = Substitute.For<IGradebookRepository>();
        var gradebook = Gradebook();
        gradebook.Evaluations =
        [
            new GradebookEvaluation { Id = 100, Name = "1er Parcial", WeightPercentage = 34m, MaximumScore = 10m, DisplayOrder = 1 },
            new GradebookEvaluation { Id = 101, Name = "2do Parcial", WeightPercentage = 33m, MaximumScore = 10m, DisplayOrder = 2 },
            new GradebookEvaluation { Id = 102, Name = "IEFI", WeightPercentage = 33m, MaximumScore = 10m, DisplayOrder = 3 }
        ];
        repository.FindForUpdateAsync(10, Arg.Any<CancellationToken>()).Returns(gradebook);
        repository.FindAsync(10, Arg.Any<CancellationToken>()).Returns(gradebook);
        repository.GetRosterAsync(gradebook, Arg.Any<CancellationToken>()).Returns([Roster()]);
        return (repository, gradebook);
    }

    private static void LowAttendance(IGradebookRepository repository)
        => repository.GetAttendanceAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([
                new EnrollmentAttendanceRow(30, 75m, AttendanceRecordStatus.Present, 1),
                new EnrollmentAttendanceRow(30, 75m, AttendanceRecordStatus.Absent, 1)
            ]);

    private static Task<GradebookDetailDto> SaveGrades(IGradebookRepository repository, params GradeEntryInput[] grades)
        => new SaveGradeEntriesCommandHandler(repository, new GradebookPolicy(), new ImmediateUnitOfWork(), new FixedTimeProvider(Now))
            .Handle(new SaveGradeEntriesCommand(10, grades, 99, true), TestContext.Current.CancellationToken);

    private static async Task<StudentGradebookDto> LoadMyGrades(Gradebook gradebook)
    {
        var students = Substitute.For<IStudentRepository>();
        students.FindByUserIdAsync(7, Arg.Any<CancellationToken>()).Returns(new Student { Id = 40 });
        var repository = Substitute.For<IGradebookRepository>();
        repository.GetForStudentAsync(40, null, Arg.Any<CancellationToken>()).Returns([gradebook]);
        var handler = new GetMyGradesQueryHandler(students, repository, new GradebookPolicy());

        return Assert.Single(await handler.Handle(new GetMyGradesQuery(7, null), TestContext.Current.CancellationToken));
    }

    private static GradeEntryRevision Revision(GradebookEvaluation evaluation, Enrollment enrollment, decimal score, long studentId = 0)
        => new()
        {
            EvaluationId = evaluation.Id,
            Evaluation = evaluation,
            EnrollmentId = enrollment.Id,
            Enrollment = enrollment,
            StudentId = studentId,
            IsCurrent = true,
            Score = score
        };

    private static Course Course() => new() { Id = 2, Code = "MAT", Name = "Mathematics" };
    private static Division Division() => new() { Id = 3, Code = "C1", Name = "Division 1" };
    private static CourseSection Position() => new()
    {
        Id = 5, CourseId = 2, Course = Course(), DivisionId = 3, Division = Division(),
        AcademicYear = 2027, Semester = 1, IsActive = true
    };
    private static Enrollment Enrollment() => new()
    {
        Id = 30,
        StudyPlanCourse = new StudyPlanCourse
        {
            ApprovalRule = new CourseApprovalRule
            {
                MinimumRegularGrade = 6m,
                MinimumPromotionGrade = 8m,
                AllowsPromotion = true
            }
        }
    };
    private static Gradebook Gradebook() => new()
    {
        Id = 10,
        IdempotencyKey = "gradebook-request-001",
        CourseSectionId = 5,
        CourseSection = Position(),
        Status = GradebookStatus.Draft,
        Evaluations =
        [
            new GradebookEvaluation { Id = 100, Name = "Partial", WeightPercentage = 40m, MaximumScore = 10m, DisplayOrder = 1 },
            new GradebookEvaluation { Id = 101, Name = "Project", WeightPercentage = 60m, MaximumScore = 10m, DisplayOrder = 2 }
        ]
    };
    private static GradebookRosterRow Roster() => new(30, 40, "Ada Lovelace", "LEG-40", "12345678");

    private static async Task<GradebookDetailDto> LoadGradebookDetailWithExam(
        IReadOnlyList<GradebookExamResultRow> latestExamResults)
    {
        var repository = Substitute.For<IGradebookRepository>();
        var gradebook = Gradebook();
        repository.FindAsync(10, Arg.Any<CancellationToken>()).Returns(gradebook);
        repository.GetRosterAsync(gradebook, Arg.Any<CancellationToken>()).Returns([Roster()]);
        repository.GetLatestExamResultsAsync(
            2, 2027, Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(latestExamResults);
        var handler = new GetGradebookQueryHandler(repository, new GradebookPolicy());

        return await handler.Handle(new GetGradebookQuery(10, 99, true), TestContext.Current.CancellationToken);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class ImmediateUnitOfWork : IUnitOfWork
    {
        public Task<int> SaveChangesAsync(CancellationToken ct = default) => Task.FromResult(0);
        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct = default) => operation(ct);
        public Task<T> ExecuteInSerializableTransactionAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct = default) => operation(ct);
    }
}
