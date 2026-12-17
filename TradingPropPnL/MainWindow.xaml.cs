using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using TradingPropPnL.Core.Models;
using TradingPropPnL.Services;
using TradingPropPnL.Localization;
using TradingPropPnL.ViewModels;
namespace TradingPropPnL;
public partial class MainWindow : Window
{
    private readonly TradingRuntime runtime;
    private bool closed;
    public MainWindow()
    {
        InitializeComponent();
        var directory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"TradingPropPnL"); Directory.CreateDirectory(directory);
        var provider=Environment.GetEnvironmentVariable("TRADING_DB_PROVIDER")??"sqlite";
        var connection=Environment.GetEnvironmentVariable("TRADING_DB_CONNECTION")??(provider=="sqlite"?$"Data Source={Path.Combine(directory,"journal.db")}":throw new InvalidOperationException("TRADING_DB_CONNECTION required"));
        var accountsPath=Path.Combine(AppContext.BaseDirectory,"accounts.json"); var accounts=File.Exists(accountsPath)?JsonSerializer.Deserialize<Accounts>(File.ReadAllText(accountsPath))??new():new Accounts();
        runtime=new(provider,connection,accounts); var vm=new MainViewModel(runtime,Dispatcher); DataContext=vm;
        Loaded+=async (_,_)=>await vm.StartAsync();
        Closing+=OnClosing;
    }
    private async void OnClosing(object? sender,CancelEventArgs e)
    { if(closed)return; e.Cancel=true; IsEnabled=false; try{await runtime.DisposeAsync();}catch(Exception ex){MessageBox.Show(ex.Message,LocalizationService.Instance["ShutdownWarning"]);} closed=true;Close(); }
}
