using PoEBot.Application.Models;
using PoEBot.Application.Ports;
using PoEBot.Domain;

namespace PoEBot.Application.Services;

public sealed class LotJourneyQueryService
{
    private readonly ILotJourneyQueryRepository _journeys;

    public LotJourneyQueryService(ILotJourneyQueryRepository journeys)
    {
        _journeys = journeys;
    }

    public async Task<IReadOnlyList<LotJourney>> GetRecentAsync(
        UserId ownerId,
        SearchProfileId? profileId,
        int limit,
        CancellationToken cancellationToken)
    {
        var boundedLimit = Math.Clamp(limit, 1, 500);
        var facts = await _journeys.GetRecentAsync(
            ownerId,
            profileId,
            boundedLimit,
            cancellationToken);
        return facts.Select(LotJourneyBuilder.Build).ToArray();
    }
}
