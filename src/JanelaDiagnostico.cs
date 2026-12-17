using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Zelo
{
    // Página Diagnóstico.
    public partial class Janela
    {
        CancellationTokenSource pararGravacao;
        List<Conclusao> problemas = new List<Conclusao>();

        void LigarDiagnostico()
        {
            B("BtProblemas").Click += async (s, e) => await ProcurarProblemas();
            E<ItemsControl>("LsProblemas").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(TratarProblema));
            B("BtResolverTudo").Click += async (s, e) => await Corrigir(problemas.Where(p => p.Automatica).ToList());
            B("BtAnular").Click += async (s, e) => await AnularCorrecoes();
            B("BtGravar").Click += async (s, e) =>
            {
                if (pararGravacao != null) pararGravacao.Cancel();
                else await GravarLentidao();
            };
            W.Closed += (s, e) => { if (pararGravacao != null) pararGravacao.Cancel(); };
        }

        public async Task ProcurarProblemas()
        {
            B("BtProblemas").IsEnabled = false;
            Texto("TxProblemas", "A ler os registos do Windows…");
            try
            {
                var l = await Task.Run(() => RegistosWindows.Interpretar(RegistosWindows.Ler(), Contexto.Ler()));
                MostrarProblemas(l);
            }
            finally { B("BtProblemas").IsEnabled = true; }
        }

        public void MostrarProblemas(List<Conclusao> l)
        {
            problemas = l;
            E<ItemsControl>("LsProblemas").ItemsSource = l;
            int auto = l.Count(p => p.Automatica);
            Mostrar(B("BtResolverTudo"), auto > 0);
            B("BtResolverTudo").Content = "Resolver " + Formato.Contagem(auto, "problema automaticamente", "problemas automaticamente");
            Mostrar(B("BtAnular"), Correcoes.HaParaAnular());
            Mostrar(E<Border>("PnProblemas"), l.Count > 0);
            Texto("TxProblemas", l.Count == 0 ? "Não encontrámos problemas nos últimos " + RegistosWindows.Dias + " dias."
                : Formato.Contagem(l.Count, "problema encontrado", "problemas encontrados") + " nos últimos " + RegistosWindows.Dias + " dias.");
        }

        async void TratarProblema(object s, RoutedEventArgs e)
        {
            var bt = e.OriginalSource as Button;
            var p = bt == null ? null : bt.DataContext as Conclusao;
            if (p == null || p.Acao == null) return;
            if (p.Automatica) await Corrigir(new List<Conclusao> { p });
            else if (p.Acao.StartsWith("pagina:", StringComparison.Ordinal)) Ir(p.Acao.Substring(7));
            else if (p.Acao == "portas") await MostrarPortas();
            else if (p.Acao.StartsWith("programa:", StringComparison.Ordinal))
            {
                Ir("Programas");
                E<TextBox>("CxProcurar").Text = p.Acao.Substring(9);
            }
        }

        async Task MostrarPortas()
        {
            var l = await Task.Run(() => Portas.PorPrograma());
            int total = l.Sum(p => p.Value);
            string lista = string.Join("\n", l.Take(6).Select(p => p.Key + ": " + Formato.Contagem(p.Value, "porta", "portas")));
            await Perguntar("Programas com mais portas abertas",
                lista + "\n\n" + (total < 4000 ? "Está tudo normal agora: " + Formato.Contagem(total, "porta em uso", "portas em uso") + ", e o limite é cerca de 16 mil. Abra esta lista quando a internet falhar, para ver o culpado."
                    : "Há muitas portas em uso (" + Formato.Contagem(total, "porta", "portas") + "). Feche ou atualize o primeiro programa da lista."), "Fechar", false);
        }

        async Task Corrigir(List<Conclusao> lista)
        {
            if (lista.Count == 0) return;
            var passos = lista.Select(p => p.Acao == "rede"
                ? "• Desligar a poupança de energia da placa de rede. A internet falha durante alguns segundos."
                : "• Retirar do Windows o serviço " + p.Acao.Substring(8) + ", cujo ficheiro já não existe.");
            if (!await Perguntar("Resolver " + Formato.Contagem(lista.Count, "problema", "problemas") + "?",
                string.Join("\n", passos) + "\n\nO Windows vai pedir permissão. Pode voltar atrás com «Anular correções».", "Resolver")) return;
            await ExecutarCorrecao(new[] { "--corrigir" }.Concat(lista.Select(p => p.Acao)).ToArray(), "Resolvido.", "Corrigiu: " + string.Join(", ", lista.Select(p => p.Titulo)));
        }

        async Task AnularCorrecoes()
        {
            if (!await Perguntar("Anular as correções?", "Repõe a poupança de energia da placa de rede e os serviços retirados, tal como estavam. Os serviços só voltam a aparecer depois de reiniciar.", "Anular correções")) return;
            await ExecutarCorrecao(new[] { "--anular" }, "As correções foram anuladas.", "Anulou as correções");
        }

        async Task ExecutarCorrecao(string[] args, string sucesso, string registo)
        {
            foreach (string b in new[] { "BtResolverTudo", "BtAnular" }) B(b).IsEnabled = false;
            Texto("TxProblemas", "A aplicar…");
            string erro = null;
            int? r = null;
            try { r = await Task.Run(() => Correcoes.Pedir(args)); }
            catch (Win32Exception e) { erro = e.Message; }
            if (r == 0) armazem.Registar("Diagnóstico", registo);
            await ProcurarProblemas();
            foreach (string b in new[] { "BtResolverTudo", "BtAnular" }) B(b).IsEnabled = true;
            if (erro == null && r == null) erro = "O pedido de permissão foi recusado. Nada foi alterado.";
            if (erro == null && r != 0)
                erro = (r & Correcoes.FalhouRede) != 0 ? "Não foi possível mudar a placa de rede. O resto da lista mostra o estado atual."
                    : (r & Correcoes.FalhouServico) != 0 ? "Não foi possível alterar um dos serviços. O resto da lista mostra o estado atual." : "O pedido não foi aceite. Nada foi alterado.";
            if (erro != null) await Perguntar("Não ficou tudo resolvido", erro, "Fechar", false);
            else Texto("TxProblemas", sucesso + " " + E<TextBlock>("TxProblemas").Text);
        }

        public async Task GravarLentidao()
        {
            if (pararGravacao != null) return;
            pararGravacao = new CancellationTokenSource();
            B("BtGravar").Content = "Parar e ver resultado";
            Mostrar(E<Panel>("PnGravacao"), false);
            Texto("TxGravacao", "A gravar… Use o PC como quando fica lento.");
            try
            {
                var g = await new Gravador().Gravar(n => Texto("TxGravacao", "A gravar há " + Formato.Contagem(n, "segundo", "segundos") + ". Use o PC como quando fica lento."), pararGravacao.Token);
                if (g.Amostras.Count < Gravador.Minimo)
                {
                    Texto("TxGravacao", "A gravação foi demasiado curta. Deixe passar pelo menos " + Gravador.Minimo + " segundos.");
                    return;
                }
                E<ItemsControl>("LsConclusoes").ItemsSource = Gravador.Concluir(g);
                E<ItemsControl>("LsResumo").ItemsSource = Gravador.Resumo(g);
                Mostrar(E<Panel>("PnGravacao"), true);
                Texto("TxGravacao", "Gravação terminada.");
            }
            finally
            {
                pararGravacao = null;
                B("BtGravar").Content = "Gravar agora";
            }
        }
    }
}
