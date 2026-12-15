using AcademiaDigital.Application.Interfaces;
using AcademiaDigital.Application.UseCases.StudyPlans;
using AcademiaDigital.Domain.Interfaces.Repositories;
using NSubstitute;
using Xunit;

namespace AcademiaDigital.Application.UnitTests.UseCases.StudyPlans;

public sealed class StudyPlanDiagramHandlersTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    [Fact]
    public async Task Upload_StoresFileUnderPlanAndKeepsReference()
    {
        var plan = DomainTestFactory.StudyPlan(id: 7, careerId: 3);
        var plans = Substitute.For<IStudyPlanRepository>();
        plans.FindForUpdateAsync(7, Arg.Any<CancellationToken>()).Returns(plan);
        var storage = Substitute.For<IFileStorage>();
        storage.SaveAsync(Arg.Any<string>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<string>(0));
        var unitOfWork = Substitute.For<IUnitOfWork>();
        var handler = new UploadStudyPlanDiagramCommandHandler(plans, storage, unitOfWork, new FixedTimeProvider(Now));

        var result = await handler.Handle(new UploadStudyPlanDiagramCommand(3, 7, "Plan Software 2023.png", Png, 42));

        Assert.True(result.HasDiagramFile);
        Assert.Equal("image/png", result.DiagramContentType);
        Assert.Equal("Plan Software 2023.png", result.DiagramFileName);
        Assert.StartsWith("study-plans/7/diagram/", plan.DiagramStorageKey);
        Assert.EndsWith("Plan_Software_2023.png", plan.DiagramStorageKey);
        Assert.Equal(42, plan.DiagramUpdatedByUserId);
        await unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Upload_RejectsFileThatIsNotPdfJpgOrPng_WithoutStoringIt()
    {
        var plans = Substitute.For<IStudyPlanRepository>();
        var storage = Substitute.For<IFileStorage>();
        var handler = new UploadStudyPlanDiagramCommandHandler(plans, storage, Substitute.For<IUnitOfWork>(), new FixedTimeProvider(Now));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            handler.Handle(new UploadStudyPlanDiagramCommand(3, 7, "plan.png", "no soy una imagen"u8.ToArray(), 42)));
        await storage.DidNotReceiveWithAnyArgs().SaveAsync(default!, default, default!, default!, default);
    }

    [Fact]
    public async Task Upload_PlanOfAnotherCareer_IsNotFound()
    {
        var plans = Substitute.For<IStudyPlanRepository>();
        plans.FindForUpdateAsync(7, Arg.Any<CancellationToken>()).Returns(DomainTestFactory.StudyPlan(id: 7, careerId: 9));
        var storage = Substitute.For<IFileStorage>();
        var handler = new UploadStudyPlanDiagramCommandHandler(plans, storage, Substitute.For<IUnitOfWork>(), new FixedTimeProvider(Now));

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            handler.Handle(new UploadStudyPlanDiagramCommand(3, 7, "plan.png", Png, 42)));
        await storage.DidNotReceiveWithAnyArgs().SaveAsync(default!, default, default!, default!, default);
    }

    [Fact]
    public async Task Remove_ClearsReference_SoScreensFallBackToGeneratedDiagram()
    {
        var plan = DomainTestFactory.StudyPlan(id: 7, careerId: 3);
        plan.SetDiagramFile("study-plans/7/diagram/x.png", "image/png", "x.png", 1, Now.UtcDateTime);
        var plans = Substitute.For<IStudyPlanRepository>();
        plans.FindForUpdateAsync(7, Arg.Any<CancellationToken>()).Returns(plan);
        var unitOfWork = Substitute.For<IUnitOfWork>();
        var handler = new RemoveStudyPlanDiagramCommandHandler(plans, unitOfWork, new FixedTimeProvider(Now));

        var result = await handler.Handle(new RemoveStudyPlanDiagramCommand(3, 7, 42));

        Assert.False(result.HasDiagramFile);
        Assert.Null(plan.DiagramStorageKey);
        await unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Get_PlanWithoutFile_IsNotFound()
    {
        var plans = Substitute.For<IStudyPlanRepository>();
        plans.GetByIdAsync(7, Arg.Any<CancellationToken>()).Returns(DomainTestFactory.StudyPlan(id: 7, careerId: 3));
        var handler = new GetStudyPlanDiagramFileQueryHandler(plans, Substitute.For<IFileStorage>());

        await Assert.ThrowsAsync<KeyNotFoundException>(() => handler.Handle(new GetStudyPlanDiagramFileQuery(3, 7)));
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
