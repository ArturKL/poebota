using PoEBot.Application.Services;
using PoEBot.Domain;
using PoEBot.Game.Windows;
using PoEBot.Infrastructure.Persistence;
using PoEBot.Trade.Browser;
using PoEBot.Trade.Http;

namespace PoEBot.Architecture.Tests;

public sealed class ArchitectureTests
{
    [Fact]
    public void Domain_References_Only_Bcl()
    {
        var references = typeof(SearchProfile).Assembly.GetReferencedAssemblies()
            .Select(assembly => assembly.Name ?? string.Empty)
            .ToArray();

        foreach (var reference in references)
        {
            var allowed = reference.StartsWith("System", StringComparison.Ordinal) ||
                          reference is "netstandard" or "mscorlib";
            Assert.True(allowed, $"Domain must not reference {reference}.");
        }
    }

    [Fact]
    public void Application_Does_Not_Reference_Infrastructure_Or_Ui()
    {
        var references = typeof(PollingCoordinator).Assembly.GetReferencedAssemblies()
            .Select(assembly => assembly.Name ?? string.Empty)
            .ToArray();

        AssertDoesNotReference(references, "PoEBot.Infrastructure");
        AssertDoesNotReference(references, "PoEBot.Trade.Http");
        AssertDoesNotReference(references, "PoEBot.ControlPlane");
        AssertNoPrefix(references, "Microsoft.EntityFrameworkCore");
        AssertNoPrefix(references, "Microsoft.AspNetCore");
        AssertNoPrefix(references, "Playwright");

        foreach (var reference in references.Where(name => name.StartsWith("PoEBot.", StringComparison.Ordinal)))
        {
            Assert.Equal("PoEBot.Domain", reference);
        }
    }

    [Fact]
    public void Infrastructure_Does_Not_Reference_Ui_Or_Adapters()
    {
        var references = typeof(PoEBotDbContext).Assembly.GetReferencedAssemblies()
            .Select(assembly => assembly.Name ?? string.Empty)
            .ToArray();

        AssertDoesNotReference(references, "PoEBot.ControlPlane");
        AssertDoesNotReference(references, "PoEBot.Trade.Http");
        AssertNoPrefix(references, "Microsoft.AspNetCore");
        AssertNoPrefix(references, "Playwright");
    }

    [Fact]
    public void Trade_Http_Does_Not_Reference_Storage_Or_Ui()
    {
        var references = typeof(HttpTradeReadClient).Assembly.GetReferencedAssemblies()
            .Select(assembly => assembly.Name ?? string.Empty)
            .ToArray();

        AssertDoesNotReference(references, "PoEBot.Infrastructure");
        AssertDoesNotReference(references, "PoEBot.ControlPlane");
        AssertNoPrefix(references, "Microsoft.EntityFrameworkCore");
        AssertNoPrefix(references, "Microsoft.AspNetCore");
        AssertNoPrefix(references, "Playwright");
    }

    [Fact]
    public void Trade_Browser_Adapter_Does_Not_Reference_Storage_Or_Ui()
    {
        var references = typeof(ChromeTravelBrowser).Assembly.GetReferencedAssemblies()
            .Select(assembly => assembly.Name ?? string.Empty)
            .ToArray();

        AssertDoesNotReference(references, "PoEBot.Infrastructure");
        AssertDoesNotReference(references, "PoEBot.ControlPlane");
        AssertNoPrefix(references, "Microsoft.EntityFrameworkCore");
        AssertNoPrefix(references, "Microsoft.AspNetCore");
    }

    [Fact]
    public void Game_Adapter_Does_Not_Reference_Storage_Ui_Or_Browser_Adapter()
    {
        var references = typeof(WindowsGameScreenReader).Assembly.GetReferencedAssemblies()
            .Select(assembly => assembly.Name ?? string.Empty)
            .ToArray();

        AssertDoesNotReference(references, "PoEBot.Infrastructure");
        AssertDoesNotReference(references, "PoEBot.ControlPlane");
        AssertDoesNotReference(references, "PoEBot.Trade.Browser");
        AssertDoesNotReference(references, "PoEBot.Trade.Http");
        AssertNoPrefix(references, "Microsoft.AspNetCore");
        AssertNoPrefix(references, "Microsoft.Playwright");
    }

    private static void AssertDoesNotReference(IEnumerable<string> references, string forbidden)
    {
        foreach (var reference in references)
        {
            Assert.False(
                string.Equals(reference, forbidden, StringComparison.OrdinalIgnoreCase),
                $"Assembly must not reference {forbidden}.");
        }
    }

    private static void AssertNoPrefix(IEnumerable<string> references, string forbiddenPrefix)
    {
        foreach (var reference in references)
        {
            Assert.False(
                reference.StartsWith(forbiddenPrefix, StringComparison.OrdinalIgnoreCase),
                $"Assembly must not reference {reference}.");
        }
    }
}
