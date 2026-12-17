using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Zelo
{
    public class ItemSistema : Observavel
    {
        bool marcado;
        public string Titulo { get; set; }
        public string Texto { get; set; }
        /// <summary>Argumento para a correção, ou null quando só a pessoa pode resolver.</summary>
        public string Acao;
        /// <summary>Uma escolha, não um problema: nunca vem marcada.</summary>
        public bool Opcional { get; set; }
        public bool Marcado { get { return marcado; } set { Mudar(ref marcado, value); } }
        public bool Corrigivel { get { return Acao != null; } }
        public string Etiqueta { get { return Opcional ? "Opcional" : ""; } }
        public List<string> Lista;
        public bool TemLista { get { return Lista != null && Lista.Count > 0; } }
        public string NomeLista { get { return "Ver lista: " + Titulo; } }
    }

    public class GrupoSistema
    {
        public string Nome { get; set; }
        public string Descricao { get; set; }
        public List<ItemSistema> Itens { get; set; }
        public bool TemItens { get { return Itens.Count > 0; } }
        public bool EmOrdem { get { return Itens.All(i => i.Opcional); } }
        public string Estado
        {
            get
            {
                int p = Itens.Count(i => !i.Opcional);
                return p == 0 ? "Tudo em ordem" : Formato.Contagem(p, "problema", "problemas");
            }
        }
    }

    /// <summary>Uma entrada do registo que aponta para um ficheiro que já não existe.</summary>
    public class Residuo
    {
        public RegistryHive Ramo;
        public RegistryView Vista;
        public string Chave;
        /// <summary>null quando o resíduo é a chave inteira.</summary>
        public string Valor;
        public string Ficheiro;
        /// <summary>Uma parte do PATH, tal como está escrita. O resto do valor mantém-se.</summary>
        public string Entrada;
    }

    /// <summary>Procura e retira resíduos do registo, sempre com cópia.</summary>
    public static class Residuos
    {
        const string Versao = @"SOFTWARE\Microsoft\Windows\CurrentVersion";

        public static List<Residuo> Procurar()
        {
            var l = Procurar(RegistryHive.CurrentUser);
            l.AddRange(Procurar(RegistryHive.LocalMachine));
            return l;
        }

        public static List<Residuo> Procurar(RegistryHive ramo)
        {
            var l = Procurar(ramo, RegistryView.Registry64, Versao, @"SOFTWARE\Classes\Applications", ramo == RegistryHive.LocalMachine ? @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment" : "Environment");
            if (ramo == RegistryHive.LocalMachine) l.AddRange(Procurar(ramo, RegistryView.Registry32, Versao, null));
            return l;
        }

        public static List<Residuo> Procurar(RegistryHive ramo, RegistryView vista, string versao, string aplicacoes, string ambiente = null)
        {
            var l = new List<Residuo>();
            using (var raiz = RegistryKey.OpenBaseKey(ramo, vista))
            {
                Action<string, string, string> ver = (chave, valor, comando) =>
                {
                    string f = Programa(comando);
                    if (f != null && Falta(f, vista)) l.Add(new Residuo { Ramo = ramo, Vista = vista, Chave = chave, Valor = valor, Ficheiro = f });
                };
                Valores(raiz, versao + @"\SharedDLLs", (nome, v) => ver(versao + @"\SharedDLLs", nome, "\"" + nome + "\""));
                Valores(raiz, versao + @"\Run", (nome, v) => ver(versao + @"\Run", nome, v));
                Chaves(raiz, versao + @"\App Paths", (c, k) => ver(c, null, Ler(k, "")));
                if (aplicacoes != null)
                    Chaves(raiz, aplicacoes, (c, k) => { using (var a = k.OpenSubKey(@"shell\open\command")) if (a != null) ver(c, null, Ler(a, "")); });
                Chaves(raiz, versao + @"\Uninstall", (c, k) =>
                {
                    string comando = Ler(k, "UninstallString"), pasta = Ler(k, "InstallLocation").Trim().Trim('"');
                    // Só quando o desinstalador e a pasta do programa desapareceram. O MSI tem registo próprio e fica de fora.
                    if (Regex.IsMatch(comando, "msiexec|rundll32", RegexOptions.IgnoreCase) || Convert.ToString(k.GetValue("WindowsInstaller")) == "1") return;
                    if (pasta.Length > 0 && !(Caminho(pasta) && Falta(pasta, vista))) return;
                    ver(c, null, comando);
                });
                if (ambiente != null)
                    using (var k = raiz.OpenSubKey(ambiente))
                        foreach (string e in LerPath(k).Split(';').Distinct())
                        {
                            // No PATH do PC, as variáveis do utilizador mudam de conta para conta.
                            if (ramo == RegistryHive.LocalMachine && Regex.IsMatch(e, "%(local)?appdata%|%user|%temp%|%tmp%|%home", RegexOptions.IgnoreCase)) continue;
                            string f = Programa("\"" + e.Trim().Trim('"') + "\"");
                            if (f != null && Falta(f, vista)) l.Add(new Residuo { Ramo = ramo, Vista = vista, Chave = ambiente, Valor = "Path", Ficheiro = f, Entrada = e });
                        }
            }
            return l;
        }

        static string LerPath(RegistryKey k) { return k == null ? "" : Convert.ToString(k.GetValue("Path", "", RegistryValueOptions.DoNotExpandEnvironmentNames)); }

        static string Ler(RegistryKey k, string nome) { return Convert.ToString(k.GetValue(nome)); }

        static void Valores(RegistryKey raiz, string chave, Action<string, string> f)
        {
            using (var k = raiz.OpenSubKey(chave))
                if (k != null) foreach (string n in k.GetValueNames().Where(n => n.Length > 0)) f(n, Ler(k, n));
        }

        static void Chaves(RegistryKey raiz, string chave, Action<string, RegistryKey> f)
        {
            using (var k = raiz.OpenSubKey(chave))
            {
                if (k == null) return;
                foreach (string n in k.GetSubKeyNames())
                {
                    try { using (var s = k.OpenSubKey(n)) if (s != null) f(chave + "\\" + n, s); }
                    catch (System.Security.SecurityException) { } // sem acesso: fica como está
                }
            }
        }

        static bool Caminho(string p) { return Regex.IsMatch(p, @"^[A-Za-z]:\\[^<>""|?*:/%\x00-\x1f]+\z"); }

        /// <returns>O ficheiro de um comando, ou null se não for possível ter a certeza.</returns>
        public static string Programa(string comando)
        {
            string c = Environment.ExpandEnvironmentVariables(comando ?? "").Trim();
            if (c.Length > 0 && c[0] != '"' && Caminho(c) && !Regex.IsMatch(c, @"\.exe\s", RegexOptions.IgnoreCase)) return c;
            var m = Regex.Match(c, "^(?:\"([^\"]+)\"|(.*?\\.exe)(?=\\s|$))", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            string p = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            return Caminho(p) ? p : null;
        }

        /// <summary>Na vista de 32 bits, o Windows troca algumas pastas: só falta se faltar em todas.</summary>
        static bool Falta(string p, RegistryView vista)
        {
            if (!Correcoes.Falta(p)) return false;
            if (vista != RegistryView.Registry32) return true;
            string w = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            return new[]
            {
                new[] { w + @"\System32\", w + @"\SysWOW64\" },
                new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + "\\", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) + "\\" }
            }.Where(t => p.StartsWith(t[0], StringComparison.OrdinalIgnoreCase)).All(t => Correcoes.Falta(t[1] + p.Substring(t[0].Length)));
        }

        /// <summary>Copia cada resíduo para a chave de anulação e só depois o retira.</summary>
        public static bool Retirar(List<Residuo> lista, string anular)
        {
            bool tudo = true;
            foreach (var r in lista)
            {
                try
                {
                    using (var copias = RegistryKey.OpenBaseKey(r.Ramo, RegistryView.Registry64))
                    using (var raiz = RegistryKey.OpenBaseKey(r.Ramo, r.Vista))
                    {
                        string id = Guid.NewGuid().ToString("N");
                        using (var c = copias.CreateSubKey(anular + "\\" + id))
                        {
                            c.SetValue("Chave", r.Chave);
                            c.SetValue("Vista32", r.Vista == RegistryView.Registry32 ? 1 : 0);
                            using (var de = raiz.OpenSubKey(r.Chave, r.Valor != null))
                            {
                                if (de == null) { tudo = false; continue; }
                                if (r.Entrada != null)
                                {
                                    c.SetValue("Entrada", r.Entrada);
                                    de.SetValue("Path", string.Join(";", LerPath(de).Split(';').Where(e => e != r.Entrada)), de.GetValueKind("Path"));
                                    continue;
                                }
                                using (var para = c.CreateSubKey("Copia"))
                                    if (r.Valor == null) Correcoes.Copiar(de, para);
                                    else para.SetValue(r.Valor, de.GetValue(r.Valor, null, RegistryValueOptions.DoNotExpandEnvironmentNames), de.GetValueKind(r.Valor));
                                if (r.Valor != null) de.DeleteValue(r.Valor, false);
                            }
                        }
                        if (r.Valor == null) raiz.DeleteSubKeyTree(r.Chave, false);
                    }
                }
                catch (IOException) { tudo = false; }
                catch (UnauthorizedAccessException) { tudo = false; }
                catch (System.Security.SecurityException) { tudo = false; }
            }
            return tudo;
        }

        public static bool Repor(RegistryHive ramo, string anular)
        {
            bool tudo = true;
            using (var copias = RegistryKey.OpenBaseKey(ramo, RegistryView.Registry64))
            using (var k = copias.OpenSubKey(anular, true))
            {
                if (k == null) return true;
                foreach (string id in k.GetSubKeyNames())
                {
                    try
                    {
                        using (var c = k.OpenSubKey(id))
                        using (var de = c.OpenSubKey("Copia"))
                        using (var raiz = RegistryKey.OpenBaseKey(ramo, Convert.ToInt32(c.GetValue("Vista32", 0)) == 1 ? RegistryView.Registry32 : RegistryView.Registry64))
                            if (c.GetValue("Entrada") != null)
                                using (var k2 = raiz.OpenSubKey((string)c.GetValue("Chave"), true))
                                {
                                    // Volta ao fim do PATH atual, para não perder o que entretanto foi acrescentado.
                                    string p = LerPath(k2), e = (string)c.GetValue("Entrada");
                                    if (k2 != null && !p.Split(';').Contains(e)) k2.SetValue("Path", p.Length == 0 ? e : p.TrimEnd(';') + ";" + e, RegistryValueKind.ExpandString);
                                }
                            else if (de != null)
                                using (var para = raiz.CreateSubKey((string)c.GetValue("Chave"))) Correcoes.Copiar(de, para);
                        k.DeleteSubKeyTree(id, false);
                    }
                    catch (IOException) { tudo = false; }
                    catch (UnauthorizedAccessException) { tudo = false; }
                    catch (System.Security.SecurityException) { tudo = false; }
                }
            }
            return tudo;
        }
    }

    /// <summary>Uma definição do Windows com um valor recomendado. A lista é fixa: de fora só entra o identificador.</summary>
    public class Ajuste
    {
        public string Id, Grupo, Titulo, Texto, Chave, Valor;
        public int Certo;
        public bool Opcional;
        /// <summary>Quando não é null, muda-se o tipo de arranque deste serviço em vez de um valor do registo.</summary>
        public string Servico;
        public Func<bool> Precisa;
    }

    public static class Manutencao
    {
        public const string Anular = @"SOFTWARE\Zelo\AnularSistema";
        const string AnularRegisto = Anular + @"\Registo", AnularAjustes = Anular + @"\Ajustes", AnularTarefas = Anular + @"\Tarefas";
        const string Politicas = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";
        const string Servicos = @"SYSTEM\CurrentControlSet\Services\";
        public const int FalhouRegisto = 8, FalhouAjuste = 16, FalhouTarefa = 32;

        static readonly string[] Telemetria =
        {
            @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser",
            @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser Exp",
            @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator",
            @"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip",
            @"\Microsoft\Windows\Feedback\Siuf\DmClient",
            @"\Microsoft\Windows\Feedback\Siuf\DmClientOnScenarioDownload"
        };

        static RegistryKey Maquina() { return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64); }

        static int? Inteiro(string chave, string valor)
        {
            using (var m = Maquina())
            using (var k = m.OpenSubKey(chave))
            {
                object v = k == null ? null : k.GetValue(valor);
                return v is int ? (int)v : (int?)null;
            }
        }

        static int? Inicio(string servico) { return Inteiro(Servicos + servico, "Start"); }

        public static readonly Ajuste[] Ajustes =
        {
            new Ajuste { Id = "uac", Grupo = "Segurança", Titulo = "O Controlo de Conta de Utilizador está desligado", Texto = "Qualquer programa pode alterar o Windows sem perguntar. Depois de corrigir, reinicie o PC.",
                Chave = Politicas, Valor = "EnableLUA", Certo = 1, Precisa = () => Inteiro(Politicas, "EnableLUA") == 0 },
            new Ajuste { Id = "uac-aviso", Grupo = "Segurança", Titulo = "O Windows não pergunta antes de dar permissões de administrador", Texto = "Repõe a pergunta habitual do Windows.",
                Chave = Politicas, Valor = "ConsentPromptBehaviorAdmin", Certo = 5, Precisa = () => Inteiro(Politicas, "ConsentPromptBehaviorAdmin") == 0 },
            new Ajuste { Id = "smb1", Grupo = "Segurança", Titulo = "A partilha de ficheiros usa o SMBv1", Texto = "É um protocolo antigo e inseguro. Equipamentos muito antigos podem deixar de aceder às pastas deste PC. Depois de corrigir, reinicie o PC.",
                Chave = Servicos + @"LanmanServer\Parameters", Valor = "SMB1", Certo = 0, Precisa = () => Inteiro(Servicos + @"LanmanServer\Parameters", "SMB1") == 1 },
            new Ajuste { Id = "registo-remoto", Grupo = "Segurança", Titulo = "O registo pode ser alterado a partir da rede", Texto = "O serviço Registo Remoto vem desligado no Windows e raramente faz falta em casa.",
                Servico = "RemoteRegistry", Certo = 4, Precisa = () => Inicio("RemoteRegistry") < 4 },
            new Ajuste { Id = "rdp", Grupo = "Segurança", Opcional = true, Titulo = "O Ambiente de Trabalho Remoto está ligado", Texto = "Permite controlar este PC a partir de outro. Desligue-o se não o usa.",
                Chave = @"SYSTEM\CurrentControlSet\Control\Terminal Server", Valor = "fDenyTSConnections", Certo = 1, Precisa = () => Inteiro(@"SYSTEM\CurrentControlSet\Control\Terminal Server", "fDenyTSConnections") == 0 },
            new Ajuste { Id = "assistencia", Grupo = "Segurança", Opcional = true, Titulo = "A Assistência Remota está ligada", Texto = "Vem ligada no Windows e só funciona com um convite seu. Desligue-a se não a usa.",
                Chave = @"SYSTEM\CurrentControlSet\Control\Remote Assistance", Valor = "fAllowToGetHelp", Certo = 0, Precisa = () => Inteiro(@"SYSTEM\CurrentControlSet\Control\Remote Assistance", "fAllowToGetHelp") == 1 },
            new Ajuste { Id = "sysmain", Grupo = "Desempenho", Opcional = true, Titulo = "O SysMain está desligado", Texto = "Prepara os programas que mais usa, e o Windows traz-no ligado. Alguns otimizadores desligam-no. Num PC com SSD, a diferença costuma ser pequena.",
                Servico = "SysMain", Certo = 2, Precisa = () => Inicio("SysMain") == 4 },
            new Ajuste { Id = "llmnr", Grupo = "Rede", Opcional = true, Titulo = "A procura de nomes por LLMNR está ligada", Texto = "Vem ligada no Windows, mas em redes públicas pode ser usada para roubar palavras-passe. Desligá-la pode impedir que encontre equipamentos antigos pelo nome.",
                Chave = @"SOFTWARE\Policies\Microsoft\Windows NT\DNSClient", Valor = "EnableMulticast", Certo = 0, Precisa = () => Inteiro(@"SOFTWARE\Policies\Microsoft\Windows NT\DNSClient", "EnableMulticast") != 0 },
            new Ajuste { Id = "wpad", Grupo = "Rede", Opcional = true, Titulo = "A deteção automática de proxy (WPAD) está ligada", Texto = "Vem ligada no Windows. Em casa não faz falta, mas algumas redes de empresas e escolas precisam dela. Depois de corrigir, reinicie o PC.",
                Chave = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Internet Settings\WinHttp", Valor = "DisableWpad", Certo = 1, Precisa = () => Inteiro(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Internet Settings\WinHttp", "DisableWpad") != 1 },
            new Ajuste { Id = "impressao", Grupo = "Serviços", Opcional = true, Titulo = "O serviço de impressão está ligado sem haver impressora", Texto = "Se o desligar, também deixa de poder guardar como PDF através de «Imprimir».",
                Servico = "Spooler", Certo = 4, Precisa = () => Inicio("Spooler") < 4 && !TemImpressora() },
            new Ajuste { Id = "fax", Grupo = "Serviços", Opcional = true, Titulo = "O serviço de fax está disponível", Texto = "Só faz falta para enviar faxes com um modem.",
                Servico = "Fax", Certo = 4, Precisa = () => Inicio("Fax") < 4 }
        };

        static bool TemImpressora()
        {
            try { return PrinterSettings.InstalledPrinters.Cast<string>().Any(n => !Regex.IsMatch(n, "PDF|XPS|OneNote|Fax", RegexOptions.IgnoreCase)); }
            catch (Win32Exception) { return true; } // sem certeza, não se sugere nada
        }

        // ---------- Verificação ----------

        public static List<GrupoSistema> Verificar()
        {
            var grupos = new[]
            {
                new[] { "Registo", "Referências e entradas PATH para ficheiros que já não existem" },
                new[] { "Segurança", "Antivírus, firewall, permissões, acesso remoto e SMBv1" },
                new[] { "Desempenho", "Serviço SysMain (Superfetch)" },
                new[] { "Rede", "LLMNR e deteção automática de proxy (WPAD)" },
                new[] { "Serviços", "Impressão e fax" },
                new[] { "Tarefas agendadas", "Tarefas sem programa e recolha de dados da Microsoft" }
            }.Select(g => new GrupoSistema { Nome = g[0], Descricao = g[1], Itens = new List<ItemSistema>() }).ToList();
            Action<string, ItemSistema> juntar = (g, i) =>
            {
                i.Marcado = !i.Opcional && i.Corrigivel;
                grupos.Single(x => x.Nome == g).Itens.Add(i);
            };

            var residuos = Residuos.Procurar();
            if (residuos.Count > 0)
                juntar("Registo", new ItemSistema
                {
                    Titulo = Formato.Contagem(residuos.Count, "referência a um ficheiro que já não existe", "referências a ficheiros que já não existem"),
                    Texto = "São inofensivas: retirá-las arruma o registo, mas não torna o PC mais rápido.",
                    Acao = "registo",
                    Lista = residuos.Select(r => r.Ficheiro).ToList()
                });

            if (Protecao.SemAntivirus) juntar("Segurança", new ItemSistema { Titulo = "O antivírus está desligado ou desatualizado", Texto = "Abra a Segurança do Windows para o ligar." });
            if (Protecao.SemFirewall) juntar("Segurança", new ItemSistema { Titulo = "A firewall está desligada", Texto = "Abra a Segurança do Windows para a ligar." });
            if (Inicio("mrxsmb10") < 4) juntar("Segurança", new ItemSistema { Titulo = "O suporte para SMBv1 está instalado", Texto = "É um protocolo antigo e inseguro. Se nenhum equipamento precisar dele, desligue-o em «Ativar ou desativar funcionalidades do Windows»." });
            foreach (var a in Ajustes.Where(a => a.Precisa()))
                juntar(a.Grupo, new ItemSistema { Titulo = a.Titulo, Texto = a.Texto, Opcional = a.Opcional, Acao = "ajuste:" + a.Id });

            foreach (string t in TarefasOrfas())
                juntar("Tarefas agendadas", new ItemSistema { Titulo = "A tarefa " + t.Substring(t.LastIndexOf('\\') + 1) + " não tem programa", Texto = "Tenta abrir um ficheiro que já não existe. Fica desligada, não apagada.", Acao = "tarefa:" + t });
            var recolha = Telemetria.Where(Ligada).ToList();
            if (recolha.Count > 0)
                juntar("Tarefas agendadas", new ItemSistema
                {
                    Opcional = true, Acao = "telemetria", Lista = recolha,
                    Titulo = Formato.Contagem(recolha.Count, "tarefa de recolha de dados está ligada", "tarefas de recolha de dados estão ligadas"),
                    Texto = "Enviam à Microsoft dados de utilização e compatibilidade. Pode desligá-las, mas o Windows pode voltar a ligá-las ao atualizar-se."
                });
            return grupos;
        }

        // ---------- Tarefas agendadas ----------

        static T Com<T>(Func<dynamic, T> f, T senao)
        {
            object o = null;
            try
            {
                o = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
                dynamic s = o;
                s.Connect();
                return f(s);
            }
            catch (COMException) { return senao; }
            catch (IOException) { return senao; }
            catch (UnauthorizedAccessException) { return senao; }
            finally { if (o != null) Marshal.ReleaseComObject(o); }
        }

        static dynamic Tarefa(dynamic s, string caminho)
        {
            int i = caminho.LastIndexOf('\\');
            return s.GetFolder(i == 0 ? "\\" : caminho.Substring(0, i)).GetTask(caminho.Substring(i + 1));
        }

        public static bool Ligada(string caminho) { return Com<bool>(s => (bool)Tarefa(s, caminho).Enabled, false); }

        static bool Ligar(string caminho, bool ligar)
        {
            return Com<bool>(s => { dynamic t = Tarefa(s, caminho); t.Enabled = ligar; return (bool)t.Enabled == ligar; }, false);
        }

        /// <summary>Tarefas ligadas, fora das pastas do Windows, cujos programas já não existem.</summary>
        public static List<string> TarefasOrfas()
        {
            return Com<List<string>>(s =>
            {
                var l = new List<string>();
                Percorrer(s.GetFolder("\\"), l);
                return l;
            }, new List<string>());
        }

        static void Percorrer(dynamic pasta, List<string> l)
        {
            foreach (dynamic t in pasta.GetTasks(0))
            {
                if (!(bool)t.Enabled) continue;
                var acoes = new List<string>();
                try { foreach (dynamic a in t.Definition.Actions) acoes.Add((int)a.Type == 0 ? (string)a.Path : null); }
                catch (COMException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                if (acoes.Count > 0 && acoes.All(TarefaSemPrograma)) l.Add((string)t.Path);
            }
            foreach (dynamic f in pasta.GetFolders(0))
                if ((string)f.Path != @"\Microsoft") Percorrer(f, l);
        }

        public static bool TarefaSemPrograma(string programa)
        {
            // Variáveis do utilizador podem apontar para outra conta: em caso de dúvida, a tarefa está boa.
            if (string.IsNullOrWhiteSpace(programa) || Regex.IsMatch(programa, "%(local)?appdata%|%user|%temp%|%tmp%|%home", RegexOptions.IgnoreCase)) return false;
            string p = Residuos.Programa("\"" + programa.Trim().Trim('"') + "\"");
            return p != null && Correcoes.Falta(p) && Correcoes.Falta(p + ".exe");
        }

        // ---------- Correção, já como administrador ----------

        public static bool Conhece(string a)
        {
            return a == "registo" || a == "telemetria" || a.StartsWith("ajuste:", StringComparison.Ordinal) || a.StartsWith("tarefa:", StringComparison.Ordinal);
        }

        public static int Corrigir(string a)
        {
            if (a == "registo") return Residuos.Retirar(Residuos.Procurar(RegistryHive.LocalMachine), AnularRegisto) ? 0 : FalhouRegisto;
            if (a == "telemetria") return Desligar(Telemetria.Where(Ligada).ToList()) ? 0 : FalhouTarefa;
            if (a.StartsWith("tarefa:", StringComparison.Ordinal))
            {
                string t = a.Substring(7);
                return TarefasOrfas().Contains(t) && Desligar(new List<string> { t }) ? 0 : FalhouTarefa;
            }
            var j = Ajustes.SingleOrDefault(x => "ajuste:" + x.Id == a);
            return j != null && Aplicar(j) ? 0 : FalhouAjuste;
        }

        static bool Desligar(List<string> tarefas)
        {
            using (var m = Maquina())
            using (var k = m.CreateSubKey(AnularTarefas))
                foreach (string t in tarefas) k.SetValue(t, 1);
            bool tudo = true;
            foreach (string t in tarefas) if (!Ligar(t, false)) tudo = false;
            return tudo;
        }

        static bool Aplicar(Ajuste a)
        {
            if (!a.Precisa()) return true;
            using (var m = Maquina())
            {
                using (var k = m.CreateSubKey(AnularAjustes))
                    k.SetValue(a.Id, a.Servico != null ? TipoArranque(a.Servico) : Convert.ToString(Inteiro(a.Chave, a.Valor)));
                if (a.Servico != null) return DefinirServico(a.Servico, a.Certo == 2 ? "auto" : "disabled") && !a.Precisa();
                using (var k = m.CreateSubKey(a.Chave)) k.SetValue(a.Valor, a.Certo, RegistryValueKind.DWord);
                return !a.Precisa();
            }
        }

        static string TipoArranque(string servico)
        {
            int? i = Inicio(servico);
            return i == 2 ? (Inteiro(Servicos + servico, "DelayedAutostart") == 1 ? "delayed-auto" : "auto") : i == 3 ? "demand" : "disabled";
        }

        static bool DefinirServico(string servico, string tipo)
        {
            if (!new[] { "auto", "delayed-auto", "demand", "disabled" }.Contains(tipo)) return false;
            if (Sc("config " + servico + " start= " + tipo) != 0) return false;
            if (tipo == "disabled") Sc("stop " + servico);
            else if (tipo != "demand") Sc("start " + servico); // se falhar, começa no próximo arranque
            return true;
        }

        static int Sc(string args)
        {
            using (var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"), args) { UseShellExecute = false, CreateNoWindow = true }))
            {
                p.WaitForExit();
                return p.ExitCode;
            }
        }

        // ---------- Anulação ----------

        static bool TemCopias(RegistryHive ramo)
        {
            using (var r = RegistryKey.OpenBaseKey(ramo, RegistryView.Registry64))
                foreach (string c in new[] { AnularRegisto, AnularAjustes, AnularTarefas })
                    using (var k = r.OpenSubKey(c)) if (k != null && k.SubKeyCount + k.ValueCount > 0) return true;
            return false;
        }

        public static bool HaParaAnularUtilizador { get { return TemCopias(RegistryHive.CurrentUser); } }
        public static bool HaParaAnularMaquina { get { return TemCopias(RegistryHive.LocalMachine); } }

        /// <summary>A parte da conta atual não precisa de administrador e corre na própria janela.</summary>
        public static bool RetirarDoUtilizador() { return Residuos.Retirar(Residuos.Procurar(RegistryHive.CurrentUser), AnularRegisto); }
        public static bool ReporNoUtilizador() { return Residuos.Repor(RegistryHive.CurrentUser, AnularRegisto); }

        public static int AnularTudo()
        {
            int r = Residuos.Repor(RegistryHive.LocalMachine, AnularRegisto) ? 0 : FalhouRegisto;
            using (var m = Maquina())
            {
                using (var k = m.OpenSubKey(AnularAjustes, true))
                    if (k != null)
                        foreach (string id in k.GetValueNames())
                        {
                            var a = Ajustes.SingleOrDefault(x => x.Id == id);
                            if (a != null && !ReporAjuste(m, a, Convert.ToString(k.GetValue(id)))) r |= FalhouAjuste;
                            else k.DeleteValue(id, false);
                        }
                using (var k = m.OpenSubKey(AnularTarefas, true))
                    if (k != null)
                        foreach (string t in k.GetValueNames())
                            if (Ligar(t, true)) k.DeleteValue(t, false); else r |= FalhouTarefa;
            }
            return r;
        }

        static bool ReporAjuste(RegistryKey m, Ajuste a, string antes)
        {
            if (a.Servico != null) return DefinirServico(a.Servico, antes);
            int v;
            using (var k = m.CreateSubKey(a.Chave))
                if (antes.Length == 0) k.DeleteValue(a.Valor, false);
                else if (int.TryParse(antes, out v)) k.SetValue(a.Valor, v, RegistryValueKind.DWord);
                else return false;
            return true;
        }
    }
}
