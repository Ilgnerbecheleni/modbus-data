namespace MiniScada.Desktop;

internal static class Program
{
    // STA (single-threaded apartment) é exigência do Windows Forms e do WebView2.
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        // Janela vazia por enquanto: o WebView2 e a injeção de dependência entram na Etapa 4.
        System.Windows.Forms.Application.Run(new Form { Text = "Mini-Supervisório Modbus TCP", Width = 1280, Height = 800 });
    }
}
