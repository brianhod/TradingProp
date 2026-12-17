namespace TradingPropPnL.Core.Models;

public enum Side { Buy, Sell }
public enum InstrumentType { Equity, Future }
public record Instrument(string Isin, string Currency, decimal Multiplier, InstrumentType Type);
public record PositionKey(string StrategyId, string Isin);
public record PropFill(string Venue, string ExecutionId, string StrategyId, Instrument Instrument,
    Side Side, decimal Quantity, decimal Price, decimal Fee, decimal Rebate, DateTimeOffset Time)
{
    public string Key => $"{Venue}:{ExecutionId}";
    public PositionKey PositionKey => new(StrategyId, Instrument.Isin);
}
public record FxQuote(string Currency, decimal EurPerUnit, DateTimeOffset AsOf, string Source);
public record Lot(decimal Quantity, decimal EntryPrice, decimal RemainingBasisEur);
public record PositionView(string StrategyId, string Isin, string Currency, InstrumentType Type,
    decimal Quantity, decimal Mark, decimal Realized, decimal Unrealized, decimal NetFees, decimal Exposure,
    decimal WriteDown)
{
    public decimal DeskNet => Realized + Unrealized - NetFees;
    public decimal Prudent => Realized + Math.Min(0m, Unrealized) - NetFees;
}
// Each transfer is a balanced debit/credit pair. Monetary values are in EUR cents.
public record Transfer(int Debit, int Credit, decimal Amount, string Text);
public record JournalEvent(string Kind, DateTimeOffset Time, string Description, Transfer[] Transfers,
    PropFill? Fill = null, FxQuote? Fx = null, PositionKey? Position = null,
    decimal? Valuation = null, long? Reverses = null, string? Actor = null, string? RiskStrategy = null);
public record Journal(long BelegNummer, string EventKey, JournalEvent Event)
{
    public decimal DebitTotal => Event.Transfers.Sum(x => x.Amount);
    public decimal CreditTotal => DebitTotal;
}
public record Accounts(int Inventory = 1500, int WriteDown = 6895, int Clearing = 1800,
    int ShortLiability = 3500, int Gain = 4900, int Loss = 6300, int Fees = 6855,
    int Rebates = 4905, int Recovery = 4930)
{
    public const int ZuschreibungDefault = 4930;
}
public static class Money { public static decimal Round(decimal x) => decimal.Round(x, 2, MidpointRounding.AwayFromZero); }
