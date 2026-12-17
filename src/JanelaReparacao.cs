using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace Zelo
{
    // Páginas Reparação e Firewall.
    public partial class Janela
    {
        bool aReparar, aFirewall, reparacaoLida;
        List<GrupoFirewall> regras = new List<GrupoFirewall>();

        void LigarReparacao()
        {
            E<ItemsControl>("LsReparacao").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(async (s, e) =>
            {
                var bt = e.OriginalSource as Button;
                var i = bt == null ? null : bt.DataContext as ItemReparacao;
                if (i != null) await Reparar(i, (string)bt.Tag == "2" ? i.Acao2 : i.Acao);
            }));
            B("BtLerFirewall").Click += async (s, e) => await LerFirewall();
            B("BtDesativarRegras").Click += async (s, e) => await DesativarRegras();
            B("BtAnularFirewall").Click += async (s, e) => await AnularFirewall();
            E<ItemsControl>("LsFirewall").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) => BotoesFirewall()));
        }

        // ---------- Reparação ----------

        public async Task LerReparacao()
        {
            if (reparacaoLida || aReparar) return;
            reparacaoLida = true;
            E<ItemsControl>("LsReparacao").ItemsSource = await Task.Run(() => Reparacao.Ler());
        }

        async Task Reparar(ItemReparacao i, string acao)
        {
            if (aReparar) return;
            if (acao == "wifi")
            {
                bool falhou = false;
                try { using (Process.Start(new ProcessStartInfo("ms-settings:network-wifi") { UseShellExecute = true })) { } }
                catch (Win32Exception) { falhou = true; }
                if (falhou) await Perguntar("Não foi possível abrir as Definições", "Abra Definições › Rede e Internet › Wi-Fi › Gerir redes conhecidas.", "Fechar", false);
                return;
            }
            if (acao == "windows")
            {
                string ocupado = LimpezaExtra.WindowsOcupado();
                if (ocupado != null) { i.Erro = true; i.Estado = ocupado + "."; return; }
                if (!await Perguntar("Verificar e reparar o Windows?", "Costuma demorar entre 10 e 30 minutos. Pode continuar a usar o PC, mas não o desligue. Os seus ficheiros não são tocados.", "Verificar e reparar")) return;
            }
            aReparar = true;
            E<ItemsControl>("LsReparacao").IsEnabled = false;
            i.Erro = false;
            var relogio = Stopwatch.StartNew();
            Action mostrar = () => i.Estado = "A trabalhar" + (relogio.Elapsed.TotalMinutes >= 1 ? " há " + Formato.Duracao(relogio.Elapsed) : "") + "…";
            mostrar();
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            t.Tick += (s, e) => mostrar();
            t.Start();
            try
            {
                int? r = await Task.Run(() => Correcoes.Pedir(new[] { "--ferramenta", acao }));
                bool erro = true;
                i.Estado = r == null ? "O pedido de permissão foi recusado. Nada foi feito." : Reparacao.Explicar(acao, r.Value, out erro);
                i.Erro = erro;
                if (r != null) armazem.Registar("Reparação", i.Titulo + ": " + i.Estado);
            }
            catch (Win32Exception e) { i.Erro = true; i.Estado = e.Message; }
            finally
            {
                t.Stop();
                aReparar = false;
                E<ItemsControl>("LsReparacao").IsEnabled = true;
            }
        }

        // ---------- Firewall ----------

        public async Task LerFirewall()
        {
            if (aFirewall) return;
            aFirewall = true;
            BotoesFirewall();
            Texto("TxFirewall", "A ler as regras e a confirmar assinaturas…");
            try { MostrarFirewall(await Task.Run(() => Firewall.Ler())); }
            catch (COMException) { Texto("TxFirewall", "Não foi possível ler as regras. Confirme que a Firewall do Windows está ligada."); }
            finally { aFirewall = false; BotoesFirewall(); }
        }

        public void MostrarFirewall(EstadoFirewall f)
        {
            regras = f.Grupos;
            E<ItemsControl>("LsFirewall").ItemsSource = regras;
            int rever = regras.SelectMany(g => g.Itens).Count(i => i.Nivel < 3);
            Texto("TxFirewall", (rever == 0 ? "Não há programas para rever." : Formato.Contagem(rever, "programa para rever.", "programas para rever."))
                + (f.RedePublica ? " Está agora numa rede pública." : "")
                + " Não mostramos " + Formato.Contagem(f.Integradas, "regra do Windows.", "regras do Windows e da loja."));
            BotoesFirewall();
        }

        void BotoesFirewall()
        {
            int n = regras.SelectMany(g => g.Itens).Count(i => i.Marcado);
            B("BtLerFirewall").IsEnabled = !aFirewall;
            E<ItemsControl>("LsFirewall").IsEnabled = !aFirewall;
            B("BtDesativarRegras").Content = n == 0 ? "Desativar selecionadas" : "Desativar selecionadas (" + n + ")";
            B("BtDesativarRegras").IsEnabled = !aFirewall && n > 0;
            Mostrar(B("BtDesativarRegras"), regras.Count > 0);
            Mostrar(B("BtAnularFirewall"), Firewall.HaParaAnular);
            B("BtAnularFirewall").IsEnabled = !aFirewall;
        }

        async Task DesativarRegras()
        {
            var l = regras.SelectMany(g => g.Itens).Where(i => i.Marcado).ToList();
            if (l.Count == 0 || aFirewall) return;
            if (!await Perguntar("Desativar as regras de " + Formato.Contagem(l.Count, "programa", "programas") + "?",
                string.Join("\n", l.Take(12).Select(i => "• " + i.Nome)) + (l.Count > 12 ? "\n… e mais " + (l.Count - 12) : "")
                + "\n\nOutros computadores deixam de conseguir ligar-se a estes programas. Neste PC continuam a funcionar e a usar a internet. O Windows pode voltar a perguntar quando os abrir.", "Desativar")) return;
            await AlterarFirewall(new[] { "--corrigir" }.Concat(l.Select(i => "regra:" + i.Id)).ToArray(), "Regras desativadas.", "Desativou as regras de: " + string.Join(", ", l.Select(i => i.Nome)));
        }

        async Task AnularFirewall()
        {
            if (aFirewall || !await Perguntar("Voltar a ativar as regras?", "Ativa de novo todas as regras que o Zelo desativou.", "Ativar")) return;
            await AlterarFirewall(new[] { "--anular-firewall" }, "As regras foram ativadas de novo.", "Voltou a ativar as regras");
        }

        async Task AlterarFirewall(string[] args, string sucesso, string registo)
        {
            aFirewall = true;
            BotoesFirewall();
            Texto("TxFirewall", "A aplicar…");
            int? r = null;
            string erro = null;
            try { r = await Task.Run(() => Correcoes.Pedir(args)); }
            catch (Win32Exception e) { erro = e.Message; }
            finally { aFirewall = false; }
            if (r == 0) armazem.Registar("Firewall", registo);
            await LerFirewall();
            if (erro == null && r == null) erro = "O pedido de permissão foi recusado. Nada foi alterado.";
            if (erro == null && r != 0) erro = "Não foi possível alterar todas as regras. A lista mostra o estado atual.";
            if (erro != null) await Perguntar("Não ficou tudo feito", erro, "Fechar", false);
            else Texto("TxFirewall", sucesso + " " + E<TextBlock>("TxFirewall").Text);
        }
    }
}
