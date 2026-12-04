using System.Text;
using api.Contratacoes;
using Models.Contratacoes;
using service.Contratacoes;
using Xunit;

namespace test.contratacoes;

/// <summary>
/// CSV com a análise técnica (pedido de 2026-12-03): as colunas "Encaminhamento à área técnica
/// em", "Área técnica (SUBSIS ou SUBINFRA)" e "Retorno da área técnica em" no fim do CSV, no
/// export e na importação, como bloco opcional (ausente preserva, presente e vazio limpa,
/// inválido rejeita nomeando a coluna), com as regras do ValidarProcesso e o resumo do retorno
/// preservado (ou anulado quando a data do retorno é limpa).
/// </summary>
public class CtrCsvAnaliseTecnicaTest : CtrTestBase
{
    private const string Numero = "04044-00000301/2026-11";
    private const string NumeroHistorico = "00480-00000302/2026-12";
    private const int ColunaEncaminhamento = 36;
    private const int ColunaArea = 37;
    private const int ColunaRetorno = 38;

    private readonly CtrProcessoService _processos;

    public CtrCsvAnaliseTecnicaTest()
    {
        _processos = NovoProcessoService();
    }

    private static string Data(DateOnly data) => data.ToString("dd/MM/yyyy");

    /// <summary>Arquivo com as primeiras <paramref name="colunas"/> colunas do export e uma linha.</summary>
    private static byte[] Arquivo(int colunas, string numero, Dictionary<int, string>? celulas = null)
    {
        var linha = new string[colunas];
        Array.Fill(linha, string.Empty);
        linha[0] = numero;
        linha[1] = "Economia";
        linha[2] = "SEEC";
        linha[4] = "Switches";
        linha[5] = CtrDominios.CategoriaObjeto.InfraestruturaRede;
        linha[6] = Data(DiasAtras(40));
        linha[12] = "Não";
        if (colunas > 18) linha[18] = CtrDominios.Origem.OrgaoComunicante;
        foreach (var (coluna, valor) in celulas ?? new Dictionary<int, string>()) linha[coluna] = valor;
        return BytesUtf8ComBom(string.Join(";", CtrCsv.Cabecalho[..colunas]) + "\r\n" + string.Join(";", linha) + "\r\n");
    }

    private static Dictionary<int, string> Analise(string encaminhamento, string area, string retorno) => new()
    {
        [ColunaEncaminhamento] = encaminhamento,
        [ColunaArea] = area,
        [ColunaRetorno] = retorno
    };

    private CtrProcesso SemearComAnalise() => SemearProcesso(Numero, p =>
    {
        p.ChegadaSgdi = DiasAtras(40);
        p.AnaliseTecnicaEncaminhadaEm = DiasAtras(20);
        p.AnaliseTecnicaArea = CtrDominios.AreaTecnica.Subinfra;
        p.AnaliseTecnicaRetornoEm = DiasAtras(10);
        p.AnaliseTecnicaRetornoResumo = "A SUBINFRA aprovou a solução de rede.";
    });

    private static string[] Celulas(byte[] bytes, int linha) =>
        Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3)
            .Split("\r\n", StringSplitOptions.RemoveEmptyEntries)[linha].Split(';');

    // ══ Cabeçalho e export ═══════════════════════════════════════════════════

    [Fact]
    public void Cabecalho_TemAsTresColunasDaAnaliseTecnicaNoFim()
    {
        Assert.Equal(39, CtrCsv.Cabecalho.Length);
        Assert.Equal(new[]
        {
            "Encaminhamento à área técnica em", "Área técnica (SUBSIS ou SUBINFRA)", "Retorno da área técnica em"
        }, CtrCsv.Cabecalho[36..]);
        Assert.True(CtrCsvColunasOpcionais.Todas.AnaliseTecnica);
    }

    [Theory]
    [InlineData(36, false)]
    [InlineData(37, false)]
    [InlineData(38, false)]
    [InlineData(39, true)]
    public void Bloco_SoComAsTresColunasNoCabecalho(int colunas, bool presente)
    {
        var linha = Assert.Single(CtrCsv.Ler(Arquivo(colunas, Numero)));

        Assert.Null(linha.Erro);
        Assert.Equal(presente, linha.ColunasOpcionais.AnaliseTecnica);
    }

    [Fact]
    public async Task Export_EscreveAsDatasEAArea_SemOResumo()
    {
        SemearComAnalise();

        var bytes = await _processos.ExportarCsvAsync(new CtrProcessoFiltro());

        var celulas = Celulas(bytes, 1);
        Assert.Equal(39, celulas.Length);
        Assert.Equal(new[] { Data(DiasAtras(20)), CtrDominios.AreaTecnica.Subinfra, Data(DiasAtras(10)) }, celulas[36..]);
        Assert.DoesNotContain(celulas, c => c.Contains("aprovou"));
    }

    // ══ Round-trip ═══════════════════════════════════════════════════════════

    [Fact]
    public async Task RoundTrip_ReimportarOExport_NaoPerdeNadaEPreservaOResumo()
    {
        var ctx = await ContextoAnalistaAsync();
        SemearComAnalise();
        var bytes = await _processos.ExportarCsvAsync(new CtrProcessoFiltro());

        var previa = await NovoImportacaoService().PreviaAsync(bytes);
        var linha = Assert.Single(previa.Linhas);
        Assert.Equal(CtrImportacaoAcao.Atualizar, linha.Acao);
        Assert.Null(linha.Motivo);

        await NovoImportacaoService().ImportarAsync(bytes, ctx);

        var gravado = Context.CtrProcessos.Single(p => p.Ativo);
        Assert.Equal(DiasAtras(20), gravado.AnaliseTecnicaEncaminhadaEm);
        Assert.Equal(CtrDominios.AreaTecnica.Subinfra, gravado.AnaliseTecnicaArea);
        Assert.Equal(DiasAtras(10), gravado.AnaliseTecnicaRetornoEm);
        Assert.Equal("A SUBINFRA aprovou a solução de rede.", gravado.AnaliseTecnicaRetornoResumo);

        // E o export de novo sai igual
        Assert.Equal(Celulas(bytes, 1), Celulas(await _processos.ExportarCsvAsync(new CtrProcessoFiltro()), 1));
    }

    [Fact]
    public async Task RoundTrip_ProcessoRecriadoPelaImportacao_VoltaComAsTresColunas()
    {
        var ctx = await ContextoAnalistaAsync();
        var processo = SemearComAnalise();
        var bytes = await _processos.ExportarCsvAsync(new CtrProcessoFiltro());

        await _processos.ExcluirAsync(processo.Id, ctx);
        var relatorio = await NovoImportacaoService().ImportarAsync(bytes, ctx);

        Assert.Equal(1, relatorio.Criados);
        var novo = Context.CtrProcessos.Single(p => p.Ativo);
        Assert.Equal(DiasAtras(20), novo.AnaliseTecnicaEncaminhadaEm);
        Assert.Equal(CtrDominios.AreaTecnica.Subinfra, novo.AnaliseTecnicaArea);
        Assert.Equal(DiasAtras(10), novo.AnaliseTecnicaRetornoEm);
        // O resumo não vai no CSV: o processo novo nasce sem ele
        Assert.Null(novo.AnaliseTecnicaRetornoResumo);
    }

    // ══ Ausente, vazia, inválida ═════════════════════════════════════════════

    [Fact]
    public async Task ColunasAusentes_PreservamAAnaliseTecnicaEOResumo()
    {
        var ctx = await ContextoAnalistaAsync();
        SemearComAnalise();

        // O export de antes (36 colunas) não conhece a análise técnica
        await NovoImportacaoService().ImportarAsync(Arquivo(36, Numero), ctx);

        var gravado = Context.CtrProcessos.Single();
        Assert.Equal(DiasAtras(20), gravado.AnaliseTecnicaEncaminhadaEm);
        Assert.Equal(CtrDominios.AreaTecnica.Subinfra, gravado.AnaliseTecnicaArea);
        Assert.Equal(DiasAtras(10), gravado.AnaliseTecnicaRetornoEm);
        Assert.Equal("A SUBINFRA aprovou a solução de rede.", gravado.AnaliseTecnicaRetornoResumo);
    }

    [Fact]
    public async Task ColunasPresentesEVazias_LimpamTudo_InclusiveOResumo()
    {
        var ctx = await ContextoAnalistaAsync();
        SemearComAnalise();

        await NovoImportacaoService().ImportarAsync(Arquivo(39, Numero), ctx);

        var gravado = Context.CtrProcessos.Single();
        Assert.Null(gravado.AnaliseTecnicaEncaminhadaEm);
        Assert.Null(gravado.AnaliseTecnicaArea);
        Assert.Null(gravado.AnaliseTecnicaRetornoEm);
        Assert.Null(gravado.AnaliseTecnicaRetornoResumo);
    }

    [Fact]
    public async Task RetornoLimpo_AnulaOResumo_EMantemOEncaminhamento()
    {
        var ctx = await ContextoAnalistaAsync();
        SemearComAnalise();

        await NovoImportacaoService().ImportarAsync(
            Arquivo(39, Numero, Analise(Data(DiasAtras(20)), "subinfra", "")), ctx);

        var gravado = Context.CtrProcessos.Single();
        Assert.Equal(DiasAtras(20), gravado.AnaliseTecnicaEncaminhadaEm);
        // A área entra na grafia do domínio
        Assert.Equal(CtrDominios.AreaTecnica.Subinfra, gravado.AnaliseTecnicaArea);
        Assert.Null(gravado.AnaliseTecnicaRetornoEm);
        Assert.Null(gravado.AnaliseTecnicaRetornoResumo);
        Assert.Equal(CtrDominios.Situacao.AguardandoAnaliseTecnica, CtrProcessoService.CalcularSituacao(gravado));
    }

    [Fact]
    public async Task RetornoNovo_PreservaOResumoGravado_ENovoProcessoEntraComOsTres()
    {
        var ctx = await ContextoAnalistaAsync();
        SemearComAnalise();

        await NovoImportacaoService().ImportarAsync(
            Arquivo(39, Numero, Analise(Data(DiasAtras(20)), CtrDominios.AreaTecnica.Subinfra, Data(DiasAtras(5)))), ctx);

        var gravado = Context.CtrProcessos.Single();
        Assert.Equal(DiasAtras(5), gravado.AnaliseTecnicaRetornoEm);
        Assert.Equal("A SUBINFRA aprovou a solução de rede.", gravado.AnaliseTecnicaRetornoResumo);

        const string outro = "04044-00000303/2026-13";
        await NovoImportacaoService().ImportarAsync(
            Arquivo(39, outro, Analise(Data(DiasAtras(15)), "SUBSIS", "")), ctx);
        var novo = Context.CtrProcessos.Single(p => p.NumeroProcesso == outro);
        Assert.Equal(DiasAtras(15), novo.AnaliseTecnicaEncaminhadaEm);
        Assert.Equal(CtrDominios.AreaTecnica.Subsis, novo.AnaliseTecnicaArea);
        Assert.Null(novo.AnaliseTecnicaRetornoEm);
    }

    [Theory]
    [InlineData(ColunaEncaminhamento, "31/02/2026", "data inválida em Encaminhamento à área técnica em")]
    [InlineData(ColunaEncaminhamento, "-", "data inválida em Encaminhamento à área técnica em")]
    [InlineData(ColunaArea, "SUBXYZ", "valor inválido em Área técnica (SUBSIS ou SUBINFRA)")]
    [InlineData(ColunaRetorno, "ontem", "data inválida em Retorno da área técnica em")]
    [InlineData(ColunaRetorno, "-", "data inválida em Retorno da área técnica em")]
    public void ValorInvalido_RejeitaALinhaNomeandoAColuna(int coluna, string valor, string motivo)
    {
        var celulas = Analise(Data(DiasAtras(20)), "SUBSIS", Data(DiasAtras(10)));
        celulas[coluna] = valor;

        var linha = Assert.Single(CtrCsv.Ler(Arquivo(39, Numero, celulas)));

        Assert.Null(linha.Dados);
        Assert.StartsWith(motivo, linha.Erro);
    }

    // ══ As regras da análise técnica do ValidarProcesso ═══════════════════════

    [Theory]
    [InlineData(20, "", "", "Informe a área técnica")]
    [InlineData(null, "", 10, "Informe a data do encaminhamento para análise técnica")]
    [InlineData(10, "SUBSIS", 20, "não pode ser anterior à data do encaminhamento")]
    [InlineData(-3, "SUBSIS", null, "não pode ser futura")]
    public async Task RegrasDaValidacao_RejeitamALinhaNaPrevia(int? encaminhamentoDiasAtras, string area,
        object? retornoDiasAtras, string mensagem)
    {
        SemearComAnalise();
        var retorno = retornoDiasAtras is int dias ? Data(DiasAtras(dias)) : string.Empty;
        var encaminhamento = encaminhamentoDiasAtras is int e ? Data(DiasAtras(e)) : string.Empty;

        var previa = await NovoImportacaoService().PreviaAsync(Arquivo(39, Numero, Analise(encaminhamento, area, retorno)));

        var linha = Assert.Single(previa.Linhas);
        Assert.Equal(CtrImportacaoAcao.Rejeitar, linha.Acao);
        Assert.Contains(mensagem, linha.Motivo);
    }

    [Fact]
    public async Task AreaSemEncaminhamento_EhAnulada_ComoNaTela()
    {
        var ctx = await ContextoAnalistaAsync();
        SemearComAnalise();

        await NovoImportacaoService().ImportarAsync(Arquivo(39, Numero, Analise("", "SUBSIS", "")), ctx);

        var gravado = Context.CtrProcessos.Single();
        Assert.Null(gravado.AnaliseTecnicaEncaminhadaEm);
        Assert.Null(gravado.AnaliseTecnicaArea);
    }

    [Fact]
    public async Task RegistroHistorico_ComAnaliseTecnica_EhRecusado()
    {
        var celulas = Analise(Data(DiasAtras(20)), "SUBSIS", "");
        celulas[16] = Data(DiasAtras(5));          // assinatura
        celulas[18] = CtrDominios.Origem.AnteriorAoRegime;
        celulas[17] = string.Empty;                 // sem criticidade
        celulas[34] = "Contrato 9/2026";            // nº do contrato

        var previa = await NovoImportacaoService().PreviaAsync(Arquivo(39, NumeroHistorico, celulas));

        var linha = Assert.Single(previa.Linhas);
        Assert.Equal(CtrImportacaoAcao.Rejeitar, linha.Acao);
        Assert.Contains("análise técnica", linha.Motivo);
    }
}
