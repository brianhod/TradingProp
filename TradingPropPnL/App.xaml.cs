using System.Globalization;
using System.Windows;
namespace TradingPropPnL;
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    { var culture=CultureInfo.GetCultureInfo("de-DE"); CultureInfo.CurrentCulture=culture; CultureInfo.CurrentUICulture=culture; CultureInfo.DefaultThreadCurrentCulture=culture; CultureInfo.DefaultThreadCurrentUICulture=culture; FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage("de-DE"))); base.OnStartup(e); }
}
