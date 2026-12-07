namespace Models.Decisoes;

/// <summary>
/// Domínios fechados do módulo Decisões e orientações de TIC (tabelas dec_). Os CHECKs do
/// banco são gerados destas listas (DecModelConfiguration).
/// </summary>
public static class DecDominios
{
    /// <summary>Situação do documento (o ciclo do item 5.2 do desenho).</summary>
    public static class Situacao
    {
        // Enviado, esperando o serviço de fundo
        public const string Recebido = "recebido";
        // O serviço de fundo está extraindo o texto ou esperando a IA
        public const string Lendo = "lendo";
        // Pronto para a pessoa conferir (com ou sem a sugestão da IA)
        public const string AguardandoConferencia = "aguardando_conferencia";
        // A barreira de sigilo achou um termo: não foi à IA
        public const string RetidoSigilo = "retido_sigilo";
        // PDF sem texto (digitalizado): conferência à mão
        public const string SemTexto = "sem_texto";
        // A leitura não terminou depois das tentativas
        public const string Falhou = "falhou";
        // Na página pública
        public const string Publicado = "publicado";
        // Saiu da página pública
        public const string Despublicado = "despublicado";
        // Só da importação do índice antigo: o documento existe, o PDF ainda não chegou
        public const string AguardandoPdf = "aguardando_pdf";

        public static readonly string[] Todas =
        {
            Recebido, Lendo, AguardandoConferencia, RetidoSigilo, SemTexto, Falhou, Publicado, Despublicado, AguardandoPdf
        };

        /// <summary>Onde a pessoa pode salvar o formulário (e publicar).</summary>
        public static readonly string[] Editaveis = { AguardandoConferencia, SemTexto, Falhou, Publicado, Despublicado };
    }

    /// <summary>As cinco listas do vocabulário controlado.</summary>
    public static class Lista
    {
        public const string Tecnologias = "tecnologias";
        public const string Temas = "temas";
        public const string Tipos = "tipos";
        public const string Desfechos = "desfechos";
        public const string Emissores = "emissores";

        public static readonly string[] Todas = { Tecnologias, Temas, Tipos, Desfechos, Emissores };

        /// <summary>Listas que têm descrição (aparece nos cartões da página pública).</summary>
        public static bool TemDescricao(string lista) => lista is Tecnologias or Temas;
    }

    /// <summary>
    /// Tipos de documento que fundamentam a decisão e não vão para a página pública (ela lista
    /// só as decisões: decisão, despacho singular, parecer, resolução e o que o vocabulário
    /// acrescentar). Comparados pelo nome normalizado (sem acento, sem caixa).
    /// </summary>
    public static readonly string[] TiposFundamento = { "relatorio/voto", "informacao tecnica", "oficio" };

    /// <summary>Categoria do desfecho: dá a cor na página pública.</summary>
    public static class Categoria
    {
        public const string Suspensao = "suspensao";
        public const string Favoravel = "favoravel";
        public const string Providencia = "providencia";
        public const string Neutro = "neutro";

        public static readonly string[] Todas = { Suspensao, Favoravel, Providencia, Neutro };
    }
}
