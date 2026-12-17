using TradingPropPnL.Core.Models;
namespace TradingPropPnL.Core.Services;

public interface IFxRateProvider { FxQuote GetRate(string currency, DateTimeOffset time); }
public sealed class SimulationFxProvider : IFxRateProvider
{
    public FxQuote GetRate(string currency, DateTimeOffset time) => new(currency, currency switch
    { "EUR" => 1m, "CHF" => 1.06m, _ => throw new InvalidOperationException($"No FX rate for {currency}") }, time, "SIMULATED FIXED RATE");
}
