using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Zelo
{
    // Página Registo e sistema.
    public partial class Janela
    {
        List<GrupoSistema> sistema = new List<GrupoSistema>();
        bool aCorrigirSistema;

        void LigarSistema()
        {
            B("BtVerSistema").Click += async (s, e) => await VerificarSistema();
            B("BtCorrigirSistema").Click += async (s, e) => await CorrigirSistema();
            B("BtAnularSistema").Click += async (s, e) => await AnularSistema();
            E<ItemsControl>("LsSistema").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(async (s, e) =>
            {
                BotoesSistema();
                var bt = e.OriginalSource as Button;
                var i = bt == null ? null : bt.DataContext as ItemSistema;
                if (i == null) return;
                const int max = 14;
                await Perguntar(i.Titulo, string.Join("\n", i.Lista.Take(max)) + (i.Lista.Count > max ? "\n… e mais " + (i.Lista.Count - max) : ""), "Fechar", false);
            }));
        }

        public async Task VerificarSistema()
        {
            if (aCorrigirSistema) return;
            aCorrigirSistema = true;
            BotoesSistema();
            Texto("TxSistema", "A verificar…");
            try { MostrarSistema(await Task.Run(() => Manutencao.Verificar())); }
            finally { aCorrigirSistema = false; BotoesSistema(); }
        }

        public void MostrarSistema(List<GrupoSistema> l)
        {
            sistema = l;
            E<ItemsControl>("LsSistema").ItemsSource = l;
            Mostrar(E<ItemsControl>("LsSistema"), true);
            int n = l.Sum(g => g.Itens.Count(i => !i.Opcional)), o = l.Sum(g => g.Itens.Count(i => i.Opcional));
            Texto("TxSistema", (n == 0 ? "Não encontrámos problemas." : Formato.Contagem(n, "problema encontrado.", "problemas encontrados."))
                + (o == 0 ? "" : " Há ainda " + Formato.Contagem(o, "escolha opcional.", "escolhas opcionais.")));
            BotoesSistema();
        }

        List<ItemSistema> EscolhidosSistema() { return sistema.SelectMany(g => g.Itens).Where(i => i.Marcado && i.Corrigivel).ToList(); }

        void BotoesSistema()
        {
            int n = EscolhidosSistema().Count;
            B("BtVerSistema").IsEnabled = !aCorrigirSistema;
            E<ItemsControl>("LsSistema").IsEnabled = !aCorrigirSistema;
            B("BtCorrigirSistema").Content = n == 0 ? "Corrigir selecionados" : "Corrigir selecionados (" + n + ")";
            B("BtCorrigirSistema").IsEnabled = !aCorrigirSistema && n > 0;
            Mostrar(B("BtCorrigirSistema"), sistema.Any(g => g.Itens.Any(i => i.Corrigivel)));
            Mostrar(B("BtAnularSistema"), Manutencao.HaParaAnularUtilizador || Manutencao.HaParaAnularMaquina);
            B("BtAnularSistema").IsEnabled = !aCorrigirSistema;
        }

        async Task CorrigirSistema()
        {
            var lista = EscolhidosSistema();
            if (lista.Count == 0 || aCorrigirSistema) return;
            if (!await Perguntar("Corrigir " + Formato.Contagem(lista.Count, "item", "itens") + "?",
                string.Join("\n", lista.Select(i => "• " + i.Titulo)) + "\n\nO Zelo guarda primeiro o estado atual. Pode voltar atrás com «Anular alterações».", "Corrigir")) return;
            await AlterarSistema(() =>
            {
                var acoes = lista.Select(i => i.Acao).ToList();
                int r = 0;
                if (acoes.Contains("registo"))
                {
                    if (!Manutencao.RetirarDoUtilizador()) r |= Manutencao.FalhouRegisto;
                    if (Residuos.Procurar(Microsoft.Win32.RegistryHive.LocalMachine).Count == 0) acoes.Remove("registo"); // não é preciso administrador
                }
                if (acoes.Count == 0) return r;
                int? c = Correcoes.Pedir(new[] { "--corrigir" }.Concat(acoes).ToArray());
                return c == null ? null : c | r;
            }, "Corrigido.", "Corrigiu: " + string.Join("; ", lista.Select(i => i.Titulo)));
        }

        async Task AnularSistema()
        {
            if (aCorrigirSistema || !await Perguntar("Anular as alterações?", "Repõe tudo o que esta página alterou: entradas do registo, definições, serviços e tarefas. Se corrigiu definições de segurança, voltam ao estado menos seguro em que estavam.", "Anular alterações")) return;
            await AlterarSistema(() =>
            {
                int r = Manutencao.ReporNoUtilizador() ? 0 : Manutencao.FalhouRegisto;
                if (!Manutencao.HaParaAnularMaquina) return r;
                int? c = Correcoes.Pedir(new[] { "--anular-sistema" });
                return c == null ? null : c | r;
            }, "As alterações foram anuladas.", "Anulou as alterações de Registo e sistema");
        }

        async Task AlterarSistema(Func<int?> f, string sucesso, string registo)
        {
            aCorrigirSistema = true;
            BotoesSistema();
            Texto("TxSistema", "A aplicar…");
            int? r = null;
            string erro = null;
            try { r = await Task.Run(f); }
            catch (Win32Exception e) { erro = e.Message; }
            finally { aCorrigirSistema = false; }
            if (r == 0) armazem.Registar("Registo e sistema", registo);
            await VerificarSistema();
            if (erro == null && r == null) erro = "O pedido de permissão foi recusado. As alterações que precisam de administrador não foram feitas.";
            if (erro == null && r != 0)
            {
                var partes = new List<string>();
                if ((r & Manutencao.FalhouRegisto) != 0) partes.Add("entradas do registo");
                if ((r & Manutencao.FalhouAjuste) != 0) partes.Add("definições ou serviços");
                if ((r & Manutencao.FalhouTarefa) != 0) partes.Add("tarefas agendadas");
                erro = (partes.Count == 0 ? "O pedido não foi aceite." : "Não foi possível alterar tudo em: " + string.Join(", ", partes) + ".") + " A lista mostra o estado atual.";
            }
            if (erro != null) await Perguntar("Não ficou tudo feito", erro, "Fechar", false);
            else Texto("TxSistema", sucesso + " " + E<TextBlock>("TxSistema").Text);
        }
    }
}
