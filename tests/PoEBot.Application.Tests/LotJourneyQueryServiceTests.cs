using PoEBot.Application.Models;
using PoEBot.Application.Ports;
using PoEBot.Application.Services;
using PoEBot.Domain;

namespace PoEBot.Application.Tests;

public sealed class LotJourneyQueryServiceTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-01-03T10:00:00Z");

    [Fact]
    public void Rejected_DryRun_Stops_Chain_With_Reasons()
    {
        var facts = Facts(
            DryRunOutcome.Rejected,
            [DryRunRejectionReason.PriceAboveMaximum, DryRunRejectionReason.GoldFeeAboveMaximum],
            Start.AddMilliseconds(1200),
            Start.AddMilliseconds(1550));

        var journey = LotJourneyBuilder.Build(facts);

        Assert.Equal(LotJourneyOutcome.DryRunRejected, journey.Outcome);
        Assert.Equal(3, journey.Steps.Count);
        Assert.Equal(LotJourneyStepStatus.Stopped, journey.Steps[^1].Status);
        Assert.Contains("цена выше лимита", journey.Steps[^1].Reason!);
        Assert.Contains("комиссия выше лимита", journey.Steps[^1].Reason!);
        Assert.Equal(1200, journey.Steps[1].DurationMs);
        Assert.Equal(350, journey.Steps[2].DurationMs);
        Assert.Equal(1550, journey.TotalDurationMs);
        Assert.Equal(Start.AddMilliseconds(1550), journey.LastEventAtUtc);
    }

    [Fact]
    public void WouldPass_Without_Travel_Awaits_Manual_Action()
    {
        var facts = Facts(
            DryRunOutcome.WouldPass,
            [],
            Start.AddMilliseconds(1000),
            Start.AddMilliseconds(1200));

        var journey = LotJourneyBuilder.Build(facts);

        Assert.Equal(LotJourneyOutcome.AwaitingTravel, journey.Outcome);
        var last = Assert.IsType<LotJourneyStep>(journey.Steps[^1]);
        Assert.Equal(LotJourneyStepKind.TravelRequested, last.Kind);
        Assert.Equal(LotJourneyStepStatus.Waiting, last.Status);
        Assert.Equal("Ожидает ручного запуска из лога лота.", last.Reason);
        Assert.Null(last.AtUtc);
        Assert.Null(last.DurationMs);
        Assert.Equal(1200, journey.TotalDurationMs);
    }

    [Fact]
    public void Verified_Travel_Shows_Every_Step_And_Unavailable_Purchase()
    {
        var travel = Travel(
            TravelActionStatus.Verified,
            now: Start.AddMilliseconds(1500),
            startedAt: Start.AddMilliseconds(1600),
            initialAt: Start.AddMilliseconds(1720),
            inDemandAt: Start.AddMilliseconds(2120),
            continueAt: Start.AddMilliseconds(2370),
            acceptedAt: Start.AddMilliseconds(2670),
            completedAt: Start.AddMilliseconds(2850));
        var facts = Facts(
            DryRunOutcome.WouldPass,
            [],
            Start.AddMilliseconds(1000),
            Start.AddMilliseconds(1200),
            travel);

        var journey = LotJourneyBuilder.Build(facts);

        Assert.Equal(LotJourneyOutcome.TravelVerified, journey.Outcome);
        Assert.Equal(11, journey.Steps.Count);
        Assert.Equal(
            [
                "Лот опубликован",
                "Бот получил лот",
                "Dry-run пройден",
                "Переход запрошен",
                "Подготовка браузера",
                "Запрос перехода отправлен",
                "Сайт ответил in demand",
                "Запрос continue отправлен",
                "Телепорт принят",
                "Витрина проверена",
                "Покупка и подтверждение покупки",
            ],
            journey.Steps.Select(step => step.Title).ToArray());
        Assert.Equal(
            new long?[] { null, 1000, 200, 300, 100, 120, 400, 250, 300, 180, null },
            journey.Steps.Select(step => step.DurationMs).ToArray());
        Assert.Equal(LotJourneyStepStatus.Unavailable, journey.Steps[^1].Status);
        Assert.Equal(
            "Покупка ещё не реализована в текущем срезе.",
            journey.Steps[^1].Reason);
        Assert.Equal(2850, journey.TotalDurationMs);
        Assert.Equal(Start.AddMilliseconds(2850), journey.LastEventAtUtc);
        Assert.Equal(1, journey.TravelActionCount);
    }

    [Fact]
    public void Stopped_Travel_Uses_Stop_Reason_Without_Purchase_Placeholder()
    {
        var travel = Travel(
            TravelActionStatus.Stopped,
            now: Start.AddMilliseconds(1500),
            startedAt: Start.AddMilliseconds(1600),
            initialAt: Start.AddMilliseconds(1700),
            completedAt: Start.AddMilliseconds(2000),
            stopCode: TravelStopCode.OperatorStopped);
        var facts = Facts(
            DryRunOutcome.WouldPass,
            [],
            Start.AddMilliseconds(1000),
            Start.AddMilliseconds(1200),
            travel);

        var journey = LotJourneyBuilder.Build(facts);

        Assert.Equal(LotJourneyOutcome.TravelStopped, journey.Outcome);
        var last = journey.Steps[^1];
        Assert.Equal("Переход остановлен", last.Title);
        Assert.Equal(LotJourneyStepStatus.Stopped, last.Status);
        Assert.Equal("остановлено пользователем", last.Reason);
        Assert.Equal(300, last.DurationMs);
        Assert.DoesNotContain(journey.Steps, step => step.Kind == LotJourneyStepKind.Purchase);
    }

    [Fact]
    public void InProgress_Travel_Has_Current_Step_But_No_Duration_Yet()
    {
        var travel = Travel(
            TravelActionStatus.InitialRequestInFlight,
            now: Start.AddMilliseconds(1500),
            startedAt: Start.AddMilliseconds(1600),
            initialAt: Start.AddMilliseconds(1720));
        var facts = Facts(
            DryRunOutcome.WouldPass,
            [],
            Start.AddMilliseconds(1000),
            Start.AddMilliseconds(1200),
            travel);

        var journey = LotJourneyBuilder.Build(facts);

        Assert.Equal(LotJourneyOutcome.TravelInProgress, journey.Outcome);
        var last = journey.Steps[^1];
        Assert.Equal("Запрос перехода отправлен", last.Title);
        Assert.Equal(LotJourneyStepStatus.InProgress, last.Status);
        Assert.Equal(Start.AddMilliseconds(1720), last.AtUtc);
        Assert.Null(last.DurationMs);
        Assert.Equal(Start.AddMilliseconds(1720), journey.LastEventAtUtc);
        Assert.DoesNotContain(journey.Steps, step => step.Kind == LotJourneyStepKind.Purchase);
    }

    [Fact]
    public async Task Service_Passes_Profile_Filter_And_Clamps_Limit()
    {
        var repository = new RecordingRepository
        {
            Facts =
            [
                Facts(
                    DryRunOutcome.WouldPass,
                    [],
                    Start.AddMilliseconds(1000),
                    Start.AddMilliseconds(1200)),
            ],
        };
        var service = new LotJourneyQueryService(repository);
        var profileId = TestData.Profile().Id;

        var result = await service.GetRecentAsync(
            LocalIdentity.LocalUserId,
            profileId,
            limit: 1000,
            CancellationToken.None);

        Assert.Single(result);
        Assert.Equal(profileId, repository.LastProfileId);
        Assert.Equal(500, repository.LastLimit);
        Assert.Equal(LocalIdentity.LocalUserId, repository.LastOwnerId);
    }

    private static LotJourneyFacts Facts(
        DryRunOutcome outcome,
        IReadOnlyList<DryRunRejectionReason> reasons,
        DateTimeOffset observedAt,
        DateTimeOffset evaluatedAt,
        LotTravelSnapshot? travel = null,
        int? travelCount = null) =>
        new(
            OfferListingId.New(),
            TestData.Profile().Id,
            DryRunDecisionId.New(),
            "Rings",
            TestData.Offer(TestData.Profile(), new ListingId("listing-1"), Start),
            observedAt,
            outcome,
            reasons,
            evaluatedAt,
            travel,
            travelCount ?? (travel is null ? 0 : 1));

    private static LotTravelSnapshot Travel(
        TravelActionStatus status,
        DateTimeOffset now,
        DateTimeOffset? startedAt = null,
        DateTimeOffset? initialAt = null,
        DateTimeOffset? inDemandAt = null,
        DateTimeOffset? continueAt = null,
        DateTimeOffset? acceptedAt = null,
        DateTimeOffset? completedAt = null,
        TravelStopCode stopCode = TravelStopCode.None) =>
        new(
            TravelActionId.New(),
            status,
            stopCode,
            now,
            startedAt,
            initialAt,
            inDemandAt,
            continueAt,
            acceptedAt,
            completedAt);

    private sealed class RecordingRepository : ILotJourneyQueryRepository
    {
        public IReadOnlyList<LotJourneyFacts> Facts { get; set; } = [];
        public UserId? LastOwnerId { get; private set; }
        public SearchProfileId? LastProfileId { get; private set; }
        public int LastLimit { get; private set; }

        public Task<IReadOnlyList<LotJourneyFacts>> GetRecentAsync(
            UserId ownerId,
            SearchProfileId? profileId,
            int limit,
            CancellationToken cancellationToken)
        {
            LastOwnerId = ownerId;
            LastProfileId = profileId;
            LastLimit = limit;
            return Task.FromResult(Facts);
        }
    }
}
