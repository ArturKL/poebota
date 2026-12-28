using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace PoEBot.Infrastructure.Persistence;

internal static class ModelBuilderExtensions
{
    public static PropertyBuilder<DateTimeOffset> HasUtcDateTimeOffsetConversion(
        this PropertyBuilder<DateTimeOffset> builder) =>
        builder.HasConversion(
            value => value.ToUnixTimeMilliseconds(),
            value => DateTimeOffset.FromUnixTimeMilliseconds(value));

    public static PropertyBuilder<DateTimeOffset?> HasUtcDateTimeOffsetConversion(
        this PropertyBuilder<DateTimeOffset?> builder) =>
        builder.HasConversion(
            value => value.HasValue ? (long?)value.Value.ToUnixTimeMilliseconds() : null,
            value => value.HasValue ? DateTimeOffset.FromUnixTimeMilliseconds(value.Value) : (DateTimeOffset?)null);
}
