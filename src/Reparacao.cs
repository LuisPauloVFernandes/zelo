using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Zelo
{
    public class ItemReparacao : Observavel
    {
        string estado = "";
        bool erro;
        public string Titulo { get; set; }
        public string Texto { get; set; }
        public string Botao { get; set; }
        public string Botao2 { get; set; }
        public string Acao, Acao2;
        public bool TemBotao2 { get { return Botao2 != null; } }
        public string NomeBotao { get { return Botao + ": " + Titulo; } }
        public string NomeBotao2 { get { return Botao2 + ": " + Titulo; } }
        public string Estado { get { return estado; } set { Mudar(ref estado, value); } }
        public bool Erro { get { return erro; } set { Mudar(ref erro, value); } }
    }

    public class GrupoReparacao
    {
        public string Nome { get; set; }
        public string Descricao { get; set; }
        public List<ItemReparacao> Itens { get; set; }
    }

    public class Disco
    {
        public char Letra;
        public string Nome, Sistema;
        public long Bytes;
        /// <summary>3 disco rígido, 4 SSD, 0 desconhecido.</summary>
        public int Tipo, Ligacao;
        public DateTime? Otimizado;
    }

    /// <summary>Ferramentas de reparação do próprio Windows: DISM, SFC, CHKDSK, otimização de discos e cache de rede.</summary>
    public static class Reparacao
    {
        public const int DismFalhou = 0x100, DismReparou = 0x200, SfcReparou = 0x400, SfcNaoReparou = 0x800, SfcIncerto = 0x1000, DiscoErros = 0x2000, Falhou = 0x4000;

        // ---------- Leitura ----------

        public static List<Disco> Discos()
        {
            var tipos = new Dictionary<int, int[]>();
            var numeros = new Dictionary<char, int>();
            try
            {
                Consultar("SELECT DeviceId, MediaType, BusType FROM MSFT_PhysicalDisk", o =>
                {
                    int n;
                    if (int.TryParse(Convert.ToString(o["DeviceId"]), out n)) tipos[n] = new[] { Convert.ToInt32(o["MediaType"]), Convert.ToInt32(o["BusType"]) };
                });
                Consultar("SELECT DriveLetter, DiskNumber FROM MSFT_Partition", o =>
                {
                    char c = Convert.ToChar(o["DriveLetter"]);
                    if (c != 0) numeros[c] = Convert.ToInt32(o["DiskNumber"]);
                });
            }
            catch (ManagementException) { } // sem o tipo, a lista continua a servir
            catch (COMException) { }
            var datas = Otimizacoes();
            return DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d =>
            {
                char c = char.ToUpperInvariant(d.Name[0]);
                int[] t = numeros.ContainsKey(c) && tipos.ContainsKey(numeros[c]) ? tipos[numeros[c]] : new[] { 0, 0 };
                return new Disco { Letra = c, Nome = d.VolumeLabel, Sistema = d.DriveFormat, Bytes = d.TotalSize, Tipo = t[0], Ligacao = t[1], Otimizado = datas.ContainsKey(c) ? datas[c] : (DateTime?)null };
            }).ToList();
        }

        static void Consultar(string q, Action<ManagementBaseObject> f)
        {
            using (var b = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage", q))
            using (var r = b.Get()) foreach (ManagementBaseObject o in r) using (o) f(o);
        }

        /// <summary>Data da última otimização de cada disco, nos registos do Windows.</summary>
        static Dictionary<char, DateTime> Otimizacoes()
        {
            var l = new Dictionary<char, DateTime>();
            try
            {
                var q = new EventLogQuery("Application", PathType.LogName, "*[System[Provider[@Name='Microsoft-Windows-Defrag'] and EventID=258]]") { ReverseDirection = true };
                using (var leitor = new EventLogReader(q))
                    for (int i = 0; i < 400; i++)
                        using (var e = leitor.ReadEvent())
                        {
                            if (e == null) break;
                            if (e.Properties.Count < 2 || e.TimeCreated == null) continue;
                            var m = Regex.Match(Convert.ToString(e.Properties[1].Value), @"\(([A-Z]):\)");
                            if (m.Success && !l.ContainsKey(m.Groups[1].Value[0])) l[m.Groups[1].Value[0]] = e.TimeCreated.Value;
                        }
            }
            catch (EventLogException) { }
            catch (UnauthorizedAccessException) { }
            return l;
        }

        public static string DescreverDisco(Disco d, DateTime agora)
        {
            string tipo = d.Tipo == 4 ? "SSD" : d.Tipo == 3 ? "Disco rígido" : "Disco";
            if (d.Ligacao == 17) tipo += " NVMe"; else if (d.Ligacao == 11) tipo += " SATA"; else if (d.Ligacao == 7) tipo += " USB";
            string quando;
            if (d.Otimizado == null) quando = "Sem registo de otimização recente";
            else
            {
                int dias = (int)(agora.Date - d.Otimizado.Value.Date).TotalDays;
                quando = "Última otimização: " + (dias <= 0 ? "hoje" : dias == 1 ? "ontem" : "há " + dias + " dias");
                if (dias > 35) quando += ". Convém otimizar";
            }
            return tipo + " · " + d.Sistema + " · " + Formato.Tamanho(d.Bytes) + "\n" + quando + ".";
        }

        public static List<GrupoReparacao> Ler()
        {
            bool agendada = Manutencao.Ligada(@"\Microsoft\Windows\Defrag\ScheduledDefrag");
            return new List<GrupoReparacao>
            {
                new GrupoReparacao
                {
                    Nome = "Ficheiros do Windows", Descricao = "Use isto se o Windows der erros, se as atualizações falharem ou se houver funções que deixaram de abrir.",
                    Itens = new List<ItemReparacao>
                    {
                        new ItemReparacao
                        {
                            Titulo = "Verificar e reparar o Windows", Botao = "Verificar e reparar", Acao = "windows",
                            Texto = "Corre o DISM e depois o SFC, pela ordem certa. Costuma demorar entre 10 e 30 minutos, e pode usar a internet para transferir ficheiros do Windows Update."
                        }
                    }
                },
                new GrupoReparacao
                {
                    Nome = "Discos", Descricao = (agendada ? "O Windows já otimiza os discos sozinho. Só precisa de o fazer aqui se a última vez foi há mais de um mês." : "A otimização automática do Windows está desligada: convém otimizar uma vez por mês.")
                        + " Procurar erros só analisa: não altera ficheiros.",
                    Itens = Discos().Select(d => new ItemReparacao
                    {
                        Titulo = (d.Nome.Length > 0 ? d.Nome + " " : "") + "(" + d.Letra + ":)", Texto = DescreverDisco(d, DateTime.Now),
                        Botao = "Otimizar", Acao = "otimizar:" + d.Letra,
                        Botao2 = d.Sistema == "NTFS" ? "Procurar erros" : null, Acao2 = "erros:" + d.Letra
                    }).ToList()
                },
                new GrupoReparacao
                {
                    Nome = "Rede", Descricao = "Ajuda quando um site não abre só neste PC. Não torna a internet mais rápida.",
                    Itens = new List<ItemReparacao>
                    {
                        new ItemReparacao { Titulo = "Cache de rede", Botao = "Limpar", Acao = "rede", Texto = "Esquece os endereços de sites (DNS) e de equipamentos (ARP) que o Windows guardou. Volta a criá-los sozinho." },
                        new ItemReparacao { Titulo = "Redes Wi-Fi guardadas", Botao = "Abrir Definições", Acao = "wifi", Texto = "Veja e esqueça redes antigas nas Definições do Windows. Para voltar a ligar-se, terá de escrever a palavra-passe." }
                    }
                }
            };
        }

        // ---------- Execução, já como administrador ----------

        public static int Executar(string a)
        {
            if (a == "windows") return RepararWindows();
            if (a == "rede") return Correr("netsh.exe", "interface ip delete arpcache", null) == 0 && DnsFlushResolverCache() ? 0 : Falhou;
            var m = Regex.Match(a, @"^(otimizar|erros):([A-Z])\z");
            if (!m.Success) return Correcoes.Invalido;
            char letra = m.Groups[2].Value[0];
            var d = Discos().FirstOrDefault(x => x.Letra == letra);
            if (d == null) return Correcoes.Invalido;
            if (m.Groups[1].Value == "erros") return Correr("chkdsk.exe", letra + ": /scan", null) == 0 ? 0 : DiscoErros;
            return Correr("defrag.exe", letra + ": " + (d.Tipo == 4 ? "/L" : "/O"), null) == 0 ? 0 : Falhou;
        }

        static int RepararWindows()
        {
            int r = 0;
            var saida = new StringBuilder();
            int dism = Correr("Dism.exe", "/Online /English /Cleanup-Image /RestoreHealth /NoRestart", saida);
            if (dism != 0 && dism != 3010) r |= DismFalhou;
            else if (saida.ToString().IndexOf("corruption was repaired", StringComparison.OrdinalIgnoreCase) >= 0) r |= DismReparou;

            DateTime inicio = DateTime.Now;
            Correr("sfc.exe", "/scannow", null);
            string registo = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Logs\CBS\CBS.log");
            try
            {
                using (var f = new FileStream(registo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var l = new StreamReader(f)) r |= LerSfc(Linhas(l), inicio);
            }
            catch (IOException) { r |= SfcIncerto; }
            catch (UnauthorizedAccessException) { r |= SfcIncerto; }
            return r;
        }

        static IEnumerable<string> Linhas(TextReader l) { string s; while ((s = l.ReadLine()) != null) yield return s; }

        /// <summary>O texto do SFC muda com a língua do Windows. O registo dele está sempre em inglês.</summary>
        public static int LerSfc(IEnumerable<string> linhas, DateTime inicio)
        {
            string desde = inicio.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            bool verificou = false, reparou = false, falhou = false;
            foreach (string l in linhas)
            {
                if (l.Length < 19 || string.CompareOrdinal(l, 0, desde, 0, 19) < 0 || l.IndexOf("[SR]", StringComparison.Ordinal) < 0) continue;
                if (l.Contains("[SR] Verify complete")) verificou = true;
                if (l.Contains("[SR] Cannot repair")) falhou = true;
                if (Regex.IsMatch(l, @"\[SR\] (Repairing corrupted file|Repairing [1-9]\d* component|Repaired file)")) reparou = true;
            }
            return falhou ? SfcNaoReparou : reparou ? SfcReparou : verificou ? 0 : SfcIncerto;
        }

        static int Correr(string programa, string args, StringBuilder saida)
        {
            var i = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, programa), args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            using (var p = Process.Start(i))
            {
                string t = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                if (saida != null) saida.Append(t);
                return p.ExitCode;
            }
        }

        // ---------- Resultado ----------

        public static string Explicar(string acao, int r, out bool erro)
        {
            erro = true;
            if ((r & Correcoes.Invalido) != 0) return "O pedido não foi aceite. Nada foi alterado.";
            if (acao == "windows")
            {
                if ((r & SfcNaoReparou) != 0) return "Há ficheiros do Windows danificados que não foi possível reparar. Reinicie o PC e tente de novo. Se continuar, use Definições › Sistema › Recuperação.";
                if ((r & DismFalhou) != 0) return "O DISM não conseguiu terminar. Confirme que tem internet, reinicie o PC e tente de novo.";
                if ((r & SfcIncerto) != 0) return "O DISM terminou, mas não foi possível ler o resultado do SFC. Reinicie o PC e tente de novo.";
                erro = false;
                return (r & (DismReparou | SfcReparou)) != 0 ? "Foram encontrados e reparados ficheiros danificados. Reinicie o PC." : "Os ficheiros do Windows estão em bom estado.";
            }
            if (r == 0)
            {
                erro = false;
                return acao == "rede" ? "Cache de rede limpa." : acao.StartsWith("erros", StringComparison.Ordinal) ? "Não foram encontrados erros." : "Disco otimizado.";
            }
            if ((r & DiscoErros) != 0) return "O Windows encontrou erros ou não conseguiu terminar a análise. Copie já os ficheiros importantes para outro disco e reinicie o PC para o Windows o reparar.";
            return "A ferramenta do Windows não conseguiu terminar. Tente de novo mais tarde.";
        }

        [DllImport("dnsapi.dll")] static extern bool DnsFlushResolverCache();
    }
}
