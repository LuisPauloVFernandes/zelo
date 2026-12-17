using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Zelo
{
    public class GrupoLimpeza : Observavel
    {
        public string Nome { get; set; }
        public List<ItemLimpeza> Itens { get; set; }
        public string Total
        {
            get { return Itens.All(i => i.Bytes < 0 || i.Varia || i.Unidade != null) ? "" : Formato.Tamanho(Itens.Sum(i => i.Soma)); }
        }
    }

    /// <summary>Limpezas que não são só «apagar ficheiros de uma pasta»: atalhos, rastros e ferramentas do Windows.</summary>
    public static class LimpezaExtra
    {
        // ---------- Atalhos ----------

        public static List<string> PastasAtalhos()
        {
            return new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.StartMenu }
                .Select(Environment.GetFolderPath).Where(p => p.Length > 0).ToList();
        }

        /// <summary>Atalhos cujo destino já não existe. Os que apontam para discos desligados ou para a rede ficam de fora.</summary>
        public static List<string> AtalhosPartidos(IEnumerable<string> pastas)
        {
            var l = new List<string>();
            object o = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            try
            {
                dynamic shell = o;
                foreach (string f in pastas.SelectMany(Atalhos))
                {
                    try
                    {
                        // 0x1000 e 0x400000: só na nuvem. Lê-los obrigaria a transferi-los.
                        if (((int)File.GetAttributes(f) & 0x401000) != 0) continue;
                        string destino = (string)shell.CreateShortcut(f).TargetPath;
                        if (Regex.IsMatch(destino ?? "", @"^[A-Za-z]:\\[^<>""|?*:/]+\z") && Correcoes.Falta(destino)) l.Add(f);
                    }
                    catch (COMException) { }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            finally { Marshal.ReleaseComObject(o); }
            return l;
        }

        static List<string> Atalhos(string pasta)
        {
            var l = new List<string>();
            try
            {
                l.AddRange(Directory.GetFiles(pasta, "*.lnk"));
                foreach (string d in Directory.GetDirectories(pasta))
                    if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) == 0) l.AddRange(Atalhos(d));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return l;
        }

        // ---------- Rastros ----------

        public const string Explorador = @"Software\Microsoft\Windows\CurrentVersion\Explorer";
        static readonly string[] Listas = { "RecentDocs", "RunMRU", "TypedPaths" };

        public static long ContarRastros(string raiz)
        {
            long n = 0;
            foreach (string lista in Listas)
                using (var k = Registry.CurrentUser.OpenSubKey(raiz + "\\" + lista))
                    if (k != null) n += k.GetValueNames().Count(v => !v.StartsWith("MRUList", StringComparison.OrdinalIgnoreCase));
            return n;
        }

        public static void ApagarRastros(string raiz)
        {
            foreach (string lista in Listas)
                using (var k = Registry.CurrentUser.OpenSubKey(raiz + "\\" + lista, true))
                {
                    if (k == null) continue;
                    foreach (string v in k.GetValueNames()) k.DeleteValue(v, false);
                    foreach (string s in k.GetSubKeyNames()) k.DeleteSubKeyTree(s, false);
                }
        }

        // ---------- Ferramentas do Windows ----------

        public static string WindowsOcupado()
        {
            if (Protecao.FaltaReiniciar) return "Reinicie primeiro o PC para terminar uma atualização";
            var p = Process.GetProcessesByName("TiWorker");
            foreach (var x in p) x.Dispose();
            return p.Length > 0 ? "O Windows está a instalar ou a preparar atualizações. Tente mais tarde" : null;
        }

        public static ResultadoLimpeza LimparComponentes()
        {
            return Ferramenta("Dism.exe", "/Online /Cleanup-Image /StartComponentCleanup /NoRestart /Quiet");
        }

        public static ResultadoLimpeza LimparOtimizacaoEntrega()
        {
            return Ferramenta(@"WindowsPowerShell\v1.0\powershell.exe", "-NoProfile -NonInteractive -Command \"$ErrorActionPreference='Stop'; Delete-DeliveryOptimizationCache -Force\"");
        }

        /// <summary>O espaço libertado é a diferença no disco: as ferramentas não o dizem.</summary>
        static ResultadoLimpeza Ferramenta(string programa, string args)
        {
            var disco = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
            long antes = disco.AvailableFreeSpace;
            var i = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, programa), args) { UseShellExecute = false, CreateNoWindow = true };
            i.EnvironmentVariables["PSModulePath"] = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\Modules");
            using (var p = Process.Start(i))
            {
                p.WaitForExit();
                if (p.ExitCode != 0 && p.ExitCode != 3010) throw new IOException("A ferramenta do Windows não conseguiu terminar (código 0x" + p.ExitCode.ToString("X") + ").");
            }
            return new ResultadoLimpeza { Bytes = Math.Max(0, disco.AvailableFreeSpace - antes), Ficheiros = 1 };
        }
    }
}
