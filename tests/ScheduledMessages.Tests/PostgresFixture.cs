using Microsoft.EntityFrameworkCore;
using ScheduledMessages.Persistence;
using Testcontainers.PostgreSql;

namespace ScheduledMessages.Tests;

/// <summary>One PostgreSQL container for all the database tests, with the migration applied.</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18-alpine").Build();

    public string ConnectionString => _container.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        var options = new DbContextOptionsBuilder<SchedulingDbContext>().UseNpgsql(ConnectionString).Options;
        await using var context = new SchedulingDbContext(options);
        await context.Database.MigrateAsync();
    }

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}

// The tests of one collection run one after another, which the sweeps need: a sweep takes every due row it finds
[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "PostgreSQL";
}
