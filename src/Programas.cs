using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Zelo
{
    public class ItemPrograma
    {
        public string Nome { get; set; }
        public string Editor { get; set; }
        public string Versao { get; set; }
        public long Bytes { get; set; }
        public string Comando;
        public string Detalhe
        {
            get { return string.Join(" · ", new[] { Editor, Versao }.Where(s => !string.IsNullOrWhiteSpace(s))); }
        }
        public string TamanhoTexto { get { return Bytes > 0 ? Formato.Tamanho(Bytes) : ""; } }
        public string NomeDesinstalar { get { return "Desinstalar " + Nome; } }
    }

    /// <summary>Lista os programas instalados e abre o desinstalador de cada um. Não apaga nada por si.</summary>
    public static class GestorProgramas
    {
        const string Chave = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";

        public static List<ItemPrograma> Ler()
        {
            var lista = new List<ItemPrograma>();
            Ler(lista, RegistryHive.CurrentUser, RegistryView.Registry64);
            Ler(lista, RegistryHive.LocalMachine, RegistryView.Registry64);
            Ler(lista, RegistryHive.LocalMachine, RegistryView.Registry32);
            return lista.GroupBy(p => p.Nome + "|" + p.Versao, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                .OrderBy(p => p.Nome, StringComparer.Create(Formato.Cultura, true)).ToList();
        }

        static void Ler(List<ItemPrograma> lista, RegistryHive ramo, RegistryView vista)
        {
            using (var raiz = RegistryKey.OpenBaseKey(ramo, vista))
            using (var k = raiz.OpenSubKey(Chave))
            {
                if (k == null) return;
                foreach (string nome in k.GetSubKeyNames())
                    using (var p = k.OpenSubKey(nome))
                    {
                        if (p == null) continue;
                        string titulo = T(p, "DisplayName"), comando = T(p, "UninstallString");
                        if (titulo.Length == 0 || comando.Length == 0) continue;
                        // Componentes e atualizações, que o Windows também esconde.
                        if (T(p, "SystemComponent") == "1" || T(p, "NoRemove") == "1" || T(p, "ParentKeyName").Length > 0 || T(p, "ReleaseType").Length > 0) continue;
                        long kb;
                        long.TryParse(T(p, "EstimatedSize"), out kb);
                        lista.Add(new ItemPrograma { Nome = titulo, Editor = T(p, "Publisher"), Versao = T(p, "DisplayVersion"), Bytes = kb * 1024, Comando = comando });
                    }
            }
        }

        static string T(RegistryKey k, string n) { return Convert.ToString(k.GetValue(n)).Trim(); }

        /// <returns>Programa e argumentos, ou null se o comando não for reconhecido.</returns>
        public static string[] Dividir(string comando)
        {
            // Programas portáteis do winget registam o comando sem ".exe".
            if (comando.StartsWith("winget uninstall ", StringComparison.OrdinalIgnoreCase)) return new[] { "winget.exe", comando.Substring(7) };
            var m = Regex.Match(Environment.ExpandEnvironmentVariables(comando).Trim(),
                "^(?:\"(?<p>[^\"]+)\"|(?<p>.*?\\.(?:exe|com|bat|cmd))(?=\\s|$))\\s*(?<a>.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (!m.Success) return null;
            string programa = m.Groups["p"].Value, args = m.Groups["a"].Value;
            // Muitos instaladores MSI registam "/I", que abre a reparação em vez de desinstalar.
            if (Path.GetFileNameWithoutExtension(programa).Equals("msiexec", StringComparison.OrdinalIgnoreCase))
                args = Regex.Replace(args, @"/I\s*(?=\{)", "/X", RegexOptions.IgnoreCase);
            return new[] { programa, args };
        }

        public static void Desinstalar(ItemPrograma p)
        {
            var c = Dividir(p.Comando);
            if (c == null) throw new InvalidOperationException("O comando de desinstalação deste programa não é reconhecido.");
            using (Process.Start(new ProcessStartInfo(c[0], c[1]) { UseShellExecute = true })) { }
        }
    }
}
