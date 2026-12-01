using Dapr.Workflow;
using EnterpriseDiagnostics.ApiService.Activities;
using EnterpriseDiagnostics.ApiService.Models;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace EnterpriseDiagnostics.Tests;

// The analysis activities return mocked output by default (MockAnalysisGenerator, no LLM call),
// so these tests need no Anthropic key. Each analysis activity sleeps 2.5 seconds on purpose
// (it gives the presenter time to pause the workflow), so only one of them is run here.
public class ActivityTests
{
    [Fact]
    public void MockAnalysisGenerator_NominalHealthHasNoIssues()
    {
        // Health is random, so repeat until a nominal result comes up and check its shape.
        var result = Enumerable.Range(0, 2000)
            .Select(_ => MockAnalysisGenerator.Generate("Hull", ["a", "b", "c"]))
            .First(r => r.HealthPercentage >= 90);

        Assert.Equal("Nominal", result.Status);
        Assert.Empty(result.Issues);
    }

    [Fact]
    public void MockAnalysisGenerator_StatusAndIssueCountFollowTheHealthPercentage()
    {
        string[] candidates = ["a", "b", "c", "d", "e"];

        for (var i = 0; i < 2000; i++)
        {
            var result = MockAnalysisGenerator.Generate("Warp Core", candidates);

            Assert.Equal("Warp Core", result.SystemName);
            Assert.InRange(result.HealthPercentage, 40, 100);
            var (expectedStatus, maxIssues) = result.HealthPercentage switch
            {
                >= 90 => ("Nominal", 0),
                >= 75 => ("Operational", 1),
                >= 60 => ("Degraded", 2),
                _ => ("Critical", 3),
            };
            Assert.Equal(expectedStatus, result.Status);
            Assert.InRange(result.Issues.Length, maxIssues == 0 ? 0 : 1, maxIssues);
            Assert.Equal(result.Issues.Length, result.Issues.Distinct().Count());
            Assert.All(result.Issues, issue => Assert.Contains(issue, candidates));
        }
    }

    [Fact]
    public async Task AnalyzeHullActivity_ReturnsAMockedHullAnalysis()
    {
        var activity = new AnalyzeHullActivity(NullLogger<AnalyzeHullActivity>.Instance);

        var result = await activity.RunAsync(
            Substitute.For<WorkflowActivityContext>(),
            new AnalysisInput("USS Enterprise", "2370-04-08", "Geordi", "Hull"));

        Assert.Equal("Hull", result.SystemName);
        Assert.InRange(result.HealthPercentage, 40, 100);
    }

    [Fact]
    public async Task GenerateRecommendationsActivity_RecommendsMaintenanceOnlyForNonNominalSystems()
    {
        var activity = new GenerateRecommendationsActivity(NullLogger<GenerateRecommendationsActivity>.Instance);
        var input = new RecommendationsInput(
            "USS Enterprise", "2370-04-08", "Geordi",
            new AnalysisResult("Hull", "Degraded", ["Micro-fractures"], 65),
            new AnalysisResult("Warp Core", "Nominal", [], 95),
            new AnalysisResult("Security Systems", "Critical", [], 45));

        var result = await activity.RunAsync(Substitute.For<WorkflowActivityContext>(), input);

        Assert.Equal(
            [
                "Schedule maintenance for Hull (Degraded, 65% health): Micro-fractures",
                "Schedule maintenance for Security Systems (Critical, 45% health): general inspection",
            ],
            result.Recommendations);
        Assert.Equal(
            [
                "P1: Security Systems - Critical (45%)",
                "P2: Hull - Degraded (65%)",
                "P3: Warp Core - Nominal (95%)",
            ],
            result.Priorities);
    }

    [Fact]
    public async Task GenerateRecommendationsActivity_WhenEverySystemIsNominal_SaysNoMaintenanceIsNeeded()
    {
        var activity = new GenerateRecommendationsActivity(NullLogger<GenerateRecommendationsActivity>.Instance);
        var input = new RecommendationsInput(
            "USS Enterprise", "2370-04-08", "Geordi",
            new AnalysisResult("Hull", "Nominal", [], 99),
            new AnalysisResult("Warp Core", "Nominal", [], 95),
            new AnalysisResult("Security Systems", "nominal", [], 92),
            new AnalysisResult("Weapon Systems", "Nominal", [], 91));

        var result = await activity.RunAsync(Substitute.For<WorkflowActivityContext>(), input);

        Assert.Equal(["All systems nominal - no maintenance recommended."], result.Recommendations);
        Assert.Equal(4, result.Priorities.Length);
        Assert.Equal("P1: Weapon Systems - Nominal (91%)", result.Priorities[0]);
    }

    [Fact]
    public async Task NotifyBridgeActivity_BuildsTheBridgeMessage()
    {
        var activity = new NotifyBridgeActivity(NullLogger<NotifyBridgeActivity>.Instance);
        var input = new BridgeNotificationInput(
            "USS Enterprise", "Geordi",
            new RecommendationsResult(["Fix the hull", "Fix the warp core"], ["P1: Hull - Critical (45%)"]));

        var result = await activity.RunAsync(Substitute.For<WorkflowActivityContext>(), input);

        Assert.Equal(
            "Bridge notification for the USS Enterprise: diagnostics requested by Geordi are complete. " +
            "2 recommendation(s) generated. Top priority: P1: Hull - Critical (45%).",
            result.Message);
    }

    [Fact]
    public async Task NotifyBridgeActivity_WithoutPriorities_SaysSo()
    {
        var activity = new NotifyBridgeActivity(NullLogger<NotifyBridgeActivity>.Instance);
        var input = new BridgeNotificationInput("USS Enterprise", "Geordi", new RecommendationsResult([], []));

        var result = await activity.RunAsync(Substitute.For<WorkflowActivityContext>(), input);

        Assert.EndsWith("0 recommendation(s) generated. Top priority: No prioritized items..", result.Message);
    }
}
