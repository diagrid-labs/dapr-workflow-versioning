using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;

namespace EnterpriseDiagnostics.SmokeTests;

// Starts the whole AppHost (Valkey, wf-app with its Dapr sidecar and the Diagrid Dev Dashboard
// container) and needs Docker and an initialized Dapr (dapr init --runtime-version 1.19.2).
// It uses the fixed ports of the demo (5467 for wf-app and 16379 for Valkey, which the Dapr
// state component points at), so stop `aspire run` first.
// The test follows the README: POST /start, then poll GET /status/{instanceId} until the
// committed V0 workflow completes with the mocked outputs.
public class AppHostSmokeTests(AppHostFixture fixture) : IClassFixture<AppHostFixture>
{
    // The value of WorkflowRuntimeStatus.Completed as the status endpoint serializes it.
    private const int Completed = 1;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private record Started(string InstanceId);
    private record State(bool Exists, int RuntimeStatus);
    private record Output(string ShipName, string BridgeNotification);
    private record Status(State State, Output? Output);

    [Fact]
    public async Task Workflow_can_be_started_and_completes_with_the_mocked_outputs()
    {
        var ct = TestContext.Current.CancellationToken;
        var wfApp = fixture.WorkflowApp;

        var start = await wfApp.PostAsJsonAsync("start", new
        {
            id = $"smoke-{Guid.NewGuid():N}",
            shipName = "USS Enterprise NCC-1701-D",
            diagnosticsDate = "2370-04-08",
            engineerName = "Geordi La Forge",
        }, ct);
        Assert.Equal(HttpStatusCode.OK, start.StatusCode);
        var instanceId = (await start.Content.ReadFromJsonAsync<Started>(Json, ct))!.InstanceId;
        Assert.False(string.IsNullOrWhiteSpace(instanceId));

        var status = await WaitForCompletedAsync(wfApp, instanceId, ct);

        Assert.Equal("USS Enterprise NCC-1701-D", status.Output!.ShipName);
        Assert.Contains("Bridge notification for the USS Enterprise NCC-1701-D", status.Output.BridgeNotification);
    }

    // Polls the status endpoint and keeps the last answer, so a failure says what the workflow looked like.
    private static async Task<Status> WaitForCompletedAsync(HttpClient wfApp, string instanceId, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(90);
        string last = "no response yet";
        while (true)
        {
            try
            {
                var response = await wfApp.GetAsync($"status/{instanceId}", ct);
                var body = await response.Content.ReadAsStringAsync(ct);
                last = $"{(int)response.StatusCode} {body}";
                if (response.IsSuccessStatusCode)
                {
                    var status = JsonSerializer.Deserialize<Status>(body, Json)!;
                    if (status.State.RuntimeStatus == Completed)
                    {
                        return status;
                    }
                }
            }
            catch (HttpRequestException ex)
            {
                last = ex.Message;
            }

            if (DateTime.UtcNow >= deadline)
            {
                Assert.Fail($"Timed out waiting for the workflow to complete. Last status response: {last}");
            }
            await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        }
    }
}

public sealed class AppHostFixture : IAsyncLifetime
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(5);

    // Model names of the resources in AppHost.cs. Every one must be healthy, so a Dapr
    // component that doesn't load (the sidecar exits) or a dashboard that can't start fails the run here.
    private static readonly string[] Resources =
        ["cache", "wf-app-dapr-cli", "wf-app", "diagrid-dashboard"];

    private DistributedApplication? _app;

    public HttpClient WorkflowApp { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;

        // The testing builder randomizes ports by default. The Dapr state component in
        // EnterpriseDiagnostics.AppHost/Resources points at localhost:16379, so keep the fixed ports.
        var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.EnterpriseDiagnostics_AppHost>(
            ["DcpPublisher:RandomizePorts=false"], ct);
        _app = await appHost.BuildAsync(ct);
        await _app.StartAsync(ct);

        using var startup = CancellationTokenSource.CreateLinkedTokenSource(ct);
        startup.CancelAfter(StartupTimeout);
        foreach (var resource in Resources)
        {
            try
            {
                await _app.ResourceNotifications.WaitForResourceHealthyAsync(resource, startup.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException($"Resource '{resource}' was not healthy within {StartupTimeout}.");
            }
        }

        WorkflowApp = _app.CreateHttpClient("wf-app", "http");
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }
}
