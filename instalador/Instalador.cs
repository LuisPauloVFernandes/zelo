using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Zelo.Instalador
{
    /// <summary>Instala e remove o Zelo. Só mexe nos ficheiros, atalhos e chave que ele próprio cria.</summary>
    public class Instalacao
    {
        public const string Chave = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Zelo";
        public string Pasta, MenuIniciar, Ambiente, ChaveRegisto = Chave;
        public RegistryHive Ramo = RegistryHive.LocalMachine;

        public static Instalacao Predefinida()
        {
            return new Instalacao
            {
                Pasta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Zelo"),
                MenuIniciar = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                Ambiente = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
            };
        }

        public string Programa { get { return Path.Combine(Pasta, "Zelo.exe"); } }
        public string Desinstalador { get { return Path.Combine(Pasta, "Desinstalar.exe"); } }
        IEnumerable<string> Atalhos { get { return new[] { MenuIniciar, Ambiente }.Select(p => Path.Combine(p, "Zelo.lnk")); } }

        public void Instalar(byte[] programa, string instalador, string versao, bool atalhoAmbiente)
        {
            FalharSeAberto();
            Directory.CreateDirectory(Pasta);
            File.WriteAllBytes(Programa, programa);
            if (!string.Equals(Path.GetFullPath(instalador), Path.GetFullPath(Desinstalador), StringComparison.OrdinalIgnoreCase)) File.Copy(instalador, Desinstalador, true);
            CriarAtalho(Path.Combine(MenuIniciar, "Zelo.lnk"));
            if (atalhoAmbiente) CriarAtalho(Path.Combine(Ambiente, "Zelo.lnk"));
            using (var r = RegistryKey.OpenBaseKey(Ramo, RegistryView.Registry64))
            using (var k = r.CreateSubKey(ChaveRegisto))
            {
                k.SetValue("DisplayName", "Zelo");
                k.SetValue("DisplayVersion", versao);
                k.SetValue("Publisher", "Zelo");
                k.SetValue("DisplayIcon", Programa);
                k.SetValue("InstallLocation", Pasta);
                k.SetValue("UninstallString", "\"" + Desinstalador + "\" /desinstalar");
                k.SetValue("QuietUninstallString", "\"" + Desinstalador + "\" /desinstalar /silencioso");
                k.SetValue("EstimatedSize", (int)((new FileInfo(Programa).Length + new FileInfo(Desinstalador).Length) / 1024), RegistryValueKind.DWord);
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        /// <summary>O desinstalador não se pode apagar a si próprio enquanto corre: fica para ApagarDesinstalador.</summary>
        public void Desinstalar()
        {
            FalharSeAberto();
            foreach (string a in Atalhos) File.Delete(a);
            File.Delete(Programa);
            using (var r = RegistryKey.OpenBaseKey(Ramo, RegistryView.Registry64)) r.DeleteSubKeyTree(ChaveRegisto, false);
        }

        public void ApagarDesinstalador()
        {
            // rmdir sem /s: se houver outros ficheiros na pasta, ela fica.
            string comando = "/d /c \"ping -n 3 127.0.0.1 >nul & del \"" + Desinstalador + "\" & rmdir \"" + Pasta + "\"\"";
            using (Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), comando) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory })) { }
        }

        void FalharSeAberto()
        {
            if (!File.Exists(Programa)) return;
            try { using (File.Open(Programa, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } }
            catch (IOException) { throw new IOException("O Zelo está aberto. Feche-o e tente de novo."); }
        }

        void CriarAtalho(string ficheiro)
        {
            object o = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            try
            {
                dynamic a = ((dynamic)o).CreateShortcut(ficheiro);
                a.TargetPath = Programa;
                a.WorkingDirectory = Pasta;
                a.Description = "Manutenção do Windows";
                a.Save();
            }
            finally { Marshal.ReleaseComObject(o); }
        }
    }

    public class JanelaInstalador
    {
        const string Desenho = @"<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
            Width='500' SizeToContent='Height' ResizeMode='NoResize' WindowStartupLocation='CenterScreen' Language='pt-PT' UseLayoutRounding='True'
            FontFamily='Segoe UI' FontSize='14' Background='#F6F8F7' Foreground='#17211E'>
          <Window.Resources>
            <Style TargetType='Button'>
              <Setter Property='MinHeight' Value='34'/><Setter Property='MinWidth' Value='92'/><Setter Property='Background' Value='#FFFFFF'/>
              <Setter Property='Foreground' Value='#17211E'/><Setter Property='BorderBrush' Value='#83918C'/>
              <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
                <Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='5' Padding='14,7'>
                  <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
                <ControlTemplate.Triggers>
                  <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.86'/></Trigger>
                  <Trigger Property='IsEnabled' Value='False'><Setter TargetName='b' Property='Opacity' Value='0.45'/></Trigger>
                </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
            </Style>
          </Window.Resources>
          <StackPanel Margin='28,24'>
            <DockPanel>
              <Image x:Name='Imagem' Width='48' Height='48' Margin='0,0,16,0'/>
              <TextBlock x:Name='Titulo' FontSize='22' FontWeight='SemiBold' VerticalAlignment='Center' TextWrapping='Wrap'/>
            </DockPanel>
            <TextBlock x:Name='Texto' TextWrapping='Wrap' Foreground='#52605B' Margin='0,16,0,0' AutomationProperties.LiveSetting='Polite'/>
            <CheckBox x:Name='Atalho' Content='Criar um atalho no ambiente de trabalho' IsChecked='True' Margin='0,16,0,0'/>
            <StackPanel Orientation='Horizontal' HorizontalAlignment='Right' Margin='0,24,0,0'>
              <Button x:Name='Fechar' Content='Cancelar' IsCancel='True'/>
              <Button x:Name='Avancar' Margin='8,0,0,0' IsDefault='True' Background='#0E6656' BorderBrush='#0E6656' Foreground='#FFFFFF' FontWeight='SemiBold'/>
            </StackPanel>
          </StackPanel>
        </Window>";

        public readonly Window W;
        readonly Instalacao destino;
        readonly bool desinstalar;
        bool feito, ocupado;
        public bool Desinstalou;

        T E<T>(string n) where T : class { return (T)W.FindName(n); }
        void Dizer(string titulo, string texto) { E<TextBlock>("Titulo").Text = titulo; E<TextBlock>("Texto").Text = texto; }

        public JanelaInstalador(Instalacao destino, bool desinstalar, string versao, Func<byte[]> programa, string instalador)
        {
            this.destino = destino;
            this.desinstalar = desinstalar;
            W = (Window)XamlReader.Parse(Desenho);
            W.Title = desinstalar ? "Desinstalar o Zelo" : "Instalar o Zelo";
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("zelo.ico"))
            {
                var d = BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                W.Icon = d.Frames[0];
                E<Image>("Imagem").Source = d.Frames.OrderByDescending(f => f.PixelWidth).First();
            }
            var atalho = E<CheckBox>("Atalho");
            var avancar = E<Button>("Avancar");
            if (desinstalar)
            {
                Dizer("Desinstalar o Zelo?", "As alterações que o Zelo fez no Windows mantêm-se. Se as quiser anular, cancele, abra o Zelo e anule-as primeiro.\n\nO histórico e as preferências também ficam, para o caso de o voltar a instalar.");
                atalho.Visibility = Visibility.Collapsed;
                avancar.Content = "Desinstalar";
            }
            else
            {
                bool atualizar = File.Exists(destino.Programa);
                Dizer((atualizar ? "Atualizar para o Zelo " : "Instalar o Zelo ") + versao, "Vai ficar em " + destino.Pasta + " e no menu Iniciar, para todos os utilizadores deste PC. Pode desinstalá-lo nas Definições do Windows.");
                avancar.Content = atualizar ? "Atualizar" : "Instalar";
            }
            E<Button>("Fechar").Click += (s, e) => W.Close();
            W.Closing += (s, e) => e.Cancel = ocupado;
            avancar.Click += async (s, e) =>
            {
                if (feito)
                {
                    // Pelo Explorador, para o Zelo não herdar as permissões de administrador do instalador.
                    using (Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "\"" + destino.Programa + "\"")) { }
                    W.Close();
                    return;
                }
                bool comAtalho = atalho.IsChecked == true;
                string erro = null;
                ocupado = true;
                avancar.IsEnabled = E<Button>("Fechar").IsEnabled = atalho.IsEnabled = false;
                try
                {
                    await Task.Run(() => { if (desinstalar) destino.Desinstalar(); else destino.Instalar(programa(), instalador, versao, comAtalho); });
                }
                catch (IOException x) { erro = x.Message; }
                catch (UnauthorizedAccessException x) { erro = x.Message; }
                catch (COMException x) { erro = x.Message; }
                ocupado = false;
                avancar.IsEnabled = E<Button>("Fechar").IsEnabled = atalho.IsEnabled = true;
                if (erro != null) { Dizer(desinstalar ? "Não foi possível desinstalar" : "Não foi possível instalar", erro); avancar.Content = "Tentar de novo"; return; }
                atalho.Visibility = Visibility.Collapsed;
                E<Button>("Fechar").Content = "Fechar";
                if (desinstalar)
                {
                    Desinstalou = true;
                    Dizer("O Zelo foi desinstalado", "Já pode fechar esta janela.");
                    avancar.Visibility = Visibility.Collapsed;
                    return;
                }
                feito = true;
                Dizer("O Zelo está instalado", "Encontra-o no menu Iniciar.");
                avancar.Content = "Abrir o Zelo";
            };
        }
    }

    public static class Programa
    {
        [STAThread]
        public static int Main(string[] args)
        {
            bool desinstalar = args.Contains("/desinstalar"), silencioso = args.Contains("/silencioso");
            var a = Assembly.GetExecutingAssembly();
            string versao = a.GetName().Version.ToString(3);
            var destino = Instalacao.Predefinida();
            bool desinstalou = false;
            if (silencioso)
            {
                try
                {
                    if (desinstalar) { destino.Desinstalar(); desinstalou = true; }
                    else destino.Instalar(LerPrograma(), a.Location, versao, false);
                }
                catch (IOException) { return 1; }
                catch (UnauthorizedAccessException) { return 1; }
                catch (COMException) { return 1; }
            }
            else
            {
                var app = new Application();
                app.DispatcherUnhandledException += (s, e) => { MessageBox.Show(e.Exception.Message, "Zelo", MessageBoxButton.OK, MessageBoxImage.Error); e.Handled = true; app.Shutdown(1); };
                var j = new JanelaInstalador(destino, desinstalar, versao, LerPrograma, a.Location);
                app.Run(j.W);
                desinstalou = j.Desinstalou;
            }
            if (desinstalou) destino.ApagarDesinstalador();
            return 0;
        }

        static byte[] LerPrograma()
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Zelo.exe"))
            using (var m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
        }
    }
}
