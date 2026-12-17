using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Zelo
{
    /// <summary>O que o diagnóstico precisa de saber sobre o estado atual, além dos registos.</summary>
    public class Contexto
    {
        /// <summary>Nome apresentado ou nome interno, para o nome interno.</summary>
        public Dictionary<string, string> Servicos = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Orfaos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public List<string> PlacasComPoupanca = new List<string>();
        public DateTime? RedeCorrigida;

        public static Contexto Ler()
        {
            var c = new Contexto { PlacasComPoupanca = Correcoes.PlacasComPoupanca(), RedeCorrigida = Correcoes.RedeCorrigidaEm() };
            foreach (var s in ServiceController.GetServices().Concat(ServiceController.GetDevices()))
                using (s)
                {
                    c.Servicos[s.DisplayName] = s.ServiceName;
                    c.Servicos[s.ServiceName] = s.ServiceName;
                }
            foreach (string n in c.Servicos.Values.Distinct().ToList()) if (Correcoes.Orfao(n)) c.Orfaos.Add(n);
            return c;
        }
    }

    /// <summary>
    /// Correções que precisam de administrador. Correm num segundo processo do Zelo, que volta a validar tudo o que recebe.
    /// O estado anterior fica em HKLM\SOFTWARE\Zelo\Anular, onde só um administrador pode escrever.
    /// </summary>
    public static class Correcoes
    {
        const string Anular = @"SOFTWARE\Zelo\Anular";
        const string ChaveServicos = @"SYSTEM\CurrentControlSet\Services";
        public const int FalhouRede = 2, FalhouServico = 4, Invalido = 1;

        static RegistryKey Maquina() { return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64); }

        // ---------- Deteção ----------

        public static List<string> PlacasComPoupanca() { return LerPoupanca().Keys.ToList(); }

        /// <returns>Placas Intel com a poupança (EEE) ligada, e o valor atual.</returns>
        static Dictionary<string, string> LerPoupanca()
        {
            var l = new Dictionary<string, string>();
            try
            {
                using (var b = new ManagementObjectSearcher(@"root\StandardCimv2", "SELECT InterfaceDescription, RegistryValue FROM MSFT_NetAdapterAdvancedPropertySettingData WHERE RegistryKeyword='*EEE'"))
                using (var r = b.Get())
                    foreach (ManagementBaseObject o in r)
                    {
                        var v = o["RegistryValue"] as string[];
                        string nome = Convert.ToString(o["InterfaceDescription"]);
                        int n;
                        if (v != null && v.Length == 1 && int.TryParse(v[0], out n) && n > 0 && PlacaValida(nome)) l[nome] = v[0];
                    }
            }
            catch (ManagementException) { }
            catch (COMException) { }
            return l;
        }

        public static bool PlacaValida(string n)
        {
            return Regex.IsMatch(n ?? "", @"^Intel\(R\) Ethernet [A-Za-z0-9 ()#\-]{3,80}\z");
        }

        public static bool ServicoValido(string n) { return Regex.IsMatch(n ?? "", @"^[A-Za-z0-9_][A-Za-z0-9_ .()\-]{0,100}\z"); }

        /// <summary>true quando o ficheiro do serviço já não existe. Em caso de dúvida, por exemplo sem acesso à pasta, é false.</summary>
        public static bool Orfao(string servico)
        {
            if (!ServicoValido(servico)) return false;
            using (var m = Maquina())
            using (var k = m.OpenSubKey(ChaveServicos + "\\" + servico))
            {
                if (k == null) return false;
                object inicio = k.GetValue("Start");
                if (!(inicio is int) || (int)inicio < 2 || (int)inicio > 3) return false; // nunca os de arranque do sistema
                string p = CaminhoServico(Convert.ToString(k.GetValue("ImagePath")));
                return p != null && Falta(p);
            }
        }

        public static string CaminhoServico(string imagem)
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string p = Environment.ExpandEnvironmentVariables(imagem ?? "").Trim();
            if (p.StartsWith(@"\??\", StringComparison.Ordinal)) p = p.Substring(4);
            if (p.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase)) p = windows + p.Substring(11);
            if (p.StartsWith(@"system32\", StringComparison.OrdinalIgnoreCase)) p = windows + "\\" + p;
            var m = Regex.Match(p, "^(?:\"([^\"]+)\"|(.*?\\.(?:exe|sys))(?=\\s|$))", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            p = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            return Regex.IsMatch(p, @"^[A-Za-z]:\\") ? p : null;
        }

        /// <summary>Percorre o caminho pasta a pasta, porque File.Exists também devolve false quando não há permissão.</summary>
        public static bool Falta(string caminho)
        {
            string atual = Path.GetPathRoot(caminho);
            foreach (string parte in caminho.Substring(atual.Length).Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string seguinte = Path.Combine(atual, parte);
                if (!File.Exists(seguinte) && !Directory.Exists(seguinte))
                {
                    try { return !Directory.EnumerateFileSystemEntries(atual).Any(e => Path.GetFileName(e).Equals(parte, StringComparison.OrdinalIgnoreCase)); }
                    catch (IOException) { return false; }
                    catch (UnauthorizedAccessException) { return false; }
                }
                atual = seguinte;
            }
            return false;
        }

        public static DateTime? RedeCorrigidaEm()
        {
            using (var m = Maquina())
            using (var k = m.OpenSubKey(Anular + @"\Rede"))
            {
                DateTime d;
                return k != null && DateTime.TryParseExact(k.GetValue("Quando") as string, "s", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d : (DateTime?)null;
            }
        }

        public static bool HaParaAnular()
        {
            using (var m = Maquina())
            using (var k = m.OpenSubKey(Anular)) return k != null && k.SubKeyCount > 0;
        }

        // ---------- Pedido, a partir da janela ----------

        /// <returns>Código de saída, ou null se a pessoa recusou o pedido do Windows.</returns>
        public static int? Pedir(string[] argumentos)
        {
            if (Sistema.Administrador) return Executar(argumentos);
            string linha = string.Join(" ", argumentos.Select(a => "\"" + a + "\""));
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, linha) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden }))
                {
                    p.WaitForExit();
                    return p.ExitCode;
                }
            }
            catch (Win32Exception e) { if (e.NativeErrorCode == 1223) return null; throw; }
        }

        // ---------- Execução, já como administrador ----------

        public static int Executar(string[] args)
        {
            if (!Sistema.Administrador || args.Length == 0) return Invalido;
            if (args[0] == "--anular" && args.Length == 1) return AnularTudo();
            if (args[0] == "--anular-sistema" && args.Length == 1) return Manutencao.AnularTudo();
            if (args[0] == "--anular-firewall" && args.Length == 1) return Tentar(() => Firewall.AnularTudo() == 0) ? 0 : Firewall.Falhou;
            if (args[0] == "--ferramenta" && args.Length == 2)
            {
                int c = Reparacao.Falhou;
                Tentar(() => { c = Reparacao.Executar(args[1]); return true; });
                return c;
            }
            if (args[0] != "--corrigir" || args.Length < 2) return Invalido;
            int r = 0;
            foreach (string a in args.Skip(1))
            {
                if (a == "rede") { if (!Tentar(CorrigirRede)) r |= FalhouRede; }
                else if (a.StartsWith("servico:", StringComparison.Ordinal)) { string n = a.Substring(8); if (!Tentar(() => RetirarServico(n))) r |= FalhouServico; }
                else if (a.StartsWith("regra:", StringComparison.Ordinal)) { string n = a.Substring(6); if (!Tentar(() => Firewall.Desativar(n) == 0)) r |= Firewall.Falhou; }
                else if (Manutencao.Conhece(a)) { int c = Manutencao.FalhouAjuste; string n = a; r |= Tentar(() => { c = Manutencao.Corrigir(n); return true; }) ? c : Manutencao.FalhouAjuste; }
                else r |= Invalido;
            }
            return r;
        }

        static bool Tentar(Func<bool> f)
        {
            try { return f(); }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (System.Security.SecurityException) { return false; }
            catch (Win32Exception) { return false; }
            catch (COMException) { return false; }
        }

        static bool CorrigirRede()
        {
            var placas = LerPoupanca();
            if (placas.Count == 0) return true;
            using (var m = Maquina())
            using (var k = m.CreateSubKey(Anular + @"\Rede"))
            {
                k.SetValue("Placas", placas.Select(p => p.Value + "|" + p.Key).ToArray(), RegistryValueKind.MultiString);
                k.SetValue("Quando", DateTime.Now.ToString("s", CultureInfo.InvariantCulture));
            }
            DefinirPoupanca(placas.Keys.ToDictionary(p => p, p => "0"));
            bool ok = PlacasComPoupanca().Count == 0;
            if (!ok) using (var m = Maquina()) m.DeleteSubKeyTree(Anular + @"\Rede", false);
            return ok;
        }

        public static string ComandoPoupanca(Dictionary<string, string> placas)
        {
            return "$ErrorActionPreference='Stop';" + string.Concat(placas.Where(p => PlacaValida(p.Key) && Regex.IsMatch(p.Value, @"^\d{1,2}\z"))
                .Select(p => "Set-NetAdapterAdvancedProperty -InterfaceDescription '" + p.Key + "' -RegistryKeyword '*EEE' -RegistryValue " + p.Value + ";"));
        }

        static void DefinirPoupanca(Dictionary<string, string> placas)
        {
            string ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0");
            string comando = Convert.ToBase64String(Encoding.Unicode.GetBytes(ComandoPoupanca(placas)));
            var i = new ProcessStartInfo(Path.Combine(ps, "powershell.exe"), "-NoProfile -NonInteractive -EncodedCommand " + comando) { UseShellExecute = false, CreateNoWindow = true };
            i.EnvironmentVariables["PSModulePath"] = Path.Combine(ps, "Modules"); // só módulos do Windows
            using (var p = Process.Start(i)) if (!p.WaitForExit(60000)) p.Kill();
        }

        static bool RetirarServico(string nome)
        {
            if (!Orfao(nome)) return false;
            using (var m = Maquina())
            {
                using (var de = m.OpenSubKey(ChaveServicos + "\\" + nome))
                using (var para = m.CreateSubKey(Anular + @"\Servicos\" + nome)) Copiar(de, para);
                using (var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"), "delete \"" + nome + "\"") { UseShellExecute = false, CreateNoWindow = true }))
                {
                    p.WaitForExit();
                    if (p.ExitCode == 0) return true;
                }
                m.DeleteSubKeyTree(Anular + @"\Servicos\" + nome, false);
                return false;
            }
        }

        public static void Copiar(RegistryKey de, RegistryKey para)
        {
            foreach (string v in de.GetValueNames())
                para.SetValue(v, de.GetValue(v, null, RegistryValueOptions.DoNotExpandEnvironmentNames), de.GetValueKind(v));
            foreach (string s in de.GetSubKeyNames())
                using (var a = de.OpenSubKey(s))
                using (var b = para.CreateSubKey(s)) Copiar(a, b);
        }

        static int AnularTudo()
        {
            int r = 0;
            using (var m = Maquina())
            {
                using (var k = m.OpenSubKey(Anular + @"\Rede"))
                {
                    var placas = k == null ? null : k.GetValue("Placas") as string[];
                    if (placas != null && !Tentar(() => { DefinirPoupanca(placas.Select(p => p.Split(new[] { '|' }, 2)).Where(p => p.Length == 2).ToDictionary(p => p[1], p => p[0])); return PlacasComPoupanca().Count > 0; })) r |= FalhouRede;
                }
                if ((r & FalhouRede) == 0) m.DeleteSubKeyTree(Anular + @"\Rede", false);
                using (var k = m.OpenSubKey(Anular + @"\Servicos"))
                    if (k != null)
                        foreach (string n in k.GetSubKeyNames().Where(ServicoValido))
                        {
                            string nome = n;
                            if (!Tentar(() =>
                            {
                                using (var de = k.OpenSubKey(nome))
                                using (var para = m.CreateSubKey(ChaveServicos + "\\" + nome)) Copiar(de, para);
                                return true;
                            })) r |= FalhouServico;
                        }
                if ((r & FalhouServico) == 0) m.DeleteSubKeyTree(Anular + @"\Servicos", false);
            }
            return r;
        }
    }

    /// <summary>Quantas portas de rede cada programa tem abertas.</summary>
    public static class Portas
    {
        public static List<KeyValuePair<string, int>> PorPrograma()
        {
            var pids = new List<int>();
            Juntar(pids, true, 2, 24, 20);
            Juntar(pids, true, 23, 56, 52);
            Juntar(pids, false, 2, 12, 8);
            Juntar(pids, false, 23, 28, 24);
            var nomes = new Dictionary<int, string>();
            foreach (var p in Process.GetProcesses()) using (p) nomes[p.Id] = p.ProcessName;
            return pids.Where(p => p > 4).GroupBy(p => nomes.ContainsKey(p) ? nomes[p] : "programa já fechado")
                .Select(g => new KeyValuePair<string, int>(g.Key, g.Count())).OrderByDescending(g => g.Value).ToList();
        }

        static void Juntar(List<int> pids, bool tcp, int familia, int tamanhoLinha, int posicaoPid)
        {
            int n = 0;
            Func<IntPtr, int> ler = b => tcp ? GetExtendedTcpTable(b, ref n, false, familia, 5, 0) : GetExtendedUdpTable(b, ref n, false, familia, 1, 0);
            ler(IntPtr.Zero);
            for (int tentativa = 0; tentativa < 4; tentativa++)
            {
                n += 4096; // a tabela pode crescer entre as duas chamadas
                IntPtr b = Marshal.AllocHGlobal(n);
                try
                {
                    if (ler(b) != 0) continue;
                    int linhas = Marshal.ReadInt32(b);
                    for (int i = 0; i < linhas; i++) pids.Add(Marshal.ReadInt32(b, 4 + i * tamanhoLinha + posicaoPid));
                    return;
                }
                finally { Marshal.FreeHGlobal(b); }
            }
        }

        [DllImport("iphlpapi.dll")] static extern int GetExtendedTcpTable(IntPtr tabela, ref int tamanho, bool ordenar, int familia, int classe, int reservado);
        [DllImport("iphlpapi.dll")] static extern int GetExtendedUdpTable(IntPtr tabela, ref int tamanho, bool ordenar, int familia, int classe, int reservado);
    }
}
