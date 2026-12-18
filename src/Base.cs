using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Principal;
using System.Text;

namespace Zelo
{
    public abstract class Observavel : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        protected void Mudar<T>(ref T campo, T valor, [CallerMemberName] string nome = null)
        {
            if (EqualityComparer<T>.Default.Equals(campo, valor)) return;
            campo = valor;
            Avisar(nome);
        }

        public void Avisar(string nome)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(nome));
        }
    }

    public static class Formato
    {
        public static readonly CultureInfo Cultura = new CultureInfo("pt-PT");

        public static string Tamanho(long bytes)
        {
            if (bytes < 1024) return bytes == 1 ? "1 byte" : bytes + " bytes";
            string[] unidades = { "KB", "MB", "GB", "TB" };
            double v = bytes;
            int i = -1;
            do { v /= 1024; i++; } while (v >= 1023.95 && i < unidades.Length - 1);
            return v.ToString(v >= 100 ? "0" : "0.#", Cultura) + " " + unidades[i];
        }

        public static string Contagem(long n, string singular, string plural)
        {
            return n.ToString("#,0", Cultura) + " " + (n == 1 ? singular : plural);
        }

        public static string Duracao(TimeSpan t)
        {
            if (t.TotalDays >= 1) return Contagem((int)t.TotalDays, "dia", "dias");
            if (t.TotalHours >= 1) return Contagem((int)t.TotalHours, "hora", "horas");
            return Contagem(Math.Max(1, (int)t.TotalMinutes), "minuto", "minutos");
        }
    }

    public static class Sistema
    {
        public static readonly bool Administrador = LerAdministrador();

        static bool LerAdministrador()
        {
            using (var id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        public static string DadosLocais
        {
            get { return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); }
        }
    }

    public class RegistoHistorico
    {
        public DateTime Data { get; set; }
        public string Tipo { get; set; }
        public string Texto { get; set; }
        public string DataTexto { get { return Data.ToString("d MMM yyyy, HH:mm", Formato.Cultura); } }
    }

    /// <summary>Histórico e preferências, em ficheiros de texto em %LOCALAPPDATA%\Zelo.</summary>
    public class Armazem
    {
        readonly string pasta;

        public Armazem(string pasta) { this.pasta = pasta; }

        public static Armazem Predefinido()
        {
            return new Armazem(Path.Combine(Sistema.DadosLocais, "Zelo"));
        }

        string FicheiroHistorico { get { return Path.Combine(pasta, "historico.txt"); } }
        string FicheiroTema { get { return Path.Combine(pasta, "tema.txt"); } }
        string FicheiroSemWinget { get { return Path.Combine(pasta, "sem-winget.txt"); } }

        /// <summary>Programas que o winget recusou atualizar, para não voltarem a ser propostos.</summary>
        public HashSet<string> SemWinget
        {
            get
            {
                try { return new HashSet<string>(File.Exists(FicheiroSemWinget) ? File.ReadAllLines(FicheiroSemWinget).Select(l => l.Trim()).Where(Winget.IdValido) : new string[0], StringComparer.OrdinalIgnoreCase); }
                catch (IOException) { return new HashSet<string>(StringComparer.OrdinalIgnoreCase); }
                catch (UnauthorizedAccessException) { return new HashSet<string>(StringComparer.OrdinalIgnoreCase); }
            }
        }

        public void JuntarSemWinget(string id)
        {
            var l = SemWinget;
            if (!Winget.IdValido(id) || !l.Add(id)) return;
            try { Directory.CreateDirectory(pasta); File.WriteAllLines(FicheiroSemWinget, l.OrderBy(x => x)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static string Limpo(string s)
        {
            return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        }

        /// <summary>Uma falha a gravar o histórico nunca deve interromper a operação principal.</summary>
        public void Registar(string tipo, string texto)
        {
            try
            {
                Directory.CreateDirectory(pasta);
                string linha = DateTime.Now.ToString("s", CultureInfo.InvariantCulture) + "\t" + Limpo(tipo) + "\t" + Limpo(texto) + "\r\n";
                File.AppendAllText(FicheiroHistorico, linha, Encoding.UTF8);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public List<RegistoHistorico> Ler(int maximo)
        {
            var lista = new List<RegistoHistorico>();
            try
            {
                if (!File.Exists(FicheiroHistorico)) return lista;
                foreach (string linha in File.ReadAllLines(FicheiroHistorico, Encoding.UTF8))
                {
                    string[] p = linha.Split('\t');
                    DateTime d;
                    if (p.Length != 3 || !DateTime.TryParseExact(p[0], "s", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) continue;
                    lista.Add(new RegistoHistorico { Data = d, Tipo = p[1], Texto = p[2] });
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            lista.Reverse();
            if (lista.Count > maximo) lista.RemoveRange(maximo, lista.Count - maximo);
            return lista;
        }

        public string Tema
        {
            get
            {
                try
                {
                    string t = File.Exists(FicheiroTema) ? File.ReadAllText(FicheiroTema).Trim() : "";
                    return t == "claro" || t == "escuro" ? t : "sistema";
                }
                catch (IOException) { return "sistema"; }
                catch (UnauthorizedAccessException) { return "sistema"; }
            }
            set
            {
                try { Directory.CreateDirectory(pasta); File.WriteAllText(FicheiroTema, value); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
