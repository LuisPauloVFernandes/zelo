using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace Zelo
{
    /// <summary>Uma regra de entrada da Firewall do Windows.</summary>
    public class RegraFirewall
    {
        public string Nome, Programa, Portas, Remotos, Grupo, Pacote;
        public int Perfis, Protocolo;
        public bool Ativa;

        /// <summary>Regras do Windows e das aplicações da loja, que o próprio Windows gere.</summary>
        public bool Integrada
        {
            get
            {
                string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
                return string.IsNullOrEmpty(Programa) || Programa.Equals("System", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrEmpty(Pacote)
                    || (Grupo ?? "").StartsWith("@", StringComparison.Ordinal) || Programa.StartsWith(windows, StringComparison.OrdinalIgnoreCase);
            }
        }

        public bool Publica { get { return (Perfis & 4) != 0; } }
        public bool Ampla { get { return Publica && Qualquer(Portas) && Qualquer(Remotos); } }
        static bool Qualquer(string s) { return string.IsNullOrEmpty(s) || s == "*"; }

        /// <summary>Identifica o par nome e programa, que a página mostra numa só linha.</summary>
        public string IdGrupo { get { return Resumo(Nome + "|" + (Programa ?? "").ToLowerInvariant()); } }
        /// <summary>O Windows não dá um identificador: usa-se tudo o que distingue a regra.</summary>
        public string Id { get { return Resumo(string.Join("|", Nome, (Programa ?? "").ToLowerInvariant(), Protocolo, Perfis, Portas, Remotos)); } }

        static string Resumo(string s)
        {
            using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(s)), 0, 16).Replace("-", "");
        }
    }

    /// <summary>As regras de um programa, numa só linha da página.</summary>
    public class ItemFirewall : Observavel
    {
        bool marcado;
        public string Nome { get; set; }
        public string Programa { get; set; }
        public string Detalhe { get; set; }
        public string Id;
        /// <summary>0 programa em falta, 1 sem assinatura, 2 aberta em redes públicas, 3 outra.</summary>
        public int Nivel;
        public bool Marcado { get { return marcado; } set { Mudar(ref marcado, value); } }
    }

    public class GrupoFirewall
    {
        public string Nome { get; set; }
        public string Descricao { get; set; }
        public List<ItemFirewall> Itens { get; set; }
    }

    public class EstadoFirewall
    {
        public List<GrupoFirewall> Grupos;
        public int Integradas;
        public bool RedePublica;
    }

    public static class Firewall
    {
        public const int Falhou = 64;
        public const string Anular = @"SOFTWARE\Zelo\AnularFirewall";

        static readonly string[][] Niveis =
        {
            new[] { "O programa já não existe", "Estas regras já não servem para nada. Pode desativá-las." },
            new[] { "Sem assinatura digital", "Não é possível confirmar quem fez o programa. Desative as que não reconhece." },
            new[] { "Abertas em redes públicas", "Programas assinados que aceitam ligações de qualquer computador, em qualquer porta, até em redes públicas. Desative os que não precisam de receber ligações." },
            new[] { "Outros programas", "Regras mais limitadas, ou só para redes privadas." }
        };

        static T Com<T>(Func<dynamic, T> f)
        {
            object o = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
            try { return f(o); }
            finally { Marshal.ReleaseComObject(o); }
        }

        static IEnumerable<KeyValuePair<RegraFirewall, dynamic>> Entrada(dynamic politica)
        {
            foreach (dynamic r in politica.Rules)
            {
                if ((int)r.Direction != 1 || (int)r.Action != 1) continue; // só as que deixam entrar
                string pacote = null;
                try { pacote = (string)r.LocalAppPackageId; }
                catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
                yield return new KeyValuePair<RegraFirewall, dynamic>(new RegraFirewall
                {
                    Nome = (string)r.Name, Programa = Environment.ExpandEnvironmentVariables((string)r.ApplicationName ?? ""), Portas = (string)r.LocalPorts,
                    Remotos = (string)r.RemoteAddresses, Grupo = (string)r.Grouping, Pacote = pacote,
                    Perfis = (int)r.Profiles, Protocolo = (int)r.Protocol, Ativa = (bool)r.Enabled
                }, r);
            }
        }

        public static EstadoFirewall Ler()
        {
            bool publica = false;
            List<RegraFirewall> regras = Com<List<RegraFirewall>>(p =>
            {
                publica = ((int)p.CurrentProfileTypes & 4) != 0;
                var l = new List<RegraFirewall>();
                foreach (KeyValuePair<RegraFirewall, dynamic> r in Entrada(p)) if (r.Key.Ativa) l.Add(r.Key);
                return l;
            });
            return new EstadoFirewall { Grupos = Agrupar(regras, Correcoes.Falta, Assinatura.Existe), Integradas = regras.Count(r => r.Integrada), RedePublica = publica };
        }

        public static List<GrupoFirewall> Agrupar(IEnumerable<RegraFirewall> regras, Func<string, bool> falta, Func<string, bool> assinado)
        {
            var itens = regras.Where(r => !r.Integrada).GroupBy(r => r.IdGrupo).Select(g =>
            {
                string p = g.First().Programa;
                bool completo = p.Length > 3 && p[1] == ':' && p[2] == '\\';
                int nivel = completo && falta(p) ? 0 : completo && File.Exists(p) && !assinado(p) ? 1 : g.Any(r => r.Ampla) ? 2 : 3;
                return new ItemFirewall { Id = g.Key, Nome = g.First().Nome, Programa = p, Nivel = nivel, Marcado = nivel == 0, Detalhe = Descrever(g.ToList()) };
            }).OrderBy(i => i.Nome, StringComparer.Create(Formato.Cultura, true)).ToList();
            return itens.GroupBy(i => i.Nivel).OrderBy(g => g.Key)
                .Select(g => new GrupoFirewall { Nome = Niveis[g.Key][0], Descricao = Niveis[g.Key][1], Itens = g.ToList() }).ToList();
        }

        static string Descrever(List<RegraFirewall> regras)
        {
            int perfis = regras.Aggregate(0, (a, r) => a | r.Perfis);
            string redes = (perfis & 7) == 7 ? "Todas as redes" : "Redes " + string.Join(" e ", new[] { (perfis & 1) != 0 ? "de domínio" : null, (perfis & 2) != 0 ? "privadas" : null, (perfis & 4) != 0 ? "públicas" : null }.Where(x => x != null));
            string protocolos = string.Join(" e ", regras.Select(r => r.Protocolo == 6 ? "TCP" : r.Protocolo == 17 ? "UDP" : r.Protocolo == 256 ? "todos os protocolos" : "outro protocolo").Distinct());
            var portas = regras.Select(r => string.IsNullOrEmpty(r.Portas) || r.Portas == "*" ? "qualquer porta" : "portas " + r.Portas).Distinct().ToList();
            bool todos = regras.Any(r => string.IsNullOrEmpty(r.Remotos) || r.Remotos == "*");
            return string.Join(" · ", redes, protocolos, string.Join(" e ", portas), todos ? "qualquer computador" : "só alguns computadores");
        }

        // ---------- Já como administrador ----------

        /// <summary>Desativa as regras dos programas indicados. Só aceita regras de entrada que não sejam do Windows.</summary>
        public static int Desativar(string idGrupo)
        {
            return Com<int>(p =>
            {
                int n = 0;
                foreach (KeyValuePair<RegraFirewall, dynamic> r in Entrada(p))
                {
                    if (!r.Key.Ativa || r.Key.Integrada || r.Key.IdGrupo != idGrupo) continue;
                    using (var m = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    using (var k = m.CreateSubKey(Anular)) k.SetValue(r.Key.Id, 1);
                    r.Value.Enabled = false;
                    n++;
                }
                return n > 0 ? 0 : Falhou;
            });
        }

        public static bool HaParaAnular
        {
            get
            {
                using (var m = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var k = m.OpenSubKey(Anular)) return k != null && k.ValueCount > 0;
            }
        }

        public static int AnularTudo()
        {
            using (var m = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var k = m.OpenSubKey(Anular, true))
            {
                if (k == null) return 0;
                var ids = new HashSet<string>(k.GetValueNames());
                Com<int>(p =>
                {
                    foreach (KeyValuePair<RegraFirewall, dynamic> r in Entrada(p)) if (ids.Contains(r.Key.Id)) r.Value.Enabled = true;
                    return 0;
                });
                foreach (string id in ids) k.DeleteValue(id, false); // as regras entretanto apagadas já não voltam
                return 0;
            }
        }
    }

    public static class Assinatura
    {
        static readonly Guid Verificacao = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

        /// <summary>true se o ficheiro tiver uma assinatura válida. Não usa a internet.</summary>
        public static bool Existe(string ficheiro)
        {
            var f = new FicheiroConfianca { tamanho = Marshal.SizeOf(typeof(FicheiroConfianca)), caminho = ficheiro };
            IntPtr pf = Marshal.AllocHGlobal(f.tamanho);
            try
            {
                Marshal.StructureToPtr(f, pf, false);
                var d = new DadosConfianca
                {
                    tamanho = Marshal.SizeOf(typeof(DadosConfianca)), interfaceUtilizador = 2, escolha = 1, ficheiro = pf,
                    acao = 1, opcoes = 0x1000 // só a cache local
                };
                Guid g = Verificacao;
                int r = WinVerifyTrust(new IntPtr(-1), ref g, ref d);
                d.acao = 2;
                WinVerifyTrust(new IntPtr(-1), ref g, ref d);
                Marshal.DestroyStructure(pf, typeof(FicheiroConfianca));
                return r == 0;
            }
            finally { Marshal.FreeHGlobal(pf); }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FicheiroConfianca { public int tamanho; [MarshalAs(UnmanagedType.LPWStr)] public string caminho; public IntPtr ficheiro, tipo; }

        [StructLayout(LayoutKind.Sequential)]
        struct DadosConfianca
        {
            public int tamanho;
            public IntPtr politica, sip;
            public int interfaceUtilizador, revogacao, escolha;
            public IntPtr ficheiro;
            public int acao;
            public IntPtr estado, url;
            public int opcoes, contexto;
            public IntPtr definicoes;
        }

        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr janela, ref Guid acao, ref DadosConfianca dados);
    }
}
