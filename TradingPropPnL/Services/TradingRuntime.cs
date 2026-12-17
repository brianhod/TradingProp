using System.IO;
using System.Threading.Channels;
using TradingPropPnL.Core.Models;
using TradingPropPnL.Core.Services;
using TradingPropPnL.Data;
namespace TradingPropPnL.Services;

public record Snapshot(IReadOnlyList<PositionView> Positions, IReadOnlyList<RiskView> Risks, IReadOnlyList<Journal> Journals);
public sealed class TradingRuntime : IAsyncDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly SemaphoreSlim gate = new(1);
    private readonly Channel<PropFill> channel = Channel.CreateBounded<PropFill>(new BoundedChannelOptions(4096) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    private readonly RiskEngine risk = new(new(1500m, 250000m));
    private readonly MultiVenueFixSimulator simulator = new();
    private readonly List<IVenueExecutionFeed> feeds = [];
    private readonly List<Task> tasks = [];
    private readonly EfJournalStore store;
    private readonly TradingEngine engine;
    private readonly List<Journal> journal = [];
    private IReadOnlyList<RiskView> latestRisk = [];
    private volatile bool faulted;
    public event Action<string>? Log;
    public event Action<Snapshot>? Changed;
    public TradingRuntime(string provider, string connection, Accounts accounts)
    { store = new(EfJournalStore.Options(provider, connection)); engine = new(store, new SimulationFxProvider(), accounts); }
    private void Say(string s) => Log?.Invoke(s);
    private static DateOnly Today() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin")).DateTime);
    public async Task StartAsync()
    {
        await store.InitializeAsync(); await engine.RestoreAsync(); journal.AddRange(await store.ReadAsync());
        foreach (var id in DemoVenues.All.Select(x => x.Strategy).Distinct())
        {
            var last = journal.LastOrDefault(x => x.Event.RiskStrategy == id && (x.Event.Kind is "RiskKill" or "RiskReset"));
            risk.Seed(id, engine.Views().Where(x => x.StrategyId == id).Sum(x => x.DeskNet), Today(), last?.Event.Kind == "RiskKill");
        }
        var p = simulator.Start(id => !faulted && risk.CanTrade(id)); Action<string> log = Say;
        feeds.AddRange([new XetraFeed(p["XETR"], log), new EuronextFeed("XPAR", p["XPAR"], log), new EuronextFeed("XAMS", p["XAMS"], log), new SixFeed(p["XSWX"], log), new EurexFeed(p["XEUR"], log)]);
        foreach (var f in feeds) tasks.Add(Task.Run(() => Guard(() => f.RunAsync(channel.Writer, stop.Token))));
        tasks.Add(Task.Run(() => Guard(Consume))); tasks.Add(Task.Run(() => Guard(MarkLoop))); Say("SIMULATION ONLY | SQLite/PostgreSQL/SQL Server | fixed CHF FX");
    }
    private async Task Guard(Func<Task> action)
    {
        try { await action(); } catch (OperationCanceledException) when (stop.IsCancellationRequested) { } catch (Exception ex) { faulted = true; Say("FAULT — new simulated executions blocked: " + ex.Message); await Broadcast("runtime fault"); }
    }
    private async Task Broadcast(string reason)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await Task.WhenAll(feeds.Select(async f => { try { await f.CancelAllAsync(reason, timeout.Token); } catch (Exception e) { Say($"{f.Venue}: CANCEL FAILED / UNKNOWN: {e.Message}"); } }));
    }
    private async Task Consume()
    {
        await foreach (var fill in channel.Reader.ReadAllAsync(stop.Token))
        {
            await gate.WaitAsync(stop.Token); try
            {
                // A fill already executed is booked even after a kill; never discard late fills.
                if (await engine.ProcessAsync(fill, stop.Token) is { } posted) { journal.Add(posted); await Evaluate(); Publish(); }
            }
            finally { gate.Release(); }
        }
    }
    private async Task MarkLoop()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(750));
        while (await timer.WaitForNextTickAsync(stop.Token))
        {
            await gate.WaitAsync(stop.Token); try
            {
                foreach (var pos in engine.Views()) { var key = new PositionKey(pos.StrategyId, pos.Isin); if (simulator.Marks.TryGetValue(key, out var mark)) engine.Mark(key, mark, DateTimeOffset.UtcNow); }
                await Evaluate(); Publish();
            }
            finally { gate.Release(); }
        }
    }
    private async Task Evaluate()
    {
        var views = engine.Views(); var result = new List<RiskView>();
        foreach (var id in DemoVenues.All.Select(x => x.Strategy).Concat(views.Select(x => x.StrategyId)).Distinct())
        {
            var rows = views.Where(x => x.StrategyId == id); var (view, kill, warn) = risk.Evaluate(id, rows.Sum(x => x.DeskNet), rows.Sum(x => x.Exposure), Today()); result.Add(view);
            if (warn) Say($"WARNING 80%: {id} ({view.Utilization:P0})");
            if (kill)
            {
                Say($"KILL 100%: {id} ({view.Utilization:P0})");
                // Issue cancellation before waiting for database IO.
                var cancel = Broadcast(id); try { journal.Add(await store.AppendAsync("RISK:" + Guid.NewGuid(), new("RiskKill", DateTimeOffset.UtcNow, "Limit breach", [], Actor: "RiskEngine", RiskStrategy: id))); } finally { await cancel; }
            }
        }
        latestRisk = result;
    }
    private async Task ReloadJournal() { journal.Clear(); journal.AddRange(await store.ReadAsync()); }
    private void Publish() => Changed?.Invoke(new(engine.Views(), latestRisk, journal.TakeLast(200).Reverse().ToArray()));
    public async Task ValueAsync()
    { await gate.WaitAsync(); try { if (faulted) throw new InvalidOperationException("Runtime faulted"); var n = await engine.ValueAsync("Demo risk officer"); await ReloadJournal(); Say($"HGB: {n} valuation documents posted (long equities only)"); Publish(); } finally { gate.Release(); } }
    public async Task ResetAsync(string id)
    {
        await gate.WaitAsync(); try
        {
            if (faulted) throw new InvalidOperationException("Runtime faulted; investigate and reconcile before restart");
            var v = latestRisk.Single(x => x.StrategyId == id); if (v.State != "HALTED" || v.Utilization >= 1m) throw new InvalidOperationException("Reset denied: strategy not halted or current breach remains");
            journal.Add(await store.AppendAsync("RESET:" + Guid.NewGuid(), new("RiskReset", DateTimeOffset.UtcNow, "Manual reset", [], Actor: "Demo risk officer", RiskStrategy: id)));
            risk.Reset(v); await Evaluate(); Publish(); Say("Manual reset: " + id);
        }
        finally { gate.Release(); }
    }
    public async Task ManualAndStornoAsync()
    {
        await gate.WaitAsync(); try
        {
            if (faulted) throw new InvalidOperationException("Runtime faulted");
            var doc = await store.AppendAsync("MANUAL:" + Guid.NewGuid(), new("Manual", DateTimeOffset.UtcNow, "DEMO Testbuchung", [new(6855, 1800, 1m, "Test")], Actor: "Demo risk officer"));
            await engine.ReverseManualAsync(doc.BelegNummer, "Demo risk officer"); await ReloadJournal(); Publish(); Say("Test booking and linked STORNO posted");
        }
        finally { gate.Release(); }
    }
    public async Task ExportAsync(string path, DatevSettings settings)
    { await gate.WaitAsync(); try { await DatevExporter.ExportAsync(path, await store.ReadAsync(), settings); Say("DATEV demo export: " + path); } finally { gate.Release(); } }
    public async ValueTask DisposeAsync()
    {
        faulted = true; stop.Cancel(); channel.Writer.TryComplete(); foreach (var f in feeds) await f.DisposeAsync(); await simulator.DisposeAsync();
        try { await Task.WhenAll(tasks); } catch (OperationCanceledException) { }
        stop.Dispose(); gate.Dispose();
    }
}
