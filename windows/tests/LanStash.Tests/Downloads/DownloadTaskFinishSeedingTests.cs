using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using LanStash.App.Features.Downloads;
using LanStash.Domain;
using LanStash.Infrastructure;

namespace LanStash.Tests.Downloads;

public sealed class DownloadTaskFinishSeedingTests
{
    [Fact]
    public async Task FinishSeedingRunsStartStatusPollingAndStopThenConfirmsFinishedReadback()
    {
        using var fixture = new Fixture { StatusPollsBeforeFinish = 2 };
        var task = Assert.Single((await fixture.Repository.ListTasksAsync(0, 100)).Tasks);

        var outcome = await fixture.Repository.ControlTaskAsync(
            new(fixture.Profile.Id, task, DownloadTaskControlAction.FinishSeeding));

        Assert.Equal(MutationResultStatus.ConfirmedSuccess, outcome.Result.Status);
        Assert.NotNull(outcome.Task);
        Assert.Equal(DownloadTaskState.Finished, outcome.Task!.State);
        Assert.Equal(new[] { "start", "status", "status", "status", "stop" }, fixture.CompleteCalls.Select(call => call["method"]));
        Assert.Equal("[\"1\"]", fixture.CompleteCalls[0]["id"]);
        Assert.Equal("\"async-complete-1\"", fixture.CompleteCalls[1]["task_id"]);
        Assert.Equal("\"async-complete-1\"", fixture.CompleteCalls[^1]["task_id"]);
        Assert.All(fixture.CompleteCalls, call =>
        {
            Assert.Equal("SYNO.DownloadStation2.Task.Complete", call["api"]);
            Assert.Equal("1", call["version"]);
        });
    }

    [Fact]
    public async Task StatusFailureStillCleansUpWithStopAndPreservesOriginalFailure()
    {
        using var fixture = new Fixture { StatusApiError = 405, StopApiError = 500 };
        var task = Assert.Single((await fixture.Repository.ListTasksAsync(0, 100)).Tasks);

        var outcome = await fixture.Repository.ControlTaskAsync(
            new(fixture.Profile.Id, task, DownloadTaskControlAction.FinishSeeding));

        Assert.Equal(MutationResultStatus.ConfirmedFailure, outcome.Result.Status);
        Assert.Equal(MutationErrorCategory.Conflict, outcome.Result.ErrorCategory);
        Assert.Equal(new[] { "start", "status", "stop" }, fixture.CompleteCalls.Select(call => call["method"]));
    }

    [Fact]
    public async Task StopFailureAfterCompletedStatusNeverReportsConfirmedSuccess()
    {
        using var fixture = new Fixture
        {
            StopHttpStatus = HttpStatusCode.InternalServerError,
            TransitionToFinishedOnComplete = false,
        };
        var task = Assert.Single((await fixture.Repository.ListTasksAsync(0, 100)).Tasks);

        var outcome = await fixture.Repository.ControlTaskAsync(
            new(fixture.Profile.Id, task, DownloadTaskControlAction.FinishSeeding));

        Assert.Equal(MutationResultStatus.SubmittedButUnverified, outcome.Result.Status);
        Assert.Equal(new[] { "start", "status", "stop" }, fixture.CompleteCalls.Select(call => call["method"]));
    }

    [Theory]
    [InlineData(true, MutationResultStatus.ConfirmedSuccess)]
    [InlineData(false, MutationResultStatus.SubmittedButUnverified)]
    public async Task StopKnownRejectionAfterCompletedStatusTriggersReadbackVerification(
        bool transitionToFinished,
        MutationResultStatus expectedStatus)
    {
        using var fixture = new Fixture
        {
            StopApiError = 404,
            TransitionToFinishedOnComplete = transitionToFinished,
        };
        var task = Assert.Single((await fixture.Repository.ListTasksAsync(0, 100)).Tasks);

        var outcome = await fixture.Repository.ControlTaskAsync(
            new(fixture.Profile.Id, task, DownloadTaskControlAction.FinishSeeding));

        Assert.Equal(expectedStatus, outcome.Result.Status);
        Assert.Equal(new[] { "start", "status", "stop" }, fixture.CompleteCalls.Select(call => call["method"]));
        if (transitionToFinished)
        {
            Assert.NotNull(outcome.Task);
            Assert.Equal(DownloadTaskState.Finished, outcome.Task!.State);
        }
    }

    [Fact]
    public async Task NonSeedingAndZeroByteTasksAreRejectedWithoutWrites()
    {
        using var fixture = new Fixture { Status = "downloading", Downloaded = 50 };
        var downloading = Assert.Single((await fixture.Repository.ListTasksAsync(0, 100)).Tasks);
        var nonSeedingOutcome = await fixture.Repository.ControlTaskAsync(
            new(fixture.Profile.Id, downloading, DownloadTaskControlAction.FinishSeeding));
        Assert.Equal(MutationResultStatus.ConfirmedFailure, nonSeedingOutcome.Result.Status);
        Assert.Equal(MutationErrorCategory.Conflict, nonSeedingOutcome.Result.ErrorCategory);
        Assert.Empty(fixture.CompleteCalls);

        using var zeroFixture = new Fixture { Status = "seeding", Downloaded = 0 };
        var zeroSeeding = Assert.Single((await zeroFixture.Repository.ListTasksAsync(0, 100)).Tasks);
        var zeroOutcome = await zeroFixture.Repository.ControlTaskAsync(
            new(zeroFixture.Profile.Id, zeroSeeding, DownloadTaskControlAction.FinishSeeding));
        Assert.Equal(MutationResultStatus.ConfirmedFailure, zeroOutcome.Result.Status);
        Assert.Equal(MutationErrorCategory.Conflict, zeroOutcome.Result.ErrorCategory);
        Assert.Empty(zeroFixture.CompleteCalls);
    }

    [Fact]
    public async Task MissingOrNonJsonCompleteCapabilityDisablesFinishSeeding()
    {
        using var missing = new Fixture(includeCompleteCapability: false);
        Assert.False(missing.Repository.CanFinishSeeding);
        var task = Assert.Single((await missing.Repository.ListTasksAsync(0, 100)).Tasks);
        var unsupported = await missing.Repository.ControlTaskAsync(
            new(missing.Profile.Id, task, DownloadTaskControlAction.FinishSeeding));
        Assert.Equal(MutationResultStatus.Unsupported, unsupported.Result.Status);
        Assert.Empty(missing.CompleteCalls);

        using var formFormat = new Fixture(completeRequestFormat: "FORM");
        Assert.False(formFormat.Repository.CanFinishSeeding);
    }

    [Fact]
    public async Task ReadbackStillSeedingRemainsSubmittedButUnverifiedAndBlocksReplay()
    {
        using var fixture = new Fixture { TransitionToFinishedOnComplete = false };
        var task = Assert.Single((await fixture.Repository.ListTasksAsync(0, 100)).Tasks);

        var first = await fixture.Repository.ControlTaskAsync(
            new(fixture.Profile.Id, task, DownloadTaskControlAction.FinishSeeding));
        Assert.Equal(MutationResultStatus.SubmittedButUnverified, first.Result.Status);
        Assert.Equal(new[] { "start", "status", "stop" }, fixture.CompleteCalls.Select(call => call["method"]));

        var second = await fixture.Repository.ControlTaskAsync(
            new(fixture.Profile.Id, task, DownloadTaskControlAction.FinishSeeding));
        Assert.Equal(MutationResultStatus.SubmittedButUnverified, second.Result.Status);
        Assert.Equal(3, fixture.CompleteCalls.Count);
    }

    [Fact]
    public async Task ViewModelBatchAndRecoveryEnforceSeedingPrechecksAndConfirmation()
    {
        using var fixture = new Fixture { Downloaded = 128 };
        using var viewModel = new DownloadStationViewModel();
        await viewModel.ActivateAsync(fixture.Repository);

        Assert.Single(viewModel.Tasks);
        viewModel.SelectTask(viewModel.Tasks[0]);
        Assert.True(viewModel.CanFinishSeedingSelectedTask);

        using var zeroFixture = new Fixture { Downloaded = 0 };
        using var zeroViewModel = new DownloadStationViewModel();
        await zeroViewModel.ActivateAsync(zeroFixture.Repository);
        zeroViewModel.SelectTask(zeroViewModel.Tasks[0]);
        Assert.False(zeroViewModel.CanFinishSeedingSelectedTask);

        using var batch = new DownloadTaskBatchViewModel(fixture.Repository);
        await batch.LoadAsync();
        Assert.True(batch.CanFinishSeeding);
        batch.SetAction(DownloadBatchAction.FinishSeeding);
        Assert.Single(batch.Choices);

        await viewModel.ControlSelectedTaskAsync(DownloadTaskControlAction.FinishSeeding);
        Assert.Equal(DownloadTaskControlNoticeKind.Success, viewModel.ControlNoticeKind);

        using var unverifiedFixture = new Fixture { TransitionToFinishedOnComplete = false };
        var task = Assert.Single((await unverifiedFixture.Repository.ListTasksAsync(0, 100)).Tasks);
        await unverifiedFixture.Repository.ControlTaskAsync(
            new(unverifiedFixture.Profile.Id, task, DownloadTaskControlAction.FinishSeeding));
        using var recovery = new DownloadRecoveryModel(unverifiedFixture.Repository);
        await recovery.LoadAsync();
        Assert.True(recovery.NeedsDangerConfirmation);
        Assert.Equal("DownloadBatchFinishSeedingWarning", recovery.NoticeKey);
    }

    private sealed class Fixture : IDisposable
    {
        public NasProfile Profile { get; } = new(Guid.NewGuid(), "Synthetic", "nas.invalid", 5001, "synthetic");
        private readonly HttpClient _http;
        private int _statusPolls;
        public DsmRepository Repository { get; }
        public string Status { get; set; } = "seeding";
        public long Downloaded { get; set; } = 100;
        public int StatusPollsBeforeFinish { get; init; }
        public int? StatusApiError { get; init; }
        public int? StopApiError { get; init; }
        public HttpStatusCode StopHttpStatus { get; init; } = HttpStatusCode.OK;
        public bool TransitionToFinishedOnComplete { get; init; } = true;
        public List<Dictionary<string, string>> CompleteCalls { get; } = [];

        public Fixture(bool includeCompleteCapability = true, string completeRequestFormat = "JSON")
        {
            _http = new(new Handler(this));
            var capabilities = new Dictionary<string, ApiCapability>(StringComparer.Ordinal)
            {
                ["SYNO.DownloadStation.Task"] = new("SYNO.DownloadStation.Task", "entry.cgi", 1, 1, "FORM"),
            };
            if (includeCompleteCapability)
            {
                capabilities["SYNO.DownloadStation2.Task.Complete"] =
                    new("SYNO.DownloadStation2.Task.Complete", "entry.cgi", 1, 1, completeRequestFormat);
            }
            Repository = new DsmRepository(
                Profile,
                new(Profile.Id, "synthetic-sid", null, null),
                new DsmApiClient(_http),
                capabilities)
            {
                DownloadCompletePollInterval = TimeSpan.Zero,
            };
        }

        private sealed class Handler(Fixture owner) : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                Assert.Empty(request.RequestUri!.Query);
                Assert.Equal("nas.invalid", request.RequestUri.Host);
                var text = await request.Content!.ReadAsStringAsync(token);
                var call = text.Split('&')
                    .Select(part => part.Split('=', 2))
                    .ToDictionary(part => WebUtility.UrlDecode(part[0]), part => WebUtility.UrlDecode(part[1]));

                if (call["api"] == "SYNO.DownloadStation.Task" && call["method"] == "list")
                {
                    var data = new JsonObject
                    {
                        ["offset"] = 0,
                        ["total"] = 1,
                        ["tasks"] = new JsonArray(new JsonObject
                        {
                            ["id"] = "1",
                            ["title"] = "Synthetic seeding task",
                            ["status"] = owner.Status,
                            ["size"] = 200,
                            ["size_downloaded"] = owner.Downloaded,
                        }),
                    };
                    return JsonResponse(HttpStatusCode.OK, new JsonObject { ["success"] = true, ["data"] = data });
                }

                if (call["api"] == "SYNO.DownloadStation2.Task.Complete")
                {
                    owner.CompleteCalls.Add(call);
                    if (call["method"] == "start")
                    {
                        return JsonResponse(HttpStatusCode.OK, new JsonObject
                        {
                            ["success"] = true,
                            ["data"] = new JsonObject { ["task_id"] = "async-complete-1" },
                        });
                    }
                    if (call["method"] == "status")
                    {
                        if (owner.StatusApiError is int statusError)
                        {
                            return JsonResponse(HttpStatusCode.OK, new JsonObject
                            {
                                ["success"] = false,
                                ["error"] = new JsonObject { ["code"] = statusError },
                            });
                        }
                        var finished = owner._statusPolls++ >= owner.StatusPollsBeforeFinish;
                        if (finished && owner.TransitionToFinishedOnComplete)
                        {
                            owner.Status = "finished";
                        }
                        return JsonResponse(HttpStatusCode.OK, new JsonObject
                        {
                            ["success"] = true,
                            ["data"] = new JsonObject { ["finish"] = finished },
                        });
                    }
                    if (call["method"] == "stop")
                    {
                        if (owner.StopHttpStatus != HttpStatusCode.OK)
                        {
                            return JsonResponse(owner.StopHttpStatus, new JsonObject());
                        }
                        if (owner.StopApiError is int stopError)
                        {
                            return JsonResponse(HttpStatusCode.OK, new JsonObject
                            {
                                ["success"] = false,
                                ["error"] = new JsonObject { ["code"] = stopError },
                            });
                        }
                        return JsonResponse(HttpStatusCode.OK, new JsonObject
                        {
                            ["success"] = true,
                            ["data"] = new JsonObject(),
                        });
                    }
                }

                throw new InvalidOperationException($"Unexpected call: {call["api"]} {call["method"]}");
            }

            private static HttpResponseMessage JsonResponse(HttpStatusCode status, JsonObject body) =>
                new(status)
                {
                    Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
                };
        }

        public void Dispose() => _http.Dispose();
    }
}
