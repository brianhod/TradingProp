using System.Globalization;
using System.Text;
using TradingPropPnL.Core.Models;
namespace TradingPropPnL.Core.Services;

public record DatevSettings(int Berater, int Mandant, DateOnly FiscalYearStart, DateOnly From, DateOnly To);
public static class DatevExporter
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    private static string Quote(string s) => "\"" + s.Replace("\"", "\"\"").Replace('\r', ' ').Replace('\n', ' ') + "\"";
    // EXTF v13 field profile; verify with DATEV import checker and advisor before importing.
    public static async Task ExportAsync(string path, IEnumerable<Journal> journals, DatevSettings s)
    {
        if (s.Berater is < 1001 or > 9999999 || s.Mandant is < 1 or > 99999 || s.From > s.To || s.From < s.FiscalYearStart || s.To >= s.FiscalYearStart.AddYears(1)) throw new ArgumentException("Invalid DATEV settings");
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var encoding = Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        var header = new string[31]; Array.Fill(header, "");
        header[0] = Quote("EXTF"); header[1] = "700"; header[2] = "21"; header[3] = Quote("Buchungsstapel"); header[4] = "13";
        header[5] = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture); header[7] = Quote("RE"); header[8] = Quote("TradingPropPnL");
        header[10] = s.Berater.ToString(CultureInfo.InvariantCulture); header[11] = s.Mandant.ToString(CultureInfo.InvariantCulture); header[12] = s.FiscalYearStart.ToString("yyyyMMdd", CultureInfo.InvariantCulture); header[13] = "4";
        header[14] = s.From.ToString("yyyyMMdd", CultureInfo.InvariantCulture); header[15] = s.To.ToString("yyyyMMdd", CultureInfo.InvariantCulture); header[16] = Quote("Eigenhandel DEMO"); header[18] = "1"; header[19] = "0"; header[20] = "0"; header[21] = Quote("EUR"); header[25] = Quote("04");
        var columns = new List<string>("Umsatz (ohne Soll/Haben-Kz);Soll/Haben-Kennzeichen;WKZ Umsatz;Kurs;Basis-Umsatz;WKZ Basis-Umsatz;Konto;Gegenkonto (ohne BU-Schlüssel);BU-Schlüssel;Belegdatum;Belegfeld 1;Belegfeld 2;Skonto;Buchungstext;Postensperre;Diverse Adressnummer;Geschäftspartnerbank;Sachverhalt;Zinssperre;Beleglink".Split(';'));
        for (int i = 1; i <= 8; i++) { columns.Add($"Beleginfo - Art {i}"); columns.Add($"Beleginfo - Inhalt {i}"); }
        columns.AddRange("KOST1 - Kostenstelle;KOST2 - Kostenstelle;Kost-Menge;EU-Mitgliedstaat u. UStID (Bestimmung);EU-Steuersatz (Bestimmung);Abw. Versteuerungsart;Sachverhalt L+L;Funktionsergänzung L+L;BU 49 Hauptfunktionstyp;BU 49 Hauptfunktionsnummer;BU 49 Funktionsergänzung".Split(';'));
        for (int i = 1; i <= 20; i++) { columns.Add($"Zusatzinformation - Art {i}"); columns.Add($"Zusatzinformation- Inhalt {i}"); }
        columns.AddRange("Stück;Gewicht;Zahlweise;Forderungsart;Veranlagungsjahr;Zugeordnete Fälligkeit;Skontotyp;Auftragsnummer;Buchungstyp;USt-Schlüssel (Anzahlungen);EU-Mitgliedstaat (Anzahlungen);Sachverhalt L+L (Anzahlungen);EU-Steuersatz (Anzahlungen);Erlöskonto (Anzahlungen);Herkunft-Kz;Leerfeld;KOST-Datum;SEPA-Mandatsreferenz;Skontosperre;Gesellschaftername;Beteiligtennummer;Identifikationsnummer;Zeichnernummer;Postensperre bis;Bezeichnung SoBil-Sachverhalt;Kennzeichen SoBil-Buchung;Festschreibung;Leistungsdatum;Datum Zuord. Steuerperiode;Fälligkeit;Generalumkehr;Steuersatz;Land;Abrechnungsreferenz;BVV-Position (Betriebsvermögensvergleich);EU-Mitgliedstaat u. UStID (Ursprung);EU-Steuersatz (Ursprung);Abw. Skontokonto".Split(';'));
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        var output = new List<string> { string.Join(';', header), string.Join(';', columns) };
        foreach (var j in journals.OrderBy(j => j.BelegNummer))
        {
            var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(j.Event.Time, zone).DateTime); if (date < s.From || date > s.To) continue;
            foreach (var t in j.Event.Transfers)
            {
                var r = new string[columns.Count]; Array.Fill(r, ""); r[0] = t.Amount.ToString("0.00", De); r[1] = Quote("S"); r[2] = Quote("EUR"); r[6] = t.Debit.ToString(CultureInfo.InvariantCulture); r[7] = t.Credit.ToString(CultureInfo.InvariantCulture); r[9] = date.ToString("ddMM", CultureInfo.InvariantCulture); r[10] = Quote(j.BelegNummer.ToString(CultureInfo.InvariantCulture));
                var text = j.Event.Description + " " + t.Text; r[13] = Quote(text[..Math.Min(text.Length, 60)]); if (j.Event.Fill is { } f) { r[20] = Quote("StrategyId"); r[21] = Quote(f.StrategyId); r[22] = Quote("ExecutionId"); r[23] = Quote(f.ExecutionId); }
                output.Add(string.Join(';', r));
            }
        }
        await File.WriteAllTextAsync(path, string.Join("\r\n", output) + "\r\n", encoding);
    }
}
