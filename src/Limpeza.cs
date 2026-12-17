using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Zelo
{
    public class ResultadoLimpeza
    {
        public long Bytes;
        public long Ficheiros;
        public long Ignorados;
        public bool Interrompida;
    }

    /// <summary>Um conjunto de pastas que pode ser analisado e limpo com as mesmas regras.</summary>
    public class ItemLimpeza : Observavel
    {
        public string Categoria;
        public string Nome { get; set; }
        public string Descricao { get; set; }
        public List<string> Pastas = new List<string>();
        public TimeSpan IdadeMinima = TimeSpan.FromHours(24);
        public bool PrecisaAdmin;
        /// <summary>Processos que têm de estar fechados para a limpeza ser segura (sem .exe).</summary>
        public string[] Processos = new string[0];
        /// <summary>Fim do nome dos ficheiros a apagar. Com filtro, as subpastas não são tocadas.</summary>
        public string Filtro;
        /// <summary>Outra razão para não limpar agora, ou null.</summary>
        public Func<string> Impede;
        /// <summary>Ferramenta do Windows: só se sabe quanto liberta no fim.</summary>
        public bool Varia;
        /// <summary>Singular e plural, quando se contam entradas em vez de bytes.</summary>
        public string[] Unidade;
        public Func<long> Contar;
        public Func<List<string>> Listar;
        public Func<ResultadoLimpeza> Executar;
        public string NomePrograma;
        public bool Reciclagem;

        bool marcado, disponivel = true;
        string estado = "";
        long bytes = -1;

        public bool Marcado { get { return marcado; } set { Mudar(ref marcado, value); } }
        public bool Disponivel { get { return disponivel; } set { Mudar(ref disponivel, value); } }
        public string Estado { get { return estado; } set { Mudar(ref estado, value); } }
        /// <summary>-1 enquanto não houver análise.</summary>
        public long Bytes
        {
            get { return bytes; }
            set { Mudar(ref bytes, value); Avisar("TamanhoTexto"); }
        }
        public string TamanhoTexto
        {
            get { return Varia ? "Varia" : bytes < 0 ? "" : Unidade != null ? Formato.Contagem(bytes, Unidade[0], Unidade[1]) : Formato.Tamanho(bytes); }
        }
        /// <summary>Bytes que contam para o total.</summary>
        public long Soma { get { return Varia || Unidade != null || bytes < 0 ? 0 : bytes; } }
        public bool Pronto { get { return Marcado && Disponivel && (Varia || bytes > 0); } }
        public bool TemDetalhes { get { return Pastas.Count > 0 || Listar != null; } }
        public string NomeDetalhes { get { return "Ver detalhes: " + Nome; } }

        public List<string> Detalhes() { return Listar != null ? Listar() : Pastas.Where(Directory.Exists).ToList(); }

        /// <summary>Razão pela qual o item não pode ser limpo agora, ou null.</summary>
        public string Impedimento()
        {
            if (PrecisaAdmin && !Sistema.Administrador) return "Precisa de permissão de administrador";
            foreach (string nome in Processos)
            {
                Process[] p = Process.GetProcessesByName(nome);
                foreach (var x in p) x.Dispose();
                if (p.Length > 0) return "Feche o " + NomePrograma + " para limpar (pode estar aberto em segundo plano)";
            }
            return Impede == null ? null : Impede();
        }
    }

    public static class Limpador
    {
        static readonly string[] CachesChromium = { "Cache", "Code Cache", "GPUCache" };
        static readonly string[] ProcessosJetBrains = { "idea64", "pycharm64", "webstorm64", "phpstorm64", "rider64", "clion64", "goland64", "rubymine64", "datagrip64", "rustrover64", "dataspell64" };

        public static List<ItemLimpeza> Criar()
        {
            string local = Sistema.DadosLocais;
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string comum = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string perfil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var lista = new List<ItemLimpeza>();

            // ---------- Sistema ----------
            lista.Add(new ItemLimpeza
            {
                Categoria = "Sistema", Nome = "Ficheiros temporários",
                Descricao = "Restos deixados pelos programas, com mais de 24 horas.",
                Pastas = { Path.Combine(local, "Temp") }, Marcado = true
            });
            lista.Add(new ItemLimpeza
            {
                Categoria = "Sistema", Nome = "Relatórios de erros",
                Descricao = "Registos de programas que bloquearam, com mais de 24 horas.",
                Pastas =
                {
                    Path.Combine(local, "CrashDumps"),
                    Path.Combine(local, @"Microsoft\Windows\WER\ReportArchive"),
                    Path.Combine(local, @"Microsoft\Windows\WER\ReportQueue")
                },
                Marcado = true
            });
            lista.Add(new ItemLimpeza
            {
                Categoria = "Sistema", Nome = "Ficheiros temporários do Windows",
                Descricao = "Restos de instalações e serviços do sistema, com mais de 24 horas.",
                Pastas = { Path.Combine(windows, "Temp") }, PrecisaAdmin = true, Marcado = true
            });
            lista.Add(new ItemLimpeza
            {
                Categoria = "Sistema", Nome = "Registos do Windows",
                Descricao = "Registos de instalação, atualização e manutenção, com mais de 7 dias.",
                Pastas = { Path.Combine(windows, "Logs"), Path.Combine(windows, "Panther"), Path.Combine(windows, "debug"), Path.Combine(comum, @"USOShared\Logs") },
                PrecisaAdmin = true, Marcado = true, IdadeMinima = TimeSpan.FromDays(7)
            });
            lista.Add(new ItemLimpeza
            {
                Categoria = "Sistema", Nome = "Relatórios de erros do sistema",
                Descricao = "Bloqueios do Windows com mais de 30 dias. Os recentes ficam, porque ajudam a encontrar a causa.",
                Pastas =
                {
                    Path.Combine(windows, "Minidump"), Path.Combine(windows, "LiveKernelReports"),
                    Path.Combine(comum, @"Microsoft\Windows\WER\ReportArchive"), Path.Combine(comum, @"Microsoft\Windows\WER\ReportQueue")
                },
                PrecisaAdmin = true, Marcado = true, IdadeMinima = TimeSpan.FromDays(30)
            });

            // ---------- Navegadores ----------
            Navegador(lista, "Microsoft Edge", "msedge", Path.Combine(local, @"Microsoft\Edge\User Data"));
            Navegador(lista, "Google Chrome", "chrome", Path.Combine(local, @"Google\Chrome\User Data"));
            Navegador(lista, "Brave", "brave", Path.Combine(local, @"BraveSoftware\Brave-Browser\User Data"));
            Navegador(lista, "Vivaldi", "vivaldi", Path.Combine(local, @"Vivaldi\User Data"));
            string opera = @"Opera Software\Opera Stable";
            Cache(lista, "Navegadores", "Opera", new[] { "opera" }, DescricaoNavegador,
                new[] { Path.Combine(local, opera), Path.Combine(local, opera, "Default"), Path.Combine(roaming, opera), Path.Combine(roaming, opera, "Default") }
                    .SelectMany(p => CachesChromium.Select(c => Path.Combine(p, c))));
            Cache(lista, "Navegadores", "Firefox", new[] { "firefox" }, DescricaoNavegador,
                Subpastas(Path.Combine(local, @"Mozilla\Firefox\Profiles")).Select(p => Path.Combine(p, "cache2")));

            // ---------- Aplicações ----------
            Aplicacao(lista, "Aplicações", "Discord", "Discord", Path.Combine(roaming, "discord"));
            Aplicacao(lista, "Aplicações", "Slack", "slack", Path.Combine(roaming, "Slack"));
            var adobe = Cache(lista, "Aplicações", "Adobe Premiere e After Effects", new[] { "Adobe Premiere Pro", "AfterFX", "Adobe Media Encoder" },
                "Pré-visualizações de vídeo e som. São criadas de novo ao abrir os projetos.",
                new[] { "Media Cache", "Media Cache Files" }.Select(p => Path.Combine(roaming, @"Adobe\Common", p)));
            if (adobe != null) adobe.Marcado = false;

            // ---------- Programação ----------
            var jetbrains = Subpastas(Path.Combine(local, "JetBrains")).Where(p => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(p), @"^[A-Za-z]+20\d\d\.\d\z")).ToList();
            var temporarios = Cache(lista, "Programação", "JetBrains", ProcessosJetBrains, "Temporários, registos e cache do navegador interno, com mais de 24 horas. Mantém projetos, definições e histórico local.",
                jetbrains.SelectMany(p => new[] { "tmp", "log", @"jcef_cache\Default\Cache", @"jcef_cache\Default\Code Cache", @"jcef_cache\Default\GPUCache" }.Select(c => Path.Combine(p, c))));
            if (temporarios != null) { temporarios.Nome = "Temporários do JetBrains"; temporarios.IdadeMinima = TimeSpan.FromHours(24); }
            var indices = Cache(lista, "Programação", "JetBrains", ProcessosJetBrains, "O programa volta a criar os índices: da próxima vez, abrir os projetos demora mais.",
                jetbrains.SelectMany(p => new[] { "caches", "index" }.Select(c => Path.Combine(p, c))));
            if (indices != null) { indices.Nome = "Índices do JetBrains"; indices.Marcado = false; }
            Aplicacao(lista, "Programação", "Visual Studio Code", "Code", Path.Combine(roaming, "Code"));
            var ferramentas = new[] { @"npm-cache\_cacache", @"pip\cache", @"Yarn\Cache", "pnpm-cache", @"NuGet\v3-cache" }.Select(p => Path.Combine(local, p)).Where(Directory.Exists).ToList();
            if (ferramentas.Count > 0) lista.Add(new ItemLimpeza
            {
                Categoria = "Programação", Nome = "Cache de ferramentas de programação",
                Descricao = "Pacotes do npm, pip, Yarn, pnpm e NuGet. Voltam a ser transferidos quando forem precisos.",
                Pastas = ferramentas
            });

            // ---------- Ferramentas de IA ----------
            Aplicacao(lista, "Ferramentas de IA", "Claude", "claude", Path.Combine(roaming, "Claude"));
            Aplicacao(lista, "Ferramentas de IA", "Cursor", "Cursor", Path.Combine(roaming, "Cursor"));
            Aplicacao(lista, "Ferramentas de IA", "Windsurf", "Windsurf", Path.Combine(roaming, "Windsurf"));

            // ---------- Jogos ----------
            const string loja = "Páginas e imagens da loja. Mantém os jogos e a sessão iniciada.";
            Cache(lista, "Jogos", "Steam", new[] { "steam", "steamwebhelper" }, loja, new[] { @"Steam\htmlcache\Cache", @"Steam\htmlcache\Code Cache", @"Steam\htmlcache\GPUCache", @"Steam\htmlcache\Default\Cache", @"Steam\htmlcache\Default\Code Cache", @"Steam\htmlcache\Default\GPUCache" }.Select(p => Path.Combine(local, p)));
            Cache(lista, "Jogos", "Epic Games", new[] { "EpicGamesLauncher" }, loja,
                Subpastas(Path.Combine(local, @"EpicGamesLauncher\Saved")).Where(p => Path.GetFileName(p).StartsWith("webcache", StringComparison.OrdinalIgnoreCase)).SelectMany(p => CachesChromium.Select(c => Path.Combine(p, c))));
            Cache(lista, "Jogos", "Battle.net", new[] { "Battle.net" }, loja, new[] { Path.Combine(local, @"Battle.net\Cache") });
            lista.Add(new ItemLimpeza
            {
                Categoria = "Jogos", Nome = "Cache gráfica",
                Descricao = "O Windows volta a criá-la. Os jogos podem demorar mais a abrir da primeira vez.",
                Pastas =
                {
                    Path.Combine(local, "D3DSCache"), Path.Combine(local, @"NVIDIA\DXCache"), Path.Combine(local, @"NVIDIA\GLCache"),
                    Path.Combine(perfil, @"AppData\LocalLow\NVIDIA\PerDriverVersion\DXCache"),
                    Path.Combine(local, @"AMD\DxCache"), Path.Combine(local, @"AMD\DxcCache"), Path.Combine(local, @"AMD\GLCache")
                }
            });

            // ---------- Reciclagem e atalhos ----------
            lista.Add(new ItemLimpeza
            {
                Categoria = "Reciclagem e atalhos", Nome = "Reciclagem",
                Descricao = "Elimina de vez tudo o que está na Reciclagem, em todos os discos.",
                Reciclagem = true
            });
            lista.Add(new ItemLimpeza
            {
                Categoria = "Reciclagem e atalhos", Nome = "Atalhos sem destino",
                Descricao = "Atalhos do ambiente de trabalho e do menu Iniciar para programas que já não existem. Vão para a Reciclagem.",
                Unidade = new[] { "atalho", "atalhos" },
                Listar = () => LimpezaExtra.AtalhosPartidos(LimpezaExtra.PastasAtalhos()),
                Contar = () => LimpezaExtra.AtalhosPartidos(LimpezaExtra.PastasAtalhos()).Count,
                Executar = () =>
                {
                    var l = LimpezaExtra.AtalhosPartidos(LimpezaExtra.PastasAtalhos());
                    if (l.Count > 0) ProcuraFicheiros.Reciclar(l, IntPtr.Zero);
                    return new ResultadoLimpeza { Ficheiros = l.Count(f => !File.Exists(f)) };
                }
            });

            // ---------- Rastros de privacidade ----------
            lista.Add(new ItemLimpeza
            {
                Categoria = "Rastros de privacidade", Nome = "Itens recentes",
                Descricao = "A lista de ficheiros e pastas abertos há pouco. Os ficheiros não são apagados.",
                Pastas = { Path.Combine(roaming, @"Microsoft\Windows\Recent") }, Filtro = ".lnk", IdadeMinima = TimeSpan.Zero
            });
            lista.Add(new ItemLimpeza
            {
                Categoria = "Rastros de privacidade", Nome = "Documentos e comandos recentes",
                Descricao = "Documentos abertos, comandos da janela Executar e caminhos escritos no Explorador. Nota-se depois de terminar sessão.",
                Unidade = new[] { "entrada", "entradas" },
                Contar = () => LimpezaExtra.ContarRastros(LimpezaExtra.Explorador),
                Executar = () =>
                {
                    long n = LimpezaExtra.ContarRastros(LimpezaExtra.Explorador);
                    LimpezaExtra.ApagarRastros(LimpezaExtra.Explorador);
                    return new ResultadoLimpeza { Ficheiros = n - LimpezaExtra.ContarRastros(LimpezaExtra.Explorador) };
                }
            });
            lista.Add(new ItemLimpeza
            {
                Categoria = "Rastros de privacidade", Nome = "Histórico do PowerShell",
                Descricao = "Os comandos que escreveu no terminal. Deixa de os poder repetir com a seta para cima.",
                Pastas = { Path.Combine(roaming, @"Microsoft\Windows\PowerShell\PSReadLine") }, Filtro = "_history.txt", IdadeMinima = TimeSpan.Zero
            });

            // ---------- Manutenção do Windows ----------
            const string manutencao = "Manutenção do Windows";
            lista.Add(new ItemLimpeza
            {
                Categoria = manutencao, Nome = "Transferências do Windows Update",
                Descricao = "Atualizações transferidas há mais de 7 dias. Se alguma ainda for precisa, o Windows volta a transferi-la.",
                Pastas = { Path.Combine(windows, @"SoftwareDistribution\Download") }, PrecisaAdmin = true, IdadeMinima = TimeSpan.FromDays(7), Impede = LimpezaExtra.WindowsOcupado
            });
            lista.Add(new ItemLimpeza
            {
                Categoria = manutencao, Nome = "Cache da Otimização da Entrega",
                Descricao = "Partes de atualizações guardadas para partilhar com outros PCs. Usa a ferramenta do Windows.",
                PrecisaAdmin = true, Varia = true, Executar = LimpezaExtra.LimparOtimizacaoEntrega
            });
            lista.Add(new ItemLimpeza
            {
                Categoria = manutencao, Nome = "Versões antigas de componentes",
                Descricao = "Usa a ferramenta do Windows e pode demorar 10 minutos ou mais, sem poder parar a meio. Pode deixar de conseguir desinstalar atualizações recentes.",
                PrecisaAdmin = true, Varia = true, Impede = LimpezaExtra.WindowsOcupado, Executar = LimpezaExtra.LimparComponentes
            });
            return lista;
        }

        public static List<GrupoLimpeza> Agrupar(IEnumerable<ItemLimpeza> itens)
        {
            return itens.GroupBy(i => i.Categoria).Select(g => new GrupoLimpeza { Nome = g.Key, Itens = g.ToList() }).ToList();
        }

        const string DescricaoNavegador = "Cópias de páginas e imagens. Mantém palavras-passe, favoritos e histórico.";

        static void Navegador(List<ItemLimpeza> lista, string nome, string processo, string dados)
        {
            Cache(lista, "Navegadores", nome, new[] { processo }, DescricaoNavegador, Subpastas(dados)
                .Where(p =>
                {
                    string n = Path.GetFileName(p);
                    return n == "Default" || n.StartsWith("Profile ", StringComparison.Ordinal);
                })
                .SelectMany(p => CachesChromium.Select(c => Path.Combine(p, c))));
        }

        static void Aplicacao(List<ItemLimpeza> lista, string categoria, string nome, string processo, string dados)
        {
            Cache(lista, categoria, nome, new[] { processo }, "Cópias temporárias. Mantém a sessão iniciada e as definições.",
                CachesChromium.Concat(new[] { "CachedData" }).Select(p => Path.Combine(dados, p)));
        }

        /// <returns>O item criado, ou null se nenhuma das pastas existir neste PC.</returns>
        static ItemLimpeza Cache(List<ItemLimpeza> lista, string categoria, string nome, string[] processos, string descricao, IEnumerable<string> pastas)
        {
            var existem = pastas.Where(Directory.Exists).ToList();
            if (existem.Count == 0) return null;
            var i = new ItemLimpeza
            {
                Categoria = categoria, Nome = "Cache do " + nome, Descricao = descricao, Pastas = existem,
                Processos = processos, NomePrograma = nome, IdadeMinima = TimeSpan.Zero, Marcado = true
            };
            lista.Add(i);
            return i;
        }

        static string[] Subpastas(string p)
        {
            try { return Directory.Exists(p) ? Directory.GetDirectories(p) : new string[0]; }
            catch (IOException) { return new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }
        }

        public static ResultadoLimpeza Analisar(ItemLimpeza item, CancellationToken ct)
        {
            if (item.Varia) return new ResultadoLimpeza();
            if (item.Contar != null) return new ResultadoLimpeza { Bytes = item.Contar() };
            return item.Reciclagem ? LerReciclagem() : Percorrer(item, false, ct);
        }

        /// <summary>Se for interrompida, devolve o que já foi apagado em vez de lançar uma exceção.</summary>
        public static ResultadoLimpeza Limpar(ItemLimpeza item, CancellationToken ct)
        {
            if (item.Executar != null) return ct.IsCancellationRequested ? new ResultadoLimpeza { Interrompida = true } : item.Executar();
            if (!item.Reciclagem) return Percorrer(item, true, ct);
            var r = LerReciclagem();
            if (r.Ficheiros == 0) return r;
            // 7 = sem confirmação, janela nem som: a aplicação já pediu confirmação.
            int hr = SHEmptyRecycleBin(IntPtr.Zero, null, 7);
            if (hr != 0) throw new IOException("Não foi possível esvaziar a Reciclagem (0x" + hr.ToString("X8") + ").");
            return r;
        }

        static ResultadoLimpeza Percorrer(ItemLimpeza item, bool apagar, CancellationToken ct)
        {
            var r = new ResultadoLimpeza();
            DateTime limite = DateTime.UtcNow - item.IdadeMinima;
            foreach (string p in item.Pastas)
            {
                if (!PastaPermitida(p)) continue;
                var d = new DirectoryInfo(p);
                if (d.Exists && !Ligacao(d)) Percorrer(d, limite, item.Filtro, apagar, r, ct);
            }
            return r;
        }

        /// <summary>Recusa raízes de discos, o perfil do utilizador e as pastas que os contêm.</summary>
        public static bool PastaPermitida(string p)
        {
            if (string.IsNullOrWhiteSpace(p) || p.Length < 4 || p[1] != ':' || p[2] != '\\') return false; // só caminhos completos, como C:\pasta
            string c = Path.GetFullPath(p).TrimEnd('\\');
            if (c.Length <= 3 || c == Path.GetPathRoot(c).TrimEnd('\\')) return false;
            var proibidas = new[]
            {
                Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.Windows,
                Environment.SpecialFolder.System, Environment.SpecialFolder.ProgramFiles,
                Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData,
                Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.DesktopDirectory
            };
            foreach (var s in proibidas)
            {
                string f = Environment.GetFolderPath(s).TrimEnd('\\');
                if (f.Length == 0) continue;
                if (f.Equals(c, StringComparison.OrdinalIgnoreCase) || f.StartsWith(c + "\\", StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        static bool Ligacao(FileSystemInfo f) { return (f.Attributes & FileAttributes.ReparsePoint) != 0; }

        /// <returns>true se algo foi apagado dentro da pasta.</returns>
        static bool Percorrer(DirectoryInfo pasta, DateTime limite, string filtro, bool apagar, ResultadoLimpeza r, CancellationToken ct)
        {
            bool apagou = false;
            FileSystemInfo[] entradas;
            try { entradas = pasta.GetFileSystemInfos(); }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }

            foreach (var e in entradas)
            {
                if (ct.IsCancellationRequested) { r.Interrompida = true; return apagou; }
                try
                {
                    // Nunca seguir nem apagar atalhos de pastas: podem apontar para fora do local.
                    if (Ligacao(e)) continue;
                    var sub = e as DirectoryInfo;
                    if (sub != null)
                    {
                        if (filtro != null || !Percorrer(sub, limite, null, apagar, r, ct)) continue;
                        apagou = true;
                        if (sub.GetFileSystemInfos().Length == 0) sub.Delete(false);
                        continue;
                    }
                    var f = (FileInfo)e;
                    if (filtro != null && !f.Name.EndsWith(filtro, StringComparison.OrdinalIgnoreCase)) continue;
                    if (f.LastWriteTimeUtc > limite || f.CreationTimeUtc > limite) continue;
                    long tamanho = f.Length;
                    if (apagar) { f.Delete(); apagou = true; }
                    r.Bytes += tamanho;
                    r.Ficheiros++;
                }
                catch (IOException) { r.Ignorados++; }
                catch (UnauthorizedAccessException) { r.Ignorados++; }
            }
            return apagou;
        }

        static ResultadoLimpeza LerReciclagem()
        {
            var info = new InfoReciclagem();
            info.cbSize = Marshal.SizeOf(typeof(InfoReciclagem));
            int hr = SHQueryRecycleBin(null, ref info);
            return hr == 0 ? new ResultadoLimpeza { Bytes = info.i64Size, Ficheiros = info.i64NumItems } : new ResultadoLimpeza();
        }

        [StructLayout(LayoutKind.Sequential)]
        struct InfoReciclagem { public int cbSize; public long i64Size; public long i64NumItems; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHQueryRecycleBin(string raiz, ref InfoReciclagem info);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHEmptyRecycleBin(IntPtr janela, string raiz, uint opcoes);
    }
}
