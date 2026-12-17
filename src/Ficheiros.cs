using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;

namespace Zelo
{
    /// <summary>Ficheiros com o mesmo conteúdo.</summary>
    public class GrupoFicheiros
    {
        public string Titulo { get; set; }
    }

    public class ItemFicheiro : Observavel
    {
        public string Caminho { get; set; }
        public string Nome { get { return Path.GetFileName(Caminho); } }
        public string Detalhe { get { return Path.GetDirectoryName(Caminho) + " · alterado a " + Alterado.ToLocalTime().ToString("d MMM yyyy", Formato.Cultura); } }
        public long Bytes { get; set; }
        public string TamanhoTexto { get { return Formato.Tamanho(Bytes); } }
        public DateTime Alterado { get; set; }
        /// <summary>null nos ficheiros grandes.</summary>
        public GrupoFicheiros Grupo { get; set; }
        public string NomeMostrar { get { return "Mostrar " + Nome + " na pasta"; } }
        bool marcado;
        public bool Marcado { get { return marcado; } set { Mudar(ref marcado, value); } }

        /// <summary>false se o ficheiro foi alterado ou apagado desde a procura.</summary>
        public bool Intacto()
        {
            try
            {
                var f = new FileInfo(Caminho);
                return f.Exists && f.Length == Bytes && f.LastWriteTimeUtc == Alterado;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }

    public static class ProcuraFicheiros
    {
        public const long MinimoGrande = 100L * 1024 * 1024;
        public const long MinimoDuplicado = 1024 * 1024;

        /// <summary>Documentos, transferências, ambiente de trabalho, imagens, vídeos e música.</summary>
        public static List<string> PastasPessoais()
        {
            var lista = new[]
            {
                Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyPictures,
                Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.MyMusic
            }.Select(Environment.GetFolderPath).ToList();
            lista.Add(Transferencias());
            return SemRepetir(lista.Where(p => !string.IsNullOrEmpty(p) && Directory.Exists(p)));
        }

        /// <summary>Retira pastas que já estão dentro de outra da lista.</summary>
        public static List<string> SemRepetir(IEnumerable<string> pastas)
        {
            var l = pastas.Select(p => p.TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return l.Where(p => !l.Any(o => p.StartsWith(o + "\\", StringComparison.OrdinalIgnoreCase))).ToList();
        }

        /// <summary>Recusa pastas do Windows e dos programas, onde apagar duplicados estraga instalações.</summary>
        public static bool PastaPermitida(string pasta)
        {
            string p = Path.GetFullPath(pasta).TrimEnd('\\') + "\\";
            if (p.Length <= 3) return false;
            foreach (var s in new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
                Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData })
            {
                string f = Environment.GetFolderPath(s);
                if (f.Length == 0) continue;
                f = f.TrimEnd('\\') + "\\";
                if (p.StartsWith(f, StringComparison.OrdinalIgnoreCase) || f.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        public static List<ItemFicheiro> Grandes(IEnumerable<string> pastas, long minimo, int maximo, CancellationToken ct)
        {
            return Enumerar(pastas, minimo, ct).OrderByDescending(f => f.Bytes).Take(maximo).ToList();
        }

        public static List<ItemFicheiro> Duplicados(IEnumerable<string> pastas, long minimo, int maximoGrupos, Action<string> progresso, CancellationToken ct)
        {
            var candidatos = Enumerar(pastas, minimo, ct).GroupBy(f => f.Bytes).Where(g => g.Count() > 1).ToList();
            int total = candidatos.Sum(g => g.Count()), feitos = 0;
            var resultado = new List<List<ItemFicheiro>>();
            foreach (var mesmoTamanho in candidatos)
            {
                // Primeiro compara só o início, para não ler ficheiros inteiros sem necessidade.
                foreach (var parecidos in Agrupar(mesmoTamanho, 64 * 1024, ct))
                    foreach (var iguais in Agrupar(parecidos, long.MaxValue, ct))
                        resultado.Add(iguais.OrderBy(f => f.Alterado).ThenBy(f => f.Caminho.Length).ToList());
                feitos += mesmoTamanho.Count();
                progresso("A comparar ficheiros: " + feitos + " de " + total + "…");
            }
            var lista = new List<ItemFicheiro>();
            foreach (var g in resultado.OrderByDescending(g => g[0].Bytes * (g.Count - 1)).Take(maximoGrupos))
            {
                var grupo = new GrupoFicheiros { Titulo = g.Count + " ficheiros iguais de " + Formato.Tamanho(g[0].Bytes) };
                foreach (var f in g) { f.Grupo = grupo; lista.Add(f); }
            }
            return lista;
        }

        static List<List<ItemFicheiro>> Agrupar(IEnumerable<ItemFicheiro> ficheiros, long limite, CancellationToken ct)
        {
            var grupos = new Dictionary<string, List<ItemFicheiro>>();
            foreach (var f in ficheiros)
            {
                string h;
                try { h = Resumo(f.Caminho, limite, ct); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                List<ItemFicheiro> l;
                if (!grupos.TryGetValue(h, out l)) grupos[h] = l = new List<ItemFicheiro>();
                l.Add(f);
            }
            return grupos.Values.Where(g => g.Count > 1).ToList();
        }

        static string Resumo(string caminho, long limite, CancellationToken ct)
        {
            using (var sha = SHA256.Create())
            using (var f = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan))
            {
                var b = new byte[1 << 16];
                long lidos = 0;
                int n;
                while (lidos < limite && (n = f.Read(b, 0, b.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    sha.TransformBlock(b, 0, n, null, 0);
                    lidos += n;
                }
                sha.TransformFinalBlock(b, 0, 0);
                return Convert.ToBase64String(sha.Hash);
            }
        }

        static IEnumerable<ItemFicheiro> Enumerar(IEnumerable<string> pastas, long minimo, CancellationToken ct)
        {
            var pilha = new Stack<DirectoryInfo>(pastas.Select(p => new DirectoryInfo(p)));
            while (pilha.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                FileSystemInfo[] entradas;
                try { entradas = pilha.Pop().GetFileSystemInfos(); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                foreach (var e in entradas)
                {
                    if ((e.Attributes & FileAttributes.ReparsePoint) != 0 && Atalho(e.FullName)) continue;
                    var d = e as DirectoryInfo;
                    if (d != null) { pilha.Push(d); continue; }
                    // Ficheiros do OneDrive que só estão na nuvem não ocupam disco, e lê-los obrigava a transferi-los.
                    if (((int)e.Attributes & (0x1000 | 0x40000 | 0x400000)) != 0) continue;
                    if ((e.Attributes & FileAttributes.System) != 0) continue;
                    ItemFicheiro item = null;
                    try
                    {
                        var f = (FileInfo)e;
                        if (f.Length >= minimo) item = new ItemFicheiro { Caminho = f.FullName, Bytes = f.Length, Alterado = f.LastWriteTimeUtc };
                    }
                    catch (IOException) { }
                    if (item != null) yield return item;
                }
            }
        }

        // As pastas do OneDrive também são "reparse points", mas não apontam para outro sítio.
        static bool Atalho(string caminho)
        {
            DadosFicheiro d;
            IntPtr h = FindFirstFile(caminho, out d);
            if (h == new IntPtr(-1)) return true;
            FindClose(h);
            return (d.Etiqueta & 0x20000000) != 0;
        }

        /// <summary>Envia para a Reciclagem. O Windows avisa antes se algum não couber e tiver de ser apagado de vez.</summary>
        public static void Reciclar(IEnumerable<string> caminhos, IntPtr janela)
        {
            var op = new OperacaoFicheiro
            {
                janela = janela,
                funcao = 3, // apagar
                origem = string.Join("\0", caminhos) + "\0\0",
                opcoes = 0x40 | 0x10 | 0x4 | 0x4000 // reciclar, sem confirmação, sem progresso, avisar se for definitivo
            };
            int r = SHFileOperation(ref op);
            // 1223 e 0x75: a pessoa cancelou no aviso do Windows. Quem chama verifica o que foi mesmo apagado.
            if (r != 0 && r != 1223 && r != 0x75) throw new IOException("O Windows não conseguiu enviar tudo para a Reciclagem (código " + r + ").");
        }

        static string Transferencias()
        {
            IntPtr p;
            if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out p) != 0) return null;
            try { return Marshal.PtrToStringUni(p); }
            finally { Marshal.FreeCoTaskMem(p); }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct OperacaoFicheiro
        {
            public IntPtr janela;
            public uint funcao;
            public string origem;
            public string destino;
            public ushort opcoes;
            [MarshalAs(UnmanagedType.Bool)] public bool cancelada;
            public IntPtr nomes;
            public string titulo;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DadosFicheiro
        {
            public uint Atributos;
            public long Criado, Acedido, Escrito;
            public uint TamanhoAlto, TamanhoBaixo, Etiqueta, Reservado;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Nome;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string NomeCurto;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref OperacaoFicheiro op);
        [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint opcoes, IntPtr utilizador, out IntPtr caminho);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindFirstFileW")] static extern IntPtr FindFirstFile(string caminho, out DadosFicheiro dados);
        [DllImport("kernel32.dll")] static extern bool FindClose(IntPtr h);
    }
}
