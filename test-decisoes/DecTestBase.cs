using System.Text;
using api.Decisoes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Models;
using Models.Decisoes;
using service.Decisoes;

namespace test.decisoes;

/// <summary>Opções trocáveis no meio do teste (o serviço lê CurrentValue a cada uso).</summary>
public sealed class OpcoesFixas : IOptionsMonitor<DecOpcoes>
{
    public DecOpcoes CurrentValue { get; set; } = new();
    public DecOpcoes Get(string? name) => CurrentValue;
    public IDisposable? OnChange(Action<DecOpcoes, string?> listener) => null;
}

/// <summary>Extração falsa: devolve o texto programado (ou lança).</summary>
public sealed class ExtratorFalso : IDecExtratorPdf
{
    public string Texto { get; set; } = string.Empty;
    public Exception? Erro { get; set; }
    public int Chamadas { get; private set; }

    // Segura a extração até o token da fila cancelar (o tempo limite)
    public bool Travar { get; set; }
    public (int MaxPaginas, long MaxCaracteres)? UltimosTetos { get; private set; }

    public string Extrair(byte[] pdf, int maxPaginas, long maxCaracteres, CancellationToken ct)
    {
        Chamadas++;
        UltimosTetos = (maxPaginas, maxCaracteres);
        if (Travar)
        {
            ct.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
            ct.ThrowIfCancellationRequested();
        }
        if (Erro != null) throw Erro;
        return Texto;
    }
}

/// <summary>IA falsa: devolve as respostas da fila, na ordem (exceção na fila = lança).</summary>
public sealed class IaFalsa : IDecIaCliente
{
    public Queue<object> Respostas { get; } = new();
    public List<(string Sistema, string Usuario)> Pedidos { get; } = new();
    public Action? AoPedir { get; set; }

    public Task<DecIaResposta> PedirAsync(string sistema, string usuario, CancellationToken ct)
    {
        Pedidos.Add((sistema, usuario));
        AoPedir?.Invoke();
        var r = Respostas.Count > 0 ? Respostas.Dequeue() : new DecIaFalhouException("sem resposta programada");
        if (r is Exception ex) throw ex;
        return Task.FromResult(new DecIaResposta((string)r, "deepseek-flash"));
    }
}

/// <summary>
/// Base dos testes do módulo Decisões: AppDbContext InMemory com um pedaço do vocabulário
/// inicial (nomes iguais aos da migration) e os serviços montados como no Program.cs.
/// O InMemory não tem CHECK, índice único nem transação: os serviços validam as regras.
/// </summary>
public abstract class DecTestBase : IDisposable
{
    protected const string Email = "conferente@local.teste";
    protected const string OutroEmail = "outra@local.teste";

    protected readonly string NomeBanco = Guid.NewGuid().ToString();
    protected readonly AppDbContext Context;
    protected readonly OpcoesFixas Opcoes = new();
    protected readonly ExtratorFalso Extrator = new();
    protected readonly IaFalsa Ia = new();

    protected readonly long TecIa, TecRedes, TemaEtp, TemaPrecos, TipoDecisao, TipoInformacao, DesfSuspensao, DesfDeterminacao, EmissorTcdf, EmissorPgdf;

    protected DecTestBase()
    {
        Context = NovoContexto();
        Context.Database.EnsureCreated();
        Opcoes.CurrentValue.Ia = new DecOpcoesIa { UrlBase = "http://ia.local/", Chave = "teste", Modelo = "deepseek-flash" };

        TecIa = Termo(DecDominios.Lista.Tecnologias, "Inteligência Artificial", "Agentes, modelos de linguagem.");
        TecRedes = Termo(DecDominios.Lista.Tecnologias, "Redes e Conectividade", "Redes locais.");
        TemaEtp = Termo(DecDominios.Lista.Temas, "Planejamento e ETP", "O ETP deve demonstrar a necessidade.");
        TemaPrecos = Termo(DecDominios.Lista.Temas, "Pesquisa de preços", "Cesta de preços.");
        TipoDecisao = Termo(DecDominios.Lista.Tipos, "Decisão");
        TipoInformacao = Termo(DecDominios.Lista.Tipos, "Informação técnica");
        DesfSuspensao = Termo(DecDominios.Lista.Desfechos, "Suspensão cautelar", categoria: DecDominios.Categoria.Suspensao, conta: true);
        DesfDeterminacao = Termo(DecDominios.Lista.Desfechos, "Determinação", categoria: DecDominios.Categoria.Providencia, conta: false);
        EmissorTcdf = Termo(DecDominios.Lista.Emissores, "TCDF");
        EmissorPgdf = Termo(DecDominios.Lista.Emissores, "PGDF");
    }

    protected AppDbContext NovoContexto() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(NomeBanco).Options);

    private int _ordem;

    protected long Termo(string lista, string nome, string? descricao = null, string? categoria = null, bool? conta = null, bool ativo = true)
    {
        var v = new DecVocabulario
        {
            Lista = lista,
            Nome = nome,
            NomeNormalizado = DecTexto.Normalizar(nome),
            Descricao = descricao,
            Ordem = ++_ordem,
            Ativo = ativo,
            Categoria = categoria,
            ContaComoSuspensao = conta
        };
        Context.DecVocabulario.Add(v);
        Context.SaveChanges();
        return v.Id;
    }

    protected DecVocabularioService Vocabulario(AppDbContext? c = null) => new(c ?? Context);
    protected DecProcessoService Processos(AppDbContext? c = null) => new(c ?? Context);
    protected DecDocumentoService Documentos(AppDbContext? c = null) => new(c ?? Context, Processos(c), Opcoes);
    protected DecPublicoService Publico(AppDbContext? c = null) => new(c ?? Context);
    protected DecImportacaoService Importacao(AppDbContext? c = null) => new(c ?? Context);

    protected DecFilaProcessador Fila(AppDbContext? c = null) =>
        new(c ?? Context, Vocabulario(c), Extrator, Ia, Opcoes, NullLogger<DecFilaProcessador>.Instance);

    protected static readonly DecEnvioForm Confirmado = new()
    {
        ConfirmaSemChancelaSigilo = true,
        ConfirmaNaoSessaoReservada = true,
        ConfirmaSemValorSigiloso = true
    };

    /// <summary>Bytes que passam pela checagem de PDF (assinatura %PDF), com conteúdo único.</summary>
    protected static byte[] PdfFalso(string marca) => Encoding.ASCII.GetBytes("%PDF-1.4\n% " + marca + "\n%%EOF\n");

    protected static DecArquivoEnviado Arquivo(string nome, string? marca = null)
    {
        var bytes = PdfFalso(marca ?? nome);
        return new DecArquivoEnviado(nome, bytes.Length, bytes);
    }

    /// <summary>Envia um PDF e devolve o id do documento aceito.</summary>
    protected async Task<long> EnviarAsync(string nome, string email = Email)
    {
        var r = await Documentos().EnviarAsync(new[] { Arquivo(nome) }, Confirmado, email);
        Assert.Equal(DecEnvioResultado.Aceito, r.Single().Resultado);
        return r.Single().DocumentoId!.Value;
    }

    protected DecDocumento Doc(long id)
    {
        using var c = NovoContexto();
        return c.DecDocumentos.Include(d => d.Desfechos).AsNoTracking().Single(d => d.Id == id);
    }

    /// <summary>Documento direto no banco numa situação qualquer (com o PDF falso).</summary>
    protected long Semear(string situacao, string nome = "doc.pdf", long? processoId = null, DateTime? enviadoEm = null, string? sugestao = null)
    {
        var bytes = PdfFalso(nome + Guid.NewGuid());
        var agora = enviadoEm ?? DateTime.UtcNow;
        var d = new DecDocumento
        {
            NomeArquivo = nome,
            TamanhoBytes = bytes.Length,
            Sha256 = DecDocumentoService.Sha256(bytes),
            Situacao = situacao,
            ProcessoId = processoId,
            EnviadoPor = Email,
            EnviadoEm = agora,
            AtualizadoEm = agora,
            Sugestao = sugestao
        };
        Context.DecDocumentos.Add(d);
        Context.SaveChanges();
        Context.DecDocumentoArquivos.Add(new DecDocumentoArquivo { DocumentoId = d.Id, Conteudo = bytes });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();
        return d.Id;
    }

    protected async Task<long> ProcessoAsync(string numero = "00600-00006975/2026-11-e")
    {
        var p = await Processos().CriarAsync(new DecProcessoForm
        {
            Numero = numero,
            EmissorId = EmissorTcdf,
            OrgaoSigla = "DETRAN/DF",
            OrgaoNome = "Departamento de Trânsito do Distrito Federal",
            Objeto = "Monitoramento de tráfego",
            ValorEstimado = 1000m,
            TecnologiaIds = new List<long> { TecIa },
            TemaIds = new List<long> { TemaEtp }
        }, Email);
        Context.ChangeTracker.Clear();
        return p.Id;
    }

    protected DecDocumentoForm FormCompleto(long processoId) => new()
    {
        ProcessoId = processoId,
        TipoId = TipoDecisao,
        Numero = "Decisão nº 1/2026",
        Data = new DateOnly(2026, 6, 26),
        Resumo = "Suspende o pregão.",
        Pontos = new List<string> { "ETP incompleto" },
        DesfechoIds = new List<long> { DesfSuspensao }
    };

    public void Dispose()
    {
        Context.Dispose();
        GC.SuppressFinalize(this);
    }
}
