using Microsoft.Extensions.Logging.Abstractions;
using PoEBot.Application.Models;
using PoEBot.Application.Ports;
using PoEBot.Application.Services;
using PoEBot.Domain;

namespace PoEBot.Application.Tests;

public sealed class TravelActionTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-01-03T10:00:00Z");

    [Fact]
    public async Task Success_Path_Requests_Travel_Then_Verifies_Game_Without_Purchase()
    {
        var fixture = Fixture();
        fixture.Executor.PrepareResult = Ready(fixture.Action);

        var processed = await fixture.Processor.ProcessNextAsync(
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            CancellationToken.None);

        Assert.True(processed);
        var action = await fixture.Store.GetAsync(fixture.Action.Id, CancellationToken.None);
        Assert.NotNull(action);
        Assert.Equal(TravelActionStatus.Verified, action.Status);
        Assert.Equal(TravelTeleportSource.InitialRequest, action.TeleportAcceptedBy);
        Assert.Equal(1, fixture.Executor.PrepareCalls);
        Assert.Equal(1, fixture.Executor.InitialCalls);
        Assert.Equal(0, fixture.Executor.ContinueCalls);
        Assert.Equal(1, fixture.Game.WaitCalls);
    }

    [Fact]
    public async Task InDemand_Is_Persisted_Before_The_Single_Continue()
    {
        var fixture = Fixture();
        fixture.Executor.PrepareResult = Ready(fixture.Action);
        fixture.Executor.InitialResult = new InitialTravelRequestResult(
            InitialTravelRequestKind.InDemand,
            TravelStopCode.None);
        fixture.Executor.ContinueResult = new ContinueTravelRequestResult(
            ContinueTravelRequestKind.Accepted,
            TravelStopCode.None);

        await fixture.Processor.ProcessNextAsync(
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            CancellationToken.None);

        var action = await fixture.Store.GetAsync(fixture.Action.Id, CancellationToken.None);
        Assert.NotNull(action);
        Assert.Equal(TravelActionStatus.Verified, action.Status);
        Assert.Equal(1, fixture.Executor.InitialCalls);
        Assert.Equal(1, fixture.Executor.ContinueCalls);
        Assert.Equal(TravelTeleportSource.ContinueRequest, action.TeleportAcceptedBy);

        var markerIndex = fixture.Events.IndexOf("store:save:InDemand:InitialRequest");
        var continueIndex = fixture.Events.IndexOf("executor:continue");
        Assert.True(markerIndex >= 0);
        Assert.True(continueIndex > markerIndex);
        Assert.Single(fixture.Store.Observations);
        Assert.Equal(InDemandObservationKind.InitialRequest, fixture.Store.Observations[0].Kind);
    }

    [Fact]
    public async Task Second_InDemand_Stops_And_Never_Calls_Game_Or_Third_Request()
    {
        var fixture = Fixture();
        fixture.Executor.PrepareResult = Ready(fixture.Action);
        fixture.Executor.InitialResult = new InitialTravelRequestResult(
            InitialTravelRequestKind.InDemand,
            TravelStopCode.None);
        fixture.Executor.ContinueResult = new ContinueTravelRequestResult(
            ContinueTravelRequestKind.InDemandAgain,
            TravelStopCode.InDemandAgain);

        await fixture.Processor.ProcessNextAsync(
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            CancellationToken.None);

        var action = await fixture.Store.GetAsync(fixture.Action.Id, CancellationToken.None);
        Assert.NotNull(action);
        Assert.Equal(TravelActionStatus.Stopped, action.Status);
        Assert.Equal(TravelStopCode.InDemandAgain, action.StopCode);
        Assert.Equal(1, fixture.Executor.ContinueCalls);
        Assert.Equal(0, fixture.Game.WaitCalls);
        Assert.Equal(2, fixture.Store.Observations.Count);
    }

    [Fact]
    public async Task Timeout_After_Send_Is_Unknown_And_Automatic_Retry_Does_Not_Happen()
    {
        var fixture = Fixture();
        fixture.Executor.PrepareResult = Ready(fixture.Action);
        fixture.Executor.InitialResult = new InitialTravelRequestResult(
            InitialTravelRequestKind.Unknown,
            TravelStopCode.OperationTimedOut);

        await fixture.Processor.ProcessNextAsync(
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            CancellationToken.None);

        var action = await fixture.Store.GetAsync(fixture.Action.Id, CancellationToken.None);
        Assert.NotNull(action);
        Assert.Equal(TravelActionStatus.Unknown, action.Status);
        Assert.Equal(TravelStopCode.OperationTimedOut, action.StopCode);
        Assert.Equal(1, fixture.Executor.InitialCalls);
        Assert.False(await fixture.Processor.ProcessNextAsync(
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            CancellationToken.None));
        Assert.Equal(1, fixture.Executor.InitialCalls);
    }

    [Fact]
    public async Task Missing_Token_Or_Changed_Listing_Stops_Before_Any_Whisper()
    {
        var tokenMissing = Fixture();
        tokenMissing.Executor.PrepareResult = new TravelPreparationResult(
            TravelPreparationOutcome.Stopped,
            null,
            TravelStopCode.TokenMissing);

        await tokenMissing.Processor.ProcessNextAsync(
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            CancellationToken.None);

        var stopped = await tokenMissing.Store.GetAsync(tokenMissing.Action.Id, CancellationToken.None);
        Assert.NotNull(stopped);
        Assert.Equal(TravelStopCode.TokenMissing, stopped.StopCode);
        Assert.Equal(0, tokenMissing.Executor.InitialCalls);

        var changed = Fixture();
        var fresh = Fresh(changed.Action);
        fresh = fresh with { Price = new Money(4, fresh.Price!.Value.Currency) };
        changed.Executor.PrepareResult = new TravelPreparationResult(
            TravelPreparationOutcome.Ready,
            new PreparedTravelListing(fresh, Now.AddMinutes(5)),
            TravelStopCode.None);
        await changed.Processor.ProcessNextAsync(
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            CancellationToken.None);
        var afterChange = await changed.Store.GetAsync(changed.Action.Id, CancellationToken.None);
        Assert.NotNull(afterChange);
        Assert.Equal(TravelStopCode.PriceMismatch, afterChange.StopCode);
        Assert.Equal(0, changed.Executor.InitialCalls);
    }

    [Fact]
    public async Task Login_Required_Stops_Before_Preparation_Or_Network()
    {
        var fixture = Fixture();
        fixture.Browser.State = BrowserSessionState.LoginRequired;

        await fixture.Processor.ProcessNextAsync(
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            CancellationToken.None);

        var action = await fixture.Store.GetAsync(fixture.Action.Id, CancellationToken.None);
        Assert.NotNull(action);
        Assert.Equal(TravelStopCode.LoginRequired, action.StopCode);
        Assert.Equal(0, fixture.Executor.PrepareCalls);
        Assert.Equal(0, fixture.Executor.InitialCalls);
    }

    [Fact]
    public async Task Recovery_Closes_Interrupted_Requests_Without_Retry()
    {
        var fixture = Fixture(inFlight: true);
        var service = new TravelActionService(
            fixture.Store,
            fixture.Feed,
            fixture.Profiles,
            new FixedTimeProvider(Now),
            NullLogger<TravelActionService>.Instance);

        await service.RecoverInterruptedAsync(
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            CancellationToken.None);

        var action = await fixture.Store.GetAsync(fixture.Action.Id, CancellationToken.None);
        Assert.NotNull(action);
        Assert.Equal(TravelActionStatus.Unknown, action.Status);
        Assert.Equal(TravelStopCode.Interrupted, action.StopCode);
        Assert.Equal(0, fixture.Executor.InitialCalls);
        Assert.Null(await fixture.Store.GetNextPendingAsync(
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            CancellationToken.None));
    }

    [Fact]
    public async Task Create_Accepts_WouldPass_And_Rejects_Rejected_Or_Duplicate_Active()
    {
        var profile = TestData.Profile();
        var snapshot = TestData.Offer(profile, new ListingId("fresh"), Now);
        var offerId = OfferListingId.New();
        var decisionId = DryRunDecisionId.New();
        var offer = new FeedOffer(
            offerId,
            snapshot,
            Now,
            [new FeedProfileDecision(decisionId, profile.Id, profile.Name, DryRunOutcome.WouldPass, [], Now)]);
        var feed = new FakeFeedRepository(offer);
        var profiles = new FakeSearchProfileRepository();
        profiles.Seed(profile);
        var store = new FakeTravelActionStore();
        var service = new TravelActionService(
            store,
            feed,
            profiles,
            new FixedTimeProvider(Now),
            NullLogger<TravelActionService>.Instance);

        var created = await service.CreateAsync(
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            new CreateTravelActionCommand(offerId, profile.Id, decisionId),
            CancellationToken.None);

        Assert.True(created.IsSuccess);
        Assert.NotNull(created.Action);
        Assert.Equal(Now, created.Action.CreatedAtUtc);
        Assert.False(created.Action.AllowReadOnlyHover);
        Assert.Equal(snapshot.ItemName, created.Action.ExpectedOffer.ItemName);

        var duplicate = await service.CreateAsync(
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            new CreateTravelActionCommand(offerId, profile.Id, decisionId),
            CancellationToken.None);
        Assert.Equal(TravelActionCreateError.ActiveActionExists, duplicate.Error);

        var rejected = new FeedOffer(
            offerId,
            snapshot,
            Now,
            [new FeedProfileDecision(decisionId, profile.Id, profile.Name, DryRunOutcome.Rejected, [], Now)]);
        feed.Offer = rejected;
        var newStore = new FakeTravelActionStore();
        var rejectedService = new TravelActionService(
            newStore,
            feed,
            profiles,
            new FixedTimeProvider(Now),
            NullLogger<TravelActionService>.Instance);
        var result = await rejectedService.CreateAsync(
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            new CreateTravelActionCommand(offerId, profile.Id, decisionId),
            CancellationToken.None);
        Assert.Equal(TravelActionCreateError.DecisionIsNotWouldPass, result.Error);
    }

    private static FixtureState Fixture(bool inFlight = false)
    {
        var profileId = SearchProfileId.New();
        var action = TravelAction.Create(
            TravelActionId.New(),
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            OfferListingId.New(),
            profileId,
            DryRunDecisionId.New(),
            new TravelExpectation(
                TestData.Source,
                TestData.League,
                new ListingId("listing-1"),
                "Test item",
                "Test base",
                new Money(3, new CurrencyId("greater-exalted-orb")),
                new GoldAmount(500),
                "seller",
                Now),
            TestData.QueryJson,
            Now);
        if (inFlight)
        {
            action.BeginPreparation(Now);
            action.MarkInitialAttempt(Now);
        }

        var store = new FakeTravelActionStore();
        store.AddAsync(action, CancellationToken.None).GetAwaiter().GetResult();
        var browser = new FakeBrowserSession { State = BrowserSessionState.SignedIn };
        var executor = new FakeTravelExecutor(store.Events);
        var game = new FakeGameScreenReader(action.ExpectedOffer);
        var feed = new FakeFeedRepository();
        var profiles = new FakeSearchProfileRepository();
        var processor = new TravelActionProcessor(
            store,
            browser,
            executor,
            game,
            new FixedTimeProvider(Now),
            new TravelExecutionOptions { GameWaitTimeoutSeconds = 5 },
            NullLogger<TravelActionProcessor>.Instance);
        return new FixtureState(action, store, browser, executor, game, feed, profiles, processor);
    }

    private static TravelPreparationResult Ready(TravelAction action) =>
        new(
            TravelPreparationOutcome.Ready,
            new PreparedTravelListing(Fresh(action), Now.AddMinutes(5)),
            TravelStopCode.None);

    private static OfferSnapshot Fresh(TravelAction action) =>
        new()
        {
            SourceId = action.ExpectedOffer.SourceId,
            LeagueId = action.ExpectedOffer.LeagueId,
            ListingId = action.ExpectedOffer.ListingId,
            ItemName = action.ExpectedOffer.ItemName,
            BaseType = action.ExpectedOffer.BaseType,
            Price = action.ExpectedOffer.Price,
            GoldFee = action.ExpectedOffer.GoldFee,
            Seller = action.ExpectedOffer.Seller,
        };

    private sealed record FixtureState(
        TravelAction Action,
        FakeTravelActionStore Store,
        FakeBrowserSession Browser,
        FakeTravelExecutor Executor,
        FakeGameScreenReader Game,
        FakeFeedRepository Feed,
        FakeSearchProfileRepository Profiles,
        TravelActionProcessor Processor)
    {
        public List<string> Events => Store.Events;
    }

    private sealed class FakeFeedRepository : IFeedQueryRepository
    {
        public FakeFeedRepository(FeedOffer? offer = null)
        {
            Offer = offer;
        }

        public FeedOffer? Offer { get; set; }

        public Task<IReadOnlyList<FeedOffer>> GetFeedAsync(
            UserId ownerId,
            int limit,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FeedOffer>>(Offer is null ? [] : [Offer]);

        public Task<FeedOffer?> GetOfferAsync(
            UserId ownerId,
            OfferListingId offerListingId,
            CancellationToken cancellationToken) =>
            Task.FromResult(Offer?.Id == offerListingId ? Offer : null);
    }

    private sealed class FakeTravelActionStore : ITravelActionStore
    {
        private readonly Dictionary<TravelActionId, TravelAction> _actions = [];

        public List<string> Events { get; } = [];
        public List<InDemandObservation> Observations { get; } = [];

        public Task AddAsync(TravelAction action, CancellationToken cancellationToken)
        {
            if (_actions.Values.Any(x => x.IsActive && x.AccountId == action.AccountId))
            {
                throw new DuplicateTravelActionException();
            }

            _actions.Add(action.Id, action);
            Events.Add($"store:add:{action.Status}");
            return Task.CompletedTask;
        }

        public Task<TravelAction?> GetAsync(TravelActionId id, CancellationToken cancellationToken) =>
            Task.FromResult(_actions.TryGetValue(id, out var action) ? action : null);

        public Task<TravelAction?> GetActiveAsync(
            UserId ownerId,
            GameAccountId accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult(_actions.Values.FirstOrDefault(
                x => x.IsActive && x.OwnerId == ownerId && x.AccountId == accountId));

        public Task<TravelAction?> GetNextPendingAsync(
            UserId ownerId,
            GameAccountId accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult(_actions.Values
                .Where(x => x.Status == TravelActionStatus.Pending &&
                            x.OwnerId == ownerId &&
                            x.AccountId == accountId)
                .OrderBy(x => x.CreatedAtUtc)
                .FirstOrDefault());

        public Task<IReadOnlyList<TravelAction>> ListIncompleteAsync(
            UserId ownerId,
            GameAccountId accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TravelAction>>(_actions.Values
                .Where(x => x.IsActive && x.OwnerId == ownerId && x.AccountId == accountId)
                .ToArray());

        public Task<IReadOnlyList<TravelAction>> ListRecentAsync(
            UserId ownerId,
            int limit,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TravelAction>>(_actions.Values
                .Where(x => x.OwnerId == ownerId)
                .OrderByDescending(x => x.CreatedAtUtc)
                .Take(limit)
                .ToArray());

        public Task SaveAsync(
            TravelAction action,
            InDemandObservation? observation,
            CancellationToken cancellationToken)
        {
            _actions[action.Id] = action;
            Events.Add($"store:save:{action.Status}:{(observation?.Kind.ToString() ?? "none")}");
            if (observation is not null)
            {
                Observations.Add(observation);
            }

            return Task.CompletedTask;
        }
    }

    private sealed class FakeBrowserSession : ITravelBrowserSession
    {
        public BrowserSessionState State { get; set; }

        public Task<BrowserSessionState> GetStateAsync(
            GameAccountId accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult(State);

        public Task<BrowserSessionState> OpenAsync(
            GameAccountId accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult(State);
    }

    private sealed class FakeTravelExecutor : ITravelRequestExecutor
    {
        private readonly List<string> _events;

        public FakeTravelExecutor(List<string> events)
        {
            _events = events;
        }

        public TravelPreparationResult PrepareResult { get; set; } =
            new(TravelPreparationOutcome.Stopped, null, TravelStopCode.TokenMissing);

        public InitialTravelRequestResult InitialResult { get; set; } =
            new(InitialTravelRequestKind.Accepted, TravelStopCode.None);

        public ContinueTravelRequestResult ContinueResult { get; set; } =
            new(ContinueTravelRequestKind.Accepted, TravelStopCode.None);

        public int PrepareCalls { get; private set; }
        public int InitialCalls { get; private set; }
        public int ContinueCalls { get; private set; }

        public Task<TravelPreparationResult> PrepareAsync(
            TravelAction action,
            CancellationToken cancellationToken)
        {
            PrepareCalls++;
            _events.Add("executor:prepare");
            return Task.FromResult(PrepareResult);
        }

        public Task<InitialTravelRequestResult> SendInitialAsync(
            TravelActionId actionId,
            CancellationToken cancellationToken)
        {
            InitialCalls++;
            _events.Add("executor:initial");
            return Task.FromResult(InitialResult);
        }

        public Task<ContinueTravelRequestResult> SendContinueAsync(
            TravelActionId actionId,
            CancellationToken cancellationToken)
        {
            ContinueCalls++;
            _events.Add("executor:continue");
            return Task.FromResult(ContinueResult);
        }

        public Task AbandonAsync(TravelActionId actionId, CancellationToken cancellationToken)
        {
            _events.Add("executor:abandon");
            return Task.CompletedTask;
        }
    }

    private sealed class FakeGameScreenReader : IGameScreenReader
    {
        private readonly TravelExpectation _expected;

        public FakeGameScreenReader(TravelExpectation expected)
        {
            _expected = expected;
        }

        public int WaitCalls { get; private set; }

        public Task<GameHostCheck> CheckHostAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new GameHostCheck(GameHostState.Ready, TravelStopCode.None));

        public Task<GameObservationResult> WaitForOfferAsync(
            TravelExpectation expectedOffer,
            bool allowReadOnlyHover,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            WaitCalls++;
            return Task.FromResult(new GameObservationResult(
                new GameOfferObservation(
                    true,
                    true,
                    _expected.ItemName,
                    _expected.BaseType,
                    _expected.Price.Amount,
                    _expected.Price.Currency.Value,
                    _expected.GoldFee.Value),
                TravelStopCode.None));
        }
    }
}
