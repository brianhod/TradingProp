using TradingPropPnL.Core.Models;
namespace TradingPropPnL.Core.Services;

public interface IJournalStore
{
    Task<IReadOnlyList<Journal>> ReadAsync(CancellationToken ct = default);
    Task<Journal> AppendAsync(string key, JournalEvent entry, CancellationToken ct = default);
}
public static class LedgerRules
{
    public static void Validate(JournalEvent e)
    {
        if (e.Transfers.Any(t => t.Amount <= 0m || t.Amount != Money.Round(t.Amount) || t.Debit == t.Credit || t.Debit < 1000 || t.Debit > 9999 || t.Credit < 1000 || t.Credit > 9999)) throw new ArgumentException("Invalid journal transfer");
    }
    public static JournalEvent Storno(Journal original, string actor, DateTimeOffset time)
    {
        if (string.IsNullOrWhiteSpace(actor)) throw new ArgumentException("Actor required");
        return new("Storno", time, $"STORNO zu Beleg #{original.BelegNummer}", original.Event.Transfers.Select(t => new Transfer(t.Credit, t.Debit, t.Amount, "STORNO " + t.Text)).ToArray(), Reverses: original.BelegNummer, Actor: actor);
    }
}
public sealed class TradingEngine(IJournalStore store, IFxRateProvider fx, Accounts accounts)
{
    private readonly Dictionary<PositionKey, Position> positions = [];
    private readonly Dictionary<string, PropFill> executions = [];
    // Single writer: runtime serializes all operations through a gate.
    public IReadOnlyList<PositionView> Views() => positions.Values.Select(p => p.View()).ToArray();
    public async Task RestoreAsync(CancellationToken ct = default)
    {
        positions.Clear(); executions.Clear();
        foreach (var j in await store.ReadAsync(ct))
        {
            var e = j.Event;
            if (e.Fill is { } f && e.Fx is { } q) { Get(f).Apply(f, q, accounts); executions.Add(f.Key, f); }
            if (e.Position is { } k && e.Valuation is { } v) positions[k].WriteDown = v;
        }
    }
    private Position Get(PropFill f) => positions.TryGetValue(f.PositionKey, out var p) ? p : positions[f.PositionKey] = new(f.PositionKey, f.Instrument);
    public async Task<Journal?> ProcessAsync(PropFill f, CancellationToken ct = default)
    {
        if (executions.TryGetValue(f.Key, out var existing)) { if (existing != f) throw new InvalidDataException("Conflicting duplicate execution: " + f.Key); return null; }
        if (string.IsNullOrWhiteSpace(f.ExecutionId) || string.IsNullOrWhiteSpace(f.Venue) || string.IsNullOrWhiteSpace(f.StrategyId)) throw new ArgumentException("Missing execution identity");
        var p = positions.TryGetValue(f.PositionKey, out var old) ? old.Copy() : new Position(f.PositionKey, f.Instrument);
        var q = fx.GetRate(f.Instrument.Currency, f.Time); var transfers = p.Apply(f, q, accounts);
        var posted = await store.AppendAsync("FILL:" + f.Key, new("Fill", f.Time, $"{f.Venue} {f.Side} {f.Instrument.Isin}", transfers, f, q), ct);
        positions[f.PositionKey] = p; executions.Add(f.Key, f); return posted;
    }
    public void Mark(PositionKey key, decimal price, DateTimeOffset time)
    { var p = positions[key]; p.SetMark(price, fx.GetRate(p.Instrument.Currency, time).EurPerUnit); }
    public async Task<int> ValueAsync(string actor, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(actor)) throw new ArgumentException("Actor required");
        int count = 0;
        foreach (var p in positions.Values.Where(p => p.Instrument.Type == InstrumentType.Equity && p.View().Quantity > 0m))
        {
            var (target, transfers) = p.Value(accounts); if (transfers.Length == 0) continue;
            await store.AppendAsync("VAL:" + Guid.NewGuid(), new("Valuation", DateTimeOffset.UtcNow, "HGB Bewertung " + p.Key.Isin, transfers, Position: p.Key, Valuation: target, Actor: actor), ct);
            p.WriteDown = target; count++;
        }
        return count;
    }
    public async Task<Journal> ReverseManualAsync(long number, string actor, CancellationToken ct = default)
    {
        var rows = await store.ReadAsync(ct); var original = rows.Single(x => x.BelegNummer == number);
        if (original.Event.Kind != "Manual") throw new InvalidOperationException("Only manual journals can be reversed here; fills need execution corrections; valuations use revaluation.");
        return await store.AppendAsync("STORNO:" + number, LedgerRules.Storno(original, actor, DateTimeOffset.UtcNow), ct);
    }
}
