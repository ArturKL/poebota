using PoEBot.Application.Models;
using PoEBot.Domain;

namespace PoEBot.Application.Ports;

public interface ILotJourneyQueryRepository
{
    Task<IReadOnlyList<LotJourneyFacts>> GetRecentAsync(
        UserId ownerId,
        SearchProfileId? profileId,
        int limit,
        CancellationToken cancellationToken);
}
