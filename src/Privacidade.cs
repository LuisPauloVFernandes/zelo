using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;

namespace Zelo
{
    public class ValorRegisto
    {
        public string Chave;
        public string Nome;
        public int Protegido;
        public ValorRegisto(string chave, string nome, int protegido) { Chave = chave; Nome = nome; Protegido = protegido; }
    }

    public class OpcaoPrivacidade : Observavel
    {
        public string Nome { get; set; }
        public string Descricao { get; set; }
        public List<ValorRegisto> Valores;
        bool ativa;
        /// <summary>true quando a proteção está aplicada.</summary>
        public bool Ativa { get { return ativa; } set { ativa = value; Avisar("Ativa"); Avisar("EstadoTexto"); } }
        public string EstadoTexto { get { return ativa ? "Protegido" : "Permitido"; } }
    }

    /// <summary>
    /// Opções da conta atual (HKCU), sem administrador. Guarda o valor original antes de mudar, para o repor tal como estava.
    /// </summary>
    public class GestorPrivacidade
    {
        const string V = @"Software\Microsoft\Windows\CurrentVersion\";
        const string Conteudo = V + "ContentDeliveryManager";
        const string Avancado = V + @"Explorer\Advanced";
        const string Originais = @"Software\Zelo\Originais";
        const string Ausente = "ausente";

        readonly RegistryKey raiz;
        public List<OpcaoPrivacidade> Opcoes { get; private set; }

        public GestorPrivacidade(RegistryKey raiz)
        {
            this.raiz = raiz;
            Opcoes = new List<OpcaoPrivacidade>
            {
                Nova("ID de publicidade", "Impede as aplicações de usarem um identificador seu para mostrar anúncios.",
                    new ValorRegisto(V + "AdvertisingInfo", "Enabled", 0)),
                Nova("Experiências personalizadas", "A Microsoft deixa de usar os dados de diagnóstico para sugestões e anúncios.",
                    new ValorRegisto(V + "Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0)),
                Nova("Reconhecimento de voz online", "A sua voz deixa de ser enviada para a Microsoft. O ditado por voz pode deixar de funcionar.",
                    new ValorRegisto(@"Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted", 0)),
                Nova("Lista de idiomas para sites", "Os sites deixam de poder consultar os idiomas que tem no Windows.",
                    new ValorRegisto(@"Control Panel\International\User Profile", "HttpAcceptLanguageOptOut", 1)),
                Nova("Registo das aplicações que abre", "O Windows deixa de registar o que abre. O menu Iniciar perde a lista das mais usadas.",
                    new ValorRegisto(Avancado, "Start_TrackProgs", 0)),
                Nova("Sugestões no menu Iniciar", "Retira dicas e promoções de aplicações do menu Iniciar.",
                    new ValorRegisto(Avancado, "Start_IrisRecommendations", 0), new ValorRegisto(Conteudo, "SubscribedContent-338388Enabled", 0)),
                Nova("Sugestões nas Definições e notificações", "Retira conteúdo sugerido, dicas e truques.",
                    new ValorRegisto(Conteudo, "SubscribedContent-338389Enabled", 0), new ValorRegisto(Conteudo, "SubscribedContent-338393Enabled", 0),
                    new ValorRegisto(Conteudo, "SubscribedContent-353694Enabled", 0), new ValorRegisto(Conteudo, "SubscribedContent-353696Enabled", 0)),
                Nova("Instalação de aplicações sugeridas", "Impede o Windows de instalar sozinho aplicações promovidas.",
                    new ValorRegisto(Conteudo, "SilentInstalledAppsEnabled", 0)),
                Nova("Promoções no Explorador de Ficheiros", "Retira avisos do OneDrive e de outros serviços de sincronização.",
                    new ValorRegisto(Avancado, "ShowSyncProviderNotifications", 0)),
                Nova("Destaques na pesquisa", "Retira imagens e conteúdo da internet da caixa de pesquisa.",
                    new ValorRegisto(V + "SearchSettings", "IsDynamicSearchBoxEnabled", 0))
            };
            Ler();
        }

        static OpcaoPrivacidade Nova(string nome, string descricao, params ValorRegisto[] valores)
        {
            return new OpcaoPrivacidade { Nome = nome, Descricao = descricao, Valores = valores.ToList() };
        }

        public void Ler() { foreach (var o in Opcoes) o.Ativa = o.Valores.All(v => Protegido(v)); }

        bool Protegido(ValorRegisto v)
        {
            using (var k = raiz.OpenSubKey(v.Chave))
            {
                object o = k == null ? null : k.GetValue(v.Nome);
                return o is int && (int)o == v.Protegido;
            }
        }

        public void Definir(OpcaoPrivacidade o, bool proteger)
        {
            try { foreach (var v in o.Valores) if (proteger) Proteger(v); else Repor(v); }
            finally { o.Ativa = o.Valores.All(v => Protegido(v)); }
        }

        void Proteger(ValorRegisto v)
        {
            if (Protegido(v)) return;
            using (var k = raiz.CreateSubKey(v.Chave))
            using (var orig = raiz.CreateSubKey(Originais))
            {
                object atual = k.GetValue(v.Nome);
                if (atual != null && !(atual is int)) throw new InvalidOperationException("Esta opção tem um valor inesperado no registo e não foi alterada.");
                orig.SetValue(v.Chave + "|" + v.Nome, atual == null ? Ausente : atual.ToString());
                k.SetValue(v.Nome, v.Protegido, RegistryValueKind.DWord);
            }
        }

        void Repor(ValorRegisto v)
        {
            using (var k = raiz.CreateSubKey(v.Chave))
            using (var orig = raiz.CreateSubKey(Originais))
            {
                string id = v.Chave + "|" + v.Nome, o = orig.GetValue(id) as string;
                int n;
                if (o == Ausente) k.DeleteValue(v.Nome, false);
                else if (int.TryParse(o, out n)) k.SetValue(v.Nome, n, RegistryValueKind.DWord);
                else k.SetValue(v.Nome, 1 - v.Protegido, RegistryValueKind.DWord); // já estava protegido antes do Zelo
                orig.DeleteValue(id, false);
            }
        }
    }
}
