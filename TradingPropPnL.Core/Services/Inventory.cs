using TradingPropPnL.Core.Models;
namespace TradingPropPnL.Core.Services;

public sealed class Position
{
    public Instrument Instrument { get; }
    public PositionKey Key { get; }
    public List<Lot> Lots { get; } = [];
    public decimal Realized { get; private set; }
    public decimal Fees { get; private set; }
    public decimal Mark { get; private set; }
    public decimal MarkFx { get; private set; }
    public decimal WriteDown { get; set; }
    public Position(PositionKey key, Instrument instrument) { Key = key; Instrument = instrument; }
    public Position Copy()
    {
        var p = new Position(Key, Instrument) { Realized = Realized, Fees = Fees, Mark = Mark, MarkFx = MarkFx, WriteDown = WriteDown };
        p.Lots.AddRange(Lots); return p;
    }
    public void SetMark(decimal price, decimal fx) { if (price <= 0m || fx <= 0m) throw new ArgumentOutOfRangeException(); Mark = price; MarkFx = fx; }
    public PositionView View()
    {
        decimal u = Lots.Sum(l => Instrument.Type == InstrumentType.Future
            ? l.Quantity * (Mark - l.EntryPrice) * Instrument.Multiplier * MarkFx
            : Math.Sign(l.Quantity) * (Math.Abs(l.Quantity) * Mark * Instrument.Multiplier * MarkFx - l.RemainingBasisEur));
        return new(Key.StrategyId, Key.Isin, Instrument.Currency, Instrument.Type, Lots.Sum(l => l.Quantity), Mark,
            Realized, u, Fees, Lots.Sum(l => Math.Abs(l.Quantity)) * Mark * Instrument.Multiplier * MarkFx, WriteDown);
    }
    public Transfer[] Apply(PropFill f, FxQuote fx, Accounts a)
    {
        if (f.PositionKey != Key || f.Instrument != Instrument || f.Quantity <= 0m || f.Price <= 0m || Instrument.Multiplier <= 0m || f.Fee < 0m || f.Rebate < 0m || fx.EurPerUnit <= 0m || fx.Currency != Instrument.Currency || (fx.Currency == "EUR" && fx.EurPerUnit != 1m) || !Enum.IsDefined(f.Side)) throw new ArgumentException("Invalid fill or FX");
        var lines = new List<Transfer>();
        void Post(int debit, int credit, decimal amount, string text) { amount = Money.Round(amount); if (amount > 0m) lines.Add(new(debit, credit, amount, text)); }
        void Pnl(decimal pnl) { Realized += pnl; if (pnl >= 0m) Post(a.Clearing, a.Gain, pnl, "Realisierter Gewinn"); else Post(a.Loss, a.Clearing, -pnl, "Realisierter Verlust"); }
        if (WriteDown > 0m) { Post(a.Inventory, a.Recovery, WriteDown, "Auflösung vorheriger Bewertung vor Umsatz"); WriteDown = 0m; }
        var sign = f.Side == Side.Buy ? 1 : -1;
        var remaining = f.Quantity;
        var cashLeft = Money.Round(f.Quantity * f.Price * Instrument.Multiplier * fx.EurPerUnit);
        while (remaining > 0m && Lots.Count > 0 && Math.Sign(Lots[0].Quantity) != sign)
        {
            var lot = Lots[0]; var abs = Math.Abs(lot.Quantity); var close = Math.Min(remaining, abs);
            var cash = close == remaining ? cashLeft : Money.Round(cashLeft * close / remaining);
            var basis = close == abs ? lot.RemainingBasisEur : Money.Round(lot.RemainingBasisEur * close / abs);
            if (Instrument.Type == InstrumentType.Future)
                Pnl(Money.Round(Math.Sign(lot.Quantity) * close * (f.Price - lot.EntryPrice) * Instrument.Multiplier * fx.EurPerUnit));
            else if (lot.Quantity > 0m) { Post(a.Clearing, a.Inventory, basis, "FIFO Abgang Long"); Pnl(cash - basis); }
            else { Post(a.ShortLiability, a.Clearing, basis, "FIFO Eindeckung Short"); Pnl(basis - cash); }
            if (close == abs) Lots.RemoveAt(0); else Lots[0] = lot with { Quantity = lot.Quantity + sign * close, RemainingBasisEur = lot.RemainingBasisEur - basis };
            remaining -= close; cashLeft -= cash;
        }
        if (remaining > 0m)
        {
            Lots.Add(new(sign * remaining, f.Price, Instrument.Type == InstrumentType.Future ? 0m : cashLeft));
            if (Instrument.Type == InstrumentType.Equity)
            { if (sign > 0) Post(a.Inventory, a.Clearing, cashLeft, "Zugang Eigenbestand"); else Post(a.Clearing, a.ShortLiability, cashLeft, "Eröffnung Short"); }
        }
        var fee = Money.Round(f.Fee * fx.EurPerUnit); var rebate = Money.Round(f.Rebate * fx.EurPerUnit);
        Fees += fee - rebate; Post(a.Fees, a.Clearing, fee, "Börsengebühr"); Post(a.Clearing, a.Rebates, rebate, "Maker Rebate");
        SetMark(f.Price, fx.EurPerUnit); return lines.ToArray();
    }
    public (decimal Target, Transfer[] Transfers) Value(Accounts a)
    {
        var v = View();
        if (Instrument.Type != InstrumentType.Equity || v.Quantity <= 0m) throw new InvalidOperationException("Only long current-asset securities supported for HGB posting");
        var target = Money.Round(Math.Max(0m, -v.Unrealized)); var delta = target - WriteDown;
        Transfer[] transfers = delta > 0m ? [new(a.WriteDown, a.Inventory, delta, "Niederstwertprinzip")] : delta < 0m ? [new(a.Inventory, a.Recovery, -delta, "Wertaufholung")] : [];
        return (target, transfers);
    }
}
