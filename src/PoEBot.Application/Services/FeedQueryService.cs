using PoEBot.Application.Models;
using PoEBot.Application.Ports;
using PoEBot.Domain;

namespace PoEBot.Application.Services;

public sealed class FeedQueryService
{
    private readonly IFeedQueryRepository _feed;

    public FeedQueryService(IFeedQueryRepository feed)
    {
        _feed = feed;
    }

    public Task<IReadOnlyList<FeedOffer>> GetFeedAsync(
        UserId ownerId,
        int limit,
        CancellationToken cancellationToken)
    {
        var boundedLimit = Math.Clamp(limit, 1, 500);
        return _feed.GetFeedAsync(ownerId, boundedLimit, cancellationToken);
    }
}
