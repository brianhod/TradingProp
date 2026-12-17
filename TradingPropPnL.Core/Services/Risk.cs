using TradingPropPnL.Core.Models;
namespace TradingPropPnL.Core.Services;

public record RiskLimits(decimal Drawdown, decimal Exposure);
public record RiskView(string StrategyId, decimal IntradayPnl, decimal Peak, decimal Drawdown, decimal Exposure, decimal Utilization, string State);
public sealed class RiskEngine(RiskLimits limits)
{
    private sealed record State(DateOnly Day, decimal Baseline, decimal Peak, bool Halted, bool Warned);
    private readonly Dictionary<string, State> states = [];
    private readonly object sync = new();
    public void Seed(string id, decimal net, DateOnly day, bool halted = false) { lock (sync) states[id] = new(day, net, 0m, halted, false); }
    public bool CanTrade(string strategy) { lock (sync) return !states.TryGetValue(strategy, out var s) || !s.Halted; }
    public void HaltAll() { lock (sync) foreach (var k in states.Keys.ToArray()) states[k] = states[k] with { Halted = true }; }
    public (RiskView View, bool Kill, bool Warning) Evaluate(string id, decimal net, decimal exposure, DateOnly day)
    {
        if (limits.Drawdown <= 0m || limits.Exposure <= 0m) throw new InvalidOperationException("Positive limits required");
        lock (sync)
        {
            var s = states.GetValueOrDefault(id) ?? new(day, 0m, 0m, false, false);
            if (s.Day != day) s = new(day, net, 0m, s.Halted, false);
            var pnl = net - s.Baseline; var peak = Math.Max(s.Peak, pnl); var dd = peak - pnl;
            var use = Math.Max(dd / limits.Drawdown, exposure / limits.Exposure);
            bool kill = !s.Halted && use >= 1m; bool warn = !s.Warned && !s.Halted && use >= 0.8m && use < 1m;
            s = s with { Peak = peak, Halted = s.Halted || kill, Warned = use >= 0.8m }; states[id] = s;
            return (new(id, pnl, peak, dd, exposure, use, s.Halted ? "HALTED" : use >= 0.8m ? "WARNING" : "ACTIVE"), kill, warn);
        }
    }
    // Reset never overrides a current limit breach.
    public bool Reset(RiskView view) { lock (sync) { if (view.Utilization >= 1m || !states.TryGetValue(view.StrategyId, out var s)) return false; states[view.StrategyId] = s with { Halted = false }; return true; } }
}
