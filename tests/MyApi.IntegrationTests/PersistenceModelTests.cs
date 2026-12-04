using Microsoft.EntityFrameworkCore;
using MyApi.Persistence;

namespace MyApi.IntegrationTests;

public sealed class PersistenceModelTests
{
    [Fact]
    public void Moved_migrations_are_discoverable_and_match_the_sql_server_model()
    {
        // Comparing model metadata does not connect to SQL Server.
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=localhost;Database=ModelCheck;Integrated Security=true;TrustServerCertificate=true")
            .Options;
        using var database = new ApplicationDbContext(options);

        Assert.Equal(new[] { "20260902095119_InitialSetup", "20261204082347_AddRefreshTokenFamilies" },
            database.Database.GetMigrations());
        Assert.False(database.Database.HasPendingModelChanges());
    }
}
