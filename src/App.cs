using System;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;

[assembly: AssemblyTitle("Zelo")]
[assembly: AssemblyProduct("Zelo")]
[assembly: AssemblyDescription("Manutenção do Windows em português de Portugal")]
[assembly: AssemblyVersion("1.9.0.0")]
[assembly: AssemblyFileVersion("1.9.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace Zelo
{
    public static class App
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length > 0) return Correcoes.Executar(args);
            Thread.CurrentThread.CurrentCulture = Thread.CurrentThread.CurrentUICulture = Formato.Cultura;
            var app = new Application();
            app.DispatcherUnhandledException += (s, e) =>
            {
                MessageBox.Show("Ocorreu um erro inesperado e o Zelo vai fechar.\n\n" + e.Exception.Message, "Zelo", MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
                app.Shutdown(1);
            };
            var j = new Janela(Armazem.Predefinido());
            j.W.Loaded += async (s, e) => await j.CarregarPC();
            return app.Run(j.W);
        }
    }
}
