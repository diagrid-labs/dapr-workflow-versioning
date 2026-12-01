using Dapr.Workflow;
using EnterpriseDiagnostics.ApiService.Activities;
using EnterpriseDiagnostics.ApiService.Models;
using EnterpriseDiagnostics.ApiService.Workflows;
using NSubstitute;

namespace EnterpriseDiagnostics.Tests;

// Pins what the committed V0 DiagnosticsWorkflow does: three analyses one after the other
// (hull, warp core, security), then the recommendations, then the bridge notification.
// DiagnosticsWorkflowV2 and V3 are .cs.temp stages that the presenter swaps in live, so
// they are not compiled here and are checked by hand.
public class DiagnosticsWorkflowTests
{
    private static readonly DiagnosticsInput Input =
        new("diag-001", "USS Enterprise NCC-1701-D", "2370-04-08", "Geordi La Forge");

    private static readonly AnalysisResult Hull = new("Hull", "Degraded", ["Micro-fractures"], 65);
    private static readonly AnalysisResult WarpCore = new("Warp Core", "Nominal", [], 95);
    private static readonly AnalysisResult Security = new("Security Systems", "Critical", ["Shield 2", "Encryption"], 45);
    private static readonly RecommendationsResult Recommendations = new(["Fix the hull"], ["P1: Security Systems - Critical (45%)"]);
    private static readonly BridgeNotificationResult Notification = new("The bridge has been told");

    private static WorkflowContext CreateContext()
    {
        var context = Substitute.For<WorkflowContext>();
        context.InstanceId.Returns("diag-001");
        context.CallActivityAsync<AnalysisResult>(
                nameof(AnalyzeHullActivity), Arg.Any<AnalysisInput>(), Arg.Any<WorkflowTaskOptions?>())
            .Returns(Task.FromResult(Hull));
        context.CallActivityAsync<AnalysisResult>(
                nameof(AnalyzeWarpCoreActivity), Arg.Any<AnalysisInput>(), Arg.Any<WorkflowTaskOptions?>())
            .Returns(Task.FromResult(WarpCore));
        context.CallActivityAsync<AnalysisResult>(
                nameof(AnalyzeSecuritySystemsActivity), Arg.Any<AnalysisInput>(), Arg.Any<WorkflowTaskOptions?>())
            .Returns(Task.FromResult(Security));
        context.CallActivityAsync<RecommendationsResult>(
                nameof(GenerateRecommendationsActivity), Arg.Any<RecommendationsInput>(), Arg.Any<WorkflowTaskOptions?>())
            .Returns(Task.FromResult(Recommendations));
        context.CallActivityAsync<BridgeNotificationResult>(
                nameof(NotifyBridgeActivity), Arg.Any<BridgeNotificationInput>(), Arg.Any<WorkflowTaskOptions?>())
            .Returns(Task.FromResult(Notification));
        return context;
    }

    private static List<(string Name, object? Input, WorkflowTaskOptions? Options)> ActivityCalls(WorkflowContext context) =>
        context.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(WorkflowContext.CallActivityAsync))
            .Select(c => ((string)c.GetArguments()[0]!, c.GetArguments()[1], (WorkflowTaskOptions?)c.GetArguments()[2]))
            .ToList();

    [Fact]
    public async Task RunAsync_CallsTheFiveActivitiesInSequentialOrder()
    {
        var context = CreateContext();

        await new DiagnosticsWorkflow().RunAsync(context, Input);

        Assert.Equal(
            [
                nameof(AnalyzeHullActivity),
                nameof(AnalyzeWarpCoreActivity),
                nameof(AnalyzeSecuritySystemsActivity),
                nameof(GenerateRecommendationsActivity),
                nameof(NotifyBridgeActivity),
            ],
            ActivityCalls(context).Select(c => c.Name));
    }

    [Fact]
    public async Task RunAsync_DoesNotAnalyzeWeaponSystems()
    {
        // The weapons analysis is added live in the talk (IsPatched in V1, fan-out in V2).
        var context = CreateContext();

        await new DiagnosticsWorkflow().RunAsync(context, Input);

        Assert.DoesNotContain(ActivityCalls(context), c => c.Name == nameof(AnalyzeWeaponSystemsActivity));
    }

    [Fact]
    public async Task RunAsync_PassesTheShipDateEngineerAndSystemNameToEachAnalysis()
    {
        var context = CreateContext();

        await new DiagnosticsWorkflow().RunAsync(context, Input);

        var analyses = ActivityCalls(context).Take(3).ToList();
        Assert.Equal(
            [
                new AnalysisInput(Input.ShipName, Input.DiagnosticsDate, Input.EngineerName, "Hull"),
                new AnalysisInput(Input.ShipName, Input.DiagnosticsDate, Input.EngineerName, "Warp Core"),
                new AnalysisInput(Input.ShipName, Input.DiagnosticsDate, Input.EngineerName, "Security Systems"),
            ],
            analyses.Select(c => (AnalysisInput)c.Input!));
    }

    [Fact]
    public async Task RunAsync_PassesTheThreeAnalysisResultsToTheRecommendationsActivity()
    {
        var context = CreateContext();

        await new DiagnosticsWorkflow().RunAsync(context, Input);

        var recommendationsInput = (RecommendationsInput)ActivityCalls(context)
            .Single(c => c.Name == nameof(GenerateRecommendationsActivity)).Input!;
        Assert.Equal(Input.ShipName, recommendationsInput.ShipName);
        Assert.Equal(Input.DiagnosticsDate, recommendationsInput.DiagnosticsDate);
        Assert.Equal(Input.EngineerName, recommendationsInput.EngineerName);
        Assert.Equal(Hull, recommendationsInput.HullAnalysis);
        Assert.Equal(WarpCore, recommendationsInput.WarpCoreAnalysis);
        Assert.Equal(Security, recommendationsInput.SecurityProtocolsAnalysis);
        Assert.Null(recommendationsInput.WeaponSystemsAnalysis);
    }

    [Fact]
    public async Task RunAsync_PassesTheRecommendationsToTheBridgeNotification()
    {
        var context = CreateContext();

        await new DiagnosticsWorkflow().RunAsync(context, Input);

        var notificationInput = (BridgeNotificationInput)ActivityCalls(context)
            .Single(c => c.Name == nameof(NotifyBridgeActivity)).Input!;
        Assert.Equal(new BridgeNotificationInput(Input.ShipName, Input.EngineerName, Recommendations), notificationInput);
    }

    [Fact]
    public async Task RunAsync_BuildsTheOutputFromTheActivityResults()
    {
        var context = CreateContext();

        var output = await new DiagnosticsWorkflow().RunAsync(context, Input);

        Assert.Equal(
            new DiagnosticsOutput(
                Input.ShipName, Input.DiagnosticsDate, Input.EngineerName, Recommendations, Notification.Message),
            output);
    }

    [Fact]
    public async Task RunAsync_UsesNoRetryPolicyOnAnyActivity()
    {
        // The retry policy is what DiagnosticsWorkflowV3 adds.
        var context = CreateContext();

        await new DiagnosticsWorkflow().RunAsync(context, Input);

        Assert.All(ActivityCalls(context), c => Assert.Null(c.Options));
    }

    [Fact]
    public async Task RunAsync_WhenAnAnalysisFails_TheExceptionReachesTheCallerAndNothingLaterRuns()
    {
        var context = CreateContext();
        context.CallActivityAsync<AnalysisResult>(
                nameof(AnalyzeWarpCoreActivity), Arg.Any<AnalysisInput>(), Arg.Any<WorkflowTaskOptions?>())
            .Returns<Task<AnalysisResult>>(_ => throw new InvalidOperationException("warp core offline"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => new DiagnosticsWorkflow().RunAsync(context, Input));

        Assert.Equal(
            [nameof(AnalyzeHullActivity), nameof(AnalyzeWarpCoreActivity)],
            ActivityCalls(context).Select(c => c.Name));
    }
}
