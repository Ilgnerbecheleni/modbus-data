using System.Windows.Forms;
using MiniScada.Application.Alerts;
using MiniScada.Application.Modbus;
using MiniScada.Application.Services;
using MiniScada.Infrastructure.Email;
using MiniScada.Infrastructure.Modbus;
using MiniScada.Infrastructure.Persistence;
using MiniScada.Infrastructure.Projects;
using FormsApplication = System.Windows.Forms.Application;

namespace MiniScada.Desktop;

internal static class Program
{
    // STA (single-threaded apartment) é exigência do Windows Forms e do WebView2.
    [STAThread]
    private static void Main()
    {
        // Duas cópias abertas comandariam o mesmo CLP e disputariam os mesmos arquivos.
        using var instance = new Mutex(initiallyOwned: true, @"Local\MiniScada", out var isFirst);
        ApplicationConfiguration.Initialize();
        if (!isFirst)
        {
            MessageBox.Show("O Mini-Supervisório já está aberto.", "Mini-Supervisório", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var dataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiniScada");
        FormsApplication.Run(new MainForm(dataDirectory, files => Compose(dataDirectory, files)));
    }

    /// <summary>
    /// Raiz de composição: o único lugar que conhece as classes concretas. As demais recebem
    /// interfaces pelo construtor, que é a injeção de dependência feita à mão.
    /// </summary>
    private static (ScadaService, BridgeRouter) Compose(string dataDirectory, IFilePicker files)
    {
        var time = TimeProvider.System;
        var log = new EventLog(time);
        var scada = new ScadaService(
            new JsonProjectStore(dataDirectory, new DpapiSecretProtector(), log),
            new DataRepositoryFactory(dataDirectory),
            new PlantSimulator(),
            new ModbusEngine(_ => new FluentModbusTransport(), log, time),
            new HistorianService(log, time),
            new AlertService(new MailKitEmailSender(), log, time),
            log);
        return (scada, new BridgeRouter(scada, files, log));
    }
}
