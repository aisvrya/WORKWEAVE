using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using WorkWeave.API.Data;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Entities;

namespace WorkWeave.API.Tests;

internal sealed class TestSqliteWorkWeaveDbContext(DbContextOptions<WorkWeaveDbContext> options)
    : WorkWeaveDbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        var dtoConverter = new DateTimeOffsetToBinaryConverter();
        var nullableDtoConverter = new DateTimeOffsetToBinaryConverter();

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties())
            {
                if (string.Equals(property.GetColumnType(), "nvarchar(max)", StringComparison.OrdinalIgnoreCase))
                {
                    property.SetColumnType("TEXT");
                }

                if (property.IsConcurrencyToken && property.ClrType == typeof(byte[]))
                {
                    // SQLite lacks SQL Server's automatic rowversion generator; manage tokens in SaveChanges.
                    property.ValueGenerated = ValueGenerated.Never;
                    property.SetColumnType("BLOB");
                }

                if (property.ClrType == typeof(DateTimeOffset))
                {
                    property.SetValueConverter(dtoConverter);
                }
                else if (property.ClrType == typeof(DateTimeOffset?))
                {
                    property.SetValueConverter(nullableDtoConverter);
                }
            }
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        AdvanceSqliteRowVersions();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        AdvanceSqliteRowVersions();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void AdvanceSqliteRowVersions()
    {
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified))
            {
                continue;
            }

            foreach (var prop in entry.Properties)
            {
                if (prop.Metadata.IsConcurrencyToken && prop.Metadata.ClrType == typeof(byte[]))
                {
                    prop.CurrentValue = Guid.NewGuid().ToByteArray()[..8];
                }
            }
        }
    }
}

internal sealed class SqliteTestDatabase : IAsyncDisposable
{
    public SqliteConnection Connection { get; }
    public DbContextOptions<WorkWeaveDbContext> Options { get; }
    public WorkWeaveDbContext DbContext { get; }

    private SqliteTestDatabase(
        SqliteConnection connection,
        DbContextOptions<WorkWeaveDbContext> options,
        WorkWeaveDbContext dbContext)
    {
        Connection = connection;
        Options = options;
        DbContext = dbContext;
    }

    public WorkWeaveDbContext CreateDbContext() => new TestSqliteWorkWeaveDbContext(Options);

    public static async Task<SqliteTestDatabase> CreateAsync(bool seedRoles = true)
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<WorkWeaveDbContext>()
            .UseSqlite(connection)
            .Options;

        var dbContext = new TestSqliteWorkWeaveDbContext(options);
        await dbContext.Database.EnsureCreatedAsync();

        if (seedRoles)
        {
            foreach (var (name, description) in SystemRoles.All)
            {
                dbContext.Roles.Add(new Role
                {
                    Id = Guid.NewGuid(),
                    Name = name,
                    Description = description,
                    IsSystemRole = true,
                    CreatedAtUtc = DateTimeOffset.UtcNow
                });
            }

            await dbContext.SaveChangesAsync();
        }

        return new SqliteTestDatabase(connection, options, dbContext);
    }

    public async ValueTask DisposeAsync()
    {
        await DbContext.DisposeAsync();
        await Connection.DisposeAsync();
    }
}
