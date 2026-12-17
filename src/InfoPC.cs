using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Zelo
{
    public class Linha { public string Rotulo { get; set; } public string Valor { get; set; } }

    public class Grupo
    {
        public string Titulo { get; set; }
        public List<Linha> Linhas { get; set; }
        public Grupo(string t) { Titulo = t; Linhas = new List<Linha>(); }
        public void Juntar(string r, string v)
        {
            if (!string.IsNullOrWhiteSpace(v)) Linhas.Add(new Linha { Rotulo = r, Valor = v.Trim() });
        }
    }

    public class Unidade
    {
        public string Nome { get; set; }
        public string Texto { get; set; }
        public double Percentagem { get; set; }
        public bool PoucoEspaco { get; set; }
    }

    public static class InfoPC
    {
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();

        public static TimeSpan TempoLigado { get { return TimeSpan.FromMilliseconds(GetTickCount64()); } }

        static List<ManagementBaseObject> Consultar(string consulta, string ambito = @"root\cimv2")
        {
            try
            {
                using (var b = new ManagementObjectSearcher(ambito, consulta))
                using (var r = b.Get()) return r.Cast<ManagementBaseObject>().ToList();
            }
            catch (ManagementException) { return new List<ManagementBaseObject>(); }
            catch (COMException) { return new List<ManagementBaseObject>(); }
            catch (UnauthorizedAccessException) { return new List<ManagementBaseObject>(); }
        }

        static string T(ManagementBaseObject o, string p) { return Convert.ToString(o[p]).Trim(); }
        static long N(ManagementBaseObject o, string p) { return o[p] == null ? 0 : Convert.ToInt64(o[p]); }

        public static string Windows()
        {
            var so = Consultar("SELECT Caption FROM Win32_OperatingSystem").FirstOrDefault();
            string nome = so == null ? "Windows" : T(so, "Caption").Replace("Microsoft ", "");
            return (nome + " " + Versao("DisplayVersion")).Trim();
        }

        static string Versao(string valor)
        {
            using (var raiz = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var k = raiz.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                return k == null ? "" : Convert.ToString(k.GetValue(valor));
        }

        public static List<Unidade> Unidades()
        {
            var lista = new List<Unidade>();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady || d.TotalSize == 0) continue;
                    string letra = d.Name.TrimEnd('\\');
                    double livre = (double)d.TotalFreeSpace / d.TotalSize;
                    lista.Add(new Unidade
                    {
                        Nome = (string.IsNullOrWhiteSpace(d.VolumeLabel) ? "Disco" : d.VolumeLabel) + " (" + letra + ")",
                        Texto = Formato.Tamanho(d.TotalFreeSpace) + " livres de " + Formato.Tamanho(d.TotalSize),
                        Percentagem = 100 * (1 - livre),
                        PoucoEspaco = livre < 0.1
                    });
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return lista;
        }

        public static List<Grupo> Ler()
        {
            var grupos = new List<Grupo>();

            var g = new Grupo("Sistema");
            g.Juntar("Windows", Windows());
            g.Juntar("Compilação", Versao("CurrentBuild") + "." + Versao("UBR"));
            foreach (var o in Consultar("SELECT Manufacturer, Model FROM Win32_ComputerSystem"))
                g.Juntar("Computador", Util(T(o, "Manufacturer") + " " + T(o, "Model")));
            foreach (var o in Consultar("SELECT Manufacturer, Product FROM Win32_BaseBoard"))
                g.Juntar("Placa-mãe", Util(T(o, "Manufacturer") + " " + T(o, "Product")));
            foreach (var o in Consultar("SELECT SMBIOSBIOSVersion FROM Win32_BIOS"))
                g.Juntar("BIOS", T(o, "SMBIOSBIOSVersion"));
            g.Juntar("Ligado há", Formato.Duracao(TempoLigado));
            grupos.Add(g);

            g = new Grupo("Processador");
            foreach (var o in Consultar("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor"))
            {
                g.Juntar("Modelo", T(o, "Name"));
                g.Juntar("Núcleos", T(o, "NumberOfCores") + " físicos, " + T(o, "NumberOfLogicalProcessors") + " lógicos");
                g.Juntar("Frequência base", (N(o, "MaxClockSpeed") / 1000.0).ToString("0.0#", Formato.Cultura) + " GHz");
            }
            grupos.Add(g);

            g = new Grupo("Memória");
            var modulos = Consultar("SELECT Capacity, ConfiguredClockSpeed, Manufacturer, PartNumber FROM Win32_PhysicalMemory");
            if (modulos.Count > 0) g.Juntar("Total instalado", Formato.Tamanho(modulos.Sum(m => N(m, "Capacity"))));
            int n = 1;
            foreach (var m in modulos)
            {
                long v = N(m, "ConfiguredClockSpeed");
                string marca = Util(T(m, "Manufacturer") + " " + T(m, "PartNumber"));
                g.Juntar("Módulo " + n++, Formato.Tamanho(N(m, "Capacity")) + (v > 0 ? " a " + v + " MT/s" : "") + (marca.Length > 0 ? ", " + marca : ""));
            }
            grupos.Add(g);

            g = new Grupo("Placa gráfica");
            foreach (var o in Consultar("SELECT Name, DriverVersion FROM Win32_VideoController"))
            {
                g.Juntar("Modelo", T(o, "Name"));
                g.Juntar("Controlador", T(o, "DriverVersion"));
            }
            grupos.Add(g);

            g = new Grupo("Discos");
            foreach (var o in Consultar("SELECT FriendlyName, MediaType, HealthStatus, Size, BusType FROM MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage"))
                g.Juntar(T(o, "FriendlyName"), Formato.Tamanho(N(o, "Size")) + ", " + TipoDisco(N(o, "MediaType"), N(o, "BusType"))
                    + ", " + Saude(o["HealthStatus"] == null ? 5 : N(o, "HealthStatus")));
            grupos.Add(g);

            g = new Grupo("Bateria");
            foreach (var o in Consultar("SELECT EstimatedChargeRemaining FROM Win32_Battery"))
                g.Juntar("Carga", T(o, "EstimatedChargeRemaining") + "%");
            grupos.Add(g);

            return grupos.Where(x => x.Linhas.Count > 0).ToList();
        }

        /// <returns>O pior estado entre os discos: 0 saudável ou desconhecido, 1 com avisos, 2 com falhas.</returns>
        public static int SaudeDiscos()
        {
            return Consultar("SELECT HealthStatus FROM MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage")
                .Select(o => (int)N(o, "HealthStatus")).Where(s => s <= 2).DefaultIfEmpty(0).Max();
        }

        /// <returns>Velocidade atual do módulo mais lento e velocidade que todos anunciam (0 se não se souber).</returns>
        public static int[] VelocidadeMemoria()
        {
            var m = Consultar("SELECT ConfiguredClockSpeed, PartNumber FROM Win32_PhysicalMemory");
            if (m.Count == 0) return new[] { 0, 0 };
            return new[] { (int)m.Min(o => N(o, "ConfiguredClockSpeed")), m.Min(o => Conselheiro.VelocidadeNominal(T(o, "PartNumber"))) };
        }

        /// <summary>Remove textos de fábrica que não dizem nada, como "To Be Filled By O.E.M.".</summary>
        static string Util(string s)
        {
            foreach (string lixo in new[] { "To Be Filled By O.E.M.", "System manufacturer", "System Product Name", "Default string", "Unknown" })
            {
                int i;
                while ((i = s.IndexOf(lixo, StringComparison.OrdinalIgnoreCase)) >= 0) s = s.Remove(i, lixo.Length);
            }
            return s.Trim();
        }

        static string TipoDisco(long tipo, long ligacao)
        {
            string t = tipo == 4 ? "SSD" : tipo == 3 ? "disco rígido" : "tipo desconhecido";
            return ligacao == 17 ? t + " NVMe" : ligacao == 11 ? t + " SATA" : ligacao == 7 ? t + " USB" : t;
        }

        static string Saude(long s)
        {
            return s == 0 ? "saudável"
                : s == 1 ? "com avisos: faça uma cópia de segurança"
                : s == 2 ? "com falhas: faça já uma cópia de segurança"
                : "estado desconhecido";
        }

        /// <summary>Não inclui o nome do PC, do utilizador nem números de série.</summary>
        public static string Resumo(List<Grupo> grupos)
        {
            var s = new StringBuilder();
            foreach (var g in grupos)
            {
                s.AppendLine(g.Titulo);
                foreach (var l in g.Linhas) s.AppendLine("  " + l.Rotulo + ": " + l.Valor);
                s.AppendLine();
            }
            return s.ToString().TrimEnd();
        }
    }
}
