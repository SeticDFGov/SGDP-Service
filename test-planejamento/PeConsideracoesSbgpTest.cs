using System.Text.Json.Nodes;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using api.Planejamento;
using Controllers.Planejamento;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.EntityFrameworkCore;
using Models.Planejamento;
using service;
using service.Planejamento;
using Xunit;

namespace test.planejamento;

/// <summary>
/// Considerações da SBGP (2026-12-03), no back-end: o "não se aplica" de seção e de campo no PDTIC
/// (decisão 1: campo a campo), que só aceita o item opcional e não travado (o campo, também não
/// principal nem calculado), não é exigido na situação do passo, no envio nem na régua do nível, vem
/// nas respostas (situação, trilha com o pdticId, registros, página do órgão), sai do documento e da
/// planilha completa, passa para a revisão e só vale com a versão 10 do modelo inicial; os
/// comentários que saíram (decisão 6); e o aviso da vigência acima de 4 anos no passo 1.1.
/// </summary>
public class PeConsideracoesSbgpTest : PePaineisTestBase
{
    private void Livre() => DefinirModoNiveis(PeDominios.ModoNiveis.Livre);

    private async Task<PePassoSituacaoResponse> MarcarAsync(long pdticId, string secao, string? campo = null, app.Models.User? user = null) =>
        await Pdtics.MarcarItemNaoSeAplicaAsync(pdticId, secao, campo, await ContextoDe(user ?? UserOrgaoSes));

    private async Task<PePassoSituacaoResponse> DesmarcarAsync(long pdticId, string secao, string? campo = null) =>
        await Pdtics.DesmarcarItemNaoSeAplicaAsync(pdticId, secao, campo, await Orgao());

    private async Task<ApiException> RecusaAsync(long pdticId, string secao, string? campo = null, app.Models.User? user = null) =>
        await Assert.ThrowsAnyAsync<ApiException>(() => MarcarAsync(pdticId, secao, campo, user));

    /// <summary>A versão do conteúdo semeado, à mão (9 = antes das considerações: o "não se aplica" de seção e de campo desligado).</summary>
    private void VersaoDoModelo(int versao)
    {
        var linha = Context.PeConfiguracoes.Single(c => c.Chave == PeConfiguracao.ChaveVersaoModelo);
        linha.Valor = versao.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Context.SaveChanges();
        Context.ChangeTracker.Clear();
    }

    private static List<string> Abas(byte[] xlsx)
    {
        using var documento = SpreadsheetDocument.Open(new MemoryStream(xlsx), false);
        return documento.WorkbookPart!.Workbook!.Sheets!.Elements<Sheet>().Select(s => s.Name!.Value!).ToList();
    }

    /// <summary>Um registro gravado direto no banco (o dado incompleto, que o motor recusaria).</summary>
    private void RegistroNoBanco(long pdticId, string secao, JsonObject dados)
    {
        Context.PeRegistros.Add(new PeRegistro
        {
            SecaoId = Secao(secao).Id, PdticId = pdticId, Ordem = 1, Dados = dados.ToJsonString(), CriadoEm = DateTime.UtcNow, CriadoPor = UserOrgaoSes.Email
        });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();
    }

    // ── O "não se aplica" de seção e de campo ─────────────────────────────────

    [Fact]
    public async Task Secao_OpcionalMarcada_NaoPedeNada_NaSituacaoNoEnvioENasRespostas()
    {
        Livre();
        var pdtic = await ProntoParaEnviarAsync();
        // O ato de designação (só no Avançado) aparece opcional no 1.1; um registro incompleto deixa o passo pendente
        RegistroNoBanco(pdtic.Id, "equipe_designacao", new JsonObject { ["ato_numero"] = "1/2026" });
        var antes = await PassoAsync(pdtic.Id, "preparacao.abrangencia");
        Assert.Equal(PeDominios.SituacaoPasso.Pendente, antes.Situacao);
        Assert.False((await Aprovacao.EnvioAsync(pdtic.Id, await Orgao())).PodeEnviar);

        var marcado = await MarcarAsync(pdtic.Id, "equipe_designacao");
        Assert.Equal(PeDominios.SituacaoPasso.Feito, marcado.Situacao);
        var item = Assert.Single(marcado.NaoSeAplicaItens);
        Assert.Equal(("equipe_designacao", (string?)null, UserOrgaoSes.Email, "Otávio da Saúde"),
            (item.SecaoChave, item.CampoChave, item.MarcadoPor, item.MarcadoPorNome));
        Assert.True((await Aprovacao.EnvioAsync(pdtic.Id, await Orgao())).PodeEnviar);
        // Marcar de novo não muda nada (uma linha só)
        await MarcarAsync(pdtic.Id, "equipe_designacao");
        Assert.Single(Context.PePdticNaoSeAplica.Where(n => n.PdticId == pdtic.Id));

        // As respostas dizem o que está marcado: a trilha com o pdticId, os registros e a página do órgão
        var trilha = await Modelo.TrilhaDoPdticAsync(pdtic.Id, await ContextoDe(UserConsultaSes), Permissoes);
        var secao = PassosDa(trilha).SelectMany(p => p.Secoes).Single(s => s.Chave == "equipe_designacao");
        Assert.Equal((true, true), (secao.NaoSeAplica, secao.AceitaNaoSeAplica));
        Assert.False(PassosDa(trilha).SelectMany(p => p.Secoes).Single(s => s.Chave == "abrangencia").NaoSeAplica);
        var registros = await Registros.ListarAsync(PeDono.DoPdtic(pdtic.Id), "equipe_designacao", await Orgao());
        Assert.Equal((true, true), (registros.Secao.NaoSeAplica, registros.Secao.AceitaNaoSeAplica));
        var resumo = await Paineis.ResumoAsync(OrgaoSes.Id, await Sgdi());
        Assert.Equal(("1.1", "equipe_designacao", "Ato de designação da equipe"),
            (Assert.Single(resumo.NaoSeAplicaItens).PassoNumero, resumo.NaoSeAplicaItens[0].SecaoChave, resumo.NaoSeAplicaItens[0].SecaoTitulo));

        // Desfazer volta a pedir (sem marca, não faz nada)
        var desfeito = await DesmarcarAsync(pdtic.Id, "equipe_designacao");
        Assert.Equal(PeDominios.SituacaoPasso.Pendente, desfeito.Situacao);
        Assert.Empty(desfeito.NaoSeAplicaItens);
        Assert.Empty((await DesmarcarAsync(pdtic.Id, "equipe_designacao")).NaoSeAplicaItens);
    }

    [Fact]
    public async Task Campo_OpcionalMarcado_ERecusas_DoObrigatorio_DoPrincipal_DoCalculado_EDoTravado()
    {
        Livre();
        var pdtic = await AbrirSesAsync();

        // O campo opcional no passo a passo livre (as unidades: opcional no Básico) aceita
        var marcado = await MarcarAsync(pdtic.Id, "abrangencia", "unidades");
        Assert.Equal(("abrangencia", "unidades"), (Assert.Single(marcado.NaoSeAplicaItens).SecaoChave, marcado.NaoSeAplicaItens[0].CampoChave));
        Assert.True(PassosDa(await Modelo.TrilhaDoPdticAsync(pdtic.Id, await Orgao(), Permissoes)).SelectMany(p => p.Secoes)
            .Single(s => s.Chave == "abrangencia").Campos.Single(c => c.Chave == "unidades").NaoSeAplica);

        // O obrigatório (o mínimo do decreto no nível base), o principal, o calculado e o travado não aceitam
        var obrigatorio = await RecusaAsync(pdtic.Id, "abrangencia", "vigencia_inicio");
        Assert.Equal(((int)ErrorCode.PeNaoSeAplicaRecusado, "Este campo é obrigatório e não pode ficar como \"não se aplica\"."),
            (obrigatorio.Error.Code, obrigatorio.Error.Message));
        Assert.StartsWith("O campo principal da seção", (await RecusaAsync(pdtic.Id, "checklist_organizacao", "consideracoes_organograma")).Error.Message);
        Assert.StartsWith("Este campo é calculado", (await RecusaAsync(pdtic.Id, "necessidades", "prioridade")).Error.Message);
        Assert.Contains("nove conteúdos mínimos", (await RecusaAsync(pdtic.Id, "acoes", "tema")).Error.Message);
        // A seção obrigatória e a travada também não
        Assert.Equal("Esta seção é obrigatória e não pode ficar como \"não se aplica\".", (await RecusaAsync(pdtic.Id, "abrangencia")).Error.Message);
        Assert.Contains("nove conteúdos mínimos", (await RecusaAsync(pdtic.Id, "necessidades")).Error.Message);
        // O campo e a seção que o órgão não vê: 404
        Assert.Equal(Codigo(ErrorCode.PeCampoIndisponivel), (await RecusaAsync(pdtic.Id, "abrangencia", "nao_existe")).Error.Code);
        DefinirModoNiveis(PeDominios.ModoNiveis.Definido);
        Assert.Equal(Codigo(ErrorCode.PeCampoIndisponivel), (await RecusaAsync(pdtic.Id, "necessidades", "gravidade")).Error.Code);
        Assert.Equal(Codigo(ErrorCode.PeSecaoIndisponivel), (await RecusaAsync(pdtic.Id, "swot_forcas")).Error.Code);
    }

    [Fact]
    public async Task QuemMarca_AEquipeComOPassoEditavel_EAVersao10()
    {
        Livre();
        var pdtic = await ProntoParaEnviarAsync();
        foreach (var user in new[] { UserConsultaSes, UserPeSgdi, UserPeAdmin, UserPeCgtic, UserOrgaoSeec })
            Assert.Equal(Codigo(ErrorCode.PeSemPermissao), (await RecusaAsync(pdtic.Id, "abrangencia", "unidades", user)).Error.Code);
        Assert.NotEmpty((await MarcarAsync(pdtic.Id, "abrangencia", "unidades", UserAdminGeral)).NaoSeAplicaItens);

        // Depois do envio, as etapas 1 a 3 não mudam
        await EnviarAsync(pdtic.Id);
        Assert.Equal(Codigo(ErrorCode.PePdticFechado), (await RecusaAsync(pdtic.Id, "equipe_elaboracao", "papel")).Error.Code);
        Assert.Equal(Codigo(ErrorCode.PePdticFechado), await ErroAsync(() => DesmarcarAsync(pdtic.Id, "abrangencia", "unidades")));

        // Antes da versão 10 (o intervalo do deploy): 409 e nenhuma marca lida
        VersaoDoModelo(9);
        Assert.Equal(Codigo(ErrorCode.PeModeloIndisponivel), (await RecusaAsync(pdtic.Id, "abrangencia", "unidades")).Error.Code);
        Assert.All((await SituacaoAsync(pdtic.Id)).Passos, p => Assert.Empty(p.NaoSeAplicaItens));
    }

    [Fact]
    public async Task Regua_OsItensMarcadosContamComoAtendidos()
    {
        Livre();
        var pdtic = await ProntoParaEnviarAsync();
        var necessidades = Passo("diagnostico.necessidades-tic").Id;
        var nivel = (await SituacaoAsync(pdtic.Id)).Nivel;
        Assert.Equal(("Básico", "Intermediário"), (nivel.AlcancadoNome, nivel.ProximoNome));
        Assert.Contains("Áreas demandantes", Assert.Single(nivel.Faltam, f => f.PassoId == necessidades).Motivo);

        // O que o Intermediário pede a mais no 2.3, marcado "não se aplica" (as seções e os campos): atende. Desde a
        // versão 11, as notas GUT são do passo da priorização (3.2) e a área demandante liga a seção do mesmo passo
        await MarcarAsync(pdtic.Id, "necessidades_informacao");
        await MarcarAsync(pdtic.Id, "areas_demandantes");
        await MarcarAsync(pdtic.Id, "riscos");
        foreach (var campo in new[] { "origem", "area_demandante" })
            await MarcarAsync(pdtic.Id, "necessidades", campo);
        var situacao = await SituacaoAsync(pdtic.Id);
        Assert.DoesNotContain(situacao.Nivel.Faltam, f => f.PassoId == necessidades);
        Assert.Equal(PeDominios.SituacaoPasso.Feito, situacao.Passos.Single(p => p.PassoId == necessidades).Situacao);
        Assert.Equal(5, situacao.Passos.Single(p => p.PassoId == necessidades).NaoSeAplicaItens.Count);
        // O mesmo nível na lista dos PDTICs (que confere as marcas na trilha de referência)
        var lista = (await Pdtics.ListarAsync(new PePdticConsulta { PageSize = 100 }, await Sgdi())).Items;
        Assert.Equal(situacao.Nivel.AlcancadoNome, lista.Single(i => i.Id == pdtic.Id).NivelAlcancadoNome);

        // Sem as marcas, volta a faltar
        await DesmarcarAsync(pdtic.Id, "necessidades_informacao");
        Assert.Contains((await SituacaoAsync(pdtic.Id)).Nivel.Faltam, f => f.PassoId == necessidades);
    }

    [Fact]
    public async Task Documento_ASecaoMarcadaSai_EOCampoMarcadoSaiDasColunas()
    {
        Livre();
        var pdtic = await ProntoParaEnviarAsync();
        await IncluirNoPdticAsync(pdtic.Id, "quadro_pessoal_tic", new { efetivos = 21, comissionados = 5, terceirizados = 19, temporarios = 2 });
        await IncluirNoPdticAsync(pdtic.Id, "equipe_elaboracao", new { nome = "Bruno Lima", papel = "membro", area = "Atenção Primária" });

        PeDocBlocoResponse? Bloco(PeDocumentoResponse doc, string capitulo, string secao) =>
            CapOuNulo(doc, capitulo)?.Blocos.FirstOrDefault(b => b.Tabela?.SecaoChave == secao);
        var antes = await DocumentoAsync(pdtic.Id);
        Assert.NotNull(Bloco(antes, "diagnostico_organizacao", "quadro_pessoal_tic"));
        Assert.Contains("papel", Bloco(antes, "folha_rosto", "equipe_elaboracao")!.Tabela!.Colunas.Select(c => c.Chave));

        await MarcarAsync(pdtic.Id, "quadro_pessoal_tic");
        await MarcarAsync(pdtic.Id, "equipe_elaboracao", "papel");
        var depois = await DocumentoAsync(pdtic.Id);
        Assert.Null(Bloco(depois, "diagnostico_organizacao", "quadro_pessoal_tic"));
        Assert.DoesNotContain("papel", Bloco(depois, "folha_rosto", "equipe_elaboracao")!.Tabela!.Colunas.Select(c => c.Chave));
        // A planilha completa também deixa a seção marcada de fora
        var abas = Abas((await Planilhas.PdticCompletaAsync(pdtic.Id, "xlsx", await Orgao())).Conteudo);
        Assert.DoesNotContain(Secao("quadro_pessoal_tic").Titulo, abas);
    }

    [Fact]
    public async Task Revisao_LevaAsMarcas()
    {
        Livre();
        var pdtic = await ProntoParaEnviarAsync();
        await MarcarAsync(pdtic.Id, "equipe_elaboracao", "papel");
        await EnviarAsync(pdtic.Id);
        await AprovarNoCgticAsync(pdtic.Id);
        await PublicarAsync(pdtic.Id);

        var revisao = await Aprovacao.RevisarAsync(pdtic.Id, new PeRevisaoDTO { Justificativa = "Mudou a estrutura." }, await Orgao());
        var copia = Assert.Single(Context.PePdticNaoSeAplica.AsNoTracking().Where(n => n.PdticId == revisao.Id));
        Assert.Equal(Campo("equipe_elaboracao", "papel").Id, copia.CampoId);
        Assert.Contains((await SituacaoAsync(revisao.Id)).Passos.SelectMany(p => p.NaoSeAplicaItens), i => i.CampoChave == "papel");
    }

    [Fact]
    public async Task Controller_AsRotasDoContrato()
    {
        Livre();
        var pdtic = await AbrirSesAsync();
        var rotas = typeof(PePdticController).GetMethods()
            .SelectMany(m => m.GetCustomAttributes(typeof(HttpMethodAttribute), false).Cast<HttpMethodAttribute>()
                .Select(a => $"{a.HttpMethods.Single()} {a.Template}"))
            .ToList();
        Assert.Contains("PUT pdtic/{id:long}/secoes/{secaoChave}/nao-se-aplica", rotas);
        Assert.Contains("DELETE pdtic/{id:long}/secoes/{secaoChave}/nao-se-aplica", rotas);
        Assert.Contains("PUT pdtic/{id:long}/secoes/{secaoChave}/campos/{campoChave}/nao-se-aplica", rotas);
        Assert.Contains("DELETE pdtic/{id:long}/secoes/{secaoChave}/campos/{campoChave}/nao-se-aplica", rotas);

        var (status, corpo) = Resultado(await ControladorPdtic(UserOrgaoSes).MarcarSecaoNaoSeAplica(pdtic.Id, "equipe_designacao"));
        Assert.Equal(200, status);
        Assert.Equal("equipe_designacao", Assert.Single(Assert.IsType<PePassoSituacaoResponse>(corpo).NaoSeAplicaItens).SecaoChave);
        (status, corpo) = Resultado(await ControladorPdtic(UserOrgaoSes).MarcarSecaoNaoSeAplica(pdtic.Id, "abrangencia"));
        Assert.Equal((409, Codigo(ErrorCode.PeNaoSeAplicaRecusado)), (status, CodigoDe(corpo)));
        (status, _) = Resultado(await ControladorModelo(UserConsultaSes).Trilha(null, pdtic.Id));
        Assert.Equal(200, status);
        (status, corpo) = Resultado(await ControladorModelo(UserOrgaoSeec).Trilha(null, pdtic.Id));
        Assert.Equal((403, Codigo(ErrorCode.PeSemPermissao)), (status, CodigoDe(corpo)));
    }

    // ── Os comentários saíram (decisão 6) ─────────────────────────────────────

    [Fact]
    public async Task Comentarios_SemRotas_EUmComentarioNoBancoNaoMudaASituacao()
    {
        var rotas = typeof(PePdticController).GetMethods()
            .SelectMany(m => m.GetCustomAttributes(typeof(HttpMethodAttribute), false).Cast<HttpMethodAttribute>())
            .Select(a => a.Template ?? string.Empty)
            .ToList();
        Assert.DoesNotContain(rotas, r => r.Contains("comentarios"));
        Assert.Null(typeof(PePassoSituacaoResponse).GetProperty("ComentariosAbertos"));
        Assert.Null(typeof(PeOrgaoResumoResponse).GetProperty("ComentariosAbertos"));
        Assert.Null(typeof(PePdticService).Assembly.GetType("service.Planejamento.PeComentarioService"));

        var pdtic = await ProntoParaEnviarAsync();
        var antes = await SituacaoAsync(pdtic.Id);
        // A tabela fica no banco, sem uso: um comentário aberto gravado nela não põe o passo em atenção
        Context.PeComentarios.Add(new PeComentario
        {
            PdticId = pdtic.Id, PassoId = Passo("diagnostico.ativos").Id, Texto = "Faltou o datacenter.", AutorEmail = UserPeSgdi.Email,
            AutorNome = "Sérgio", CriadoEm = DateTime.UtcNow
        });
        Context.SaveChanges();
        var depois = await SituacaoAsync(pdtic.Id);
        Assert.Equal(PeDominios.SituacaoPasso.Feito, depois.Passos.Single(p => p.Chave == "diagnostico.ativos").Situacao);
        Assert.Equal(antes.ProximoPasso, depois.ProximoPasso);
        Assert.True((await Aprovacao.EnvioAsync(pdtic.Id, await Orgao())).PodeEnviar);
    }

    // ── A vigência acima de 4 anos ────────────────────────────────────────────

    [Fact]
    public async Task Vigencia_AcimaDe4Anos_AvisaNoPasso11_SemBloquear()
    {
        var pdtic = await AbrirSesAsync();
        await PreencherAbrangenciaAsync(pdtic.Id, new { vigencia_inicio = "2026-01-01", vigencia_fim = "2030-01-02" });
        var passo = await PassoAsync(pdtic.Id, "preparacao.abrangencia");
        Assert.Equal("A vigência informada (01/01/2026 a 02/01/2030) passa de 4 anos. Confira as datas.", Assert.Single(passo.Avisos));
        Assert.Equal(PePdticService.AvisoVigencia(new DateOnly(2026, 1, 1), new DateOnly(2030, 1, 2)), passo.Avisos[0]);

        // Exatamente 4 anos (ou menos) não avisa; o aviso não bloqueia a gravação nem a situação
        var registro = (await Registros.ListarAsync(PeDono.DoPdtic(pdtic.Id), "abrangencia", await Orgao())).Registros.Single();
        await Registros.AtualizarAsync(PeDono.DoPdtic(pdtic.Id), "abrangencia", registro.Id,
            Salvar(new { tipo_abrangencia = "todo_com_vinculadas", vigencia_inicio = "2026-01-01", vigencia_fim = "2030-01-01", periodicidade_revisao = "anual" }),
            await Orgao());
        Assert.Empty((await PassoAsync(pdtic.Id, "preparacao.abrangencia")).Avisos);

        var pronto = await ProntoParaEnviarAsync2();
        Assert.True((await Aprovacao.EnvioAsync(pronto, await ContextoDe(UserOrgaoSeec))).PodeEnviar);
    }

    /// <summary>O PDTIC da SEEC pronto para enviar, com a vigência de 6 anos (o aviso não bloqueia o envio).</summary>
    private async Task<long> ProntoParaEnviarAsync2()
    {
        var id = (await AbrirSeecAsync()).Id;
        var seec = UserOrgaoSeec;
        await IncluirNoPdticAsync(id, "abrangencia", new
        {
            tipo_abrangencia = "todo_com_vinculadas", vigencia_inicio = "2026-01-01", vigencia_fim = "2031-12-31", periodicidade_revisao = "anual"
        }, user: seec);
        await IncluirNoPdticAsync(id, "nomes", new { comite = "SGTIC", equipe_elaboracao = "Equipe", autoridade_cargo = "Secretário", autoridade_nome = "Fulano", unidade_tic = "TIC" }, user: seec);
        await IncluirNoPdticAsync(id, "sgtic", new { forma = "subcomite", ato_tipo = "portaria", ato_numero = "12/2026", ato_data = "2026-01-10" }, user: seec);
        await IncluirNoPdticAsync(id, "sgtic_membros", new { nome = "Maria da Silva", papel = "presidente" }, user: seec);
        await IncluirNoPdticAsync(id, "equipe_elaboracao", new { nome = "Ana Souza" }, user: seec);
        await IncluirNoPdticAsync(id, "metodologia", new { descricao = "Oficinas com as áreas." }, user: seec);
        await IncluirNoPdticAsync(id, "alinhamento_petic", new { }, user: seec);
        await IncluirNoPdticAsync(id, "diagnostico_ambiente", new Dictionary<string, object> { ["diagnostico"] = Rico("A TIC atende todas as unidades.") }, user: seec);
        await IncluirNoPdticAsync(id, "ativos", new { nome = "Sistema", tipo = "sistema", situacao = "em_operacao" }, user: seec);
        var necessidade = await IncluirNoPdticAsync(id, "necessidades", new { descricao = "Trocar o sistema.", tipo = "servico", prioridade_simples = "alta" }, user: seec);
        await IncluirNoPdticAsync(id, "metas", new { descricao = "Implantar.", indicador = "Unidades", valor = "100%", prazo = "2027-12-31" },
            new { necessidades = new[] { necessidade.Id } }, user: seec);
        await IncluirNoPdticAsync(id, "acoes", new
        {
            descricao = "Contratar.", tema = new[] { "seguranca", "transformacao_digital", "governanca_dados" }, responsavel = "TIC",
            conclusao = "2027-06-30", situacao = "nao_iniciada"
        }, user: seec);
        await IncluirNoPdticAsync(id, "contratacoes", new { objeto = "Solução.", tipo = "solucao", valor_estimado = 1000m, ano_previsto = 2026, no_pca = true }, user: seec);
        await Documentos.GerarPdfAsync(id, await ContextoDe(seec));
        await IncluirNoPdticAsync(id, "aprovacao_sgtic", new { decisao = "aprovado", data = "2026-09-01", instancia = "sgtic" }, user: seec);
        Assert.Contains(PePdticService.AvisoVigencia(new DateOnly(2026, 1, 1), new DateOnly(2031, 12, 31)),
            (await SituacaoAsync(id, seec)).Passos.Single(p => p.Chave == "preparacao.abrangencia").Avisos);
        return id;
    }
}
