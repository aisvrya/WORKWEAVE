using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using WorkWeave.API.Data;
using WorkWeave.API.Domain.Entities;

namespace WorkWeave.SqlConsoleCheckpoint;

// Assessment 2 (C# + SQL CRUD & LINQ) + Assessment 1 Delegate/Event demonstration
public delegate void CheckpointAuditHandler(string action, string entityCode);

internal static class Program
{
    public static event CheckpointAuditHandler? OnEntityProcessed;

    private static async Task<int> Main(string[] args)
    {
        OnEntityProcessed += (action, code) =>
            Console.WriteLine($"[EVENT] {action}: {code}");

        var sqlConnectionString = Environment.GetEnvironmentVariable("CHECKPOINT_SQL_CONNECTION");
        SqliteConnection? sqliteConn = null;
        DbContextOptions<WorkWeaveDbContext> options;

        if (!string.IsNullOrWhiteSpace(sqlConnectionString))
        {
            Console.WriteLine("Mode: Connected SQL Server database (CHECKPOINT_SQL_CONNECTION).");
            options = new DbContextOptionsBuilder<WorkWeaveDbContext>()
                .UseSqlServer(sqlConnectionString)
                .Options;
        }
        else
        {
            Console.WriteLine("Mode: Isolated SQLite in-memory database (WorkWeaveDbContext schema).");
            sqliteConn = new SqliteConnection("DataSource=:memory:");
            await sqliteConn.OpenAsync();
            options = new DbContextOptionsBuilder<WorkWeaveDbContext>()
                .UseSqlite(sqliteConn)
                .Options;
        }

        try
        {
            await using var db = new CheckpointDbContext(options);
            if (sqliteConn is not null)
            {
                await db.Database.EnsureCreatedAsync();
            }

            // 1. CREATE
            var adminRole = await db.Roles.FirstOrDefaultAsync(r => r.Name == "Admin")
                ?? new Role { Name = "Admin", Description = "Checkpoint role", IsSystemRole = true };
            if (db.Entry(adminRole).State == EntityState.Detached)
            {
                db.Roles.Add(adminRole);
            }

            var actor = await db.Users.FirstOrDefaultAsync(u => u.Email == "checkpoint@workweave.local")
                ?? new User
                {
                    Role = adminRole,
                    RoleId = adminRole.Id,
                    Email = "checkpoint@workweave.local",
                    FullName = "Checkpoint Runner",
                    PasswordHash = "HASHED_PLACEHOLDER"
                };
            if (db.Entry(actor).State == EntityState.Detached)
            {
                db.Users.Add(actor);
            }

            var wf1 = new WorkflowDefinition
            {
                Code = $"CHK_FIN_{Guid.NewGuid():N}"[..16],
                Name = "Checkpoint Invoice Audit",
                Category = "Finance",
                CreatedByUser = actor,
                CreatedByUserId = actor.Id,
                IsActive = true
            };
            var wf2 = new WorkflowDefinition
            {
                Code = $"CHK_HR_{Guid.NewGuid():N}"[..15],
                Name = "Checkpoint Leave Audit",
                Category = "HR",
                CreatedByUser = actor,
                CreatedByUserId = actor.Id,
                IsActive = true
            };

            db.WorkflowDefinitions.AddRange(wf1, wf2);
            await db.SaveChangesAsync();
            OnEntityProcessed?.Invoke("CREATE", wf1.Code);
            OnEntityProcessed?.Invoke("CREATE", wf2.Code);

            // 2. READ + LINQ (method & query syntax, filtering, projection, grouping, aggregation)
            var activeSummaries = await db.WorkflowDefinitions
                .AsNoTracking()
                .Where(w => w.IsActive)
                .OrderBy(w => w.Category)
                .ThenBy(w => w.Name)
                .Select(w => new { w.Code, w.Name, w.Category })
                .ToListAsync();

            var groupedByCategory = (
                from w in activeSummaries
                group w by w.Category ?? "Uncategorized" into grp
                orderby grp.Count() descending
                select new { Category = grp.Key, Count = grp.Count() }
            ).ToList();

            Console.WriteLine($"Active workflows read: {activeSummaries.Count}");
            foreach (var row in groupedByCategory)
            {
                Console.WriteLine($"  Category={row.Category}, Count={row.Count}");
            }

            // 3. UPDATE
            wf1.Name = "Checkpoint Invoice Audit (Updated)";
            wf1.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            OnEntityProcessed?.Invoke("UPDATE", wf1.Code);

            // 4. DELETE (clean up isolated checkpoint records)
            db.WorkflowDefinitions.RemoveRange(wf1, wf2);
            await db.SaveChangesAsync();
            OnEntityProcessed?.Invoke("DELETE", $"{wf1.Code},{wf2.Code}");

            Console.WriteLine("Assessment 2 CRUD + LINQ checkpoint succeeded.");
            return 0;
        }
        finally
        {
            if (sqliteConn is not null)
            {
                await sqliteConn.DisposeAsync();
            }
        }
    }

    private sealed class CheckpointDbContext(DbContextOptions<WorkWeaveDbContext> options)
        : WorkWeaveDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            if (Database.IsSqlite())
            {
                var dtoConverter = new DateTimeOffsetToBinaryConverter();
                foreach (var entityType in modelBuilder.Model.GetEntityTypes())
                {
                    foreach (var prop in entityType.GetProperties())
                    {
                        if (string.Equals(prop.GetColumnType(), "nvarchar(max)", StringComparison.OrdinalIgnoreCase))
                        {
                            prop.SetColumnType("TEXT");
                        }
                        if (prop.IsConcurrencyToken && prop.ClrType == typeof(byte[]))
                        {
                            prop.ValueGenerated = ValueGenerated.Never;
                            prop.SetColumnType("BLOB");
                        }
                        if (prop.ClrType == typeof(DateTimeOffset) || prop.ClrType == typeof(DateTimeOffset?))
                        {
                            prop.SetValueConverter(dtoConverter);
                        }
                    }
                }
            }
        }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            foreach (var entry in ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified))
            {
                foreach (var prop in entry.Properties.Where(p => p.Metadata.IsConcurrencyToken && p.Metadata.ClrType == typeof(byte[])))
                {
                    prop.CurrentValue = Guid.NewGuid().ToByteArray()[..8];
                }
            }
            return base.SaveChangesAsync(cancellationToken);
        }
    }
}
