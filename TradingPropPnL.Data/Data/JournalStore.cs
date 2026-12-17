using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TradingPropPnL.Core.Models;
using TradingPropPnL.Core.Services;
namespace TradingPropPnL.Data;

public sealed class JournalRow
{
    public long BelegNummer { get; set; }
    public string EventKey { get; set; } = "";
    public string Payload { get; set; } = "";
}
public sealed class TradingDbContext(DbContextOptions<TradingDbContext> options) : DbContext(options)
{
    public DbSet<JournalRow> Journal => Set<JournalRow>();
    protected override void OnModelCreating(ModelBuilder b)
    {
        var e = b.Entity<JournalRow>(); e.ToTable("Journal", t => t.HasTrigger("journal_immutable"));
        e.HasKey(x => x.BelegNummer); e.Property(x => x.BelegNummer).ValueGeneratedNever();
        e.Property(x => x.EventKey).HasMaxLength(300).IsRequired(); e.HasIndex(x => x.EventKey).IsUnique(); e.Property(x => x.Payload).IsRequired();
    }
    private void Protect() { if (ChangeTracker.Entries<JournalRow>().Any(x => x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Posted journal is immutable"); }
    public override int SaveChanges(bool acceptAllChangesOnSuccess) { Protect(); return base.SaveChanges(acceptAllChangesOnSuccess); }
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default) { Protect(); return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken); }
}
public sealed class EfJournalStore(DbContextOptions<TradingDbContext> options) : IJournalStore
{
    public static DbContextOptions<TradingDbContext> Options(string provider, string connection)
    {
        var b = new DbContextOptionsBuilder<TradingDbContext>();
        switch (provider.ToLowerInvariant()) { case "sqlite": b.UseSqlite(connection); break; case "postgres": b.UseNpgsql(connection); break; case "sqlserver": b.UseSqlServer(connection); break; default: throw new ArgumentException("Unknown provider"); }
        return b.Options;
    }
    public async Task InitializeAsync()
    {
        await using var db = new TradingDbContext(options); await db.Database.EnsureCreatedAsync();
        string[] statements = db.Database.ProviderName switch
        {
            "Microsoft.EntityFrameworkCore.Sqlite" => [
                "CREATE TRIGGER IF NOT EXISTS journal_immutable_update BEFORE UPDATE ON Journal BEGIN SELECT RAISE(ABORT, 'Immutable journal'); END;",
                "CREATE TRIGGER IF NOT EXISTS journal_immutable_delete BEFORE DELETE ON Journal BEGIN SELECT RAISE(ABORT, 'Immutable journal'); END;",
                "CREATE TRIGGER IF NOT EXISTS journal_sequence BEFORE INSERT ON Journal WHEN NEW.BelegNummer != (SELECT COALESCE(MAX(BelegNummer),0)+1 FROM Journal) BEGIN SELECT RAISE(ABORT, 'Invalid document sequence'); END;"],
            "Npgsql.EntityFrameworkCore.PostgreSQL" => [
                "CREATE OR REPLACE FUNCTION journal_protect() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'Immutable journal'; END; $$;",
                "CREATE OR REPLACE FUNCTION journal_sequence_guard() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN PERFORM pg_advisory_xact_lock(847218); IF NEW.\"BelegNummer\" <> (SELECT COALESCE(MAX(\"BelegNummer\"),0)+1 FROM \"Journal\") THEN RAISE EXCEPTION 'Invalid document sequence'; END IF; RETURN NEW; END; $$;",
                "CREATE OR REPLACE TRIGGER journal_immutable BEFORE UPDATE OR DELETE ON \"Journal\" FOR EACH ROW EXECUTE FUNCTION journal_protect();",
                "CREATE OR REPLACE TRIGGER journal_no_truncate BEFORE TRUNCATE ON \"Journal\" FOR EACH STATEMENT EXECUTE FUNCTION journal_protect();",
                "CREATE OR REPLACE TRIGGER journal_sequence BEFORE INSERT ON \"Journal\" FOR EACH ROW EXECUTE FUNCTION journal_sequence_guard();"],
            "Microsoft.EntityFrameworkCore.SqlServer" => [
                "CREATE OR ALTER TRIGGER journal_immutable ON dbo.Journal INSTEAD OF UPDATE, DELETE AS BEGIN THROW 51000, 'Immutable journal', 1; END;",
                "CREATE OR ALTER TRIGGER journal_sequence ON dbo.Journal AFTER INSERT AS BEGIN SET NOCOUNT ON; IF (SELECT COUNT(*) FROM inserted) <> 1 OR (SELECT MIN(BelegNummer) FROM inserted) <> (SELECT COALESCE(MAX(j.BelegNummer),0)+1 FROM dbo.Journal j WITH (UPDLOCK,HOLDLOCK) WHERE j.BelegNummer NOT IN (SELECT BelegNummer FROM inserted)) THROW 51001, 'Invalid document sequence', 1; END;"],
            _ => throw new InvalidOperationException("Unsupported provider")
        };
        foreach (var sql in statements) await db.Database.ExecuteSqlRawAsync(sql);
    }
    private static Journal Map(JournalRow r) => new(r.BelegNummer, r.EventKey, JsonSerializer.Deserialize<JournalEvent>(r.Payload) ?? throw new InvalidDataException("Invalid journal payload"));
    public async Task<IReadOnlyList<Journal>> ReadAsync(CancellationToken ct = default)
    {
        await using var db = new TradingDbContext(options); var rows = await db.Journal.AsNoTracking().OrderBy(x => x.BelegNummer).ToListAsync(ct);
        var result = rows.Select(Map).ToArray(); for (int i = 0; i < result.Length; i++) { if (result[i].BelegNummer != i + 1L) throw new InvalidDataException("Journal gap"); LedgerRules.Validate(result[i].Event); }
        return result;
    }
    public async Task<Journal> AppendAsync(string key, JournalEvent entry, CancellationToken ct = default)
    {
        LedgerRules.Validate(entry); if (string.IsNullOrWhiteSpace(key) || key.Length > 300) throw new ArgumentException("Invalid event key");
        await using var db = new TradingDbContext(options); await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (db.Database.IsNpgsql()) await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(847218)", ct);
        if (db.Database.IsSqlServer()) await db.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r = sp_getapplock @Resource='TradingPropPnL.Journal', @LockMode='Exclusive', @LockOwner='Transaction'; IF @r < 0 THROW 51002, 'Journal lock failed', 1;", ct);
        if (await db.Journal.AnyAsync(x => x.EventKey == key, ct)) throw new InvalidOperationException("Duplicate event: " + key);
        var next = (await db.Journal.MaxAsync(x => (long?)x.BelegNummer, ct) ?? 0L) + 1;
        var row = new JournalRow { BelegNummer = next, EventKey = key, Payload = JsonSerializer.Serialize(entry) };
        db.Journal.Add(row); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return Map(row);
    }
}
