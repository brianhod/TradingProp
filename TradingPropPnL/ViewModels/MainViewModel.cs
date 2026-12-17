using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using TradingPropPnL.Core.Models;
using TradingPropPnL.Core.Services;
using TradingPropPnL.Services;
using TradingPropPnL.Localization;
namespace TradingPropPnL.ViewModels;

public record JournalView(long BelegNummer, string Time, string Kind, string Description, decimal Amount, string Original, string Actor, IReadOnlyList<Transfer> Transfers);
public partial class MainViewModel : ObservableObject
{
    private readonly TradingRuntime runtime;
    private readonly Dispatcher dispatcher;
    [ObservableProperty] private IReadOnlyList<PositionView> positions = [];
    [ObservableProperty] private IReadOnlyList<RiskView> risks = [];
    [ObservableProperty] private IReadOnlyList<JournalView> journals = [];
    [ObservableProperty] private RiskView? selectedRisk;
    [ObservableProperty] private decimal deskNet;
    [ObservableProperty] private decimal prudent;
    [ObservableProperty] private decimal exposure;
    [ObservableProperty] private decimal netFees;
    [ObservableProperty] private string status = "";
    [ObservableProperty] private string berater = "";
    [ObservableProperty] private string mandant = "";
    [ObservableProperty] private DateTime fiscalStart = new(DateTime.Today.Year, 1, 1);
    [ObservableProperty] private DateTime dateFrom = new(DateTime.Today.Year, 1, 1);
    [ObservableProperty] private DateTime dateTo = DateTime.Today;
    public ObservableCollection<string> Alerts { get; } = [];
    public MainViewModel(TradingRuntime runtime, Dispatcher dispatcher)
    {
        this.runtime = runtime;
        this.dispatcher = dispatcher;

        Status = LocalizationService.Instance["Starting"];
        LocalizationService.Instance.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LocalizationService.Language) && Alerts.Count == 0)
                Status = LocalizationService.Instance["Starting"];
        };

        runtime.Log += s => dispatcher.BeginInvoke(new Action(() => { Status = s; Alerts.Insert(0, $"{DateTime.Now:dd.MM.yyyy HH:mm:ss} | {s}"); while (Alerts.Count > 300) Alerts.RemoveAt(Alerts.Count - 1); }));

        runtime.Changed += s => dispatcher.BeginInvoke(new Action(() =>
        {
            var id = SelectedRisk?.StrategyId; Positions = s.Positions; Risks = s.Risks; SelectedRisk = Risks.FirstOrDefault(x => x.StrategyId == id);
            DeskNet = Positions.Sum(x => x.DeskNet); Prudent = Positions.Sum(x => x.Prudent); Exposure = Positions.Sum(x => x.Exposure); NetFees = Positions.Sum(x => x.NetFees);
            Journals = s.Journals.Select(j => new JournalView(j.BelegNummer, j.Event.Time.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss"), j.Event.Kind, j.Event.Description, j.DebitTotal, j.Event.Fill is { } f ? $"{f.Quantity:N2} × {f.Price:N2} {f.Instrument.Currency}; FX {j.Event.Fx?.EurPerUnit:N6}" : "", j.Event.Actor ?? "", j.Event.Transfers)).ToArray();
        }));
    }
    private async Task Safe(Func<Task> action) { try { await action(); } catch (Exception e) { Status = e.Message; Alerts.Insert(0, $"{DateTime.Now:dd.MM.yyyy HH:mm:ss} | {LocalizationService.Instance["Error"]} {e.Message}"); } }
    [RelayCommand] private Task Value() => Safe(runtime.ValueAsync);
    [RelayCommand] private Task Reset() => Safe(() => SelectedRisk is null ? throw new InvalidOperationException(LocalizationService.Instance["SelectStrategy"]) : runtime.ResetAsync(SelectedRisk.StrategyId));
    [RelayCommand] private Task Storno() => Safe(runtime.ManualAndStornoAsync);
    [RelayCommand]
    private Task Export() => Safe(async () =>
    {
        if (!int.TryParse(Berater, out int b) || !int.TryParse(Mandant, out int m)) throw new ArgumentException(LocalizationService.Instance["EnterIds"]);
        var dialog = new SaveFileDialog { FileName = "EXTF_Buchungsstapel.csv", Filter = "DATEV CSV (*.csv)|*.csv" }; if (dialog.ShowDialog() != true) return;
        await runtime.ExportAsync(dialog.FileName, new(b, m, DateOnly.FromDateTime(FiscalStart), DateOnly.FromDateTime(DateFrom), DateOnly.FromDateTime(DateTo)));
    });
    public Task StartAsync() => Safe(runtime.StartAsync);
}
