using service.Decisoes;

namespace test.decisoes;

/// <summary>
/// Barreira de sigilo, calibrada contra os 40 PDFs do acervo (nenhum publicado retido): as
/// expressões que retêm e trechos reais que citam sigilo em contexto legal e passam.
/// </summary>
public class DecBarreiraSigiloTest
{
    [Theory]
    [InlineData("Documento com chancela de sigilo aposta pelo Tribunal.")]
    [InlineData("Decisão tomada em Sessão\nReservada do Plenário.")]
    [InlineData("Decisão tomada em sessão extraordinária reservada.")]
    [InlineData("Segue o anexo sujeito a sigilo, com a planilha de custos.")]
    [InlineData("Valor Estimado: Sigiloso")]
    [InlineData("O valor estimado sigiloso da contratação não foi divulgado.")]
    [InlineData("Orçamento estimado: (sigiloso)")]
    [InlineData("Este é um documento sigiloso e não deve circular.")]
    [InlineData("Nível de acesso: Restrito")]
    [InlineData("Cabeçalho\n   SIGILOSO   \nCorpo do texto")]
    [InlineData("Contém informação classificada no grau reservado.")]
    [InlineData("Os autos tramitam em sigilo por determinação do relator.")]
    [InlineData("Trata-se de processo de acesso restrito.")]
    [InlineData("RESTRITO (não publicar)")]
    [InlineData("O feito corre em segredo de justiça.")]
    [InlineData("Peça de caráter sigiloso.")]
    // Normalização (revisão): hifenização no fim de linha, NBSP e outros espaços Unicode,
    // hífen opcional, espaço de largura zero, palavras coladas pela extração, ligaduras
    [InlineData("Documento com chancela de si-\ngilo aposta.")]
    [InlineData("Este docu-\n  mento sigi- \r\n loso não circula.")]
    [InlineData("Documento com chancela de sigilo.")]
    [InlineData("Documento com chancela de sigilo.")]
    [InlineData("Documento com chan­cela de si­gilo.")]
    [InlineData("Documento com chancela de​ sigilo.")]
    [InlineData("Documento com chanceladesigilo aposta.")]
    [InlineData("Sessãoreservada do Plenário.")]
    [InlineData("Valor estimado:sigiloso")]
    [InlineData("Contém informação classiﬁcada no grau reservado.")]
    // Carimbos dos graus da LAI, sozinhos na linha e em caixa alta
    [InlineData("Cabeçalho\n  RESERVADO  \nCorpo do texto")]
    [InlineData("SECRETO\nTribunal de Contas")]
    [InlineData("Rodapé\nDOCUMENTO ULTRASSECRETO")]
    [InlineData("Contém informações sigilosas do fornecedor.")]
    [InlineData("A informação sigilosa foi juntada.")]
    public void Retem(string texto)
    {
        var achado = DecBarreiraSigilo.Verificar(texto);
        Assert.NotNull(achado);
        Assert.False(string.IsNullOrWhiteSpace(achado!.Motivo));
        Assert.False(string.IsNullOrWhiteSpace(achado.Trecho));
        Assert.True(achado.Trecho.Length <= 1000);
    }

    [Theory]
    // Trechos do acervo publicado, em contexto legal
    [InlineData("ANEXO III - Termo de Confidencialidade e Sigilo, a ser assinado pela contratada.")]
    [InlineData("Nos termos do art. 24 da Lei nº 14.133/2021, o orçamento estimado da contratação poderá ter caráter sigiloso, desde que justificado.")]
    [InlineData("A contratada deverá guardar sigilo sobre os dados a que tiver acesso.")]
    [InlineData("o sigilo não prevalecerá para os órgãos de controle interno e externo.")]
    [InlineData("O lance será sigiloso até o encerramento deste prazo.")]
    [InlineData("O órgão deverá mantê-lo sob sigilo até a adjudicação.")]
    [InlineData("Cota reservada para microempresas e empresas de pequeno porte.")]
    [InlineData("Capacidade reservada em nuvem para o ambiente de homologação.")]
    [InlineData("Secretaria das Sessões, 16/09/2026.")]
    [InlineData("Decisão nº 3060/2026, Sessão Ordinária nº 5480.")]
    [InlineData("")]
    // Os graus da LAI em frase comum ou fora da caixa alta não são carimbo
    [InlineData("Fica reservado o direito de a Administração revogar o certame.")]
    [InlineData("O voto é secreto nos termos do regimento.")]
    [InlineData("Capacidade\nReservada\nem nuvem")]
    [InlineData("Item\nreservado\nME/EPP")]
    [InlineData("RESERVADO PARA ME/EPP")]
    [InlineData("Termo de Confidencialidade e Sigilo assinado.")]
    public void NaoRetem(string texto)
    {
        Assert.Null(DecBarreiraSigilo.Verificar(texto));
    }

    [Fact]
    public void Trecho_TemUmaLinhaSo()
    {
        var achado = DecBarreiraSigilo.Verificar("Linha 1\nLinha 2 com chancela de sigilo\nLinha 3");
        Assert.NotNull(achado);
        Assert.DoesNotContain('\n', achado!.Trecho);
        Assert.Contains("chancela de sigilo", achado.Trecho);
    }

    [Fact]
    public void Normalizar_PorCodePoint_LetraMatematicaViraX_ESubstitutoSoltoNaoLanca()
    {
        // U+1D465 (x matemático itálico) é um par substituto: vira "x" pela decomposição
        var n = DecBarreiraSigilo.Normalizar("a\U0001D465b");
        Assert.Equal("axb", n.Minusculo);
        Assert.Equal(new[] { 0, 1, 3 }, n.Origem);

        // Substituto solto (texto quebrado do PDF): não lança
        var solto = DecBarreiraSigilo.Normalizar("ab\uD800cd\uDC00e");
        Assert.Equal(solto.Caixa.Length, solto.Minusculo.Length);
        Assert.Equal(solto.Caixa.Length, solto.Origem.Length);
        Assert.Null(DecBarreiraSigilo.Verificar("texto \uD800 solto"));
        Assert.NotNull(DecBarreiraSigilo.Verificar("\uDC00 chancela de sigilo \U0001D465"));
        Assert.NotNull(DecBarreiraSigilo.Verificar("chancela de sigilo\U0001D465"));
    }

    [Fact]
    public void Trecho_MostraOOriginal_ComOsCaracteresQueANormalizacaoTirou()
    {
        var achado = DecBarreiraSigilo.Verificar("Documento com chan­cela de si-\ngilo aposta.");
        Assert.NotNull(achado);
        Assert.Contains("chan­cela de si- gilo", achado!.Trecho);
    }

    [Theory]
    [InlineData("Parecer_sigiloso.pdf")]
    [InlineData("documento-sigiloso.v2.pdf")]
    [InlineData("Anexo.CONFIDENCIAL.pdf")]
    [InlineData("Decisao_chancela_de_sigilo.pdf")]
    [InlineData("RESERVADO.pdf")]
    [InlineData("Informacoes_sigilosas_do_contrato.pdf")]
    public void Nome_Retem(string nome)
    {
        Assert.NotNull(DecBarreiraSigilo.VerificarNome(nome));
    }

    [Theory]
    // Nomes do acervo publicado
    [InlineData("Decisao_3392_2026.pdf")]
    [InlineData("Parecer_Referencial_nº_66_2024___PGDF_PGCONS (1).pdf")]
    [InlineData("6975_2026CLicita_o_ao_DETRAN.Irregularidades.Suspens_ao.Representa_o_ao.Dilig_oncia.Proced_onciadarepresenta_o_ao.Manuten_o_aodasuspens_ao.pdf")]
    [InlineData("49DespachoSingularPC8842_26.PMDF.Preg_aoeletr_nico.Arquivamento.pdf")]
    [InlineData("Termo_de_Confidencialidade_e_Sigilo.pdf")]
    [InlineData("Cota_reservada_ME.pdf")]
    [InlineData("")]
    public void Nome_NaoRetem(string nome)
    {
        Assert.Null(DecBarreiraSigilo.VerificarNome(nome));
    }
}
