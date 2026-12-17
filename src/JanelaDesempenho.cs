using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Zelo
{
    // Página Desempenho.
    public partial class Janela
    {
        const int Amostras = 60;
        readonly Medidor medidor = new Medidor();
        readonly List<double> histCpu = new List<double>(), histMemoria = new List<double>();
        readonly DispatcherTimer temporizador = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        int segundos;
        bool aMedirProcessos, aLerModo;
        int memoriaAtual, memoriaNominal, saudeDiscos;
        bool hardwareLido;

        void LigarDesempenho()
        {
            medidor.Cpu(); // primeira medição, para a seguinte ter com que comparar
            temporizador.Tick += async (s, e) =>
            {
                if (W.WindowState == WindowState.Minimized) return;
                MedirAgora();
                if (segundos++ % 3 == 0) await MedirProcessos();
            };
            W.Closed += (s, e) => temporizador.Stop();
            foreach (string n in new[] { "GrCpu", "GrMemoria" }) E<Canvas>(n).SizeChanged += (s, e) => DesenharGraficos();
            LigarModo("MdPoupanca", Energia.Poupanca);
            LigarModo("MdEquilibrado", Energia.Equilibrado);
            LigarModo("MdDesempenho", Energia.Desempenho);
            E<ItemsControl>("LsProcessos").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(FecharPrograma));
            E<ItemsControl>("LsRecomendacoes").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(SeguirRecomendacao));
            B("IrDesempenho").Click += (s, e) => Ir("Desempenho");
        }

        /// <summary>Só mede com a página à vista, para o próprio Zelo não gastar recursos.</summary>
        void PaginaDesempenho(bool visivel)
        {
            if (!visivel) { temporizador.Stop(); return; }
            segundos = 0;
            LerModo();
            Recomendar();
            temporizador.Start();
        }

        public void MedirAgora()
        {
            double cpu = medidor.Cpu();
            long usada, existente;
            Medidor.Memoria(out usada, out existente);
            Juntar(histCpu, cpu);
            Juntar(histMemoria, 100.0 * usada / existente);
            Texto("TxCpu", cpu.ToString("0", Formato.Cultura) + "%");
            Texto("TxMemoria", Formato.Tamanho(usada));
            Texto("TxMemoriaTotal", "de " + Formato.Tamanho(existente) + " em uso");
            DesenharGraficos();
        }

        static void Juntar(List<double> l, double v)
        {
            l.Add(v);
            if (l.Count > Amostras) l.RemoveAt(0);
        }

        void DesenharGraficos()
        {
            Desenhar("GrCpu", "LnCpu", histCpu);
            Desenhar("GrMemoria", "LnMemoria", histMemoria);
        }

        void Desenhar(string area, string linha, List<double> valores)
        {
            var a = E<Canvas>(area);
            double w = a.ActualWidth, h = a.ActualHeight - 2, passo = w / (Amostras - 1);
            var pontos = new PointCollection();
            for (int i = 0; i < valores.Count; i++)
                pontos.Add(new Point(w - (valores.Count - 1 - i) * passo, 1 + h * (1 - valores[i] / 100)));
            E<Polyline>(linha).Points = pontos;
        }

        public async Task MedirProcessos()
        {
            var lista = E<ItemsControl>("LsProcessos");
            // Não trocar as linhas debaixo do rato ou do teclado: podia fechar-se o programa errado.
            if (aMedirProcessos || lista.IsMouseOver || lista.IsKeyboardFocusWithin) return;
            aMedirProcessos = true;
            try
            {
                var novos = await Task.Run(() => medidor.Processos(8));
                if (!lista.IsMouseOver && !lista.IsKeyboardFocusWithin) lista.ItemsSource = novos;
            }
            finally { aMedirProcessos = false; }
        }

        void FecharPrograma(object s, RoutedEventArgs e)
        {
            var bt = e.OriginalSource as Button;
            var p = bt == null ? null : bt.DataContext as ItemProcesso;
            if (p == null) return;
            Medidor.Fechar(p.Processo);
            bt.Content = "Pedido enviado";
            bt.IsEnabled = false;
        }

        // ---------- Modo de energia ----------

        void LigarModo(string botao, Guid modo)
        {
            E<RadioButton>(botao).Checked += (s, e) =>
            {
                if (aLerModo) return;
                string nome = (string)E<RadioButton>(botao).Content;
                if (Energia.Definir(modo)) armazem.Registar("Desempenho", "Modo de energia: " + nome);
                else Texto("TxModo", "O Windows não aceitou a mudança. Tente em Definições › Sistema › Energia.");
                LerModo();
                Recomendar();
            };
        }

        void LerModo()
        {
            Guid? m = Energia.Ler();
            aLerModo = true;
            E<RadioButton>("MdPoupanca").IsChecked = m == Energia.Poupanca;
            E<RadioButton>("MdEquilibrado").IsChecked = m == Energia.Equilibrado;
            E<RadioButton>("MdDesempenho").IsChecked = m == Energia.Desempenho;
            aLerModo = false;
            E<Panel>("PnModo").IsEnabled = m != null;
            if (m == null) Texto("TxModo", "O plano de energia deste PC não usa modos. Pode mudá-lo nas Definições do Windows.");
        }

        // ---------- Recomendações ----------

        /// <summary>Chamado quando as informações do PC já foram lidas. Antes disso não há pontuação.</summary>
        void GuardarHardware(int atual, int nominal, int saude)
        {
            memoriaAtual = atual;
            memoriaNominal = nominal;
            saudeDiscos = saude;
            hardwareLido = true;
            Recomendar();
        }

        void Recomendar()
        {
            if (!hardwareLido) return;
            long usada, existente;
            Medidor.Memoria(out usada, out existente);
            string letra = System.IO.Path.GetPathRoot(Environment.SystemDirectory).TrimEnd('\\');
            var arranque = E<ItemsControl>("LsArranque").ItemsSource as IEnumerable<ItemArranque>;
            var lista = Conselheiro.Avaliar(new EstadoPC
            {
                MemoriaAtual = memoriaAtual, MemoriaNominal = memoriaNominal, MemoriaUsada = (double)usada / existente,
                Ligado = InfoPC.TempoLigado, Modo = Energia.Ler(), SaudeDiscos = saudeDiscos,
                PoucoEspaco = InfoPC.Unidades().Any(u => u.PoucoEspaco && u.Nome.EndsWith("(" + letra + ")", StringComparison.OrdinalIgnoreCase)),
                ProgramasArranque = arranque == null ? 0 : arranque.Count(i => i.Ativo),
                SemAntivirus = Protecao.SemAntivirus, SemFirewall = Protecao.SemFirewall, FaltaReiniciar = Protecao.FaltaReiniciar,
                PorLimpar = limpeza.Where(i => i.Pronto).Sum(i => i.Soma),
                PorAtualizar = atualizacoes.Count(i => i.Disponivel)
            });
            E<ItemsControl>("LsRecomendacoes").ItemsSource = lista;
            Mostrar(E<Border>("PnRecomendacoes"), lista.Count > 0);
            Mostrar(E<TextBlock>("TxSemRecomendacoes"), lista.Count == 0);

            int pontos = Conselheiro.Pontuacao(lista);
            string porque = lista.Count == 0 ? "Não encontrámos problemas." : lista[0].Titulo + (lista.Count == 1 ? "." : lista.Count == 2 ? ", e mais 1 recomendação." : ", e mais " + (lista.Count - 1) + " recomendações.");
            if (limpeza.All(i => i.Bytes < 0)) porque += " Use «Verificar tudo» no Início para incluir a limpeza e as atualizações.";
            foreach (string p in new[] { "Inicio", "Desempenho" })
            {
                Texto("TxPontos" + p, pontos.ToString());
                Texto("TxNivel" + p, Conselheiro.Nivel(pontos));
                Texto("TxPorque" + p, porque);
                var arco = E<System.Windows.Shapes.Path>("Arco" + p);
                arco.Data = Arco(pontos, 96, 8);
                arco.SetResourceReference(Shape.StrokeProperty, pontos >= 75 ? "Acento" : pontos >= 50 ? "Aviso" : "Erro");
            }
        }

        static Geometry Arco(int pontos, double lado, double espessura)
        {
            double r = (lado - espessura) / 2, c = lado / 2;
            if (pontos <= 0) return Geometry.Empty;
            if (pontos >= 100) return new EllipseGeometry(new Point(c, c), r, r);
            double ang = 2 * Math.PI * pontos / 100;
            var g = new StreamGeometry();
            using (var x = g.Open())
            {
                x.BeginFigure(new Point(c, c - r), false, false);
                x.ArcTo(new Point(c + r * Math.Sin(ang), c - r * Math.Cos(ang)), new Size(r, r), 0, pontos > 50, SweepDirection.Clockwise, true, false);
            }
            return g;
        }

        async void SeguirRecomendacao(object s, RoutedEventArgs e)
        {
            var bt = e.OriginalSource as Button;
            var r = bt == null ? null : bt.DataContext as Recomendacao;
            if (r == null || r.Destino == null) return;
            if (r.Destino.EndsWith(":", StringComparison.Ordinal))
            {
                bool falhou = false;
                try { using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(r.Destino) { UseShellExecute = true })) { } }
                catch (System.ComponentModel.Win32Exception) { falhou = true; }
                if (falhou) await Perguntar("Não foi possível abrir a Segurança do Windows", "Abra-a a partir do menu Iniciar.", "Fechar", false);
                return;
            }
            if (r.Destino != "xmp") { Ir(r.Destino); return; }
            await Perguntar("Ativar o perfil XMP",
                "1. Se usa o BitLocker, guarde antes a chave de recuperação.\n" +
                "2. Reinicie o PC e carregue várias vezes em Delete ou F2 para entrar na BIOS.\n" +
                "3. Procure XMP, DOCP ou EXPO nas opções de memória e escolha o perfil 1.\n" +
                "4. Guarde e saia, normalmente com F10.\n\n" +
                "Se o PC não arrancar ou ficar instável, volte à BIOS e desligue o perfil.", "Fechar", false);
        }
    }
}
