using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace Zelo
{
    public class Conclusao
    {
        public string Titulo { get; set; }
        public string Texto { get; set; }
        public bool Importante;
        public string Etiqueta { get { return Importante ? "Importante" : ""; } }
        public string Botao { get; set; }
        /// <summary>"rede" ou "servico:nome" (automáticas), "programa:texto" ou "portas".</summary>
        public string Acao;
        public bool TemBotao { get { return Botao != null; } }
        public string NomeBotao { get { return Botao + ": " + Titulo; } }
        public bool Automatica { get { return Acao != null && (Acao == "rede" || Acao.StartsWith("servico:", StringComparison.Ordinal)); } }
    }

    public class Evento
    {
        public string Origem;
        public int Id;
        public DateTime Quando;
        public string[] Dados = new string[0];
        public string Dado(int i) { return i < Dados.Length ? Dados[i] : ""; }
    }

    /// <summary>Procura nos registos do Windows problemas que se sentem como lentidão ou bloqueios.</summary>
    public static class RegistosWindows
    {
        public const int Dias = 14;
        static readonly string[] Discos = { "disk", "storahci", "stornvme", "Ntfs", "Microsoft-Windows-Ntfs" };
        static readonly string[] PlacasIntel = { "e2fnexpress", "e2fexpress", "e1dexpress", "e1rexpress", "e1iexpress" };

        public static List<Evento> Ler()
        {
            var l = new List<Evento>();
            Ler(l, "System", "EventID=7 or EventID=51 or EventID=153 or EventID=129 or EventID=55 or EventID=37 or EventID=27 or EventID=4231 or EventID=4266 or EventID=7000 or EventID=7034 or EventID=20");
            Ler(l, "System", "EventID=41 or EventID=42 or EventID=107 or EventID=109 or EventID=506 or EventID=507 or EventID=6005 or EventID=6006 or EventID=6008");
            Ler(l, "System", "Provider[@Name='Microsoft-Windows-WHEA-Logger'] and (Level=1 or Level=2 or Level=3)");
            Ler(l, "Application", "EventID=1000 or EventID=1002");
            return l;
        }

        static void Ler(List<Evento> l, string registo, string filtro)
        {
            string x = "*[System[(" + filtro + ") and TimeCreated[timediff(@SystemTime) <= " + (long)TimeSpan.FromDays(Dias).TotalMilliseconds + "]]]";
            try
            {
                using (var leitor = new EventLogReader(new EventLogQuery(registo, PathType.LogName, x)))
                {
                    EventRecord e;
                    while ((e = leitor.ReadEvent()) != null)
                        using (e)
                            l.Add(new Evento
                            {
                                Origem = e.ProviderName ?? "", Id = e.Id, Quando = e.TimeCreated ?? DateTime.MinValue,
                                Dados = e.Properties.Select(p => Convert.ToString(p.Value)).ToArray()
                            });
                }
            }
            catch (EventLogException) { }
            catch (UnauthorizedAccessException) { }
        }

        static string Vezes(int n) { return Formato.Contagem(n, "vez", "vezes"); }
        static string Ultima(IEnumerable<Evento> l) { return "A última foi a " + l.Max(e => e.Quando).ToString("d 'de' MMMM, 'às' HH:mm", Formato.Cultura) + "."; }

        public static List<Conclusao> Interpretar(List<Evento> eventos, Contexto c = null)
        {
            var r = new List<Conclusao>();
            Func<string[], int[], List<Evento>> de = (origens, ids) => eventos.Where(e => origens.Contains(e.Origem) && ids.Contains(e.Id)).ToList();

            var x = eventos.Where(e => e.Origem == "Microsoft-Windows-WHEA-Logger").ToList();
            if (x.Count > 0) r.Add(new Conclusao { Importante = true, Titulo = "O hardware comunicou erros", Texto = Vezes(x.Count) + ". Pode ser memória, processador ou uma placa. Se usa XMP ou overclock, desligue-o e veja se os erros param. " + Ultima(x) });

            x = de(Discos, new[] { 7, 51, 153, 129, 55 });
            if (x.Count > 0) r.Add(new Conclusao { Importante = true, Titulo = "Houve erros ao ler ou escrever num disco", Texto = Vezes(x.Count) + ". Pode ser um disco externo desligado a meio. Se não foi o caso, faça uma cópia de segurança. " + Ultima(x) });

            x = de(new[] { "Microsoft-Windows-Kernel-Power" }, new[] { 41 });
            if (x.Count > 0) r.Add(new Conclusao { Importante = x.Count > 2, Titulo = "O PC desligou-se sem encerrar o Windows", Texto = Vezes(x.Count) + ". Acontece com falhas de energia, bloqueios ou ao manter o botão premido. " + Ultima(x) });

            x = de(new[] { "Microsoft-Windows-Kernel-Processor-Power" }, new[] { 37 });
            if (x.Count > 0) r.Add(new Conclusao { Importante = true, Titulo = "O processador foi travado", Texto = "A placa-mãe limitou a velocidade, normalmente por calor ou energia. Limpe o pó e verifique as ventoinhas. " + Ultima(x) });

            x = de(new[] { "Tcpip" }, new[] { 4231, 4266 });
            if (x.Count > 0) r.Add(new Conclusao { Importante = true, Botao = "Ver programas", Acao = "portas", Titulo = "O Windows ficou sem portas de rede livres", Texto = Vezes(x.Count) + ". Um programa abriu ligações a mais, o que bloqueia a internet em todos os outros. Se voltar a acontecer, veja aqui qual é antes de reiniciar. " + Ultima(x) });

            // A ligação cai sempre ao suspender, desligar ou arrancar: isso não é um problema.
            var energia = eventos.Where(e => (e.Origem == "Microsoft-Windows-Kernel-Power" && e.Id != 41) || e.Origem == "EventLog").Select(e => e.Quando).ToList();
            x = de(PlacasIntel, new[] { 27 }).Where(e => !energia.Any(t => Math.Abs((t - e.Quando).TotalSeconds) < 90) && (c == null || c.RedeCorrigida == null || e.Quando > c.RedeCorrigida)).ToList();
            bool poupanca = c != null && c.PlacasComPoupanca.Count > 0;
            if (x.Count >= 5) r.Add(new Conclusao { Titulo = "A ligação por cabo à rede caiu", Botao = poupanca ? "Resolver" : null, Acao = poupanca ? "rede" : null,
                Texto = Vezes(x.Count) + " em " + Dias + " dias. " + (poupanca ? "A poupança de energia da placa está ligada e é uma causa conhecida. Se continuar depois de resolver, experimente" : "Experimente") + " outro cabo e outra porta do router. " + Ultima(x) });

            foreach (var g in de(new[] { "Application Error", "Application Hang" }, new[] { 1000, 1002 }).GroupBy(e => e.Dado(0), StringComparer.OrdinalIgnoreCase).Where(g => g.Key.Length > 0 && g.Count() > 1).OrderByDescending(g => g.Count()).Take(5))
                r.Add(new Conclusao { Titulo = g.Key + " fechou ou bloqueou", Texto = Vezes(g.Count()) + ". Atualize ou reinstale o programa. " + Ultima(g) });

            foreach (var g in de(new[] { "Service Control Manager" }, new[] { 7000, 7034 }).GroupBy(e => e.Dado(0), StringComparer.OrdinalIgnoreCase).Where(g => g.Key.Length > 0 && g.Count() > 2).OrderByDescending(g => g.Count()).Take(5))
            {
                var n = new Conclusao { Titulo = "O serviço " + g.Key + " falha repetidamente", Texto = Vezes(g.Count()) + ". Atualize o programa a que pertence, ou desinstale-o se não o usa. " + Ultima(g) };
                string interno = null;
                if (c != null && !c.Servicos.TryGetValue(g.Key, out interno)) continue; // já foi removido do Windows
                if (interno != null && c.Orfaos.Contains(interno))
                {
                    n.Texto = Vezes(g.Count()) + ". O ficheiro deste serviço já não existe: é um resto de um programa desinstalado. " + Ultima(g);
                    n.Botao = "Resolver";
                    n.Acao = "servico:" + interno;
                }
                else if (g.Key.IndexOf("queencreek", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    n.Texto = Vezes(g.Count()) + ". Pertence ao Intel Computing Improvement Program, que envia dados de utilização à Intel. O PC não precisa dele. " + Ultima(g);
                    n.Botao = "Desinstalar";
                    n.Acao = "programa:Computing Improvement Program";
                }
                r.Add(n);
            }

            // 0x80073D02: a aplicação estava aberta. Resolve-se sozinho.
            x = de(new[] { "Microsoft-Windows-WindowsUpdateClient" }, new[] { 20 }).Where(e => !e.Dados.Any(d => d == "2147958018" || d == "-2147009278" || d.Equals("0x80073D02", StringComparison.OrdinalIgnoreCase))).ToList();
            if (x.Count > 0) r.Add(new Conclusao { Titulo = "Há atualizações do Windows que falharam", Botao = "Ver reparação", Acao = "pagina:Reparacao", Texto = Vezes(x.Count) + ". Abra Definições › Windows Update e tente de novo. Se voltar a falhar, repare o Windows. " + Ultima(x) });

            return r.OrderByDescending(p => p.Importante).ToList();
        }
    }

    public class Amostra
    {
        public double Cpu, Memoria, Disco;
    }

    public class UsoPrograma
    {
        public string Nome;
        /// <summary>Segundos de processador gastos durante a gravação.</summary>
        public double SegundosCpu;
        public long BytesDisco;
    }

    public class Gravacao
    {
        public double Segundos;
        public int Nucleos = Environment.ProcessorCount;
        public List<Amostra> Amostras = new List<Amostra>();
        public List<UsoPrograma> Programas = new List<UsoPrograma>();
    }

    /// <summary>Regista o que o PC faz, uma vez por segundo. Fica tudo em memória: nada é gravado nem enviado.</summary>
    public class Gravador
    {
        public const int Maximo = 120, Minimo = 5;

        class Conta { public string Nome; public TimeSpan Cpu; public ulong Bytes; }
        class EstadoDisco { public long Parado, Agora; }

        Dictionary<int, Conta> antes;
        readonly Dictionary<string, UsoPrograma> uso = new Dictionary<string, UsoPrograma>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<int, EstadoDisco> discos = new Dictionary<int, EstadoDisco>();

        public async Task<Gravacao> Gravar(Action<int> progresso, CancellationToken parar)
        {
            var g = new Gravacao();
            var m = new Medidor();
            m.Cpu();
            Disco();
            await Task.Run(() => ContarProgramas());
            var relogio = Stopwatch.StartNew();
            while (g.Amostras.Count < Maximo && !parar.IsCancellationRequested)
            {
                await Task.WhenAny(Task.Delay(1000, parar));
                if (parar.IsCancellationRequested) break;
                g.Amostras.Add(await Task.Run(() =>
                {
                    long usada, total;
                    Medidor.Memoria(out usada, out total);
                    ContarProgramas();
                    return new Amostra { Cpu = m.Cpu(), Memoria = 100.0 * usada / total, Disco = Disco() };
                }));
                progresso(g.Amostras.Count);
            }
            g.Segundos = Math.Max(1, relogio.Elapsed.TotalSeconds);
            g.Programas = uso.Values.ToList();
            return g;
        }

        void ContarProgramas()
        {
            var agora = new Dictionary<int, Conta>();
            foreach (var p in Process.GetProcesses())
                using (p)
                {
                    if (p.Id <= 4) continue;
                    try
                    {
                        IntPtr h = OpenProcess(0x1000, false, p.Id); // consulta limitada
                        if (h == IntPtr.Zero) continue;
                        try
                        {
                            long criado, saida, kernel, utilizador;
                            Contadores io;
                            if (!GetProcessTimes(h, out criado, out saida, out kernel, out utilizador)) continue;
                            GetProcessIoCounters(h, out io);
                            agora[p.Id] = new Conta { Nome = p.ProcessName, Cpu = TimeSpan.FromTicks(kernel + utilizador), Bytes = io.BytesLidos + io.BytesEscritos };
                        }
                        finally { CloseHandle(h); }
                    }
                    catch (InvalidOperationException) { }
                }
            if (antes != null)
                foreach (var a in agora)
                {
                    Conta b;
                    if (!antes.TryGetValue(a.Key, out b) || b.Nome != a.Value.Nome || a.Value.Cpu < b.Cpu || a.Value.Bytes < b.Bytes) continue;
                    UsoPrograma u;
                    if (!uso.TryGetValue(b.Nome, out u)) uso[b.Nome] = u = new UsoPrograma { Nome = b.Nome };
                    u.SegundosCpu += (a.Value.Cpu - b.Cpu).TotalSeconds;
                    u.BytesDisco += (long)(a.Value.Bytes - b.Bytes);
                }
            antes = agora;
        }

        /// <returns>Percentagem de tempo ocupado do disco mais ocupado, desde a chamada anterior.</returns>
        double Disco()
        {
            double pior = 0;
            for (int n = 0; n < 16; n++)
                using (var h = CreateFile(@"\\.\PhysicalDrive" + n, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) // acesso 0: só consulta, sem administrador
                {
                    if (h.IsInvalid) continue;
                    var b = new byte[88];
                    int lidos;
                    if (!DeviceIoControl(h, 0x70020, IntPtr.Zero, 0, b, b.Length, out lidos, IntPtr.Zero)) continue;
                    var novo = new EstadoDisco { Parado = BitConverter.ToInt64(b, 32), Agora = BitConverter.ToInt64(b, 56) };
                    EstadoDisco velho;
                    if (discos.TryGetValue(n, out velho) && novo.Agora > velho.Agora)
                        pior = Math.Max(pior, 100 * (1 - (double)(novo.Parado - velho.Parado) / (novo.Agora - velho.Agora)));
                    discos[n] = novo;
                }
            return Math.Max(0, Math.Min(100, pior));
        }

        public static List<Conclusao> Concluir(Gravacao g)
        {
            var r = new List<Conclusao>();
            if (g.Amostras.Count == 0) return r;
            Func<Func<Amostra, bool>, double> parte = f => (double)g.Amostras.Count(f) / g.Amostras.Count;
            var cpu = g.Programas.OrderByDescending(p => p.SegundosCpu).FirstOrDefault();
            var disco = g.Programas.OrderByDescending(p => p.BytesDisco).FirstOrDefault();

            if (parte(a => a.Memoria >= 90) >= 0.25)
                r.Add(new Conclusao { Importante = true, Titulo = "A memória esteve quase cheia", Texto = "O Windows passa a usar o disco como memória, que é muito mais lento. Feche programas, ou considere juntar memória." });
            if (parte(a => a.Disco >= 90) >= 0.25)
                r.Add(new Conclusao { Importante = true, Titulo = "Um disco esteve no limite", Texto = disco == null ? "Espere que termine ou feche programas." : "O programa que mais leu e escreveu foi " + disco.Nome + ", com " + Formato.Tamanho(disco.BytesDisco) + "." });
            if (parte(a => a.Cpu >= 85) >= 0.25)
                r.Add(new Conclusao { Importante = true, Titulo = "O processador esteve no limite", Texto = cpu == null ? "Feche programas que não está a usar." : "O programa que mais o usou foi " + cpu.Nome + ". Se não precisa dele agora, feche-o." });
            else if (cpu != null && g.Nucleos > 2 && cpu.SegundosCpu / g.Segundos >= 0.85)
                r.Add(new Conclusao { Titulo = cpu.Nome + " ocupou " + Formato.Contagem((long)Math.Round(cpu.SegundosCpu / g.Segundos), "núcleo inteiro", "núcleos inteiros"), Texto = "O resto do processador esteve livre. Se é este o programa lento, o limite pode estar nele: muitas tarefas só conseguem usar um núcleo." });
            if (r.Count == 0)
                r.Add(new Conclusao { Titulo = "O processador, a memória e os discos tinham margem", Texto = "Se o PC esteve lento durante a gravação, a causa pode ser a placa gráfica, a internet ou o próprio programa. O Zelo não mede essas partes." });
            return r;
        }

        public static List<Linha> Resumo(Gravacao g)
        {
            Func<double, string> pc = v => v.ToString("0", Formato.Cultura) + "%";
            Func<Func<Amostra, double>, string> mm = f => "média " + pc(g.Amostras.Average(f)) + ", máximo " + pc(g.Amostras.Max(f));
            var l = new List<Linha>
            {
                new Linha { Rotulo = "Duração", Valor = Formato.Contagem((long)Math.Round(g.Segundos), "segundo", "segundos") },
                new Linha { Rotulo = "Processador", Valor = mm(a => a.Cpu) },
                new Linha { Rotulo = "Memória", Valor = mm(a => a.Memoria) },
                new Linha { Rotulo = "Disco mais ocupado", Valor = mm(a => a.Disco) }
            };
            string c = string.Join(", ", g.Programas.Where(p => p.SegundosCpu > 0).OrderByDescending(p => p.SegundosCpu).Take(3)
                .Select(p => p.Nome + " (" + (100 * p.SegundosCpu / g.Segundos / g.Nucleos).ToString("0.0", Formato.Cultura) + "%)"));
            string d = string.Join(", ", g.Programas.Where(p => p.BytesDisco > 1 << 20).OrderByDescending(p => p.BytesDisco).Take(3)
                .Select(p => p.Nome + " (" + Formato.Tamanho(p.BytesDisco) + ")"));
            if (c.Length > 0) l.Add(new Linha { Rotulo = "Mais processador", Valor = c });
            if (d.Length > 0) l.Add(new Linha { Rotulo = "Mais leituras e escritas", Valor = d });
            return l;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Contadores { public ulong Leituras, Escritas, Outras, BytesLidos, BytesEscritos, BytesOutros; }

        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint acesso, bool herdar, int id);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr h, out long criado, out long saida, out long kernel, out long utilizador);
        [DllImport("kernel32.dll")] static extern bool GetProcessIoCounters(IntPtr h, out Contadores c);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern SafeFileHandle CreateFile(string nome, uint acesso, uint partilha, IntPtr seguranca, uint criacao, uint opcoes, IntPtr modelo);
        [DllImport("kernel32.dll")]
        static extern bool DeviceIoControl(SafeFileHandle h, uint codigo, IntPtr entrada, int tamanhoEntrada, byte[] saida, int tamanhoSaida, out int devolvidos, IntPtr sobreposto);
    }
}
