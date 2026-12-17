using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Zelo
{
    public class ItemProcesso
    {
        /// <summary>Nome do processo, sem .exe.</summary>
        public string Processo;
        public string Nome { get; set; }
        public double Cpu { get; set; }
        public long Memoria { get; set; }
        public bool PodeFechar { get; set; }
        public string CpuTexto { get { return Cpu.ToString("0.0", Formato.Cultura) + "%"; } }
        public string MemoriaTexto { get { return Formato.Tamanho(Memoria); } }
        public string NomeFechar { get { return "Fechar " + Nome; } }
    }

    public class Recomendacao
    {
        public string Titulo { get; set; }
        public string Texto { get; set; }
        public string Botao { get; set; }
        /// <summary>Quanto este problema desconta na pontuação.</summary>
        public int Pontos { get; set; }
        public string PontosTexto { get { return "Resolver dá +" + Pontos + " pontos"; } }
        /// <summary>Página a abrir, endereço do Windows, ou "xmp" para as instruções da BIOS.</summary>
        public string Destino;
        public bool TemBotao { get { return Botao != null; } }
        public string NomeBotao { get { return Botao + ": " + Titulo; } }
    }

    public class EstadoPC
    {
        public int MemoriaAtual, MemoriaNominal, ProgramasArranque;
        public double MemoriaUsada;
        public TimeSpan Ligado;
        public bool PoucoEspaco, SemAntivirus, SemFirewall, FaltaReiniciar;
        /// <summary>0 saudável, 1 com avisos, 2 com falhas.</summary>
        public int SaudeDiscos;
        /// <summary>Bytes que a limpeza recomendada liberta, e atualizações encontradas. 0 se ainda não foram verificados.</summary>
        public long PorLimpar;
        public int PorAtualizar;
        public Guid? Modo;
    }

    /// <summary>Mede o sistema. Cada instância guarda a medição anterior, para calcular a diferença.</summary>
    public class Medidor
    {
        long parado, total;
        readonly Dictionary<int, TimeSpan> cpuAnterior = new Dictionary<int, TimeSpan>();
        readonly HashSet<int> semAcesso = new HashSet<int>();
        readonly Dictionary<string, string> nomes = new Dictionary<string, string>();
        readonly Stopwatch relogio = new Stopwatch();

        // Fechar a janela principal destes deixava o Windows sem ambiente de trabalho ou sem aplicações da Store.
        static readonly HashSet<string> Protegidos = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "explorer", "ApplicationFrameHost", "SystemSettings", "TextInputHost", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "LockApp", "Zelo", "Testes" };

        /// <returns>Utilização do processador desde a chamada anterior, de 0 a 100.</returns>
        public double Cpu()
        {
            long p, k, u;
            if (!GetSystemTimes(out p, out k, out u)) return 0;
            long dp = p - parado, dt = k + u - total; // o tempo de kernel já inclui o tempo parado
            parado = p;
            total = k + u;
            return dt <= 0 ? 0 : Math.Max(0, Math.Min(100, 100.0 * (dt - dp) / dt));
        }

        public static void Memoria(out long usada, out long existente)
        {
            var m = new EstadoMemoria { tamanho = (uint)Marshal.SizeOf(typeof(EstadoMemoria)) };
            if (!GlobalMemoryStatusEx(ref m)) { usada = 0; existente = 1; return; }
            existente = (long)m.total;
            usada = (long)(m.total - m.livre);
        }

        /// <summary>Junta os processos do mesmo programa e devolve os que gastam mais memória.</summary>
        public List<ItemProcesso> Processos(int maximo)
        {
            double segundos = relogio.IsRunning ? relogio.Elapsed.TotalSeconds : 0;
            relogio.Restart();
            var grupos = new Dictionary<string, ItemProcesso>(StringComparer.OrdinalIgnoreCase);
            var vistos = new HashSet<int>();
            foreach (var p in Process.GetProcesses())
                using (p)
                {
                    try
                    {
                        if (p.Id <= 4) continue;
                        vistos.Add(p.Id);
                        string n = p.ProcessName;
                        ItemProcesso g;
                        if (!grupos.TryGetValue(n, out g)) grupos[n] = g = new ItemProcesso { Processo = n };
                        g.Memoria += p.PrivateMemorySize64;
                        if (!g.PodeFechar && !Protegidos.Contains(n) && p.MainWindowHandle != IntPtr.Zero) g.PodeFechar = true;
                        if (!nomes.ContainsKey(n)) nomes[n] = Descricao(p) ?? n;
                        if (semAcesso.Contains(p.Id)) continue;
                        TimeSpan agora = p.TotalProcessorTime, antes;
                        if (segundos > 0 && cpuAnterior.TryGetValue(p.Id, out antes) && agora >= antes)
                            g.Cpu += 100 * (agora - antes).TotalSeconds / segundos / Environment.ProcessorCount;
                        cpuAnterior[p.Id] = agora;
                    }
                    catch (Win32Exception) { semAcesso.Add(p.Id); } // processos protegidos do Windows
                    catch (InvalidOperationException) { } // terminou entretanto
                }
            foreach (int id in cpuAnterior.Keys.Where(i => !vistos.Contains(i)).ToList()) cpuAnterior.Remove(id);
            semAcesso.IntersectWith(vistos);
            var lista = grupos.Values.OrderByDescending(g => g.Memoria).Take(maximo).ToList();
            foreach (var g in lista)
            {
                string nome;
                g.Nome = nomes.TryGetValue(g.Processo, out nome) ? nome : g.Processo;
                g.Cpu = Math.Min(100, g.Cpu);
            }
            return lista;
        }

        static string Descricao(Process p)
        {
            try
            {
                string d = p.MainModule.FileVersionInfo.FileDescription;
                return string.IsNullOrWhiteSpace(d) ? null : d.Trim();
            }
            catch (Win32Exception) { return null; }
            catch (InvalidOperationException) { return null; }
            catch (FileNotFoundException) { return null; }
        }

        /// <summary>Pede ao programa para fechar, como no X da janela. Ele pode perguntar se quer guardar.</summary>
        public static void Fechar(string processo)
        {
            foreach (var p in Process.GetProcessesByName(processo))
                using (p)
                    try { if (p.MainWindowHandle != IntPtr.Zero) p.CloseMainWindow(); }
                    catch (InvalidOperationException) { }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct EstadoMemoria
        {
            public uint tamanho, percentagem;
            public ulong total, livre, totalPaginacao, livrePaginacao, totalVirtual, livreVirtual, livreExtra;
        }
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long parado, out long kernel, out long utilizador);
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref EstadoMemoria m);
    }

    /// <summary>Modo de energia do Windows (Definições › Sistema › Energia). Só existe com o plano Equilibrado.</summary>
    public static class Energia
    {
        public static readonly Guid Poupanca = new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a");
        public static readonly Guid Equilibrado = Guid.Empty;
        public static readonly Guid Desempenho = new Guid("ded574b5-45a0-4f42-8737-46345c09c238");
        static readonly Guid PlanoEquilibrado = new Guid("381b4222-f694-41f0-9685-ff5bb260df2e");

        /// <returns>null se este PC não usar modos de energia.</returns>
        public static Guid? Ler()
        {
            try
            {
                IntPtr p;
                if (PowerGetActiveScheme(IntPtr.Zero, out p) != 0) return null;
                var plano = (Guid)Marshal.PtrToStructure(p, typeof(Guid));
                LocalFree(p);
                Guid g;
                if (plano != PlanoEquilibrado || PowerGetActualOverlayScheme(out g) != 0) return null;
                return g;
            }
            catch (EntryPointNotFoundException) { return null; }
        }

        public static bool Definir(Guid modo)
        {
            try { return PowerSetActiveOverlayScheme(modo) == 0 && Ler() == modo; }
            catch (EntryPointNotFoundException) { return false; }
        }

        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr raiz, out IntPtr plano);
        [DllImport("powrprof.dll")] static extern uint PowerGetActualOverlayScheme(out Guid modo);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveOverlayScheme(Guid modo);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
    }

    public static class Conselheiro
    {
        /// <summary>Velocidade anunciada na referência do módulo, como em "CMW32GX4M2E3200C16". 0 se não a indicar.</summary>
        public static int VelocidadeNominal(string referencia)
        {
            var m = Regex.Match(referencia ?? "", @"(?<!\d)(\d{4})C\d{2}(?!\d)");
            int v = m.Success ? int.Parse(m.Groups[1].Value) : 0;
            return v >= 2133 && v <= 9600 ? v : 0;
        }

        public static List<Recomendacao> Avaliar(EstadoPC e)
        {
            var l = new List<Recomendacao>();
            if (e.SaudeDiscos > 0)
                l.Add(new Recomendacao { Pontos = e.SaudeDiscos > 1 ? 50 : 30, Titulo = e.SaudeDiscos > 1 ? "Um disco está com falhas" : "Um disco tem avisos", Texto = "Faça já uma cópia de segurança dos seus ficheiros.", Botao = "Ver discos", Destino = "PC" });
            if (e.SemAntivirus)
                l.Add(new Recomendacao { Pontos = 30, Titulo = "O PC está sem proteção antivírus", Texto = "Ative a proteção em tempo real na Segurança do Windows.", Botao = "Abrir Segurança", Destino = "windowsdefender:" });
            if (e.SemFirewall)
                l.Add(new Recomendacao { Pontos = 15, Titulo = "A firewall está desligada", Texto = "Volte a ligá-la na Segurança do Windows.", Botao = "Abrir Segurança", Destino = "windowsdefender:" });
            if (e.MemoriaNominal > 0 && e.MemoriaAtual > 0 && e.MemoriaAtual < e.MemoriaNominal * 0.95)
                l.Add(new Recomendacao
                {
                    Pontos = 10, Titulo = "A memória está abaixo da velocidade anunciada",
                    Texto = "Funciona a " + e.MemoriaAtual + " MT/s, mas os módulos são de " + e.MemoriaNominal + ". Ative o perfil XMP na BIOS.",
                    Botao = "Ver como", Destino = "xmp"
                });
            if (e.Modo == Energia.Poupanca)
                l.Add(new Recomendacao { Pontos = 10, Titulo = "O modo de energia limita a velocidade", Texto = "Escolha «Equilibrado» ou «Melhor desempenho» nesta página." });
            if (e.MemoriaUsada >= 0.85)
                l.Add(new Recomendacao { Pontos = 10, Titulo = "A memória está quase cheia", Texto = "Feche os programas que não está a usar. Veja na lista quais gastam mais." });
            if (e.PoucoEspaco)
                l.Add(new Recomendacao { Pontos = 15, Titulo = "O disco do Windows está quase cheio", Texto = "Com menos de 10% livre, o Windows e as atualizações ficam mais lentos.", Botao = "Abrir Limpeza", Destino = "Limpeza" });
            if (e.ProgramasArranque > 5)
                l.Add(new Recomendacao { Pontos = 10, Titulo = e.ProgramasArranque + " programas abrem com o Windows", Texto = "Desligue os que não precisa logo ao iniciar.", Botao = "Abrir Arranque", Destino = "Arranque" });
            if (e.Ligado.TotalDays >= 7)
                l.Add(new Recomendacao { Pontos = 5, Titulo = "O PC está ligado há " + Formato.Duracao(e.Ligado), Texto = "Reiniciar liberta memória e termina atualizações pendentes." });
            if (e.FaltaReiniciar)
                l.Add(new Recomendacao { Pontos = 5, Titulo = "O Windows está à espera de reiniciar", Texto = "Reinicie para terminar de instalar atualizações." });
            if (e.PorAtualizar > 0)
                l.Add(new Recomendacao { Pontos = 5, Titulo = Formato.Contagem(e.PorAtualizar, "programa por atualizar", "programas por atualizar"), Texto = "As versões novas corrigem erros e falhas de segurança.", Botao = "Abrir Atualizações", Destino = "Atualizacoes" });
            if (e.PorLimpar >= 1L << 30)
                l.Add(new Recomendacao { Pontos = 5, Titulo = "Pode libertar " + Formato.Tamanho(e.PorLimpar), Texto = "São ficheiros de que o PC já não precisa.", Botao = "Abrir Limpeza", Destino = "Limpeza" });
            return l.OrderByDescending(r => r.Pontos).ToList();
        }

        /// <summary>Começa em 100 e desce só por problemas encontrados. Usar o Zelo, por si, não dá pontos.</summary>
        public static int Pontuacao(IEnumerable<Recomendacao> problemas) { return Math.Max(0, 100 - problemas.Sum(r => r.Pontos)); }

        public static string Nivel(int pontos)
        {
            return pontos >= 90 ? "Em muito bom estado" : pontos >= 75 ? "Em bom estado" : pontos >= 50 ? "Precisa de atenção" : "Precisa de cuidados urgentes";
        }
    }

    public static class Protecao
    {
        /// <param name="tipo">1 firewall, 4 antivírus.</param>
        /// <returns>true só quando o Windows diz que a proteção está em mau estado.</returns>
        static bool Falha(uint tipo)
        {
            try
            {
                int estado;
                return WscGetSecurityProviderHealth(tipo, out estado) == 0 && estado == 2;
            }
            catch (DllNotFoundException) { return false; }
        }

        public static bool SemFirewall { get { return Falha(1); } }
        public static bool SemAntivirus { get { return Falha(4); } }

        public static bool FaltaReiniciar
        {
            get
            {
                using (var r = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64))
                    return new[] { @"WindowsUpdate\Auto Update\RebootRequired", @"Component Based Servicing\RebootPending" }.Any(c =>
                    {
                        using (var k = r.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\" + c)) return k != null;
                    });
            }
        }

        [DllImport("wscapi.dll")] static extern int WscGetSecurityProviderHealth(uint tipo, out int estado);
    }
}
