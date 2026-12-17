using TradingPropPnL.Core.Models;
using TradingPropPnL.Core.Services;
using TradingPropPnL.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Xunit;
namespace TradingPropPnL.Tests;

public class DomainTests
{
    private static readonly DateTimeOffset Time = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly Instrument Equity = new("DE0007236101", "EUR", 1m, InstrumentType.Equity);
    private static PropFill Fill(Side side, decimal qty, decimal price, Instrument? instrument = null, decimal fee = 0m, decimal rebate = 0m, string? id = null) => new("TEST", id ?? Guid.NewGuid().ToString("N"), "S1", instrument ?? Equity, side, qty, price, fee, rebate, Time);
    private static FxQuote Rate(decimal rate = 1m, string ccy = "EUR") => new(ccy, rate, Time, "TEST");
    private static Position Pos(Instrument? instrument = null) => new(new("S1", (instrument ?? Equity).Isin), instrument ?? Equity);
    [Fact]
    public void Fifo_PartialClose_RelievesOldestLot()
    {
        var p = Pos(); var a = new Accounts(); p.Apply(Fill(Side.Buy, 100m, 10m), Rate(), a); p.Apply(Fill(Side.Buy, 100m, 12m), Rate(), a);
        p.Apply(Fill(Side.Sell, 150m, 15m), Rate(), a); var v = p.View(); Assert.Equal(650m, v.Realized); Assert.Equal(50m, v.Quantity); Assert.Equal(150m, v.Unrealized); Assert.Equal(600m, p.Lots.Single().RemainingBasisEur);
    }
    [Fact]
    public void PositionFlip_LongToShortThenCover()
    {
        var p = Pos(); var a = new Accounts(); p.Apply(Fill(Side.Buy, 10m, 100m), Rate(), a); p.Apply(Fill(Side.Sell, 15m, 110m), Rate(), a);
        Assert.Equal(-5m, p.View().Quantity); Assert.Equal(100m, p.View().Realized); p.Apply(Fill(Side.Buy, 8m, 90m), Rate(), a); Assert.Equal(3m, p.View().Quantity); Assert.Equal(200m, p.View().Realized);
    }
    [Fact]
    public void Fx_OriginalCashAndFeeAreConverted()
    {
        var instrument = Equity with { Currency = "CHF" }; var p = Pos(instrument); var a = new Accounts(); var buy = p.Apply(Fill(Side.Buy, 10m, 100m, instrument, 2m, 1m), Rate(1.05m, "CHF"), a);
        Assert.Contains(buy, x => x.Debit == a.Inventory && x.Amount == 1050m); Assert.Equal(1.05m, p.View().NetFees);
        p.Apply(Fill(Side.Sell, 10m, 110m, instrument), Rate(1.10m, "CHF"), a); Assert.Equal(160m, p.View().Realized);
    }
    [Fact]
    public void Hgb_CapsGainAndPostsLossWithRecovery()
    {
        var p = Pos(); var a = new Accounts(); p.Apply(Fill(Side.Buy, 10m, 100m), Rate(), a); p.SetMark(120m, 1m);
        Assert.Equal(200m, p.View().DeskNet); Assert.Equal(0m, p.View().Prudent); Assert.Empty(p.Value(a).Transfers);
        p.SetMark(90m, 1m); var (target, entries) = p.Value(a); Assert.Equal(100m, target); Assert.Equal(new Transfer(6895, 1500, 100m, "Niederstwertprinzip"), Assert.Single(entries));
        p.WriteDown = target; Assert.Empty(p.Value(a).Transfers); p.SetMark(95m, 1m); var recovery = p.Value(a); Assert.Equal(50m, recovery.Target); Assert.Equal(50m, Assert.Single(recovery.Transfers).Amount); Assert.Equal(a.Inventory, recovery.Transfers[0].Debit);
    }
    [Fact]
    public void Futures_UseMultiplierWithoutBookingFullNotional()
    {
        var i = new Instrument("FUT", "EUR", 10m, InstrumentType.Future); var p = Pos(i); var a = new Accounts(); Assert.Empty(p.Apply(Fill(Side.Buy, 2m, 5000m, i), Rate(), a));
        p.SetMark(5010m, 1m); Assert.Equal(200m, p.View().Unrealized); Assert.Equal(100200m, p.View().Exposure); p.Apply(Fill(Side.Sell, 1m, 5020m, i), Rate(), a); Assert.Equal(200m, p.View().Realized);
    }
    [Fact]
    public void Risk_WarnsAt80AndKillsAt100_OnlyOnce()
    {
        var r = new RiskEngine(new(100m, 1000m)); var day = DateOnly.FromDateTime(Time.DateTime); r.Seed("S1", 0m, day);
        r.Evaluate("S1", 50m, 0m, day); Assert.True(r.Evaluate("S1", -30m, 0m, day).Warning); var breach = r.Evaluate("S1", -50m, 0m, day); Assert.True(breach.Kill); Assert.Equal(100m, breach.View.Drawdown); Assert.False(r.CanTrade("S1")); Assert.False(r.Reset(breach.View)); Assert.False(r.Evaluate("S1", -60m, 0m, day).Kill); var recovered = r.Evaluate("S1", 0m, 0m, day); Assert.True(r.Reset(recovered.View)); Assert.True(r.CanTrade("S1"));
        Assert.True(r.Evaluate("S2", 0m, 1000m, day).Kill);
    }
    [Fact]
    public void Fix_MassCancel_HasValidFraming()
    {
        var f = FixWire.Parse(FixWire.Build("q", "PROP", "XETR", 1, (11, "A"), (530, "7"))); Assert.Equal("q", f[35]); Assert.Equal("7", f[530]);
    }
    [Fact]
    public async Task Store_Storno_Sequence_AndDatabaseTriggers()
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db"); var connection = $"Data Source={file};Pooling=False";
        try
        {
            var options = EfJournalStore.Options("sqlite", connection); var store = new EfJournalStore(options); await store.InitializeAsync();
            var original = await store.AppendAsync("M1", new("Manual", Time, "Test", [new(6855, 1800, 12.34m, "Fee")])); var engine = new TradingEngine(store, new SimulationFxProvider(), new Accounts());
            var reverse = await engine.ReverseManualAsync(original.BelegNummer, "Officer"); Assert.Equal(1L, original.BelegNummer); Assert.Equal(2L, reverse.BelegNummer); Assert.Equal(1L, reverse.Event.Reverses); Assert.Equal(1800, reverse.Event.Transfers[0].Debit); Assert.Equal(6855, reverse.Event.Transfers[0].Credit); Assert.Equal(original.DebitTotal, reverse.CreditTotal);
            await Assert.ThrowsAsync<InvalidOperationException>(() => engine.ReverseManualAsync(1, "Officer"));
            await using var db = new TradingDbContext(options); await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync("UPDATE Journal SET Payload='bad' WHERE BelegNummer=1")); await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync("DELETE FROM Journal")); await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync("INSERT INTO Journal (BelegNummer,EventKey,Payload) VALUES (9,'bad','{}')"));
            Assert.Equal(2, (await store.ReadAsync()).Count);
        }
        finally { File.Delete(file); }
    }
    [Fact]
    public async Task Fill_Deduplication_AndRestartReplay()
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db"); try
        {
            var s = new EfJournalStore(EfJournalStore.Options("sqlite", $"Data Source={file};Pooling=False")); await s.InitializeAsync(); var e = new TradingEngine(s, new SimulationFxProvider(), new Accounts()); var f = Fill(Side.Buy, 5m, 100m, id: "1");
            Assert.NotNull(await e.ProcessAsync(f)); Assert.Null(await e.ProcessAsync(f)); await e.ProcessAsync(Fill(Side.Sell, 2m, 110m)); var r = new TradingEngine(s, new SimulationFxProvider(), new Accounts()); await r.RestoreAsync(); Assert.Equal(3m, r.Views().Single().Quantity); Assert.Equal(20m, r.Views().Single().Realized); Assert.Null(await r.ProcessAsync(f));
        }
        finally { File.Delete(file); }
    }
}
