using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Interop;
using Microsoft.Win32;

namespace Zelo
{
    // Páginas Ficheiros, Programas e Privacidade.
    public partial class Janela
    {
        List<ItemFicheiro> ficheiros = new List<ItemFicheiro>();
        List<ItemPrograma> programas = new List<ItemPrograma>();
        GestorPrivacidade privacidade;
        List<string> pastasFicheiros;
        CancellationTokenSource cancelarFicheiros;
        bool aProcurarFicheiros;

        void LigarPaginasNovas()
        {
            pastasFicheiros = ProcuraFicheiros.PastasPessoais();
            MostrarPastas();
            B("BtGrandes").Click += async (s, e) => await ProcurarFicheiros(false, pastasFicheiros);
            B("BtDuplicados").Click += async (s, e) => await ProcurarFicheiros(true, pastasFicheiros);
            B("BtPararFicheiros").Click += (s, e) => { if (cancelarFicheiros != null) cancelarFicheiros.Cancel(); };
            B("BtPasta").Click += async (s, e) => await EscolherPasta();
            B("BtPastasPessoais").Click += (s, e) => { pastasFicheiros = ProcuraFicheiros.PastasPessoais(); MostrarPastas(); };
            B("BtMarcarCopias").Click += (s, e) => MarcarCopias();
            B("BtReciclar").Click += async (s, e) => await Reciclar();
            E<ItemsControl>("LsFicheiros").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var bt = e.OriginalSource as Button;
                if (bt != null) MostrarNaPasta((ItemFicheiro)bt.DataContext);
                else ResumirFicheiros();
            }));

            E<TextBox>("CxProcurar").TextChanged += (s, e) => FiltrarProgramas();
            B("BtLerProgramas").Click += (s, e) => LerProgramas();
            E<ItemsControl>("LsProgramas").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(Desinstalar));

            privacidade = new GestorPrivacidade(Registry.CurrentUser);
            E<ItemsControl>("LsPrivacidade").ItemsSource = privacidade.Opcoes;
            E<ItemsControl>("LsPrivacidade").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(AlternarPrivacidade));
            W.Closed += (s, e) => { if (cancelarFicheiros != null) cancelarFicheiros.Cancel(); };
        }

        // ---------- Ficheiros ----------

        void MostrarPastas()
        {
            bool pessoais = pastasFicheiros.SequenceEqual(ProcuraFicheiros.PastasPessoais());
            Texto("TxPastas", pessoais ? "Procura em Documentos, Transferências, Ambiente de Trabalho, Imagens, Vídeos e Música." : "Procura em " + string.Join(", ", pastasFicheiros) + ".");
            Mostrar(B("BtPastasPessoais"), !pessoais);
        }

        async Task EscolherPasta()
        {
            string p;
            using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = "Escolha a pasta onde procurar.", ShowNewFolderButton = false })
            {
                if (d.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                p = d.SelectedPath;
            }
            if (!ProcuraFicheiros.PastaPermitida(p))
            {
                await Perguntar("Escolha outra pasta", "Esta pasta contém ficheiros do Windows ou de programas. Apagar ficheiros aqui podia estragar instalações.", "Fechar", false);
                return;
            }
            pastasFicheiros = new List<string> { p };
            MostrarPastas();
        }

        public async Task ProcurarFicheiros(bool duplicados, List<string> pastas)
        {
            if (aProcurarFicheiros) return;
            aProcurarFicheiros = true;
            cancelarFicheiros = new CancellationTokenSource();
            var ct = cancelarFicheiros.Token;
            MostrarFicheiros(new List<ItemFicheiro>());
            Texto("TxFicheiros", "A procurar ficheiros…");
            string t = null;
            IProgress<string> progresso = new Progress<string>(x => { if (aProcurarFicheiros) Texto("TxFicheiros", x); });
            try
            {
                var lista = await Task.Run(() => duplicados
                    ? ProcuraFicheiros.Duplicados(pastas, ProcuraFicheiros.MinimoDuplicado, 100, progresso.Report, ct)
                    : ProcuraFicheiros.Grandes(pastas, ProcuraFicheiros.MinimoGrande, 100, ct));
                aProcurarFicheiros = false;
                MostrarFicheiros(lista);
                if (lista.Count == 0) t = duplicados ? "Não há duplicados com mais de 1 MB." : "Não há ficheiros com mais de 100 MB.";
            }
            catch (OperationCanceledException) { t = "Procura interrompida."; }
            finally { aProcurarFicheiros = false; ResumirFicheiros(); }
            if (t != null) Texto("TxFicheiros", t);
        }

        void MostrarFicheiros(List<ItemFicheiro> lista)
        {
            ficheiros = lista;
            var vista = new ListCollectionView(lista);
            if (lista.Any(f => f.Grupo != null)) vista.GroupDescriptions.Add(new PropertyGroupDescription("Grupo"));
            E<ItemsControl>("LsFicheiros").ItemsSource = vista;
            Mostrar(E<Border>("PnFicheiros"), lista.Count > 0);
            ResumirFicheiros();
        }

        void ResumirFicheiros()
        {
            foreach (string b in new[] { "BtGrandes", "BtDuplicados", "BtPasta", "BtPastasPessoais" }) B(b).IsEnabled = !aProcurarFicheiros;
            Mostrar(B("BtPararFicheiros"), aProcurarFicheiros);
            Mostrar(B("BtMarcarCopias"), ficheiros.Any(f => f.Grupo != null));
            var marcados = ficheiros.Where(f => f.Marcado).ToList();
            B("BtReciclar").IsEnabled = !aProcurarFicheiros && marcados.Count > 0;
            if (aProcurarFicheiros || ficheiros.Count == 0) return;
            Texto("TxFicheiros", marcados.Count > 0
                ? Formato.Contagem(marcados.Count, "ficheiro selecionado", "ficheiros selecionados") + ", " + Formato.Tamanho(marcados.Sum(f => f.Bytes)) + "."
                : Formato.Contagem(ficheiros.Count, "ficheiro encontrado.", "ficheiros encontrados.") + " Selecione os que já não quer.");
        }

        void MarcarCopias()
        {
            foreach (var g in ficheiros.Where(f => f.Grupo != null).GroupBy(f => f.Grupo))
            {
                bool primeiro = true; // cada grupo está ordenado do mais antigo para o mais recente
                foreach (var f in g) { f.Marcado = !primeiro; primeiro = false; }
            }
            ResumirFicheiros();
        }

        /// <summary>Os marcados que é seguro apagar: sem alterações desde a procura e com pelo menos uma cópia que fica.</summary>
        public static List<ItemFicheiro> Seguros(List<ItemFicheiro> lista)
        {
            var bons = lista.Where(f => f.Marcado && f.Grupo == null && f.Intacto()).ToList();
            foreach (var g in lista.Where(f => f.Grupo != null).GroupBy(f => f.Grupo))
                if (g.Any(f => !f.Marcado && f.Intacto())) bons.AddRange(g.Where(f => f.Marcado && f.Intacto()));
            return bons;
        }

        async Task Reciclar()
        {
            var marcados = ficheiros.Where(f => f.Marcado).ToList();
            if (ficheiros.Where(f => f.Grupo != null).GroupBy(f => f.Grupo).Any(g => g.All(f => f.Marcado)))
            {
                await Perguntar("Deixe uma cópia de cada ficheiro", "Há grupos com todas as cópias selecionadas. Retire a seleção de pelo menos uma em cada grupo.", "Fechar", false);
                return;
            }
            if (!await Perguntar("Enviar " + Formato.Contagem(marcados.Count, "ficheiro", "ficheiros") + " para a Reciclagem?",
                "Ocupam " + Formato.Tamanho(marcados.Sum(f => f.Bytes)) + ". Pode recuperá-los na Reciclagem; o espaço só fica livre depois de a esvaziar.", "Enviar")) return;

            var bons = Seguros(ficheiros);
            string erro = null;
            if (bons.Count > 0)
            {
                try { ProcuraFicheiros.Reciclar(bons.Select(f => f.Caminho), new WindowInteropHelper(W).Handle); }
                catch (IOException e) { erro = e.Message; }
            }
            var apagados = bons.Where(f => !File.Exists(f.Caminho)).ToList();
            var restantes = ficheiros.Except(apagados).ToList();
            var sozinhos = restantes.Where(f => f.Grupo != null).GroupBy(f => f.Grupo).Where(g => g.Count() < 2).SelectMany(g => g).ToList();
            MostrarFicheiros(restantes.Except(sozinhos).ToList());

            int ficaram = marcados.Count - apagados.Count;
            string t = Formato.Contagem(apagados.Count, "ficheiro enviado", "ficheiros enviados") + " para a Reciclagem."
                + (ficaram > 0 ? " " + Formato.Contagem(ficaram, "ficheiro ficou", "ficheiros ficaram") + " no lugar, por ter mudado ou estar em uso." : "");
            Texto("TxFicheiros", erro ?? t);
            if (apagados.Count > 0)
                armazem.Registar("Ficheiros", "Enviou para a Reciclagem " + Formato.Contagem(apagados.Count, "ficheiro", "ficheiros") + ", " + Formato.Tamanho(apagados.Sum(f => f.Bytes)));
        }

        void MostrarNaPasta(ItemFicheiro f)
        {
            try { using (Process.Start("explorer.exe", "/select,\"" + f.Caminho + "\"")) { } }
            catch (Win32Exception) { Texto("TxFicheiros", "Não foi possível abrir a pasta."); }
        }

        // ---------- Programas ----------

        void LerProgramas()
        {
            programas = GestorProgramas.Ler();
            FiltrarProgramas();
        }

        void FiltrarProgramas()
        {
            string f = E<TextBox>("CxProcurar").Text.Trim();
            Mostrar(E<TextBlock>("TxDicaProcurar"), E<TextBox>("CxProcurar").Text.Length == 0);
            var comparar = Formato.Cultura.CompareInfo;
            var opcoes = System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace;
            var lista = programas.Where(p => f.Length == 0 || comparar.IndexOf(p.Nome + " " + p.Editor, f, opcoes) >= 0).ToList();
            E<ItemsControl>("LsProgramas").ItemsSource = lista;
            Mostrar(E<Border>("PnProgramas"), lista.Count > 0);
            Texto("TxProgramas", lista.Count == 0 ? "Nenhum programa encontrado." : Formato.Contagem(lista.Count, "programa", "programas"));
        }

        async void Desinstalar(object s, RoutedEventArgs e)
        {
            var bt = e.OriginalSource as Button;
            var p = bt == null ? null : bt.DataContext as ItemPrograma;
            if (p == null) return;
            if (!await Perguntar("Desinstalar " + p.Nome + "?", "O Zelo abre o desinstalador do próprio programa, que o guia no resto. No fim, use «Atualizar lista».", "Desinstalar")) return;
            string erro = null;
            try
            {
                GestorProgramas.Desinstalar(p);
                armazem.Registar("Programas", "Abriu o desinstalador de " + p.Nome);
            }
            catch (Win32Exception x) { if (x.NativeErrorCode != 1223) erro = x.Message; } // 1223: recusou o pedido do Windows
            catch (InvalidOperationException x) { erro = x.Message; }
            if (erro != null) await Perguntar("Não foi possível abrir o desinstalador", erro + " Tente em Definições › Aplicações.", "Fechar", false);
        }

        // ---------- Privacidade ----------

        async void AlternarPrivacidade(object s, RoutedEventArgs e)
        {
            var caixa = e.OriginalSource as CheckBox;
            var o = caixa == null ? null : caixa.DataContext as OpcaoPrivacidade;
            if (o == null) return;
            bool novo = !o.Ativa;
            string erro = null;
            try
            {
                privacidade.Definir(o, novo);
                armazem.Registar("Privacidade", (novo ? "Protegeu: " : "Repôs: ") + o.Nome);
            }
            catch (UnauthorizedAccessException) { erro = "O Windows não deu permissão para alterar esta opção."; }
            catch (System.Security.SecurityException) { erro = "O Windows não deu permissão para alterar esta opção."; }
            catch (InvalidOperationException x) { erro = x.Message; }
            catch (IOException x) { erro = x.Message; }
            o.Avisar("Ativa");
            if (erro != null) await Perguntar("Não foi possível alterar", erro, "Fechar", false);
        }
    }
}
