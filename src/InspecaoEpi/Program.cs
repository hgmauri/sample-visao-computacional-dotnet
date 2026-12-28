using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using InspecaoEpi;
using InspecaoEpi.Imagens;
using InspecaoEpi.Infra;
using InspecaoEpi.Inspecoes;
using InspecaoEpi.Regras;
using InspecaoEpi.Visao;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<OpcoesDeVisao>(builder.Configuration.GetSection("Visao"));
builder.Services.Configure<OpcoesDeRegras>(builder.Configuration.GetSection("Regras"));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

var visao = builder.Configuration.GetSection("Visao").Get<OpcoesDeVisao>() ?? new OpcoesDeVisao();

// Corta upload gigante antes de ler o corpo inteiro
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = visao.TamanhoMaximoEmBytes + 1024 * 1024);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<RepositorioDeInspecoes>();
builder.Services.AddSingleton<RegrasDeEpi>();
builder.Services.AddSingleton<InspetorVisual>();
builder.Services.AddSingleton<ServicoDeInspecao>();

// Sem endpoint configurado roda com o modelo simulado (CI e primeira execução)
var endpoint = builder.Configuration["Foundry:Endpoint"];
var usandoFoundry = !string.IsNullOrWhiteSpace(endpoint);
builder.Services
    .AddChatClient(_ => usandoFoundry
        ? Foundry.CriarChat(endpoint!, builder.Configuration["Foundry:Deployment"] ?? "gpt-5.4-mini")
        : new ChatClientSimulado())
    .UseLogging();

// Cada imagem custa tokens: limite por minuto evita que uma câmera com defeito estoure a conta
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("inspecoes", _ => RateLimitPartition.GetFixedWindowLimiter("todas", _ => new FixedWindowRateLimiterOptions
    {
        PermitLimit = visao.InspecoesPorMinuto,
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0,
    }));
});

var app = builder.Build();
app.UseRateLimiter();

app.MapGet("/saude", () => Results.Ok(new
{
    status = "ok",
    modelo = usandoFoundry ? "foundry" : "simulado",
    chamadasAoModeloSimulado = ChatClientSimulado.Chamadas,
}));

var api = app.MapGroup("").AddEndpointFilter(async (ctx, next) =>
{
    var esperada = ctx.HttpContext.RequestServices.GetRequiredService<IConfiguration>()["Seguranca:ApiKey"] ?? "";
    var recebida = ctx.HttpContext.Request.Headers["X-Api-Key"].ToString();
    var ok = esperada.Length > 0 && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(esperada), Encoding.UTF8.GetBytes(recebida));
    return ok ? await next(ctx) : Results.Unauthorized();
});

api.MapPost("/inspecoes", async ([FromForm] string? area, [FromForm] string? camera, IFormFile? imagem,
    ServicoDeInspecao servico, IOptions<OpcoesDeVisao> opcoes, CancellationToken ct) =>
{
    if (imagem is null)
        return Results.Problem("Envie a imagem no campo 'imagem' (multipart/form-data).", statusCode: 400);
    if (imagem.Length > opcoes.Value.TamanhoMaximoEmBytes)
        return Results.Problem($"Imagem maior que {opcoes.Value.TamanhoMaximoEmBytes / 1024 / 1024} MB.", statusCode: 413);

    using var memoria = new MemoryStream();
    await imagem.CopyToAsync(memoria, ct);

    var resultado = await servico.InspecionarAsync(area, camera, memoria.ToArray(), ct);
    if (resultado.Erro is { } erro)
        return Results.Problem(erro.Mensagem, statusCode: erro.Status);

    return Results.Ok(new { inspecao = resultado.Inspecao, deCache = resultado.DeCache });
})
.DisableAntiforgery()
.RequireRateLimiting("inspecoes");

api.MapGet("/inspecoes/{id:guid}", (Guid id, RepositorioDeInspecoes repo) =>
    repo.Buscar(id) is { } i ? Results.Ok(i) : Results.NotFound());

api.MapGet("/inspecoes/{id:guid}/anotada.svg", (Guid id, RepositorioDeInspecoes repo, IOptions<OpcoesDeRegras> regras) =>
{
    if (repo.Buscar(id) is not { } inspecao) return Results.NotFound();
    if (repo.Imagem(id) is not var (bytes, mediaType))
        return Results.Problem("A imagem já foi apagada pela política de retenção; o resultado continua disponível.", statusCode: 410);
    var svg = AnotadorSvg.Gerar(inspecao, bytes, mediaType, regras.Value.Areas[inspecao.Area]);
    return Results.Text(svg, "image/svg+xml");
});

// Fila do revisor: tudo que o modelo não teve segurança para decidir
api.MapGet("/revisao", (RepositorioDeInspecoes repo) =>
    Results.Ok(repo.Todas().Where(i => i.Decisao == Decisao.RevisaoHumana && i.Revisao is null)));

// Também aceita auditoria por amostragem de inspeções que o modelo decidiu sozinho
api.MapPost("/revisao/{id:guid}", (Guid id, PedidoDeRevisao pedido, RepositorioDeInspecoes repo, TimeProvider relogio) =>
{
    if (pedido.Decisao == Decisao.RevisaoHumana || string.IsNullOrWhiteSpace(pedido.Revisor))
        return Results.Problem("Informe a decisão (Conforme ou NaoConforme) e quem revisou.", statusCode: 400);
    var revisada = repo.Revisar(id, new RevisaoHumana(pedido.Decisao, pedido.Revisor, pedido.Comentario, relogio.GetUtcNow()));
    return revisada is null ? Results.NotFound() : Results.Ok(revisada);
});

api.MapGet("/metricas", (RepositorioDeInspecoes repo) => Results.Ok(Metricas.Calcular(repo.Todas())));

app.Run();
