using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Zelo
{
    /// <summary>
    /// Testes sem dependências. Só mexem numa pasta temporária própria e na chave HKCU\Software\ZeloTestes.
    /// Com "--capturas PASTA", grava também imagens de cada página.
    /// </summary>
    static class Testes
    {
        static int falhas, total;

        static void Verificar(bool ok, string nome)
        {
            total++;
            if (!ok) falhas++;
            Console.WriteLine((ok ? "ok     " : "FALHOU ") + nome);
        }

        static void Igual(object esperado, object obtido, string nome)
        {
            bool ok = Equals(esperado, obtido);
            Verificar(ok, nome + (ok ? "" : " (esperado: " + esperado + "; obtido: " + obtido + ")"));
        }

        [STAThread]
        static int Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            Thread.CurrentThread.CurrentCulture = Thread.CurrentThread.CurrentUICulture = Formato.Cultura;
            string pasta = Path.Combine(Path.GetTempPath(), "ZeloTestes-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(pasta);
            try
            {
                Formatos();
                Limpeza(pasta);
                Arranque();
                TabelaWinget();
                Historico(pasta);
                Ficheiros(pasta);
                Programas();
                Privacidade();
                Desempenho();
                Diagnostico();
                RegistoESistema(pasta);
                FirewallEReparacao(pasta);
                Instalador(pasta, args.Length == 2 && args[0] == "--capturas" ? args[1] : null);
                Interface(pasta, args.Length == 2 && args[0] == "--capturas" ? args[1] : null);
            }
            finally { Directory.Delete(pasta, true); }
            Console.WriteLine("\n" + (total - falhas) + " de " + total + " testes passaram.");
            return falhas == 0 ? 0 : 1;
        }

        static void Instalador(string raiz, string capturas)
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            const string chave = @"Software\ZeloTestes";
            string menu = Path.Combine(raiz, "menu"), ambiente = Path.Combine(raiz, "ambiente"), origem = Path.Combine(raiz, "instalador.exe");
            Directory.CreateDirectory(menu);
            Directory.CreateDirectory(ambiente);
            File.WriteAllText(origem, "instalador");
            var d = new Zelo.Instalador.Instalacao { Pasta = Path.Combine(raiz, "Meus Programas", "Zelo"), MenuIniciar = menu, Ambiente = ambiente, Ramo = RegistryHive.CurrentUser, ChaveRegisto = chave + @"\Instalado" };
            try
            {
                d.Instalar(new byte[] { 1, 2 }, origem, "1.0.0", true);
                Verificar(File.Exists(d.Programa) && File.Exists(d.Desinstalador) && File.Exists(Path.Combine(menu, "Zelo.lnk")) && File.Exists(Path.Combine(ambiente, "Zelo.lnk")), "instalador: programa e atalhos criados");
                using (var k = Registry.CurrentUser.OpenSubKey(d.ChaveRegisto))
                    Igual(d.Desinstalador + "|/desinstalar", string.Join("|", GestorProgramas.Dividir((string)k.GetValue("UninstallString"))), "instalador: comando de desinstalação reconhecido");
                d.Instalar(new byte[] { 3 }, origem, "1.1.0", false);
                Igual(1L, new FileInfo(d.Programa).Length, "instalador: atualizar substitui o programa");
                using (File.Open(d.Programa, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    bool avisou = false;
                    try { d.Desinstalar(); } catch (IOException e) { avisou = e.Message.Contains("aberto"); }
                    Verificar(avisou && File.Exists(Path.Combine(menu, "Zelo.lnk")), "instalador: com o Zelo aberto, avisa e não mexe em nada");
                }
                foreach (bool des in new[] { false, true })
                {
                    var j = new Zelo.Instalador.JanelaInstalador(d, des, "1.1.0", () => new byte[] { 4 }, origem);
                    j.W.ShowInTaskbar = false;
                    j.W.WindowStartupLocation = WindowStartupLocation.Manual;
                    j.W.Left = -5000;
                    j.W.Show();
                    Action<string> captura = n =>
                    {
                        Desenhar();
                        if (capturas == null) return;
                        var c = (FrameworkElement)j.W.Content;
                        var v = new DrawingVisual();
                        using (var x = v.RenderOpen()) { x.DrawRectangle(j.W.Background, null, new Rect(0, 0, c.ActualWidth + 56, c.ActualHeight + 48)); x.DrawRectangle(new VisualBrush(c) { Stretch = Stretch.None }, null, new Rect(28, 24, c.ActualWidth, c.ActualHeight)); }
                        var b = new RenderTargetBitmap((int)c.ActualWidth + 56, (int)c.ActualHeight + 48, 96, 96, PixelFormats.Pbgra32);
                        b.Render(v);
                        var p = new PngBitmapEncoder();
                        p.Frames.Add(BitmapFrame.Create(b));
                        using (var f = File.Create(Path.Combine(capturas, n + ".png"))) p.Save(f);
                    };
                    captura(des ? "instalador-remover" : "instalador");
                    ((Button)j.W.FindName("Avancar")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    var limite = Stopwatch.StartNew();
                    while (!((Button)j.W.FindName("Avancar")).IsEnabled && limite.ElapsedMilliseconds < 10000) Desenhar();
                    Igual(des ? "O Zelo foi desinstalado" : "O Zelo está instalado", ((TextBlock)j.W.FindName("Titulo")).Text, "instalador: janela termina");
                    captura(des ? "instalador-removido" : "instalador-fim");
                    j.W.Close();
                }
                using (var k = Registry.CurrentUser.OpenSubKey(d.ChaveRegisto)) Verificar(k == null && !File.Exists(d.Programa) && Directory.GetFiles(menu).Length + Directory.GetFiles(ambiente).Length == 0, "instalador: desinstalar remove tudo o que criou");
                d.ApagarDesinstalador();
                var t = Stopwatch.StartNew();
                while (Directory.Exists(d.Pasta) && t.ElapsedMilliseconds < 15000) Thread.Sleep(200);
                Verificar(!Directory.Exists(d.Pasta) && Directory.Exists(Path.GetDirectoryName(d.Pasta)), "instalador: a pasta do programa desaparece no fim");
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(chave, false); }
        }

        static void FirewallEReparacao(string pasta)
        {
            string falta = Path.Combine(pasta, "nao-existe.exe"), semAssinatura = Path.Combine(pasta, "sem.exe");
            File.WriteAllText(semAssinatura, "x");
            Func<string, string, int, int, string, RegraFirewall> regra = (nome, programa, protocolo, perfis, portas) => new RegraFirewall { Nome = nome, Programa = programa, Protocolo = protocolo, Perfis = perfis, Portas = portas, Remotos = "*", Ativa = true };
            string assinado = Process.GetCurrentProcess().MainModule.FileName;
            var lista = new List<RegraFirewall>
            {
                regra("Velho", falta, 6, 4, "*"), regra("Velho", falta.ToUpperInvariant(), 17, 4, "*"), regra("Meu", semAssinatura, 6, 4, "*"),
                regra("Aberto", assinado, 6, 4, "*"), regra("Privado", assinado, 6, 2, "*"), regra("Porta", assinado, 6, 4, "80"),
                regra("Windows", @"C:\Windows\System32\svchost.exe", 6, 4, "*"), regra("Sistema", "System", 6, 4, "445"), regra("Sem programa", "", 6, 4, "*")
            };
            var g = Firewall.Agrupar(lista, Correcoes.Falta, p => p == assinado);
            Igual("Velho|Meu|Aberto|Porta,Privado", string.Join("|", g.Select(x => string.Join(",", x.Itens.Select(i => i.Nome)))), "firewall: regras agrupadas por risco, sem as do Windows");
            Igual("Redes públicas · TCP e UDP · qualquer porta · qualquer computador", g[0].Itens[0].Detalhe, "firewall: TCP e UDP do mesmo programa numa linha");
            Verificar(g.SelectMany(x => x.Itens).All(i => i.Marcado == (i.Nivel == 0)), "firewall: só vêm marcadas as de programas em falta");
            Verificar(lista[0].Id != lista[1].Id && lista[0].IdGrupo == lista[1].IdGrupo, "firewall: identificadores");
            Verificar(!Assinatura.Existe(semAssinatura) && Assinatura.Existe(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")), "assinatura digital reconhecida");
            Igual(Firewall.Falhou, Firewall.Desativar("inventado"), "firewall: regra desconhecida recusada");

            var t = new DateTime(2026, 12, 17, 20, 0, 0);
            const string p0 = "2026-12-17 20:01:00, Info                  CSI    00000001 [SR] ", antigo = "2026-12-17 19:01:00, Info                  CSI    00000001 [SR] ";
            Igual(0, Reparacao.LerSfc(new[] { antigo + "Cannot repair member file x", p0 + "Beginning Verify and Repair transaction", p0 + "Verify complete" }, t), "SFC: sem problemas, ignora resultados antigos");
            Igual(Reparacao.SfcReparou, Reparacao.LerSfc(new[] { p0 + "Repairing corrupted file x", p0 + "Verify complete" }, t), "SFC: reparado");
            Igual(Reparacao.SfcNaoReparou, Reparacao.LerSfc(new[] { p0 + "Repairing 2 components", p0 + "Cannot repair member file x" }, t), "SFC: por reparar");
            Igual(Reparacao.SfcIncerto, Reparacao.LerSfc(new string[0], t), "SFC: sem registo não diz que está bom");
            foreach (string a in new[] { "otimizar:C & calc", "erros:c", "erros:1", "x", "" }) Igual(Correcoes.Invalido, Reparacao.Executar(a), "ferramenta recusada: " + a);
            bool erro;
            Reparacao.Explicar("windows", Reparacao.DismFalhou, out erro);
            Verificar(erro, "falha do DISM aparece como erro");
            Reparacao.Explicar("windows", Reparacao.DismReparou | Reparacao.SfcReparou, out erro);
            Verificar(!erro, "reparação feita não é erro");
            Verificar(Reparacao.DescreverDisco(new Disco { Letra = 'C', Nome = "", Sistema = "NTFS", Tipo = 4, Ligacao = 17, Bytes = 1, Otimizado = t.AddDays(-40) }, t).Contains("há 40 dias. Convém otimizar"), "disco por otimizar");
            if (!Sistema.Administrador) Igual(Correcoes.Invalido, Correcoes.Executar(new[] { "--ferramenta", "windows" }), "ferramentas exigem administrador");
        }

        static void RegistoESistema(string pasta)
        {
            const string chave = @"Software\ZeloTestes", versao = chave + @"\Versao", apps = chave + @"\Apps", anular = chave + @"\Anular";
            string existe = Path.Combine(pasta, "existe programa.exe"), falta = Path.Combine(pasta, "nao existe", "x.exe");
            File.WriteAllText(existe, "x");
            Igual(falta, Residuos.Programa("\"" + falta + "\" /s"), "programa entre aspas");
            Igual(existe, Residuos.Programa(existe + " /s"), "programa com espaços e sem aspas");
            foreach (string c in new[] { null, "", "notepad.exe", @"\\servidor\x\y.exe", "%naoexiste%\\x.exe", "explorer.exe shell:x" })
                Igual(null, Residuos.Programa(c), "comando incerto ignorado: " + c);
            try
            {
                using (var r = Registry.CurrentUser.CreateSubKey(versao))
                {
                    using (var k = r.CreateSubKey("SharedDLLs")) { k.SetValue(falta, 3); k.SetValue(existe, 1); k.SetValue(@"Q:\disco desligado\x.dll", 1); }
                    using (var k = r.CreateSubKey("Run")) { k.SetValue("Mau", "\"" + falta + "\" -x", RegistryValueKind.ExpandString); k.SetValue("Bom", existe + " -x"); }
                    using (var k = r.CreateSubKey(@"App Paths\mau.exe")) { k.SetValue("", falta); k.SetValue("Path", "p"); }
                    using (var k = r.CreateSubKey(@"App Paths\bom.exe")) k.SetValue("", existe);
                    using (var k = r.CreateSubKey(@"Uninstall\Mau")) { k.SetValue("UninstallString", "\"" + falta + "\""); k.SetValue("InstallLocation", Path.GetDirectoryName(falta)); }
                    using (var k = r.CreateSubKey(@"Uninstall\PastaExiste")) { k.SetValue("UninstallString", "\"" + falta + "\""); k.SetValue("InstallLocation", pasta); }
                    using (var k = r.CreateSubKey(@"Uninstall\Msi")) k.SetValue("UninstallString", "MsiExec.exe /X{0}");
                }
                using (var k = Registry.CurrentUser.CreateSubKey(apps + @"\mau.exe\shell\open\command")) k.SetValue("", "\"" + falta + "\" \"%1\"");
                using (var k = Registry.CurrentUser.CreateSubKey(apps + @"\sem.exe")) k.SetValue("NoOpenWith", "");
                Func<List<Residuo>> procurar = () => Residuos.Procurar(RegistryHive.CurrentUser, RegistryView.Registry64, versao, apps);
                var l = procurar();
                Igual(5, l.Count, "só são resíduos as entradas sem ficheiro");
                Verificar(l.All(x => x.Ficheiro == falta), "resíduos apontam para o ficheiro em falta");
                Verificar(Residuos.Retirar(l, anular), "resíduos retirados");
                Igual(0, procurar().Count, "já não há resíduos");
                using (var k = Registry.CurrentUser.OpenSubKey(versao))
                using (var s = k.OpenSubKey("SharedDLLs"))
                using (var u = k.OpenSubKey("Uninstall")) Verificar(s.ValueCount == 2 && u.SubKeyCount == 2, "as entradas boas ficam");
                Verificar(Residuos.Repor(RegistryHive.CurrentUser, anular), "resíduos repostos");
                Igual(5, procurar().Count, "anular repõe tudo");
                using (var k = Registry.CurrentUser.OpenSubKey(versao + @"\Run")) Igual(RegistryValueKind.ExpandString, k.GetValueKind("Mau"), "anular mantém o tipo do valor");
                using (var k = Registry.CurrentUser.OpenSubKey(versao + @"\App Paths\mau.exe")) Igual("p", k.GetValue("Path"), "anular repõe a chave inteira");
                using (var k = Registry.CurrentUser.OpenSubKey(anular)) Igual(0, k.SubKeyCount, "as cópias são apagadas depois de repor");
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(chave, false); }
            try
            {
                string original = "%SystemRoot%;" + falta + ";" + pasta + @";Q:\x";
                using (var k = Registry.CurrentUser.CreateSubKey(chave)) k.SetValue("Path", original, RegistryValueKind.ExpandString);
                var l = Residuos.Procurar(RegistryHive.CurrentUser, RegistryView.Registry64, versao, null, chave);
                Igual(1, l.Count, "PATH: só a entrada sem pasta");
                Residuos.Retirar(l, anular);
                Func<string> path = () => { using (var k = Registry.CurrentUser.OpenSubKey(chave)) return k.GetValueKind("Path") + " " + k.GetValue("Path", "", RegistryValueOptions.DoNotExpandEnvironmentNames); };
                Igual("ExpandString %SystemRoot%;" + pasta + @";Q:\x", path(), "PATH: as outras entradas e as variáveis mantêm-se");
                Residuos.Repor(RegistryHive.CurrentUser, anular);
                Igual("ExpandString %SystemRoot%;" + pasta + @";Q:\x;" + falta, path(), "PATH: anular volta a juntar a entrada");
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(chave, false); }

            Verificar(Manutencao.TarefaSemPrograma(falta) && !Manutencao.TarefaSemPrograma(existe) && !Manutencao.TarefaSemPrograma("powershell.exe") && !Manutencao.TarefaSemPrograma(@"%LOCALAPPDATA%\zelo-nao-existe.exe"), "tarefas sem programa");
            Igual(Manutencao.Ajustes.Length, Manutencao.Ajustes.Select(a => a.Id).Distinct().Count(), "identificadores únicos");
            Igual(Manutencao.FalhouAjuste, Manutencao.Corrigir("ajuste:inventado"), "definição desconhecida recusada");
            Igual(Manutencao.FalhouTarefa, Manutencao.Corrigir(@"tarefa:\Microsoft\Windows\Defrag\ScheduledDefrag"), "tarefa boa recusada");
            if (!Sistema.Administrador) Igual(Correcoes.Invalido, Correcoes.Executar(new[] { "--anular-sistema" }), "anular sistema exige administrador");
            var g = Manutencao.Verificar();
            Igual(6, g.Count, "seis grupos de verificações");
            Verificar(g.SelectMany(x => x.Itens).All(i => !(i.Opcional && i.Marcado)), "as opções nunca vêm marcadas");
            foreach (var x in g) { Console.WriteLine("       " + x.Nome + ": " + x.Estado); foreach (var i in x.Itens) Console.WriteLine("         - " + (i.Opcional ? "(opcional) " : "") + i.Titulo + " -> " + i.Acao); }
        }

        static void Formatos()
        {
            Igual("0 bytes", Formato.Tamanho(0), "tamanho zero");
            Igual("1,5 KB", Formato.Tamanho(1536), "tamanho com vírgula decimal");
            Igual("1 MB", Formato.Tamanho(1024 * 1024 - 1), "arredondamento passa à unidade seguinte");
            Igual("932 GB", Formato.Tamanho(1000204886016), "tamanho de disco");
            Igual("1 programa", Formato.Contagem(1, "programa", "programas"), "singular");
            Igual("3 dias", Formato.Duracao(TimeSpan.FromHours(75)), "duração");
        }

        static string Criar(string pasta, string nome, bool antigo)
        {
            string f = Path.Combine(pasta, nome);
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            File.WriteAllText(f, "0123456789");
            if (antigo)
            {
                File.SetCreationTimeUtc(f, DateTime.UtcNow.AddDays(-3));
                File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddDays(-3));
            }
            return f;
        }

        static void Limpeza(string raiz)
        {
            string alvo = Path.Combine(raiz, "alvo"), fora = Path.Combine(raiz, "fora");
            string antigo = Criar(alvo, "antigo.tmp", true), recente = Criar(alvo, "recente.tmp", false);
            string fundo = Criar(alvo, @"a\b\fundo.tmp", true), emUso = Criar(alvo, "em-uso.tmp", true);
            string externo = Criar(fora, "importante.txt", true);
            Directory.CreateDirectory(Path.Combine(alvo, "vazia"));
            var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + Path.Combine(alvo, "atalho") + "\" \"" + fora + "\"") { UseShellExecute = false, CreateNoWindow = true });
            p.WaitForExit();
            Verificar(File.Exists(Path.Combine(alvo, @"atalho\importante.txt")), "preparação: atalho de pasta criado");

            var item = new ItemLimpeza { Pastas = { alvo } };
            using (File.Open(emUso, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var r = Limpador.Analisar(item, CancellationToken.None);
                Igual(30L, r.Bytes, "análise conta só ficheiros antigos");
                Verificar(File.Exists(antigo) && File.Exists(fundo), "análise não apaga nada");

                r = Limpador.Limpar(item, new CancellationToken(true));
                Verificar(r.Interrompida && File.Exists(antigo), "limpeza cancelada não apaga");

                r = Limpador.Limpar(item, CancellationToken.None);
                Igual(20L, r.Bytes, "limpeza conta só o que apagou");
                Igual(1L, r.Ignorados, "ficheiro em uso é ignorado");
            }
            Verificar(!File.Exists(antigo) && !File.Exists(fundo), "ficheiros antigos apagados");
            Verificar(!Directory.Exists(Path.Combine(alvo, "a")), "subpastas que ficaram vazias são removidas");
            Verificar(File.Exists(recente), "ficheiro recente mantido");
            Verificar(File.Exists(emUso), "ficheiro em uso mantido");
            Verificar(File.Exists(externo), "ficheiro fora da pasta (via atalho) mantido");
            Verificar(Directory.Exists(Path.Combine(alvo, "vazia")), "pasta que já estava vazia mantida");
            Directory.Delete(Path.Combine(alvo, "atalho")); // remove só o atalho

            string perfil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (string proibida in new[] { null, "", @"C:\", "C:", "Temp", perfil, Path.GetDirectoryName(perfil), Sistema.DadosLocais, @"C:\Windows", @"C:\Windows\Temp\.." })
                Verificar(!Limpador.PastaPermitida(proibida), "pasta recusada: " + (proibida ?? "(nula)").Replace(perfil, "%USERPROFILE%"));
            Verificar(Limpador.Criar().SelectMany(i => i.Pastas).All(Limpador.PastaPermitida), "todas as pastas da aplicação são aceites");

            string recentes = Path.Combine(raiz, "recentes");
            string lnk = Criar(recentes, "a.lnk", true), outro = Criar(recentes, "a.txt", true), dentro = Criar(recentes, @"sub\b.lnk", true);
            Limpador.Limpar(new ItemLimpeza { Pastas = { recentes }, Filtro = ".lnk", IdadeMinima = TimeSpan.Zero }, CancellationToken.None);
            Verificar(!File.Exists(lnk) && File.Exists(outro) && File.Exists(dentro), "com filtro, só apaga esse tipo e não entra em subpastas");

            string atalhos = Path.Combine(raiz, "atalhos");
            Directory.CreateDirectory(Path.Combine(atalhos, "sub"));
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            foreach (var x in new[] { new[] { "bom.lnk", Path.Combine(Environment.SystemDirectory, "cmd.exe") }, new[] { @"sub\mau.lnk", Path.Combine(raiz, "nao-existe.exe") }, new[] { "disco.lnk", @"Q:\x\y.exe" } })
            {
                dynamic s = shell.CreateShortcut(Path.Combine(atalhos, x[0]));
                s.TargetPath = x[1];
                s.Save();
            }
            Igual("mau.lnk", string.Join(",", LimpezaExtra.AtalhosPartidos(new[] { atalhos }).Select(Path.GetFileName)), "só o atalho sem destino é encontrado");

            const string rastros = @"Software\ZeloTestes";
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(rastros + @"\RecentDocs")) { k.SetValue("0", "x"); k.SetValue("MRUListEx", "x"); using (var s = k.CreateSubKey(".txt")) s.SetValue("0", "x"); }
                using (var k = Registry.CurrentUser.CreateSubKey(rastros + @"\RunMRU")) { k.SetValue("a", "cmd"); k.SetValue("MRUList", "a"); }
                using (var k = Registry.CurrentUser.CreateSubKey(rastros + @"\Outra")) k.SetValue("a", "fica");
                Igual(2L, LimpezaExtra.ContarRastros(rastros), "contagem de rastros");
                LimpezaExtra.ApagarRastros(rastros);
                using (var k = Registry.CurrentUser.OpenSubKey(rastros + @"\Outra")) Verificar(LimpezaExtra.ContarRastros(rastros) == 0 && k.ValueCount == 1, "apaga só as listas de rastros");
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(rastros, false); }

            var itens = Limpador.Criar();
            Verificar(itens.All(i => i.Categoria != null) && itens.Select(i => i.Nome).Distinct().Count() == itens.Count, "itens com categoria e nomes únicos");
            Verificar(itens.Where(i => i.Categoria == "Rastros de privacidade" || i.Varia || i.Reciclagem || i.Unidade != null).All(i => !i.Marcado), "rastros, Reciclagem e ferramentas nunca vêm marcados");
            Verificar(!itens.SelectMany(i => i.Pastas).Any(q => q.Contains("LocalHistory") || q.EndsWith(@"\projects")), "histórico local e projetos do JetBrains nunca são tocados");
        }

        static void Arranque()
        {
            Igual(@"C:\Meus Programas\a.exe", GestorArranque.CaminhoDoComando("\"C:\\Meus Programas\\a.exe\" /x"), "comando com aspas");
            Igual(@"C:\Meus Programas\a.exe", GestorArranque.CaminhoDoComando(@"C:\Meus Programas\a.exe --x y.exe"), "comando com espaços sem aspas");
            Igual(Path.Combine(Environment.SystemDirectory, "cmd.exe"), GestorArranque.CaminhoDoComando("cmd.exe /c x"), "comando sem caminho");

            const string chave = @"Software\ZeloTestes";
            var u = Registry.CurrentUser;
            try
            {
                Verificar(GestorArranque.EstaAtivo(u, chave, "x"), "sem marca conta como ligado");
                GestorArranque.Definir(u, chave, "x", false);
                Verificar(!GestorArranque.EstaAtivo(u, chave, "x"), "desligar");
                GestorArranque.Definir(u, chave, "x", true);
                Verificar(GestorArranque.EstaAtivo(u, chave, "x"), "voltar a ligar");
                using (var k = u.CreateSubKey(chave)) k.SetValue("y", new byte[] { 1, 0, 0, 0 }, RegistryValueKind.Binary);
                Verificar(!GestorArranque.EstaAtivo(u, chave, "y"), "marca ímpar do Windows conta como desligado");
            }
            finally { u.DeleteSubKeyTree(chave, false); }
        }

        const string Tabela =
            "\r   - \r   \\ \r                \rNome               ID                  Versão   Disponível Origem\r\n" +
            "-------------------------------------------------------------------\r\n" +
            "Programa de Teste  Empresa.Programa    1.0.0    1.2.0      winget\r\n" +
            "Nome, com (sinais) Outra.App+x_64      2.1      3.0.15     winget\r\n" +
            "Cortado            Empresa.MuitoLongo… 2.1      3.0        winget\r\n" +
            "3 atualizações disponíveis e mais um texto comprido a seguir à tabela.\r\n\r\n" +
            "Nome  ID  Versão  Disponível  Origem\r\n----------------\r\nX     Y   1       2           winget\r\n";

        static void TabelaWinget()
        {
            var r = Winget.Interpretar(Tabela.Replace("Empresa.Programa  ", "Microsoft.Edge    "), new HashSet<string> { "Outra.App+x_64" });
            Igual(Winget.AtualizaSozinho + "|" + Winget.NoProprioPrograma, r[0].Estado + "|" + r[1].Estado, "winget: Edge e programas recusados ficam por atualizar no próprio programa");
            Verificar(!r[0].Disponivel && !r[0].Marcado && !r[1].Disponivel, "winget: esses não contam como atualização em falta");
            Verificar(Winget.SoNoPrograma(unchecked((int)0x8A15008E)) && !Winget.SoNoPrograma(unchecked((int)0x8A150107)) && Winget.Explicar(unchecked((int)0x8A15008E)).Contains("próprio programa"), "winget: 0x8A15008E explicado e não volta a ser proposto");
            var a = new Armazem(Path.Combine(Path.GetTempPath(), "ZeloTestes-" + Guid.NewGuid().ToString("N")));
            a.JuntarSemWinget("Microsoft.Edge");
            a.JuntarSemWinget("Microsoft.Edge");
            a.JuntarSemWinget("mau id");
            Igual("Microsoft.Edge", string.Join(",", a.SemWinget), "winget: lembra os programas recusados, sem repetir nem aceitar lixo");
            var l = Winget.Interpretar(Tabela);
            Igual(3, l.Count, "tabela do winget: número de linhas, sem rodapé");
            Igual("Programa de Teste|Empresa.Programa|1.0.0|1.2.0", l[0].Nome + "|" + l[0].Id + "|" + l[0].VersaoAtual + "|" + l[0].VersaoNova, "tabela do winget: colunas");
            Igual("Outra.App+x_64", l[1].Id, "tabela do winget: id com sinais");
            Verificar(!l[2].Disponivel && !l[2].Marcado, "id cortado não pode ser atualizado");
            Igual(0, Winget.Interpretar("Nenhum pacote instalado foi encontrado.\r\n").Count, "winget sem atualizações");
            Verificar(!Winget.IdValido("a b") && !Winget.IdValido("a\" --x") && !Winget.IdValido("--all") && !Winget.IdValido("a\n"), "ids perigosos recusados");
            Igual("Reinicie o PC para terminar", Winget.Explicar(Winget.FaltaReiniciar), "código do winget explicado");
        }

        static void Historico(string raiz)
        {
            var a = new Armazem(Path.Combine(raiz, "dados"));
            Igual(0, a.Ler(10).Count, "histórico vazio");
            a.Registar("Limpeza", "Primeiro\tcom tabulação\ne linha");
            a.Registar("Arranque", "Segundo: ação");
            var l = a.Ler(10);
            Igual("Segundo: ação", l[0].Texto, "histórico: mais recente primeiro");
            Igual("Primeiro com tabulação e linha", l[1].Texto, "histórico: texto numa só linha");
            Igual("sistema", a.Tema, "tema predefinido");
            a.Tema = "escuro";
            Igual("escuro", new Armazem(Path.Combine(raiz, "dados")).Tema, "tema guardado");
        }

        static void Grande(string f, byte conteudo, byte fim = 0)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            var b = new byte[2 * 1024 * 1024];
            for (int i = 0; i < b.Length; i++) b[i] = conteudo;
            b[b.Length - 1] = fim;
            File.WriteAllBytes(f, b);
        }

        static void Ficheiros(string raiz)
        {
            string p = Path.Combine(raiz, "ficheiros"), a = Path.Combine(p, "a.bin"), b = Path.Combine(p, @"sub\b.bin"), c = Path.Combine(p, "c.bin");
            Grande(a, 1);
            Grande(b, 1);
            Grande(c, 1, 9); // só difere no último byte
            File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddDays(-5));
            var pastas = new List<string> { p };
            var d = ProcuraFicheiros.Duplicados(pastas, 1024, 10, x => { }, CancellationToken.None);
            Igual("a.bin,b.bin", string.Join(",", d.Select(f => f.Nome)), "duplicados pelo conteúdo, mais antigo primeiro");
            Igual(3, ProcuraFicheiros.Grandes(pastas, 1024, 10, CancellationToken.None).Count, "ficheiros grandes");
            Igual(0, ProcuraFicheiros.Grandes(pastas, 1L << 30, 10, CancellationToken.None).Count, "mínimo de tamanho respeitado");

            d[0].Marcado = d[1].Marcado = true;
            Igual(0, Janela.Seguros(d).Count, "nunca apaga todas as cópias");
            d[0].Marcado = false;
            Igual(1, Janela.Seguros(d).Count, "apaga a cópia quando fica outra");
            File.AppendAllText(a, "x");
            Igual(0, Janela.Seguros(d).Count, "não apaga se a cópia que ficava mudou");

            ProcuraFicheiros.Reciclar(new[] { b }, IntPtr.Zero);
            Verificar(!File.Exists(b) && File.Exists(a), "enviar para a Reciclagem");

            Verificar(!ProcuraFicheiros.PastaPermitida(@"C:\") && !ProcuraFicheiros.PastaPermitida(@"C:\Windows\System32") && !ProcuraFicheiros.PastaPermitida(@"C:\Program Files"), "pastas do sistema recusadas");
            Igual(@"C:\x,C:\y", string.Join(",", ProcuraFicheiros.SemRepetir(new[] { @"C:\x", @"C:\x\z", @"C:\y\" })), "pastas repetidas retiradas");
        }

        static void Programas()
        {
            Igual(@"C:\A B\u.exe|/S x", string.Join("|", GestorProgramas.Dividir("\"C:\\A B\\u.exe\" /S x")), "desinstalador com aspas");
            Igual(@"C:\A B\u.exe|", string.Join("|", GestorProgramas.Dividir(@"C:\A B\u.exe")), "desinstalador com espaços sem aspas");
            Igual("MsiExec.exe|/X{12-34}", string.Join("|", GestorProgramas.Dividir("MsiExec.exe /I{12-34}")), "MSI desinstala em vez de reparar");
            Igual("winget.exe|uninstall --product-code A.B", string.Join("|", GestorProgramas.Dividir("winget uninstall --product-code A.B")), "programa portátil do winget");
            Verificar(GestorProgramas.Dividir("qualquer coisa") == null, "comando desconhecido recusado");
        }

        static void Diagnostico()
        {
            var t = new DateTime(2026, 1, 10, 12, 0, 0);
            Func<string, int, int, string, Evento> ev = (o, id, min, dado) => new Evento { Origem = o, Id = id, Quando = t.AddMinutes(min), Dados = new[] { dado } };
            Igual(0, RegistosWindows.Interpretar(new List<Evento>()).Count, "registos limpos sem problemas");

            var rede = Enumerable.Range(0, 6).Select(i => ev("e2fnexpress", 27, i * 10, "")).ToList();
            Igual(1, RegistosWindows.Interpretar(rede).Count, "quebras de rede durante o uso");
            rede.AddRange(Enumerable.Range(0, 6).Select(i => ev("Microsoft-Windows-Kernel-Power", 42, i * 10, "")));
            Igual(0, RegistosWindows.Interpretar(rede).Count, "quebras de rede ao suspender são ignoradas");

            var v = RegistosWindows.Interpretar(new List<Evento> { ev("App", 7, 0, ""), ev("Microsoft-Windows-Kernel-Power", 41, 0, ""), ev("disk", 7, 0, "") });
            Igual(2, v.Count, "números iguais de outras origens são ignorados");
            Verificar(v[0].Importante && v[0].Titulo.Contains("disco"), "problemas importantes primeiro");
            Igual(1, RegistosWindows.Interpretar(new List<Evento> { ev("Application Error", 1000, 0, "a.exe"), ev("Application Hang", 1002, 1, "A.exe"), ev("Application Error", 1000, 0, "b.exe") }).Count, "só programas que falham mais de uma vez");
            Igual(0, RegistosWindows.Interpretar(new List<Evento> { ev("Microsoft-Windows-WindowsUpdateClient", 20, 0, "0x80073D02") }).Count, "atualização de aplicação aberta é ignorada");

            var ctx = new Contexto { RedeCorrigida = null };
            ctx.PlacasComPoupanca.Add("Intel(R) Ethernet Controller I226-V");
            ctx.Servicos["Servico Velho"] = "velho";
            ctx.Servicos["Servico Bom"] = "bom";
            ctx.Orfaos.Add("velho");
            var quebras = Enumerable.Range(0, 6).Select(i => ev("e2fnexpress", 27, i * 10, "")).ToList();
            Igual("rede", RegistosWindows.Interpretar(quebras, ctx).Single().Acao, "quebras com poupança ligada têm correção");
            ctx.RedeCorrigida = t.AddHours(5);
            Igual(0, RegistosWindows.Interpretar(quebras, ctx).Count, "quebras anteriores à correção deixam de aparecer");
            var falhasServico = new[] { "Servico Velho", "Servico Bom", "Servico Removido" }.SelectMany(n => Enumerable.Range(0, 3).Select(i => ev("Service Control Manager", 7000, i, n))).ToList();
            var fs = RegistosWindows.Interpretar(falhasServico, ctx);
            Igual(2, fs.Count, "serviços já removidos deixam de aparecer");
            Igual("servico:velho", string.Join(",", fs.Where(f => f.Automatica).Select(f => f.Acao)), "só o serviço sem ficheiro tem correção automática");

            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            Igual(win + @"\System32\drivers\x.sys", Correcoes.CaminhoServico(@"\??\" + win + @"\System32\drivers\x.sys"), "caminho de controlador");
            Igual(win + @"\system32\x.exe", Correcoes.CaminhoServico(@"\SystemRoot\system32\x.exe -k"), "caminho com SystemRoot");
            Verificar(Correcoes.Falta(win + @"\System32\zelo-nao-existe.sys") && !Correcoes.Falta(win + @"\System32\cmd.exe"), "deteção de ficheiro em falta");
            Verificar(!Correcoes.Orfao("EventLog") && !Correcoes.Orfao("zelo-nao-existe") && !Correcoes.Orfao("a\" & b"), "serviços bons ou inválidos não são órfãos");
            Verificar(Correcoes.PlacaValida("Intel(R) Ethernet Controller I226-V #2") && !Correcoes.PlacaValida("Intel(R) Ethernet x'; calc"), "nomes de placa perigosos recusados");
            Igual("$ErrorActionPreference='Stop';Set-NetAdapterAdvancedProperty -InterfaceDescription 'Intel(R) Ethernet Controller I226-V' -RegistryKeyword '*EEE' -RegistryValue 0;",
                Correcoes.ComandoPoupanca(new Dictionary<string, string> { { "Intel(R) Ethernet Controller I226-V", "0" }, { "Outra'; calc", "0" }, { "Intel(R) Ethernet Controller X", "0;calc" } }), "comando da placa de rede só aceita valores seguros");
            if (!Sistema.Administrador) Igual(Correcoes.Invalido, Correcoes.Executar(new[] { "--corrigir", "rede" }), "sem administrador nada é executado");
            const string chave = @"Software\ZeloTestes";
            try
            {
                using (var de = Registry.CurrentUser.CreateSubKey(chave + @"\de"))
                using (var para = Registry.CurrentUser.CreateSubKey(chave + @"\para"))
                {
                    de.SetValue("ImagePath", @"%SystemRoot%\x.exe", RegistryValueKind.ExpandString);
                    using (var s = de.CreateSubKey("Parameters")) s.SetValue("n", 5, RegistryValueKind.DWord);
                    Correcoes.Copiar(de, para);
                    using (var s = para.OpenSubKey("Parameters"))
                        Verificar((int)s.GetValue("n") == 5 && para.GetValueKind("ImagePath") == RegistryValueKind.ExpandString
                            && (string)para.GetValue("ImagePath", null, RegistryValueOptions.DoNotExpandEnvironmentNames) == @"%SystemRoot%\x.exe", "cópia de segurança do serviço é fiel");
                }
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(chave, false); }
            Verificar(Portas.PorPrograma().Sum(p => p.Value) > 0, "portas por programa");

            Func<double, double, double, double, Gravacao> gr = (cpu, mem, disco, seg) => new Gravacao
            {
                Segundos = 10, Nucleos = 8, Amostras = Enumerable.Repeat(new Amostra { Cpu = cpu, Memoria = mem, Disco = disco }, 10).ToList(),
                Programas = { new UsoPrograma { Nome = "jogo", SegundosCpu = seg, BytesDisco = 5 << 20 } }
            };
            Verificar(Gravador.Concluir(gr(5, 30, 2, 0.1))[0].Titulo.Contains("margem"), "gravação sem limites");
            Verificar(Gravador.Concluir(gr(95, 30, 2, 70)).Single().Texto.Contains("jogo"), "gravação: processador no limite diz o programa");
            Verificar(Gravador.Concluir(gr(14, 30, 2, 9.8)).Single().Titulo.Contains("1 núcleo inteiro"), "gravação: um núcleo no limite");
            Igual(3, Gravador.Concluir(gr(95, 95, 99, 70)).Count, "gravação: vários limites");
        }

        static void Desempenho()
        {
            Igual(3200, Conselheiro.VelocidadeNominal("CMW32GX4M2E3200C16"), "velocidade na referência Corsair");
            Igual(6000, Conselheiro.VelocidadeNominal("F5-6000C36-16G"), "velocidade na referência G.Skill");
            Igual(0, Conselheiro.VelocidadeNominal("M471A1K43DB1-CWE"), "referência sem velocidade");
            var bom = new EstadoPC { MemoriaAtual = 3200, MemoriaNominal = 3200, MemoriaUsada = 0.3, ProgramasArranque = 2, Ligado = TimeSpan.FromDays(1), Modo = Energia.Equilibrado };
            Igual(0, Conselheiro.Avaliar(bom).Count, "PC em bom estado sem recomendações");
            Igual(0, Conselheiro.Avaliar(new EstadoPC { MemoriaAtual = 2400 }).Count, "sem velocidade conhecida não recomenda XMP");
            var mau = new EstadoPC { MemoriaAtual = 2133, MemoriaNominal = 3200, MemoriaUsada = 0.9, ProgramasArranque = 9, Ligado = TimeSpan.FromDays(8), PoucoEspaco = true, Modo = Energia.Poupanca };
            Igual(6, Conselheiro.Avaliar(mau).Count, "PC com problemas tem todas as recomendações");
            Igual(100, Conselheiro.Pontuacao(Conselheiro.Avaliar(bom)), "pontuação máxima sem problemas");
            Igual(40, Conselheiro.Pontuacao(Conselheiro.Avaliar(mau)), "pontuação desce com cada problema");
            mau.SaudeDiscos = 2;
            mau.SemAntivirus = mau.SemFirewall = mau.FaltaReiniciar = true;
            Igual(0, Conselheiro.Pontuacao(Conselheiro.Avaliar(mau)), "pontuação nunca é negativa");
            bom.MemoriaAtual = 2133;
            Igual(90, Conselheiro.Pontuacao(Conselheiro.Avaliar(bom)), "memória lenta desconta 10");
            bom.PorLimpar = 5L << 30;
            bom.PorAtualizar = 3;
            Igual(80, Conselheiro.Pontuacao(Conselheiro.Avaliar(bom)), "limpeza e atualizações descontam 5 cada");
            var m = new Medidor();
            m.Cpu();
            var fim = DateTime.UtcNow.AddMilliseconds(300);
            while (DateTime.UtcNow < fim) { }
            double cpu = m.Cpu();
            Verificar(cpu > 0 && cpu <= 100, "medição do processador");
            long usada, total;
            Medidor.Memoria(out usada, out total);
            Verificar(usada > 0 && usada < total, "medição da memória");
        }

        static void Privacidade()
        {
            const string chave = @"Software\ZeloTestes";
            try
            {
                using (var r = Registry.CurrentUser.CreateSubKey(chave))
                {
                    var g = new GestorPrivacidade(r);
                    var o = g.Opcoes.First(x => x.Valores.Count > 1);
                    using (var k = r.CreateSubKey(o.Valores[0].Chave)) k.SetValue(o.Valores[0].Nome, 7, RegistryValueKind.DWord);
                    Verificar(g.Opcoes.All(x => !x.Ativa), "privacidade: sem valores conta como permitido");
                    g.Definir(o, true);
                    Verificar(o.Ativa && new GestorPrivacidade(r).Opcoes.First(x => x.Nome == o.Nome).Ativa, "privacidade: proteger");
                    g.Definir(o, false);
                    using (var k = r.OpenSubKey(o.Valores[0].Chave)) Igual(7, k.GetValue(o.Valores[0].Nome), "privacidade: repõe o valor original");
                    using (var k = r.OpenSubKey(o.Valores[1].Chave)) Verificar(k.GetValue(o.Valores[1].Nome) == null, "privacidade: volta a retirar o que não existia");
                    foreach (var x in g.Opcoes) { g.Definir(x, true); Verificar(x.Ativa, "privacidade: " + x.Nome); }
                }
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(chave, false); }
        }

        // ---------- Interface ----------

        static void Esperar(Task t)
        {
            var f = new DispatcherFrame();
            t.ContinueWith(x => f.Continue = false, TaskScheduler.FromCurrentSynchronizationContext());
            Dispatcher.PushFrame(f);
            t.GetAwaiter().GetResult();
        }

        static void Desenhar() { Dispatcher.CurrentDispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle); }

        static void Captura(Janela j, string pasta, string nome)
        {
            Desenhar();
            if (pasta == null) return;
            var c = (FrameworkElement)j.W.Content;
            var d = new DrawingVisual();
            var area = new Rect(0, 0, c.ActualWidth, c.ActualHeight);
            using (var x = d.RenderOpen())
            {
                x.DrawRectangle(j.W.Background, null, area);
                x.DrawRectangle(new VisualBrush(c) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, area);
            }
            var b = new RenderTargetBitmap((int)area.Width, (int)area.Height, 96, 96, PixelFormats.Pbgra32);
            b.Render(d);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(b));
            Directory.CreateDirectory(pasta);
            using (var f = File.Create(Path.Combine(pasta, nome + ".png"))) png.Save(f);
        }

        static T Obter<T>(Janela j, string nome) where T : class { return (T)j.W.FindName(nome); }
        static void Clicar(Janela j, string nome) { Obter<Button>(j, nome).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Desenhar(); }

        static void Interface(string raiz, string capturas)
        {
            new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var armazem = new Armazem(Path.Combine(raiz, "interface"));
            armazem.Registar("Limpeza", "Libertou 1,2 GB: Ficheiros temporários");
            armazem.Registar("Arranque", "Desligou Programa de exemplo");
            var j = new Janela(armazem);
            j.W.ShowInTaskbar = false;
            j.W.ShowActivated = false;
            j.W.WindowStartupLocation = WindowStartupLocation.Manual;
            j.W.Left = -4000;
            j.W.Show();

            Esperar(j.CarregarPC());
            Verificar(Obter<ItemsControl>(j, "LsGrupos").Items.Count >= 4, "informações do PC lidas");
            string resumo = InfoPC.Resumo(InfoPC.Ler());
            Verificar(resumo.IndexOf(Environment.MachineName, StringComparison.OrdinalIgnoreCase) < 0 && resumo.IndexOf(Environment.UserName, StringComparison.OrdinalIgnoreCase) < 0, "resumo sem nome do PC nem do utilizador");

            Esperar(j.Analisar());
            Console.WriteLine("       " + Obter<TextBlock>(j, "TxLimpeza").Text);
            foreach (GrupoLimpeza g in Obter<ItemsControl>(j, "LsLimpeza").Items)
                foreach (var i in g.Itens) Console.WriteLine("       " + g.Nome + " | " + (i.Marcado ? "[x] " : "[ ] ") + i.Nome + " | " + i.TamanhoTexto + " | " + i.Estado);
            Verificar(Obter<TextBlock>(j, "TxLimpeza").Text.Length > 0 && Obter<Button>(j, "BtAnalisar").IsEnabled, "análise termina e liberta os botões");
            Esperar(j.Procurar());
            Console.WriteLine("       winget: " + Obter<TextBlock>(j, "TxAtualizacoes").Text);
            Verificar(Obter<Button>(j, "BtProcurar").IsEnabled, "procura de atualizações termina");

            Guid? modo = Energia.Ler();
            j.Ir("Desempenho");
            for (int i = 0; i < 12; i++) { Esperar(Task.Delay(120)); j.MedirAgora(); }
            Esperar(j.MedirProcessos());
            Verificar(Obter<ItemsControl>(j, "LsProcessos").Items.Count == 8, "lista de programas em uso");
            Verificar(Obter<System.Windows.Shapes.Polyline>(j, "LnCpu").Points.Count >= 12, "gráfico do processador");
            Igual(modo, Energia.Ler(), "abrir a página não muda o modo de energia");
            Console.WriteLine("       recomendações: " + Obter<TextBlock>(j, "TxPontosInicio").Text + " pontos. " + Obter<TextBlock>(j, "TxPorqueInicio").Text);

            j.Ir("Diagnostico");
            Esperar(j.ProcurarProblemas());
            Verificar(Obter<Button>(j, "BtProblemas").IsEnabled, "procura de problemas termina");
            Console.WriteLine("       " + Obter<TextBlock>(j, "TxProblemas").Text);
            foreach (Conclusao c in Obter<ItemsControl>(j, "LsProblemas").Items) Console.WriteLine("       - " + c.Titulo + ": " + c.Texto);
            foreach (Conclusao c in Obter<ItemsControl>(j, "LsProblemas").Items) if (c.Acao != null) Console.WriteLine("       * " + c.Botao + " -> " + c.Acao);
            if (Obter<Button>(j, "BtResolverTudo").IsVisible)
            {
                Clicar(j, "BtResolverTudo");
                Verificar(Obter<Grid>(j, "Dialogo").IsVisible, "resolver pede confirmação");
                Captura(j, capturas, "claro-Resolver");
                Clicar(j, "DgNao");
            }
            var ver = j.VerificarSistema();
            while (!ver.IsCompleted) Desenhar();
            j.Ir("Sistema");
            Desenhar();
            if (Obter<Button>(j, "BtCorrigirSistema").IsEnabled)
            {
                Clicar(j, "BtCorrigirSistema");
                Verificar(Obter<Grid>(j, "Dialogo").IsVisible, "corrigir o sistema pede confirmação");
                Captura(j, capturas, "claro-SistemaCorrigir");
                Clicar(j, "DgNao");
            }
            var lista = Manutencao.Verificar().SelectMany(x => x.Itens).FirstOrDefault(i => i.TemLista);
            if (lista != null)
            {
                Obter<ItemsControl>(j, "LsSistema").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, new Button { DataContext = lista }));
                Desenhar();
                Captura(j, capturas, "claro-SistemaLista");
                Clicar(j, "DgSim");
            }
            var fw = j.LerFirewall();
            while (!fw.IsCompleted) Desenhar();
            fw.GetAwaiter().GetResult();
            Console.WriteLine("       " + Obter<TextBlock>(j, "TxFirewall").Text);
            foreach (GrupoFirewall g in Obter<ItemsControl>(j, "LsFirewall").Items) foreach (var i in g.Itens) Console.WriteLine("       " + g.Nome + " | " + i.Nome + " | " + i.Detalhe);
            var rep = j.LerReparacao();
            while (!rep.IsCompleted) Desenhar();
            j.Ir("Reparacao");
            while (Obter<ItemsControl>(j, "LsReparacao").Items.Count == 0) Desenhar();
            foreach (GrupoReparacao g in Obter<ItemsControl>(j, "LsReparacao").Items) foreach (var i in g.Itens) Console.WriteLine("       " + g.Nome + " | " + i.Titulo + " | " + i.Texto.Replace("\n", " / "));
            j.Ir("Diagnostico");
            var gravar = j.GravarLentidao();
            Esperar(Task.Delay(7000));
            Clicar(j, "BtGravar");
            Esperar(gravar);
            Verificar(Obter<StackPanel>(j, "PnGravacao").Visibility == Visibility.Visible && Obter<ItemsControl>(j, "LsResumo").Items.Count >= 5, "gravação mostra o resultado");
            foreach (Linha l in Obter<ItemsControl>(j, "LsResumo").Items) Console.WriteLine("       " + l.Rotulo + ": " + l.Valor);

            foreach (string tema in new[] { "claro", "escuro" })
            {
                j.DefinirTema(tema);
                foreach (string p in new[] { "Inicio", "Desempenho", "Diagnostico", "PC", "Limpeza", "Ficheiros", "Programas", "Arranque", "Atualizacoes", "Sistema", "Reparacao", "Firewall", "Privacidade", "Historico" })
                {
                    j.Ir(p);
                    Captura(j, capturas, tema + "-" + p);
                }
            }

            j.Ir("Atualizacoes");
            j.MostrarAtualizacoes(Winget.Interpretar(Tabela));
            Obter<ItemsControl>(j, "LsAtualizacoes").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Captura(j, capturas, "escuro-Atualizacoes-lista");
            Clicar(j, "BtAtualizar");
            Verificar(Obter<Grid>(j, "Dialogo").IsVisible, "atualizar pede confirmação");
            Captura(j, capturas, "escuro-Dialogo");
            Clicar(j, "DgNao");
            Verificar(!Obter<Grid>(j, "Dialogo").IsVisible && Obter<Grid>(j, "Principal").IsEnabled, "cancelar fecha o diálogo");
            Igual("", ((ItemAtualizacao)Obter<ItemsControl>(j, "LsAtualizacoes").Items[0]).Estado, "cancelar não atualiza nada");

            j.DefinirTema("claro");
            j.Ir("Ficheiros");
            string amostra = Path.Combine(raiz, "amostra");
            foreach (string n in new[] { "ferias.mp4", @"copia\ferias.mp4", @"copia\ferias (1).mp4", "relatorio.pdf", @"copia\relatorio.pdf" }) Grande(Path.Combine(amostra, n), n.Contains("ferias") ? (byte)1 : (byte)2);
            Esperar(j.ProcurarFicheiros(true, new List<string> { amostra }));
            Igual(5, Obter<ItemsControl>(j, "LsFicheiros").Items.Count, "página de duplicados mostra as cópias");
            Clicar(j, "BtMarcarCopias");
            Captura(j, capturas, "claro-Ficheiros-lista");
            Verificar(Obter<TextBlock>(j, "TxFicheiros").Text.StartsWith("3 ficheiros"), "selecionar cópias deixa uma por grupo");
            foreach (ItemFicheiro f in Obter<ItemsControl>(j, "LsFicheiros").Items) f.Marcado = true;
            Clicar(j, "BtReciclar");
            Igual("Deixe uma cópia de cada ficheiro", Obter<TextBlock>(j, "DgTitulo").Text, "recusa apagar todas as cópias");
            Clicar(j, "DgSim");
            Igual(5, Directory.GetFiles(amostra, "*", SearchOption.AllDirectories).Length, "nada foi apagado");

            j.Ir("Programas");
            int todos = Obter<ItemsControl>(j, "LsProgramas").Items.Count;
            Obter<TextBox>(j, "CxProcurar").Text = "zzzz-nao-existe";
            Verificar(todos > 0 && Obter<ItemsControl>(j, "LsProgramas").Items.Count == 0, "filtro de programas");
            Obter<TextBox>(j, "CxProcurar").Text = "";

            j.W.Width = j.W.MinWidth;
            j.W.Height = j.W.MinHeight;
            foreach (string p in new[] { "Inicio", "Desempenho", "Diagnostico", "Limpeza", "Ficheiros", "Programas", "Arranque", "Atualizacoes", "Sistema", "Reparacao", "Firewall", "Privacidade" }) { j.Ir(p); Captura(j, capturas, "pequena-" + p); }
            j.W.Close();
        }
    }
}
