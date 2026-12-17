using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Zelo
{
    public class ItemArranque : Observavel
    {
        public string Nome { get; set; }
        public string Detalhe { get; set; }
        public ImageSource Icone { get; set; }
        /// <summary>Nome do valor no registo.</summary>
        public string Chave;
        /// <summary>Subchave de StartupApproved: Run, Run32 ou StartupFolder.</summary>
        public string ChaveAprovacao;
        public bool TodosUtilizadores;
        bool ativo;

        public bool Ativo { get { return ativo; } set { ativo = value; Avisar("Ativo"); Avisar("EstadoTexto"); } }
        public string EstadoTexto { get { return ativo ? "Ligado" : "Desligado"; } }
        public bool PodeAlterar { get { return !TodosUtilizadores || Sistema.Administrador; } }
        public string NomeAcessivel { get { return "Abrir " + Nome + " com o Windows"; } }
    }

    /// <summary>Usa a mesma marca do Gestor de Tarefas (StartupApproved): nada é apagado e tudo é reversível.</summary>
    public static class GestorArranque
    {
        const string Correr = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Correr32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
        const string Aprovacao = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

        static RegistryKey Raiz(bool todos)
        {
            return RegistryKey.OpenBaseKey(todos ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64);
        }

        public static List<ItemArranque> Ler()
        {
            var lista = new List<ItemArranque>();
            LerRegisto(lista, false, Correr, "Run");
            LerRegisto(lista, true, Correr, "Run");
            LerRegisto(lista, true, Correr32, "Run32");
            LerPasta(lista, false, Environment.SpecialFolder.Startup);
            LerPasta(lista, true, Environment.SpecialFolder.CommonStartup);
            return lista.OrderByDescending(i => i.Ativo).ThenBy(i => i.Nome, StringComparer.Create(Formato.Cultura, true)).ToList();
        }

        static void LerRegisto(List<ItemArranque> lista, bool todos, string caminho, string aprovacao)
        {
            using (var raiz = Raiz(todos))
            using (var k = raiz.OpenSubKey(caminho))
            {
                if (k == null) return;
                foreach (string nome in k.GetValueNames())
                {
                    string comando = Convert.ToString(k.GetValue(nome));
                    if (nome.Length == 0 || string.IsNullOrWhiteSpace(comando)) continue;
                    Juntar(lista, raiz, todos, nome, aprovacao, NomeLegivel(nome), CaminhoDoComando(comando));
                }
            }
        }

        static void LerPasta(List<ItemArranque> lista, bool todos, Environment.SpecialFolder pasta)
        {
            string p = Environment.GetFolderPath(pasta);
            if (p.Length == 0 || !Directory.Exists(p)) return;
            using (var raiz = Raiz(todos))
                foreach (string f in Directory.GetFiles(p))
                {
                    string nome = Path.GetFileName(f);
                    if (nome.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    Juntar(lista, raiz, todos, nome, "StartupFolder", Path.GetFileNameWithoutExtension(f), f);
                }
        }

        static void Juntar(List<ItemArranque> lista, RegistryKey raiz, bool todos, string chave, string aprovacao, string nome, string ficheiro)
        {
            var item = new ItemArranque { Chave = chave, ChaveAprovacao = aprovacao, TodosUtilizadores = todos, Nome = nome };
            item.Ativo = EstaAtivo(raiz, Aprovacao + aprovacao, chave);
            string empresa = null;
            try
            {
                if (File.Exists(ficheiro))
                {
                    var v = FileVersionInfo.GetVersionInfo(ficheiro);
                    empresa = string.IsNullOrWhiteSpace(v.CompanyName) ? null : v.CompanyName.Trim();
                    item.Icone = Icone(ficheiro);
                }
                else empresa = "Ficheiro não encontrado: " + ficheiro;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            item.Detalhe = (empresa ?? (aprovacao == "StartupFolder" ? "Pasta de arranque" : "Editor desconhecido"))
                + (todos ? " · Todos os utilizadores" : "");
            lista.Add(item);
        }

        static string NomeLegivel(string n)
        {
            if (n == "SecurityHealth") return "Segurança do Windows";
            return Regex.Replace(n, @"^MicrosoftEdgeAutoLaunch_[0-9A-F]+$", "Microsoft Edge (abertura antecipada)");
        }

        static ImageSource Icone(string ficheiro)
        {
            using (var i = System.Drawing.Icon.ExtractAssociatedIcon(ficheiro))
            {
                if (i == null) return null;
                var s = Imaging.CreateBitmapSourceFromHIcon(i.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                s.Freeze();
                return s;
            }
        }

        public static string CaminhoDoComando(string comando)
        {
            string c = Environment.ExpandEnvironmentVariables(comando).Trim();
            if (c.StartsWith("\"", StringComparison.Ordinal))
            {
                int fim = c.IndexOf('"', 1);
                return fim > 0 ? c.Substring(1, fim - 1) : c.Trim('"');
            }
            var m = Regex.Match(c, @"^.*?\.(exe|com|bat|cmd)(?=\s|$)", RegexOptions.IgnoreCase);
            string r = m.Success ? m.Value : c;
            if (m.Success && r.IndexOf('\\') < 0)
            {
                string s = Path.Combine(Environment.SystemDirectory, r);
                if (File.Exists(s)) return s;
            }
            return r;
        }

        /// <summary>Sem marca, o Windows abre o programa. Primeiro byte ímpar = desligado.</summary>
        public static bool EstaAtivo(RegistryKey raiz, string caminho, string nome)
        {
            using (var k = raiz.OpenSubKey(caminho))
            {
                var b = k == null ? null : k.GetValue(nome) as byte[];
                return b == null || b.Length == 0 || (b[0] & 1) == 0;
            }
        }

        public static void Definir(RegistryKey raiz, string caminho, string nome, bool ativo)
        {
            var b = new byte[12];
            b[0] = (byte)(ativo ? 2 : 3);
            if (!ativo) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(b, 4);
            using (var k = raiz.CreateSubKey(caminho)) k.SetValue(nome, b, RegistryValueKind.Binary);
        }

        public static void Definir(ItemArranque item, bool ativo)
        {
            using (var raiz = Raiz(item.TodosUtilizadores))
            {
                Definir(raiz, Aprovacao + item.ChaveAprovacao, item.Chave, ativo);
                item.Ativo = EstaAtivo(raiz, Aprovacao + item.ChaveAprovacao, item.Chave);
            }
        }
    }
}
