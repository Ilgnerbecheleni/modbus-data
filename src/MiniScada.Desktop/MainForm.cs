using System.Diagnostics;
using System.Drawing;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using MiniScada.Application.Services;

namespace MiniScada.Desktop;

/// <summary>Só a moldura: carrega a interface no WebView2 e repassa mensagens JSON nos dois sentidos.</summary>
internal sealed class MainForm : Form, IFilePicker
{
    // Endereço fictício, atendido pela pasta local. Nada sai para a internet.
    private const string AppHost = "miniscada.local";
    private const string AppOrigin = $"https://{AppHost}/";

    private readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(15, 18, 19) };
    private readonly string _dataDirectory;
    private readonly ScadaService _scada;
    private readonly BridgeRouter _router;
    private bool _closing;

    public MainForm(string dataDirectory, Func<IFilePicker, (ScadaService, BridgeRouter)> compose)
    {
        _dataDirectory = dataDirectory;
        (_scada, _router) = compose(this);

        Text = "Mini-Supervisório Modbus TCP";
        Icon = LoadIcon();
        BackColor = _web.DefaultBackgroundColor;
        ClientSize = new Size(1440, 900);
        MinimumSize = new Size(1100, 700);
        StartPosition = FormStartPosition.CenterScreen;
        WindowState = FormWindowState.Maximized;
        Controls.Add(_web);
    }

    // ExtractAssociatedIcon traria só 32x32, borrado em telas com escala; o .ico completo deixa o Windows escolher o tamanho.
    private static Icon LoadIcon()
    {
        using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico")!;
        return new Icon(stream);
    }

    // "async void" só é aceitável em eventos de interface; por isso o try/catch cobre o método inteiro.
    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        try
        {
            await _scada.InitializeAsync();
            await InitializeWebViewAsync();
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(this, "O WebView2 Runtime não está instalado neste computador.\n\nBaixe em https://developer.microsoft.com/microsoft-edge/webview2/ e abra o programa de novo.",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Não foi possível iniciar o programa.\n\n{ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
        }
    }

    private async Task InitializeWebViewAsync()
    {
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(_dataDirectory, "WebView2"));
        await _web.EnsureCoreWebView2Async(environment);
        var core = _web.CoreWebView2;

        core.Settings.AreDevToolsEnabled = Debugger.IsAttached;
        core.Settings.AreDefaultContextMenusEnabled = Debugger.IsAttached;
        core.Settings.AreBrowserAcceleratorKeysEnabled = Debugger.IsAttached; // F5 recarregaria no meio de uma edição
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;

        core.SetVirtualHostNameToFolderMapping(AppHost, Path.Combine(AppContext.BaseDirectory, "wwwroot"), CoreWebView2HostResourceAccessKind.Deny);

        // Esta janela comanda equipamentos: nenhuma outra página pode ser aberta dentro dela.
        core.NavigationStarting += (_, args) => args.Cancel = !args.Uri.StartsWith(AppOrigin, StringComparison.OrdinalIgnoreCase);
        core.NewWindowRequested += (_, args) => args.Handled = true;
        core.ProcessFailed += (_, args) =>
        {
            if (args.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                core.Reload(); // o motor Modbus segue rodando no C#; a tela pede o estado de novo
        };

        core.WebMessageReceived += OnWebMessageReceived;
        _router.Outgoing += Post;
        core.Navigate($"{AppOrigin}index.html");
    }

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!e.Source.StartsWith(AppOrigin, StringComparison.OrdinalIgnoreCase)) return;
        // HandleAsync não lança exceção. O await volta para a thread da janela, exigida pelo WebView2.
        var response = await _router.HandleAsync(e.WebMessageAsJson);
        Post(response);
    }

    /// <summary>Pode ser chamado de qualquer thread; o envio acontece na thread da janela.</summary>
    private void Post(string json)
    {
        if (_closing || !IsHandleCreated) return;
        try
        {
            BeginInvoke(() =>
            {
                if (!_closing) _web.CoreWebView2?.PostWebMessageAsJson(json);
            });
        }
        catch (InvalidOperationException) { /* a janela fechou entre a verificação e o envio */ }
    }

    public Task<string?> PickSqliteFileAsync()
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Arquivo do histórico",
            Filter = "Banco SQLite (*.db)|*.db|Todos os arquivos (*.*)|*.*",
            DefaultExt = "db",
            FileName = "historico.db",
            OverwritePrompt = false, // escolher um arquivo existente continua a usá-lo, não o apaga
        };
        return Task.FromResult(dialog.ShowDialog(this) is DialogResult.OK ? dialog.FileName : null);
    }

    public Task<string?> PickCsvFileAsync(string suggestedName)
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Exportar histórico",
            Filter = "Planilha CSV (*.csv)|*.csv",
            DefaultExt = "csv",
            FileName = suggestedName,
        };
        return Task.FromResult(dialog.ShowDialog(this) is DialogResult.OK ? dialog.FileName : null);
    }

    /// <summary>Segura o fechamento até desligar pulsos ativos e gravar o que está na fila.</summary>
    protected override async void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (_closing) return;
        _closing = true;
        e.Cancel = true;
        _router.Outgoing -= Post;
        Hide();
        try
        {
            await Task.Run(async () => await _scada.DisposeAsync());
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Falha ao encerrar: {ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        Close();
    }
}
