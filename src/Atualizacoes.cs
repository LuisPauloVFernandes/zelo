using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Zelo
{
    public class ItemAtualizacao : Observavel
    {
        public string Nome { get; set; }
        public string Id { get; set; }
        public string VersaoAtual { get; set; }
        public string VersaoNova { get; set; }
        public string Versoes { get { return VersaoAtual + "  →  " + VersaoNova; } }
        bool marcado = true, disponivel = true;
        string estado = "";
        public bool Marcado { get { return marcado; } set { Mudar(ref marcado, value); } }
        public bool Disponivel { get { return disponivel; } set { Mudar(ref disponivel, value); } }
        public string Estado { get { return estado; } set { Mudar(ref estado, value); } }
    }

    public class ErroWinget : Exception { public ErroWinget(string m) : base(m) { } }

    public static class Winget
    {
        const int NadaEncontrado = unchecked((int)0x8A150014);
        const int SemAtualizacao = unchecked((int)0x8A15002B);
        public const int FaltaReiniciar = unchecked((int)0x8A150109);
        public const string AtualizaSozinho = "Atualiza-se sozinho";
        public const string NoProprioPrograma = "Atualize no próprio programa";

        /// <summary>Têm atualizador próprio e foram instalados sem o winget, que por isso os recusa (0x8A15008E).</summary>
        static readonly string[] Sozinhos = { "Microsoft.Edge", "Microsoft.Edge.Beta", "Microsoft.Edge.Dev", "Microsoft.Edge.Canary", "Microsoft.EdgeWebView2Runtime" };

        /// <summary>Falhas que se repetem sempre: o programa tem de ser atualizado por ele próprio.</summary>
        public static bool SoNoPrograma(int codigo)
        {
            switch (unchecked((uint)codigo))
            {
                case 0x8A15008E: // instalado de outra forma (MSI, MSIX ou instalador próprio)
                case 0x8A150056: // o instalador recusa correr como administrador
                case 0x8A15007D: // instalado só para o utilizador
                case 0x8A150010: return true; // sem instalador para este PC
                default: return false;
            }
        }

        class Saida { public int Codigo; public string Texto; }

        static Task<Saida> Correr(string argumentos, int limiteMs)
        {
            return Task.Run(() =>
            {
                var info = new ProcessStartInfo("winget.exe", argumentos)
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
                };
                Process p;
                try { p = Process.Start(info); }
                catch (Win32Exception)
                {
                    throw new ErroWinget("O winget não está disponível. Instale o «Instalador de Aplicações» a partir da Microsoft Store.");
                }
                using (p)
                {
                    var saida = p.StandardOutput.ReadToEndAsync();
                    var erros = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(limiteMs))
                    {
                        try { p.Kill(); } catch (InvalidOperationException) { } catch (Win32Exception) { }
                        throw new ErroWinget("O winget demorou demasiado a responder. Verifique a ligação à internet e tente de novo.");
                    }
                    return new Saida { Codigo = p.ExitCode, Texto = saida.Result + erros.Result };
                }
            });
        }

        public static async Task<List<ItemAtualizacao>> Procurar(ICollection<string> recusados)
        {
            var s = await Correr("upgrade --source winget --accept-source-agreements --disable-interactivity", 180000);
            var lista = Interpretar(s.Texto, recusados);
            if (lista.Count == 0 && s.Codigo != 0 && s.Codigo != NadaEncontrado && s.Codigo != SemAtualizacao)
                throw new ErroWinget("Não foi possível procurar atualizações (código 0x" + s.Codigo.ToString("X8") + "). Verifique a ligação à internet.");
            return lista;
        }

        /// <summary>
        /// Lê a tabela do winget pela posição das colunas, porque os títulos mudam com o idioma do Windows.
        /// </summary>
        public static List<ItemAtualizacao> Interpretar(string texto, ICollection<string> recusados = null)
        {
            var lista = new List<ItemAtualizacao>();
            var linhas = texto.Split('\n').Select(l =>
            {
                l = l.TrimEnd('\r', ' ');
                return l.Substring(l.LastIndexOf('\r') + 1); // descarta a animação de progresso
            }).ToList();

            int traco = linhas.FindIndex(l => l.Length > 10 && l.All(c => c == '-'));
            if (traco < 1) return lista;
            var col = Regex.Matches(linhas[traco - 1], @"\S+").Cast<Match>().Select(m => m.Index).ToList();
            if (col.Count < 4) return lista;

            for (int i = traco + 1; i < linhas.Count; i++)
            {
                string l = linhas[i];
                if (l.Length <= col[3]) break; // rodapé
                if (!col.Skip(1).Take(3).All(c => l[c - 1] == ' ' && l[c] != ' ')) break;
                string nova = col.Count > 4 && l.Length > col[4] ? l.Substring(col[3], col[4] - col[3]) : l.Substring(col[3]);
                var item = new ItemAtualizacao
                {
                    Nome = l.Substring(0, col[1]).Trim(),
                    Id = l.Substring(col[1], col[2] - col[1]).Trim(),
                    VersaoAtual = l.Substring(col[2], col[3] - col[2]).Trim(),
                    VersaoNova = nova.Trim()
                };
                if (item.Id.IndexOf(' ') >= 0) break; // frase do rodapé, não é uma linha da tabela
                string motivo = !IdValido(item.Id) || (recusados != null && recusados.Contains(item.Id)) ? NoProprioPrograma
                    : Sozinhos.Contains(item.Id, StringComparer.OrdinalIgnoreCase) ? AtualizaSozinho : null;
                if (motivo != null)
                {
                    item.Disponivel = false;
                    item.Marcado = false;
                    item.Estado = motivo;
                }
                lista.Add(item);
            }
            return lista;
        }

        public static bool IdValido(string id)
        {
            return Regex.IsMatch(id ?? "", @"^[A-Za-z0-9][A-Za-z0-9._+\-]*\z");
        }

        /// <returns>O código de saída do winget; 0 é sucesso.</returns>
        public static async Task<int> Atualizar(ItemAtualizacao item)
        {
            if (!IdValido(item.Id)) throw new ErroWinget("Identificador inválido");
            var s = await Correr("upgrade --id " + item.Id + " --exact --source winget --silent --accept-source-agreements --accept-package-agreements --disable-interactivity", 45 * 60000);
            return s.Codigo;
        }

        public static string Explicar(int codigo)
        {
            switch (unchecked((uint)codigo))
            {
                case 0: return "Atualizado";
                case 0x8A150109: return "Reinicie o PC para terminar";
                case 0x8A15002B: return "Já não há atualização para instalar";
                case 0x8A150101:
                case 0x8A150103:
                case 0x8A150111: return "Feche o programa e tente de novo";
                case 0x8A150102: return "Há outra instalação a decorrer";
                case 0x8A150105: return "Não há espaço suficiente no disco";
                case 0x8A150107: return "Sem ligação à internet";
                case 0x8A15010A: return "Reinicie o PC e tente de novo";
                case 0x8A15010C: return "Instalação cancelada";
                case 0x8A15010F: return "Bloqueada pela sua organização";
                case 0x8A15008E: return "Instalado sem o winget: atualize no próprio programa";
                case 0x8A150056:
                case 0x8A15007D: return NoProprioPrograma;
                case 0x8A150010: return "Não há versão para este PC no winget";
                case 0x8A150011: return "A transferência não confere: tente mais tarde";
                default: return "Falhou (código 0x" + codigo.ToString("X8") + ")";
            }
        }
    }
}
