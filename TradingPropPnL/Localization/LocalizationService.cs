using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Data;
namespace TradingPropPnL.Localization;

public sealed class LocalizationService : INotifyPropertyChanged
{
    public static LocalizationService Instance { get; } = new();

    private static readonly Dictionary<string, (string English, string German)> Texts = new(StringComparer.Ordinal)
    {
        ["WindowTitle"] = ("TradingPropPnL | Proprietary trading · Risk & Accounting", "TradingPropPnL | Eigenhandel · Risiko & Rechnungswesen"),
        ["Simulation"] = ("● SIMULATION / NO LIVE ORDERS", "● SIMULATION / KEINE LIVE-ORDERS"),
        ["CurrencyNote"] = ("EUR functional currency · FIX lab", "EUR als funktionale Währung · FIX-Testumgebung"),
        ["Subtitle"] = ("PROPRIETARY TRADING / STRATEGY P&L / INTRADAY RISK / SKR04 DEMO", "EIGENHANDEL / STRATEGIE-G&V / INTRADAY-RISIKO / SKR04-DEMO"),
        ["DeskNet"] = ("DESK NET P&L", "NETTO-G&V HANDEL"),
        ["Prudent"] = ("HGB PRUDENT P&L", "G&V NACH HGB"),
        ["Gross"] = ("GROSS EXPOSURE", "BRUTTOEXPOSURE"),
        ["NetFees"] = ("NET EXCHANGE FEES", "NETTO-BÖRSENGEBÜHREN"),
        ["Inventory"] = ("01  INVENTORY & STRATEGY PROFITABILITY · FIFO", "01  BESTÄNDE & STRATEGIEERGEBNIS · FIFO"),
        ["Strategy"] = ("Strategy", "Strategie"),
        ["Instrument"] = ("ISIN / contract", "ISIN / Kontrakt"),
        ["Currency"] = ("CCY", "Währung"),
        ["Quantity"] = ("Qty", "Menge"),
        ["Mark"] = ("Mark", "Marktkurs"),
        ["Realized"] = ("Realized", "Realisiert"),
        ["Mtm"] = ("MtM", "MtM"),
        ["Fees"] = ("Fees", "Gebühren"),
        ["Desk"] = ("Desk net", "Netto-G&V"),
        ["PrudentCol"] = ("Prudent (HGB)", "HGB-G&V"),
        ["WriteDown"] = ("Write-down", "Abschreibung"),
        ["Reset"] = ("Risk officer reset (demo)", "Risiko-Reset (Demo)"),
        ["Risk"] = ("02  INTRADAY RISK · 1.500 € drawdown / 250.000 € exposure", "02  INTRADAY-RISIKO · 1.500 € Drawdown / 250.000 € Exposure"),
        ["Session"] = ("Session P&L", "Tages-G&V"),
        ["Peak"] = ("Peak", "Höchststand"),
        ["Drawdown"] = ("Drawdown", "Drawdown"),
        ["Exposure"] = ("Exposure", "Exposure"),
        ["Utilization"] = ("Utilization", "Auslastung"),
        ["State"] = ("State", "Status"),
        ["Valuation"] = ("HGB valuation", "HGB-Bewertung"),
        ["Storno"] = ("Test booking + reversal", "Testbuchung + STORNO"),
        ["Adviser"] = ("Adviser", "Berater"),
        ["Client"] = ("Client", "Mandant"),
        ["Fiscal"] = ("Fiscal year", "WJ-Beginn"),
        ["From"] = ("From", "Von"),
        ["To"] = ("To", "Bis"),
        ["Export"] = ("DATEV CSV", "DATEV CSV"),
        ["Journal"] = ("03  IMMUTABLE JOURNAL · latest 200", "03  UNVERÄNDERBARES JOURNAL · letzte 200"),
        ["Debit"] = ("Debit ", "Soll "),
        ["Credit"] = ("Credit ", "Haben "),
        ["Document"] = ("Doc. no.", "Beleg-Nr."),
        ["Time"] = ("Time", "Zeit"),
        ["Type"] = ("Type", "Art"),
        ["Text"] = ("Text", "Text"),
        ["DebitCredit"] = ("EUR debit/credit", "EUR Soll/Haben"),
        ["OriginalFx"] = ("Original FX", "Original / WK"),
        ["Events"] = ("04  RISK & CONNECTIVITY EVENTS", "04  RISIKO- & VERBINDUNGSEREIGNISSE"),
        ["Language"] = ("Language", "Sprache"),
        ["Starting"] = ("Starting simulation…", "Simulation wird gestartet…"),
        ["SelectStrategy"] = ("Select a strategy first", "Bitte zuerst eine Strategie auswählen"),
        ["EnterIds"] = ("Enter adviser and client IDs", "Bitte Berater- und Mandantennummer eingeben"),
        ["ShutdownWarning"] = ("Shutdown warning", "Warnung beim Beenden"),
        ["Error"] = ("ERROR", "FEHLER"),
        ["Code_ACTIVE"] = ("ACTIVE", "AKTIV"),
        ["Code_WARNING"] = ("WARNING", "WARNUNG"),
        ["Code_HALTED"] = ("HALTED", "GESTOPPT"),
        ["Code_Fill"] = ("Execution", "Ausführung"),
        ["Code_RiskKill"] = ("Risk halt", "Risikostopp"),
        ["Code_RiskReset"] = ("Risk reset", "Risiko-Reset"),
        ["Code_Manual"] = ("Manual", "Manuell"),
        ["Code_Storno"] = ("Reversal", "Storno"),
        ["Code_STORNO"] = ("Reversal", "Storno"),
        ["Code_Valuation"] = ("Valuation", "Bewertung"),
        ["Code_HgbValuation"] = ("HGB valuation", "HGB-Bewertung"),
    };
    private readonly string preferencePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TradingPropPnL", "language.txt");
    private string language = "de";
    private LocalizationService()
    {
        try { var saved = File.ReadAllText(preferencePath).Trim(); if (saved is "en" or "de") language = saved; }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Language
    {
        get => language;
        set
        {
            if (value is not ("en" or "de") || language == value) return;
            language = value;
            try { Directory.CreateDirectory(Path.GetDirectoryName(preferencePath)!); File.WriteAllText(preferencePath, value); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { } // UI still works when preferences cannot be saved.
            PropertyChanged?.Invoke(this, new(nameof(Language)));
            PropertyChanged?.Invoke(this, new("Item[]"));
        }
    }
    public string this[string key] => Translate(key, Language);
    public static string Translate(string key, string language) => Texts.TryGetValue(key, out var text) ? (language == "de" ? text.German : text.English) : key;
    public static string TranslateCode(string code, string language) => Texts.ContainsKey("Code_" + code) ? Translate("Code_" + code, language) : code;
}

public sealed class CodeTranslationConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values.Length == 2 && values[0] is string code && values[1] is string language
            ? LocalizationService.TranslateCode(code, language) : string.Empty;
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
