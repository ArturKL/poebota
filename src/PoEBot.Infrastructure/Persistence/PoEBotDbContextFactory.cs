using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace PoEBot.Infrastructure.Persistence;

public sealed class PoEBotDbContextFactory : IDesignTimeDbContextFactory<PoEBotDbContext>
{
    public PoEBotDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PoEBotDbContext>()
            .UseSqlite("Data Source=poebota-design.db")
            .Options;

        return new PoEBotDbContext(options);
    }
}
