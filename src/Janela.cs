using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Zelo
{
    public partial class Janela
    {
        public readonly Window W;
        readonly Armazem armazem;
        readonly Dictionary<string, FrameworkElement> paginas = new Dictionary<string, FrameworkElement>();
        List<ItemLimpeza> limpeza;
        List<GrupoLimpeza> gruposLimpeza;
        List<ItemAtualizacao> atualizacoes = new List<ItemAtualizacao>();
        List<Grupo> grupos;
        CancellationTokenSource cancelar;
        bool aLimpar, aAtualizar, pararAtualizar, fecharMesmo;
        TaskCompletionSource<bool> resposta;
        IInputElement focoAnterior;

        T E<T>(string nome) where T : class
        {
            var e = W.FindName(nome) as T;
            if (e == null) throw new InvalidOperationException("Elemento em falta na interface: " + nome);
            return e;
        }
        Button B(string n) { return E<Button>(n); }
        void Texto(string n, string t) { E<TextBlock>(n).Text = t; }
        static void Mostrar(UIElement e, bool v) { e.Visibility = v ? Visibility.Visible : Visibility.Collapsed; }

        public Janela(Armazem armazem)
        {
            this.armazem = armazem;
            var a = Assembly.GetExecutingAssembly();
            using (var s = a.GetManifestResourceStream("Janela.xaml")) W = (Window)XamlReader.Load(s);
            using (var s = a.GetManifestResourceStream("zelo.ico"))
                W.Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Texto("TxVersao", "Versão " + a.GetName().Version.ToString(3) + (Sistema.Administrador ? " · administrador" : ""));

            foreach (string p in new[] { "Inicio", "Desempenho", "Diagnostico", "PC", "Limpeza", "Ficheiros", "Programas", "Arranque", "Atualizacoes", "Sistema", "Reparacao", "Firewall", "Privacidade", "Historico" })
            {
                string nome = p;
                paginas[nome] = E<FrameworkElement>("Pg" + nome);
                E<RadioButton>("Mn" + nome).Checked += (s, e) => MostrarPagina(nome);
            }
            B("IrLimpeza").Click += (s, e) => Ir("Limpeza");
            B("IrArranque").Click += (s, e) => Ir("Arranque");
            B("IrAtualizacoes").Click += (s, e) => Ir("Atualizacoes");
            B("BtVerificar").Click += async (s, e) => await VerificarTudo();
            B("BtCopiar").Click += (s, e) => CopiarResumo();
            B("BtAnalisar").Click += async (s, e) => await Analisar();
            B("BtLimpar").Click += async (s, e) => await Limpar();
            B("BtPararLimpeza").Click += (s, e) => { if (cancelar != null) cancelar.Cancel(); };
            B("BtProcurar").Click += async (s, e) => await Procurar();
            B("BtAtualizar").Click += async (s, e) => await Atualizar();
            B("BtPararAtualizar").Click += (s, e) => { pararAtualizar = true; B("BtPararAtualizar").IsEnabled = false; };
            B("BtAdminLimpeza").Click += async (s, e) => await ReabrirComoAdministrador();
            B("BtAdminArranque").Click += async (s, e) => await ReabrirComoAdministrador();
            B("BtDefArranque").Click += async (s, e) => await AbrirDefinicoes();
            B("BtTema").Click += (s, e) => TrocarTema();
            B("DgSim").Click += (s, e) => Responder(true);
            B("DgNao").Click += (s, e) => Responder(false);
            E<ItemsControl>("LsArranque").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(AlternarArranque));
            E<ItemsControl>("LsLimpeza").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(async (s, e) => { ResumirLimpeza(); await VerDetalhes(e.OriginalSource as Button); }));
            E<ItemsControl>("LsAtualizacoes").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) => AtivarBotoes()));
            W.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape && resposta != null) { Responder(false); e.Handled = true; } };
            W.Closing += AoFechar;
            W.SourceInitialized += (s, e) => AplicarTema();
            UserPreferenceChangedEventHandler mudou = (s, e) =>
            {
                if (e.Category == UserPreferenceCategory.General) W.Dispatcher.BeginInvoke(new Action(AplicarTema));
            };
            SystemEvents.UserPreferenceChanged += mudou;
            W.Closed += (s, e) => SystemEvents.UserPreferenceChanged -= mudou;

            LigarPaginasNovas();
            LigarDesempenho();
            LigarDiagnostico();
            LigarSistema();
            LigarReparacao();
            Mostrar(E<Border>("AvAdminLimpeza"), !Sistema.Administrador);
            limpeza = Limpador.Criar();
            VerImpedimentos();
            gruposLimpeza = Limpador.Agrupar(limpeza);
            E<ItemsControl>("LsLimpeza").ItemsSource = gruposLimpeza;
            AplicarTema();
            LerArranque();
            E<ItemsControl>("LsUnidades").ItemsSource = InfoPC.Unidades();
            Ir("Inicio");
        }

        // ---------- Navegação ----------

        public void Ir(string pagina) { E<RadioButton>("Mn" + pagina).IsChecked = true; }

        void MostrarPagina(string nome)
        {
            foreach (var p in paginas) Mostrar(p.Value, p.Key == nome);
            E<RadioButton>("Mn" + nome).BringIntoView(); // em janelas baixas, o menu tem deslocamento
            if (nome == "Inicio") { E<ItemsControl>("LsUnidades").ItemsSource = InfoPC.Unidades(); Recomendar(); }
            if (nome == "Limpeza" && !aLimpar) VerImpedimentos();
            if (nome == "Arranque") LerArranque();
            PaginaDesempenho(nome == "Desempenho");
            if (nome == "Programas") LerProgramas();
            if (nome == "Sistema") BotoesSistema();
            if (nome == "Reparacao") { var t = LerReparacao(); }
            if (nome == "Firewall") BotoesFirewall();
            if (nome == "Privacidade") privacidade.Ler();
            if (nome == "Historico") LerHistorico();
        }

        // ---------- O meu PC ----------

        public async Task CarregarPC()
        {
            try
            {
                grupos = await Task.Run(() => InfoPC.Ler());
                E<ItemsControl>("LsGrupos").ItemsSource = grupos;
                var m = await Task.Run(() => InfoPC.VelocidadeMemoria());
                GuardarHardware(m[0], m[1], await Task.Run(() => InfoPC.SaudeDiscos()));
                string windows = grupos.SelectMany(g => g.Linhas).Where(l => l.Rotulo == "Windows").Select(l => l.Valor).FirstOrDefault();
                Texto("TxResumoPC", windows + ", ligado há " + Formato.Duracao(InfoPC.TempoLigado) + ".");
                Texto("TxPC", "O que tem dentro do computador. O resumo copiado não inclui o seu nome, o nome do PC nem números de série.");
                B("BtCopiar").IsEnabled = true;
            }
            catch (Exception e)
            {
                Texto("TxResumoPC", "Não foi possível ler todas as informações do PC.");
                Texto("TxPC", "Não foi possível ler as informações do PC: " + e.Message);
            }
        }

        void CopiarResumo()
        {
            try
            {
                Clipboard.SetText(InfoPC.Resumo(grupos));
                B("BtCopiar").Content = "Resumo copiado";
            }
            catch (COMException) { B("BtCopiar").Content = "Tentar copiar de novo"; } // área de transferência ocupada por outro programa
        }

        // ---------- Verificar tudo ----------

        async Task VerificarTudo()
        {
            B("BtVerificar").IsEnabled = false;
            B("BtVerificar").Content = "A verificar…";
            await Task.WhenAll(Analisar(), Procurar());
            B("BtVerificar").Content = "Verificar tudo";
            B("BtVerificar").IsEnabled = true;
        }

        // ---------- Limpeza ----------

        void VerImpedimentos()
        {
            foreach (var i in limpeza)
            {
                string razao = i.Impedimento();
                i.Disponivel = razao == null;
                i.Estado = razao ?? "";
            }
            ResumirLimpeza();
        }

        void ResumirLimpeza()
        {
            AtivarBotoes();
            if (aLimpar || limpeza.All(i => i.Bytes < 0)) return;
            foreach (var g in gruposLimpeza) g.Avisar("Total");
            long total = limpeza.Where(i => i.Pronto).Sum(i => i.Soma), tudo = limpeza.Where(i => i.Disponivel).Sum(i => i.Soma);
            Texto("TxEstLimpeza", total > 0 ? "Pode libertar " + Formato.Tamanho(total) + "." : "Não há nada para limpar nos itens selecionados.");
            Texto("TxLimpeza", tudo > 0 ? "Selecionou " + Formato.Tamanho(total) + " de " + Formato.Tamanho(tudo) + " que pode libertar." : "Não há nada para limpar.");
        }

        async Task VerDetalhes(Button bt)
        {
            var i = bt == null ? null : bt.DataContext as ItemLimpeza;
            if (i == null) return;
            var l = await Task.Run(() => i.Detalhes());
            const int max = 12;
            await Perguntar(i.Nome, l.Count == 0 ? "Não há nada para mostrar neste PC."
                : string.Join("\n", l.Take(max)) + (l.Count > max ? "\n… e mais " + (l.Count - max) : ""), "Fechar", false);
        }

        void AtivarBotoes()
        {
            B("BtAnalisar").IsEnabled = !aLimpar;
            B("BtLimpar").IsEnabled = !aLimpar && limpeza.Any(i => i.Pronto);
            E<ItemsControl>("LsLimpeza").IsEnabled = !aLimpar;
            Mostrar(B("BtPararLimpeza"), aLimpar);
            B("BtProcurar").IsEnabled = !aAtualizar;
            B("BtAtualizar").IsEnabled = !aAtualizar && atualizacoes.Any(i => i.Marcado && i.Disponivel);
            E<ItemsControl>("LsAtualizacoes").IsEnabled = !aAtualizar;
        }

        public async Task Analisar()
        {
            if (aLimpar) return;
            aLimpar = true;
            cancelar = new CancellationTokenSource();
            VerImpedimentos();
            bool parou = false;
            try
            {
                Texto("TxEstLimpeza", "A analisar…");
                foreach (var i in limpeza)
                {
                    if (i.PrecisaAdmin && !i.Disponivel) continue;
                    Texto("TxLimpeza", "A analisar: " + i.Nome + "…");
                    var item = i;
                    var r = await Task.Run(() => Limpador.Analisar(item, cancelar.Token));
                    if (r.Interrompida || cancelar.IsCancellationRequested) { parou = true; break; }
                    i.Bytes = r.Bytes;
                }
            }
            finally { aLimpar = false; ResumirLimpeza(); Recomendar(); }
            if (parou)
            {
                Texto("TxLimpeza", "Análise interrompida. Nada foi apagado.");
                Texto("TxEstLimpeza", "Análise interrompida.");
            }
        }

        async Task Limpar()
        {
            VerImpedimentos();
            // A Reciclagem primeiro: os atalhos enviados para lá nesta limpeza podem ser recuperados.
            var lista = limpeza.Where(i => i.Pronto).OrderByDescending(i => i.Reciclagem).ToList();
            if (lista.Count == 0 || aLimpar) return;
            string texto = "Vai libertar " + (lista.Any(i => i.Varia) ? "pelo menos " : "cerca de ") + Formato.Tamanho(lista.Sum(i => i.Soma)) + " em: " + string.Join(", ", lista.Select(i => i.Nome)) + ".\n\nEsta ação não pode ser anulada.";
            if (lista.Any(i => i.Reciclagem)) texto += " Tudo o que está na Reciclagem será eliminado de vez.";
            if (!await Perguntar("Limpar os itens selecionados?", texto, "Limpar")) return;

            aLimpar = true;
            cancelar = new CancellationTokenSource();
            AtivarBotoes();
            long bytes = 0, ignorados = 0;
            var feitos = new List<string>();
            var falhas = new Dictionary<ItemLimpeza, string>();
            try
            {
                foreach (var i in lista)
                {
                    if (cancelar.IsCancellationRequested) break;
                    string razao = i.Impedimento(); // o navegador pode ter sido aberto entretanto
                    if (razao != null) { falhas[i] = razao; continue; }
                    Texto("TxLimpeza", "A limpar: " + i.Nome + "…");
                    var item = i;
                    try
                    {
                        var r = await Task.Run(() => Limpador.Limpar(item, cancelar.Token));
                        bytes += r.Bytes;
                        ignorados += r.Ignorados;
                        if (i.Varia) i.Marcado = false; else i.Bytes = Math.Max(0, i.Bytes - (i.Unidade != null ? r.Ficheiros : r.Bytes));
                        if (r.Ficheiros > 0) feitos.Add(i.Nome);
                    }
                    catch (IOException e) { falhas[i] = e.Message; }
                    catch (UnauthorizedAccessException) { falhas[i] = "O Windows não deu permissão"; }
                    catch (System.Security.SecurityException) { falhas[i] = "O Windows não deu permissão"; }
                }
            }
            finally { aLimpar = false; VerImpedimentos(); Recomendar(); }

            foreach (var f in falhas) f.Key.Estado = f.Value;
            string fim = (cancelar.IsCancellationRequested ? "Limpeza interrompida. Libertou " : "Libertou ") + Formato.Tamanho(bytes) + "."
                + (ignorados > 0 ? " " + Formato.Contagem(ignorados, "ficheiro em uso ficou", "ficheiros em uso ficaram") + " por apagar." : "");
            Texto("TxLimpeza", fim);
            Texto("TxEstLimpeza", fim);
            if (feitos.Count > 0) armazem.Registar("Limpeza", "Libertou " + Formato.Tamanho(bytes) + ": " + string.Join(", ", feitos));
        }

        // ---------- Arranque ----------

        void LerArranque()
        {
            List<ItemArranque> lista;
            try { lista = GestorArranque.Ler(); }
            catch (Exception e)
            {
                if (!(e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException)) throw;
                Texto("TxEstArranque", "Não foi possível ler os programas de arranque.");
                return;
            }
            E<ItemsControl>("LsArranque").ItemsSource = lista;
            Mostrar(E<TextBlock>("TxArranqueVazio"), lista.Count == 0);
            Mostrar(E<Border>("AvAdminArranque"), lista.Any(i => !i.PodeAlterar));
            ResumirArranque(lista);
        }

        void ResumirArranque(IEnumerable<ItemArranque> lista)
        {
            int n = lista.Count(i => i.Ativo);
            Texto("TxEstArranque", n == 0 ? "Nenhum programa abre com o Windows." : Formato.Contagem(n, "programa abre", "programas abrem") + " com o Windows.");
        }

        async void AlternarArranque(object s, RoutedEventArgs e)
        {
            var caixa = e.OriginalSource as CheckBox;
            var item = caixa == null ? null : caixa.DataContext as ItemArranque;
            if (item == null) return;
            bool novo = !item.Ativo;
            string erro = null;
            try
            {
                GestorArranque.Definir(item, novo);
                armazem.Registar("Arranque", (novo ? "Ligou " : "Desligou ") + item.Nome);
            }
            catch (UnauthorizedAccessException) { erro = "O Windows não deu permissão para alterar este programa."; }
            catch (System.Security.SecurityException) { erro = "O Windows não deu permissão para alterar este programa."; }
            catch (IOException x) { erro = x.Message; }
            item.Avisar("Ativo"); // repõe o interruptor no estado real
            ResumirArranque((IEnumerable<ItemArranque>)E<ItemsControl>("LsArranque").ItemsSource);
            if (erro != null) await Perguntar("Não foi possível alterar", erro, "Fechar", false);
        }

        async Task AbrirDefinicoes()
        {
            bool falhou = false;
            try { using (Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true })) { } }
            catch (Win32Exception) { falhou = true; }
            if (falhou) await Perguntar("Não foi possível abrir as Definições", "Abra Definições › Aplicações › Arranque.", "Fechar", false);
        }

        // ---------- Atualizações ----------

        public async Task Procurar()
        {
            if (aAtualizar) return;
            aAtualizar = true;
            AtivarBotoes();
            string t;
            Texto("TxAtualizacoes", "A procurar atualizações…");
            Texto("TxEstAtualizacoes", "A procurar atualizações…");
            try
            {
                MostrarAtualizacoes(await Winget.Procurar(armazem.SemWinget));
                int n = atualizacoes.Count(i => i.Disponivel);
                t = n == 0 ? "Não há atualizações para instalar pelo winget." : Formato.Contagem(n, "atualização disponível.", "atualizações disponíveis.");
                if (n < atualizacoes.Count) t += " Os programas sem caixa ativa atualizam-se sozinhos ou no próprio programa.";
            }
            catch (ErroWinget e) { t = e.Message; }
            aAtualizar = false;
            AtivarBotoes();
            Recomendar();
            Texto("TxAtualizacoes", t);
            Texto("TxEstAtualizacoes", t);
        }

        public void MostrarAtualizacoes(List<ItemAtualizacao> lista)
        {
            atualizacoes = lista;
            E<ItemsControl>("LsAtualizacoes").ItemsSource = lista;
            Mostrar(E<Border>("PnAtualizacoes"), lista.Count > 0);
        }

        async Task Atualizar()
        {
            var lista = atualizacoes.Where(i => i.Marcado && i.Disponivel).ToList();
            if (lista.Count == 0 || aAtualizar) return;
            if (!await Perguntar("Atualizar " + Formato.Contagem(lista.Count, "programa", "programas") + "?",
                "Guarde o seu trabalho antes de continuar: alguns instaladores fecham o programa. Ao atualizar, aceita os termos de licença de cada um. O Windows pode pedir permissão durante a instalação.", "Atualizar")) return;

            aAtualizar = true;
            pararAtualizar = false;
            AtivarBotoes();
            B("BtPararAtualizar").IsEnabled = true;
            Mostrar(B("BtPararAtualizar"), lista.Count > 1);
            int bem = 0, feitos = 0;
            foreach (var i in lista) i.Estado = "Em espera";
            foreach (var i in lista)
            {
                if (pararAtualizar) { i.Estado = ""; continue; }
                feitos++;
                Texto("TxAtualizacoes", "A atualizar " + feitos + " de " + lista.Count + ": " + i.Nome + "…");
                i.Estado = "A atualizar…";
                try
                {
                    int codigo = await Winget.Atualizar(i);
                    i.Estado = Winget.Explicar(codigo);
                    if (codigo == 0 || codigo == Winget.FaltaReiniciar)
                    {
                        bem++;
                        i.Marcado = false;
                        i.Disponivel = false;
                        armazem.Registar("Atualização", i.Nome + ": " + i.VersaoAtual + " para " + i.VersaoNova);
                    }
                    else if (Winget.SoNoPrograma(codigo))
                    {
                        // Não vale a pena tentar de novo nem contar como atualização em falta.
                        i.Marcado = false;
                        i.Disponivel = false;
                        armazem.JuntarSemWinget(i.Id);
                    }
                }
                catch (ErroWinget e) { i.Estado = e.Message; }
            }
            aAtualizar = false;
            Mostrar(B("BtPararAtualizar"), false);
            AtivarBotoes();
            Recomendar();
            string t = bem == feitos ? Formato.Contagem(bem, "programa atualizado.", "programas atualizados.")
                : bem + " de " + feitos + " programas atualizados. Veja na lista o que falhou.";
            Texto("TxAtualizacoes", t);
            Texto("TxEstAtualizacoes", t);
        }

        // ---------- Histórico ----------

        void LerHistorico()
        {
            var lista = armazem.Ler(200);
            E<ItemsControl>("LsHistorico").ItemsSource = lista;
            Mostrar(E<Border>("PnHistorico"), lista.Count > 0);
            Texto("TxHistorico", lista.Count > 0 ? "O que o Zelo alterou neste PC, do mais recente para o mais antigo."
                : "Ainda não há nada. As limpezas, atualizações e alterações ao arranque ficam registadas aqui.");
        }

        // ---------- Administrador e fecho ----------

        async Task ReabrirComoAdministrador()
        {
            if (aLimpar || aAtualizar || aCorrigirSistema || aReparar || aFirewall)
            {
                await Perguntar("Há uma operação a decorrer", "Espere que termine antes de reabrir o Zelo.", "Fechar", false);
                return;
            }
            try
            {
                using (Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location) { UseShellExecute = true, Verb = "runas" })) { }
            }
            catch (Win32Exception) { return; } // a pessoa recusou o pedido do Windows
            W.Close();
        }

        async void AoFechar(object s, CancelEventArgs e)
        {
            if (fecharMesmo || !(aLimpar || aAtualizar || aReparar)) return;
            e.Cancel = true;
            if (resposta != null) return;
            string texto = aReparar ? "A ferramenta do Windows continua em segundo plano, mas não verá o resultado." : aAtualizar ? "Se fechar agora, a instalação em curso pode continuar em segundo plano, mas as seguintes não serão feitas."
                : "Se fechar agora, a operação é interrompida. O que já foi apagado não é reposto.";
            if (!await Perguntar("Fechar o Zelo?", texto, "Fechar")) return;
            fecharMesmo = true;
            if (cancelar != null) cancelar.Cancel();
            W.Close();
        }

        // ---------- Diálogo ----------

        Task<bool> Perguntar(string titulo, string texto, string sim, bool podeCancelar = true)
        {
            if (resposta != null) return Task.FromResult(false);
            Texto("DgTitulo", titulo);
            Texto("DgTexto", texto);
            B("DgSim").Content = sim;
            Mostrar(B("DgNao"), podeCancelar);
            var dialogo = E<Grid>("Dialogo");
            AutomationProperties.SetName(dialogo, titulo);
            focoAnterior = Keyboard.FocusedElement;
            E<Grid>("Principal").IsEnabled = false;
            Mostrar(dialogo, true);
            dialogo.UpdateLayout();
            B(podeCancelar ? "DgNao" : "DgSim").Focus();
            resposta = new TaskCompletionSource<bool>();
            return resposta.Task;
        }

        void Responder(bool r)
        {
            var t = resposta;
            if (t == null) return;
            resposta = null;
            Mostrar(E<Grid>("Dialogo"), false);
            E<Grid>("Principal").IsEnabled = true;
            if (focoAnterior != null) focoAnterior.Focus();
            t.SetResult(r);
        }

        // ---------- Tema ----------

        void TrocarTema()
        {
            string t = armazem.Tema;
            DefinirTema(t == "sistema" ? "claro" : t == "claro" ? "escuro" : "sistema");
        }

        public void DefinirTema(string tema) { armazem.Tema = tema; AplicarTema(); }

        static bool SistemaEscuro()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                return k != null && Convert.ToInt32(k.GetValue("AppsUseLightTheme", 1)) == 0;
        }

        static readonly string[,] Cores =
        {
            //  nome          claro      escuro
            { "Fundo",       "#F6F8F7", "#131917" },
            { "Painel",      "#FFFFFF", "#1B2220" },
            { "Barra",       "#EAEFED", "#0E1311" },
            { "Realce",      "#DDE5E2", "#1B2220" },
            { "Texto",       "#17211E", "#E8EFEC" },
            { "Secundario",  "#52605B", "#A0B0AA" },
            { "Linha",       "#DCE3E0", "#2C3734" },
            { "Contorno",    "#83918C", "#6B7B75" },
            { "Acento",      "#0E6656", "#5CC4A9" },
            { "TextoAcento", "#FFFFFF", "#08221B" },
            { "AcentoSuave", "#D5E8E2", "#1D3932" },
            { "Aviso",       "#8A5000", "#E5B062" },
            { "Erro",        "#B3261E", "#F2A097" }
        };

        void AplicarTema()
        {
            string t = armazem.Tema;
            bool escuro = t == "escuro" || (t == "sistema" && SistemaEscuro());
            for (int i = 0; i < Cores.GetLength(0); i++)
            {
                var p = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Cores[i, escuro ? 2 : 1]));
                p.Freeze();
                W.Resources[Cores[i, 0]] = p;
            }
            B("BtTema").Content = "Tema: " + (t == "sistema" ? "do Windows" : t);
            var h = new WindowInteropHelper(W).Handle;
            int v = escuro ? 1 : 0;
            if (h != IntPtr.Zero) DwmSetWindowAttribute(h, 20, ref v, 4); // barra de título escura
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr janela, int atributo, ref int valor, int tamanho);
    }
}
