using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using TradingPropPnL.Core.Models;
namespace TradingPropPnL.Core.Services;

public interface IVenueExecutionFeed : IAsyncDisposable
{
    string Venue { get; }
    Task RunAsync(ChannelWriter<PropFill> writer, CancellationToken ct);
    Task CancelAllAsync(string reason, CancellationToken ct);
}
public record VenueDefinition(string Mic, string Strategy, Instrument Instrument, decimal InitialPrice);
public static class DemoVenues
{
    public static readonly VenueDefinition[] All = [
        new("XETR", "XETR-MM-ALPHA", new("DE0007236101","EUR",1m,InstrumentType.Equity), 180m),
        new("XPAR", "ENX-STATARB-01", new("FR0000120271","EUR",1m,InstrumentType.Equity), 60m),
        new("XAMS", "ENX-STATARB-01", new("NL0010273215","EUR",1m,InstrumentType.Equity), 650m),
        new("XSWX", "SIX-FXARB-01", new("CH0038863350","CHF",1m,InstrumentType.Equity), 90m),
        new("XEUR", "EUREX-FUT-01", new("DEMO-FESX-DEC","EUR",10m,InstrumentType.Future), 5000m)];
}
// Deliberately limited FIX framing over TCP; LF separates complete frames in this simulator.
public static class FixWire
{
    public const char Soh = '\u0001';
    public static string Build(string type, string sender, string target, int sequence, params (int Tag, string Value)[] fields)
    {
        var body = $"35={type}{Soh}49={sender}{Soh}56={target}{Soh}34={sequence}{Soh}52={DateTime.UtcNow:yyyyMMdd-HH:mm:ss.fff}{Soh}";
        foreach (var f in fields) { if (f.Value.Contains(Soh) || f.Value.Contains('\n') || f.Value.Any(c => c > 127)) throw new ArgumentException("Invalid FIX field"); body += $"{f.Tag}={f.Value}{Soh}"; }
        var prefix = $"8=FIX.4.4{Soh}9={Encoding.ASCII.GetByteCount(body)}{Soh}{body}";
        return prefix + $"10={Encoding.ASCII.GetBytes(prefix).Sum(b => (int)b) % 256:000}{Soh}";
    }
    public static Dictionary<int, string> Parse(string frame)
    {
        if (!frame.StartsWith("8=FIX.4.4" + Soh) || !frame.EndsWith(Soh)) throw new FormatException("Invalid FIX framing");
        var checksumStart = frame.LastIndexOf(Soh + "10=", StringComparison.Ordinal) + 1; if (checksumStart <= 0) throw new FormatException("Missing checksum");
        var fields = frame.Split(Soh, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split('=', 2)).ToDictionary(s => int.Parse(s[0], CultureInfo.InvariantCulture), s => s[1]);
        var bodyStart = frame.IndexOf(Soh, frame.IndexOf(Soh) + 1) + 1;
        if (int.Parse(fields[9], CultureInfo.InvariantCulture) != Encoding.ASCII.GetByteCount(frame[bodyStart..checksumStart]) || int.Parse(fields[10], CultureInfo.InvariantCulture) != Encoding.ASCII.GetBytes(frame[..checksumStart]).Sum(b => (int)b) % 256) throw new FormatException("FIX length/checksum mismatch");
        return fields;
    }
    public static string D(decimal d) => d.ToString(CultureInfo.InvariantCulture);
    public static decimal N(Dictionary<int, string> f, int tag) => decimal.Parse(f[tag], CultureInfo.InvariantCulture);
}
public sealed class MultiVenueFixSimulator : IAsyncDisposable
{
    private readonly List<TcpListener> listeners = [];
    private readonly List<Task> tasks = [];
    private readonly CancellationTokenSource stop = new();
    private readonly ConcurrentDictionary<PositionKey, decimal> marks = new();
    public IReadOnlyDictionary<PositionKey, decimal> Marks => marks;
    public IReadOnlyDictionary<string, int> Start(Func<string, bool> canTrade)
    {
        var ports = new Dictionary<string, int>();
        foreach (var venue in DemoVenues.All)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); listeners.Add(listener);
            ports[venue.Mic] = ((IPEndPoint)listener.LocalEndpoint).Port;
            marks[new(venue.Strategy, venue.Instrument.Isin)] = venue.InitialPrice;
            tasks.Add(ServeAsync(listener, venue, canTrade, stop.Token));
        }
        return ports;
    }
    private async Task ServeAsync(TcpListener listener, VenueDefinition v, Func<string, bool> canTrade, CancellationToken ct)
    {
        using var client = await listener.AcceptTcpClientAsync(ct); client.NoDelay = true;
        using var session = CancellationTokenSource.CreateLinkedTokenSource(ct); ct = session.Token;
        using var stream = client.GetStream(); using var reader = new StreamReader(stream, Encoding.ASCII); await using var writer = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true };
        using var gate = new SemaphoreSlim(1); int seq = 0; var rng = new Random(); var price = v.InitialPrice;
        async Task Send(string type, params (int, string)[] tags) { await gate.WaitAsync(ct); try { await writer.WriteLineAsync(FixWire.Build(type, v.Mic, "PROP", ++seq, tags).AsMemory(), ct); } finally { gate.Release(); } }
        async Task Receive()
        {
            while (await reader.ReadLineAsync(ct) is { } line)
            {
                var f = FixWire.Parse(line); if (f[35] == "q" && f[530] == "7") await Send("r", (11, f[11]), (530, "7"), (531, "7"), (532, "0"), (58, "SIMULATED ACK - NO LIVE ORDERS"));
            }
        }
        async Task Generate()
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(rng.Next(550, 1400), ct); price = Math.Max(0.01m, price + rng.Next(-12, 13) * v.InitialPrice / 10000m); price = Money.Round(price);
                marks[new(v.Strategy, v.Instrument.Isin)] = price;
                if (!canTrade(v.Strategy)) continue;
                var quantity = v.Instrument.Type == InstrumentType.Future ? 1m : rng.Next(1, 21);
                await Send("8", (17, Guid.NewGuid().ToString("N")), (150, "F"), (39, "2"), (54, rng.Next(2) == 0 ? "1" : "2"), (48, v.Instrument.Isin), (22, "4"), (31, FixWire.D(price)), (32, FixWire.D(quantity)), (15, v.Instrument.Currency), (9001, v.Strategy), (9002, FixWire.D(quantity * 0.015m)), (9003, FixWire.D(rng.Next(2) == 0 ? quantity * 0.005m : 0m)), (60, DateTime.UtcNow.ToString("yyyyMMdd-HH:mm:ss.fff", CultureInfo.InvariantCulture)));
            }
        }
        var receive = Receive(); var generate = Generate();
        try { var done = await Task.WhenAny(receive, generate); await done; }
        finally { session.Cancel(); try { await Task.WhenAll(receive, generate); } catch (OperationCanceledException) when (session.IsCancellationRequested) { } }
    }
    public async ValueTask DisposeAsync() { stop.Cancel(); foreach (var l in listeners) l.Stop(); try { await Task.WhenAll(tasks); } catch (OperationCanceledException) { } catch (SocketException) { } catch (IOException) { } stop.Dispose(); }
}
public class FixDropCopyFeed(string venue, string host, int port, Action<string> log) : IVenueExecutionFeed
{
    public string Venue => venue; private TcpClient? client; private StreamWriter? output; private readonly SemaphoreSlim sendGate = new(1); private int sequence;
    public async Task RunAsync(ChannelWriter<PropFill> writer, CancellationToken ct)
    {
        client = new TcpClient(); await client.ConnectAsync(host, port, ct); client.NoDelay = true;
        var stream = client.GetStream(); using var input = new StreamReader(stream, Encoding.ASCII); output = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true };
        log($"{Venue}: simulator connected");
        while (await input.ReadLineAsync(ct) is { } line)
        {
            var f = FixWire.Parse(line);
            if (f[35] == "r") { log($"{Venue}: SIM cancel report {f[11]} (531={f[531]})"); continue; }
            if (f[35] != "8" || f[150] != "F") continue;
            var d = DemoVenues.All.Single(x => x.Mic == Venue);
            if (f[48] != d.Instrument.Isin || f[15] != d.Instrument.Currency || f[9001] != d.Strategy || f[54] is not ("1" or "2")) throw new FormatException("Unexpected simulated instrument or side");
            var time = DateTimeOffset.ParseExact(f[60], "yyyyMMdd-HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
            await writer.WriteAsync(new(Venue, f[17], d.Strategy, d.Instrument, f[54] == "1" ? Side.Buy : Side.Sell, FixWire.N(f, 32), FixWire.N(f, 31), FixWire.N(f, 9002), FixWire.N(f, 9003), time), ct);
        }
        if (!ct.IsCancellationRequested) throw new IOException($"{Venue}: feed disconnected");
    }
    public async Task CancelAllAsync(string reason, CancellationToken ct)
    {
        await sendGate.WaitAsync(ct); try
        {
            var w = output ?? throw new InvalidOperationException("Not connected");
            await w.WriteLineAsync(FixWire.Build("q", "PROP", Venue, ++sequence, (11, Guid.NewGuid().ToString("N")), (530, "7"), (60, DateTime.UtcNow.ToString("yyyyMMdd-HH:mm:ss.fff", CultureInfo.InvariantCulture))).AsMemory(), ct); log($"{Venue}: 35=q / 530=7 SENT (simulator)");
        }
        finally { sendGate.Release(); }
    }
    public ValueTask DisposeAsync() { client?.Dispose(); return ValueTask.CompletedTask; }
}
public sealed class XetraFeed(int port, Action<string> log) : FixDropCopyFeed("XETR", "127.0.0.1", port, log) { }
public sealed class EuronextFeed(string mic, int port, Action<string> log) : FixDropCopyFeed(mic, "127.0.0.1", port, log) { }
public sealed class SixFeed(int port, Action<string> log) : FixDropCopyFeed("XSWX", "127.0.0.1", port, log) { }
public sealed class EurexFeed(int port, Action<string> log) : FixDropCopyFeed("XEUR", "127.0.0.1", port, log) { }
// Integration boundary for external broker-specific gateways. Not native SDK connectivity.
// A trusted local sidecar translates broker callbacks into newline-delimited PropFill JSON.
public abstract class NormalizedBrokerFeed(string venue, int port) : IVenueExecutionFeed
{
    public string Venue => venue; private TcpClient? client;
    public async Task RunAsync(ChannelWriter<PropFill> writer, CancellationToken ct)
    {
        client = new TcpClient(); await client.ConnectAsync(IPAddress.Loopback, port, ct); using var reader = new StreamReader(client.GetStream());
        while (await reader.ReadLineAsync(ct) is { } line) { var fill = JsonSerializer.Deserialize<PropFill>(line) ?? throw new FormatException("Invalid bridge fill"); if (fill.Venue != Venue) throw new FormatException("Venue mismatch"); await writer.WriteAsync(fill, ct); }
        if (!ct.IsCancellationRequested) throw new IOException("Bridge disconnected");
    }
    public Task CancelAllAsync(string reason, CancellationToken ct) => Task.FromException(new NotSupportedException($"{Venue} native cancellation not implemented; do not connect to live trading"));
    public ValueTask DisposeAsync() { client?.Dispose(); return ValueTask.CompletedTask; }
}
public sealed class InteractiveBrokersFeed(int port) : NormalizedBrokerFeed("IBKR", port) { }
public sealed class CTraderFeed(int port) : NormalizedBrokerFeed("CTRADER", port) { }
public sealed class MetaTrader5Feed(int port) : NormalizedBrokerFeed("MT5", port) { }
