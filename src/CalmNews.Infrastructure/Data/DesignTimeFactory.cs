using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace CalmNews.Infrastructure.Data;

/// <summary>Lets "dotnet ef" create migrations without starting the application or reaching a database.</summary>
public class DesignTimeFactory : IDesignTimeDbContextFactory<CalmDbContext>
{
    public CalmDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<CalmDbContext>();
        CalmDbContext.Configure(options, "Host=localhost");
        return new CalmDbContext(options.Options);
    }
}
